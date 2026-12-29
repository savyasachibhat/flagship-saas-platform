namespace SupportHub.Api.Infrastructure.Payments.Options;

public class StripeOptions
{
    public const string SectionName = "Stripe";

    /// <summary>Your Stripe test-mode secret key (starts with sk_test_). Leave blank until you have one.</summary>
    public string SecretKey { get; set; } = "";

    /// <summary>The signing secret for your webhook endpoint (starts with whsec_). Leave blank until you have one.</summary>
    public string WebhookSecret { get; set; } = "";

    /// <summary>
    /// Where Stripe sends the tenant admin back after a successful checkout. Stripe fills in
    /// {CHECKOUT_SESSION_ID}; we fill in {SUBSCRIPTION_ID} ourselves before handing this to
    /// Stripe, since Stripe only knows about its own session id, not our subscription id.
    /// </summary>
    public string SuccessUrl { get; set; } = "http://localhost:4200/billing/success?subscriptionId={SUBSCRIPTION_ID}&session_id={CHECKOUT_SESSION_ID}";

    /// <summary>Where Stripe sends the tenant admin back if they cancel checkout.</summary>
    public string CancelUrl { get; set; } = "http://localhost:4200/billing/cancelled";
}
