using SupportHub.Api.Domain.Entities.Billing;

namespace SupportHub.Api.Application.Abstractions;

public record StripeCheckoutSession(string SessionId, string CheckoutUrl);

public interface IStripeCheckoutClient
{
    Task<StripeCheckoutSession> CreateSessionAsync(TenantSubscription subscription, string idempotencyKey, CancellationToken cancellationToken);
}
