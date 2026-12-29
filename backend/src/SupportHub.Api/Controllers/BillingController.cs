using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Application.Billing;
using SupportHub.Api.Authorization;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Api.Controllers;

[ApiController]
[Route("api/billing")]
[Authorize]
public class BillingController(SupportHubDbContext db, ICurrentTenantService currentTenant, BillingCheckoutService checkoutService) : ControllerBase
{
    [HttpGet("plans")]
    public async Task<ActionResult<IReadOnlyList<PlanResponse>>> GetPlans(CancellationToken cancellationToken)
    {
        var plans = await db.SubscriptionPlans
            .Select(p => new PlanResponse(p.Id, p.Name, p.Description, p.PriceInPaise, p.Currency, p.BillingPeriodLabel))
            .ToListAsync(cancellationToken);

        return Ok(plans);
    }

    [HttpGet("subscription")]
    public async Task<ActionResult<SubscriptionStatusResponse>> GetCurrentSubscription(CancellationToken cancellationToken)
    {
        var latest = await db.TenantSubscriptions
            .OrderByDescending(s => s.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        return latest is null
            ? NotFound(new { message = "This tenant has no subscription yet - still on the free Starter plan." })
            : Ok(new SubscriptionStatusResponse(latest.Id, latest.PlanName, latest.Status.ToString(), latest.AmountInPaise, latest.Currency, latest.CreatedAtUtc, latest.ActivatedAtUtc));
    }

    [HttpPost("checkout")]
    [Authorize(Policy = Policies.CanManageTenant)]
    public async Task<ActionResult<CheckoutResponse>> Checkout(
        [FromBody] CheckoutRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (currentTenant.TenantId is not { } tenantId)
        {
            return Problem(title: "No tenant resolved", statusCode: StatusCodes.Status400BadRequest);
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Problem(
                title: "Missing Idempotency-Key header",
                detail: "Send a unique Idempotency-Key header with every checkout request so a retry doesn't create a duplicate subscription attempt.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            var response = await checkoutService.CreateCheckoutAsync(tenantId, request, idempotencyKey, cancellationToken);
            return Ok(response);
        }
        catch (PlanNotFoundException ex)
        {
            return Problem(title: "Unknown plan", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
