namespace SupportHub.Api.Application.Abstractions;

public interface IStripeWebhookVerifier
{
    Stripe.Event ConstructEvent(string json, string stripeSignatureHeader);
}
