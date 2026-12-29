using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SupportHub.Api.Domain.Entities.Billing;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Middleware;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

public class BillingTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public BillingTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<TenantSubscription> FindSubscriptionAsync(int subscriptionId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
        // IgnoreQueryFilters() - this fresh DbContext scope has no CurrentTenantService set (it
        // never went through TenantResolutionMiddleware), so the normal tenant query filter
        // would hide every row. Fine for a test assertion reaching in directly; BillingWebhookService
        // itself has the same real need and its own doc comment explaining why it's safe there.
        return await db.TenantSubscriptions.IgnoreQueryFilters().FirstAsync(s => s.Id == subscriptionId);
    }

    private static HttpRequestMessage BuildWebhookRequest(string json, string signatureHeader)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/stripe")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Stripe-Signature", signatureHeader);
        return request;
    }

    [Fact]
    public async Task GetPlans_ReturnsTheSeededCatalog()
    {
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", $"acme-{Guid.NewGuid():N}");

        var plans = await client.GetFromJsonAsync<List<PlanResponse>>("/api/billing/plans");

        plans.Should().Contain(p => p.Name == "Pro").And.Contain(p => p.Name == "Enterprise");
    }

    [Fact]
    public async Task Checkout_ReturnsSessionAndCreatesAPendingSubscription()
    {
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", $"acme-{Guid.NewGuid():N}");
        var plans = await client.GetFromJsonAsync<List<PlanResponse>>("/api/billing/plans");
        var proPlan = plans!.Single(p => p.Name == "Pro");

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/billing/checkout")
        {
            Content = JsonContent.Create(new CheckoutRequest(proPlan.Id, "priya@acme.test")),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = (await response.Content.ReadFromJsonAsync<CheckoutResponse>())!;
        body.CheckoutUrl.Should().NotBeNullOrWhiteSpace();

        var subscription = await FindSubscriptionAsync(body.SubscriptionId);
        subscription.Status.Should().Be(TenantSubscriptionStatus.Pending);
        subscription.StripeCheckoutSessionId.Should().Be(body.StripeSessionId);
        subscription.AmountInPaise.Should().Be(proPlan.PriceInPaise);
    }

    [Fact]
    public async Task Checkout_RetriedWithSameIdempotencyKey_ReturnsSameSubscriptionInsteadOfCreatingANewOne()
    {
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", $"acme-{Guid.NewGuid():N}");
        var plans = await client.GetFromJsonAsync<List<PlanResponse>>("/api/billing/plans");
        var proPlan = plans!.Single(p => p.Name == "Pro");
        var idempotencyKey = Guid.NewGuid().ToString();

        async Task<CheckoutResponse> PostAsync()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/billing/checkout")
            {
                Content = JsonContent.Create(new CheckoutRequest(proPlan.Id, "priya@acme.test")),
            };
            request.Headers.Add("Idempotency-Key", idempotencyKey);
            var response = await client.SendAsync(request);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.Content.ReadFromJsonAsync<CheckoutResponse>())!;
        }

        var first = await PostAsync();
        var second = await PostAsync();

        second.SubscriptionId.Should().Be(first.SubscriptionId);
        second.StripeSessionId.Should().Be(first.StripeSessionId);
    }

    [Fact]
    public async Task Checkout_WithoutIdempotencyKeyHeader_ReturnsBadRequest()
    {
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", $"acme-{Guid.NewGuid():N}");
        var plans = await client.GetFromJsonAsync<List<PlanResponse>>("/api/billing/plans");

        var response = await client.PostAsJsonAsync("/api/billing/checkout", new CheckoutRequest(plans!.First().Id, "priya@acme.test"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Checkout_WithUnknownPlanId_ReturnsBadRequest()
    {
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", $"acme-{Guid.NewGuid():N}");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/billing/checkout")
        {
            Content = JsonContent.Create(new CheckoutRequest(99999, "priya@acme.test")),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Checkout_AsAnAgent_IsForbidden_OnlyTenantAdminCanManageBilling()
    {
        var slug = $"acme-{Guid.NewGuid():N}";
        await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", slug);

        // Second user registered in the same tenant becomes Agent (see IdentitySeeder) - Agent
        // has no tenant.manage permission.
        _client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);
        _client.DefaultRequestHeaders.Add(TenantResolutionMiddleware.TenantSlugHeaderName, slug);
        var agentEmail = $"agent-{Guid.NewGuid():N}@{slug}.test";
        await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(agentEmail, TestAuthHelper.DefaultPassword, "Rohan", "Verma"));
        var login = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(agentEmail, TestAuthHelper.DefaultPassword));
        var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        _client.DefaultRequestHeaders.Remove(TenantResolutionMiddleware.TenantSlugHeaderName);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var plans = await _client.GetFromJsonAsync<List<PlanResponse>>("/api/billing/plans");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/billing/checkout")
        {
            Content = JsonContent.Create(new CheckoutRequest(plans!.First().Id, "rohan@acme.test")),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ValidlySignedCheckoutCompletedEvent_ActivatesTheMatchingSubscription()
    {
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", $"acme-{Guid.NewGuid():N}");
        var plans = await client.GetFromJsonAsync<List<PlanResponse>>("/api/billing/plans");
        var checkoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/billing/checkout")
        {
            Content = JsonContent.Create(new CheckoutRequest(plans!.First().Id, "priya@acme.test")),
        };
        checkoutRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var checkoutResponse = (await (await client.SendAsync(checkoutRequest)).Content.ReadFromJsonAsync<CheckoutResponse>())!;

        var (json, signature) = StripeTestEvents.CheckoutSessionCompleted(
            eventId: $"evt_{Guid.NewGuid():N}", checkoutResponse.StripeSessionId, CustomWebApplicationFactory.TestWebhookSecret);

        var response = await _client.SendAsync(BuildWebhookRequest(json, signature));
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var subscription = await FindSubscriptionAsync(checkoutResponse.SubscriptionId);
        subscription.Status.Should().Be(TenantSubscriptionStatus.Active);
        subscription.ActivatedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task WebhookWithAnInvalidSignature_IsRejectedAndDoesNotTouchTheSubscription()
    {
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", $"acme-{Guid.NewGuid():N}");
        var plans = await client.GetFromJsonAsync<List<PlanResponse>>("/api/billing/plans");
        var checkoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/billing/checkout")
        {
            Content = JsonContent.Create(new CheckoutRequest(plans!.First().Id, "priya@acme.test")),
        };
        checkoutRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var checkoutResponse = (await (await client.SendAsync(checkoutRequest)).Content.ReadFromJsonAsync<CheckoutResponse>())!;

        var (json, _) = StripeTestEvents.CheckoutSessionCompleted(
            eventId: $"evt_{Guid.NewGuid():N}", checkoutResponse.StripeSessionId, CustomWebApplicationFactory.TestWebhookSecret);

        var response = await _client.SendAsync(BuildWebhookRequest(json, "t=1,v1=not_a_real_signature"));
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var subscription = await FindSubscriptionAsync(checkoutResponse.SubscriptionId);
        subscription.Status.Should().Be(TenantSubscriptionStatus.Pending);
    }

    [Fact]
    public async Task TheSameEventIdDeliveredTwice_IsOnlyRecordedAsProcessedOnce()
    {
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", $"acme-{Guid.NewGuid():N}");
        var plans = await client.GetFromJsonAsync<List<PlanResponse>>("/api/billing/plans");
        var checkoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/billing/checkout")
        {
            Content = JsonContent.Create(new CheckoutRequest(plans!.First().Id, "priya@acme.test")),
        };
        checkoutRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var checkoutResponse = (await (await client.SendAsync(checkoutRequest)).Content.ReadFromJsonAsync<CheckoutResponse>())!;

        var eventId = $"evt_{Guid.NewGuid():N}";
        var (json, signature) = StripeTestEvents.CheckoutSessionCompleted(eventId, checkoutResponse.StripeSessionId, CustomWebApplicationFactory.TestWebhookSecret);

        var first = await _client.SendAsync(BuildWebhookRequest(json, signature));
        var second = await _client.SendAsync(BuildWebhookRequest(json, signature));

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SupportHubDbContext>();
        var processedCount = await db.ProcessedWebhookEvents.CountAsync(e => e.StripeEventId == eventId);

        processedCount.Should().Be(1);
    }
}
