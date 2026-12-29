using Microsoft.Extensions.Options;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Infrastructure.Payments.Options;
using Stripe;

namespace SupportHub.Api.Infrastructure.Payments;

public class StripeWebhookVerifier(IOptions<StripeOptions> stripeOptions) : IStripeWebhookVerifier
{
    private readonly StripeOptions _options = stripeOptions.Value;

    public Event ConstructEvent(string json, string stripeSignatureHeader) =>
        EventUtility.ConstructEvent(json, stripeSignatureHeader, _options.WebhookSecret);
}
