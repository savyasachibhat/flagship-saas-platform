using Microsoft.Extensions.Options;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Entities.Billing;
using SupportHub.Api.Infrastructure.Payments.Options;
using Stripe;
using Stripe.Checkout;

namespace SupportHub.Api.Infrastructure.Payments;

/// <summary>
/// Real implementation, backed by Stripe's own .NET SDK and Stripe-hosted Checkout page. The
/// injected HttpClient ("Stripe") carries the resilience pipeline registered in Program.cs
/// (retry + circuit breaker + timeout) - Stripe.net's SystemNetHttpClient wraps that HttpClient
/// so every call to the Stripe API goes through the same pipeline instead of making its own bare
/// HttpClient internally.
/// </summary>
public class StripeCheckoutClient : IStripeCheckoutClient
{
    private readonly StripeOptions _options;
    private readonly Lazy<SessionService> _sessionService;

    public StripeCheckoutClient(IOptions<StripeOptions> stripeOptions, IHttpClientFactory httpClientFactory)
    {
        _options = stripeOptions.Value;

        // Lazy, not constructed here - found live, not in any test: Stripe.net's own StripeClient
        // constructor throws immediately ("API key cannot be the empty string") if SecretKey is
        // blank, which is the correct, documented default for this "ready to connect, not pre-
        // connected" project. The bug was that BillingController constructor-injects
        // BillingCheckoutService (which depends on this class) for EVERY action on that
        // controller, including GET /api/billing/plans, which never touches Stripe at all - DI
        // had to construct this whole object graph just to instantiate the controller, so an
        // unconfigured Stripe key crashed plan browsing too, confirmed live via curl (a 500 on
        // GET /api/billing/plans with an empty-string-API-key stack trace, not anything related
        // to listing plans). Deferring construction until CreateSessionAsync is actually called
        // means checkout still correctly fails without a real key, but browsing plans doesn't.
        _sessionService = new Lazy<SessionService>(() =>
        {
            // maxNetworkRetries: 0 - Stripe.net's SystemNetHttpClient retries transient failures
            // itself by default, completely independent of and invisible to the resilience
            // pipeline on the "Stripe" HttpClient below. Left at its default, every single Polly-
            // level attempt would silently become multiple real network calls, multiplying actual
            // Stripe API traffic and confusing the circuit breaker's failure count. Disabling it
            // here makes the Polly pipeline the one and only retry authority.
            var stripeClient = new StripeClient(
                apiKey: _options.SecretKey,
                httpClient: new SystemNetHttpClient(httpClientFactory.CreateClient("Stripe"), maxNetworkRetries: 0));
            return new SessionService(stripeClient);
        });
    }

    public async Task<StripeCheckoutSession> CreateSessionAsync(TenantSubscription subscription, string idempotencyKey, CancellationToken cancellationToken)
    {
        // Mode "payment" (a one-time charge), not "subscription" - a deliberate scope cut.
        // Real recurring billing would use Stripe's subscription-mode Checkout with a recurring
        // Price object and the invoice.paid/customer.subscription.updated webhook family instead
        // of checkout.session.completed alone; that's real additional surface area this project
        // doesn't need to prove the checkout + webhook + resilience pattern itself.
        var sessionOptions = new SessionCreateOptions
        {
            Mode = "payment",
            ClientReferenceId = subscription.Id.ToString(),
            CustomerEmail = subscription.BillingEmail,
            SuccessUrl = _options.SuccessUrl.Replace("{SUBSCRIPTION_ID}", subscription.Id.ToString()),
            CancelUrl = _options.CancelUrl,
            LineItems =
            [
                new SessionLineItemOptions
                {
                    Quantity = 1,
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = subscription.Currency,
                        UnitAmount = subscription.AmountInPaise,
                        ProductData = new SessionLineItemPriceDataProductDataOptions { Name = $"SupportHub {subscription.PlanName} plan" },
                    },
                },
            ],
        };

        // Passing our own idempotency key through to Stripe too: if our API call gets retried
        // (e.g. the process crashes after calling Stripe but before saving the result), Stripe
        // hands back the *same* session instead of creating a second, duplicate one.
        var requestOptions = new RequestOptions
        {
            ApiKey = _options.SecretKey,
            IdempotencyKey = idempotencyKey,
        };

        var session = await _sessionService.Value.CreateAsync(sessionOptions, requestOptions, cancellationToken);

        return new StripeCheckoutSession(session.Id, session.Url);
    }
}
