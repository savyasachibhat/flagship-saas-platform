using System.Net.Http.Json;
using FluentAssertions;
using SupportHub.Api.Controllers;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Tests.Integration;

/// <summary>
/// Proves the full outbox -> message bus -> consumer pipeline actually works end to end, not
/// just that each piece compiles in isolation: a real Stripe-signed webhook activates a
/// subscription, which writes an OutboxMessage in the same transaction; OutboxDispatcher (polling
/// every 100ms in Testing, see Program.cs) picks it up and publishes to the in-memory channel;
/// SubscriptionEventConsumer reads it and sends a real welcome notification. Genuinely
/// asynchronous now (unlike the synchronous ticket-notification path), so this polls for the
/// result instead of asserting immediately after the webhook call returns.
/// </summary>
public class MessagingTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public MessagingTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    private async Task<List<NotificationResponse>?> PollForNotificationAsync(HttpClient client, Func<NotificationResponse, bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            var notifications = await client.GetFromJsonAsync<List<NotificationResponse>>("/api/notifications");
            if (notifications is not null && notifications.Any(predicate))
            {
                return notifications;
            }

            await Task.Delay(50);
        }

        return null;
    }

    [Fact]
    public async Task ActivatingASubscription_ViaWebhook_EventuallySendsAWelcomeNotification_ThroughTheRealQueuePipeline()
    {
        var client = await TestAuthHelper.CreateTenantWithAuthenticatedClientAsync(_client, "Acme Corp", $"acme-{Guid.NewGuid():N}");
        var plans = await client.GetFromJsonAsync<List<PlanResponse>>("/api/billing/plans");
        var plan = plans!.First();

        var checkoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/billing/checkout")
        {
            Content = JsonContent.Create(new CheckoutRequest(plan.Id, "priya@acme.test")),
        };
        checkoutRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var checkoutResponse = (await (await client.SendAsync(checkoutRequest)).Content.ReadFromJsonAsync<CheckoutResponse>())!;

        var (json, signature) = StripeTestEvents.CheckoutSessionCompleted(
            eventId: $"evt_{Guid.NewGuid():N}", checkoutResponse.StripeSessionId, CustomWebApplicationFactory.TestWebhookSecret);
        var webhookRequest = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/stripe")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        webhookRequest.Headers.Add("Stripe-Signature", signature);
        var webhookResponse = await _client.SendAsync(webhookRequest);
        webhookResponse.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);

        var notifications = await PollForNotificationAsync(client, n => n.Subject.Contains(plan.Name) && n.Recipient == "priya@acme.test");

        notifications.Should().NotBeNull("the outbox dispatcher and consumer should have processed the message well within the poll window");
        notifications!.Should().ContainSingle(n => n.Subject.Contains(plan.Name) && n.Recipient == "priya@acme.test" && n.Sent);
    }
}
