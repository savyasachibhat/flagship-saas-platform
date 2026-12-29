using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Api.Controllers;

/// <summary>
/// Deliberately not tenant-scoped (see TenantResolutionMiddleware's exempt-path list) - creating
/// a new tenant is, definitionally, something that happens before that tenant's own data
/// isolation can apply to it.
/// </summary>
[ApiController]
[Route("api/tenants")]
public class TenantsController(SupportHubDbContext db) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<TenantResponse>> Create([FromBody] CreateTenantRequest request, CancellationToken cancellationToken)
    {
        if (await db.Tenants.AnyAsync(t => t.Slug == request.Slug.ToLowerInvariant(), cancellationToken))
        {
            return Problem(title: "Slug already in use", detail: $"A tenant with slug '{request.Slug}' already exists.", statusCode: StatusCodes.Status409Conflict);
        }

        var tenant = Tenant.Create(request.Name, request.Slug);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync(cancellationToken);

        return Ok(new TenantResponse(tenant.Id.Value, tenant.Name, tenant.Slug));
    }
}
