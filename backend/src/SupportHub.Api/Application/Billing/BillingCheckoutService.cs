using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Entities.Billing;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.Observability;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Api.Application.Billing;

public class PlanNotFoundException(int planId) : Exception($"Plan {planId} does not exist.");

public class BillingCheckoutService(SupportHubDbContext db, IStripeCheckoutClient stripeClient, SupportHubMetrics metrics)
{
    /// <summary>
    /// Creates a pending subscription attempt and a Stripe Checkout Session for it. Safe to call
    /// again with the same idempotency key (a network retry, a double-click) - it will not
    /// create a second attempt or a second Stripe session; it just hands back the first result.
    /// </summary>
    public async Task<CheckoutResponse> CreateCheckoutAsync(
        TenantId tenantId, CheckoutRequest request, string idempotencyKey, CancellationToken cancellationToken)
    {
        var existing = await db.IdempotentRequests
            .FirstOrDefaultAsync(r => r.IdempotencyKey == idempotencyKey, cancellationToken);

        if (existing is not null)
        {
            return JsonSerializer.Deserialize<CheckoutResponse>(existing.ResponseBodyJson)!;
        }

        var plan = await db.SubscriptionPlans.FirstOrDefaultAsync(p => p.Id == request.PlanId, cancellationToken)
            ?? throw new PlanNotFoundException(request.PlanId);

        var subscription = new TenantSubscription
        {
            TenantId = tenantId,
            PlanId = plan.Id,
            PlanName = plan.Name,
            BillingEmail = request.BillingEmail,
            AmountInPaise = plan.PriceInPaise,
            Currency = plan.Currency,
        };

        db.TenantSubscriptions.Add(subscription);
        await db.SaveChangesAsync(cancellationToken);

        var session = await stripeClient.CreateSessionAsync(subscription, idempotencyKey, cancellationToken);
        subscription.StripeCheckoutSessionId = session.SessionId;
        await db.SaveChangesAsync(cancellationToken);
        metrics.RecordCheckoutCreated(plan.Name);

        var response = new CheckoutResponse(subscription.Id, session.CheckoutUrl, session.SessionId);

        db.IdempotentRequests.Add(new IdempotentRequest
        {
            IdempotencyKey = idempotencyKey,
            Endpoint = "POST /api/billing/checkout",
            TenantSubscriptionId = subscription.Id,
            ResponseBodyJson = JsonSerializer.Serialize(response),
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another request with the same key won the race and saved first - return what it
            // saved instead of ours.
            var saved = await db.IdempotentRequests
                .AsNoTracking()
                .FirstAsync(r => r.IdempotencyKey == idempotencyKey, cancellationToken);
            return JsonSerializer.Deserialize<CheckoutResponse>(saved.ResponseBodyJson)!;
        }

        return response;
    }
}
