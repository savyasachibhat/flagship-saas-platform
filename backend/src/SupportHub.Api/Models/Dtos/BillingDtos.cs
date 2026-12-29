using System.ComponentModel.DataAnnotations;

namespace SupportHub.Api.Models.Dtos;

public record PlanResponse(int Id, string Name, string Description, long PriceInPaise, string Currency, string BillingPeriodLabel);

public record CheckoutRequest(
    [Required] int PlanId,
    [Required, EmailAddress] string BillingEmail
);

public record CheckoutResponse(int SubscriptionId, string CheckoutUrl, string StripeSessionId);

public record SubscriptionStatusResponse(
    int SubscriptionId, string PlanName, string Status, long AmountInPaise, string Currency,
    DateTime CreatedAtUtc, DateTime? ActivatedAtUtc);
