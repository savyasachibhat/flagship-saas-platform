using Microsoft.AspNetCore.Mvc;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Application.Billing;
using Stripe;

namespace SupportHub.Api.Controllers;

/// <summary>
/// Deliberately not [Authorize] and not tenant-scoped - Stripe calls this directly, server to
/// server, with no JWT and no tenant header at all. See TenantResolutionMiddleware's exempt-path
/// list and BillingWebhookService's own doc comment for how the real identity check here is the
/// Stripe signature, not auth middleware.
/// </summary>
[ApiController]
[Route("api/webhooks")]
public class WebhooksController(
    IStripeWebhookVerifier webhookVerifier, BillingWebhookService webhookService, ILogger<WebhooksController> logger)
    : ControllerBase
{
    [HttpPost("stripe")]
    public async Task<IActionResult> Stripe(CancellationToken cancellationToken)
    {
        var json = await new StreamReader(Request.Body).ReadToEndAsync(cancellationToken);
        var signatureHeader = Request.Headers["Stripe-Signature"].ToString();

        Event stripeEvent;
        try
        {
            stripeEvent = webhookVerifier.ConstructEvent(json, signatureHeader);
        }
        catch (StripeException ex)
        {
            logger.LogWarning(ex, "Rejected a webhook call with an invalid Stripe signature.");
            return BadRequest(new { error = "Invalid signature." });
        }

        await webhookService.HandleEventAsync(stripeEvent, cancellationToken);

        // Stripe just needs a fast 200 - it has nothing useful to do with a response body.
        return Ok();
    }
}
