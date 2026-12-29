using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.GraphQL.Types;
using SupportHub.Api.Infrastructure.Persistence;

namespace SupportHub.Api.GraphQL;

/// <summary>
/// A read-only query surface alongside the existing REST API (Controllers/), not a replacement
/// for it - mutations (create/comment/close/etc.) stay REST-only. The point being demonstrated
/// here is picking the right tool for each job: REST for commands with real side effects and a
/// predictable URL-per-action shape, GraphQL for a flexible admin dashboard that wants to ask
/// for exactly the ticket/customer fields it needs in one round trip, without a new endpoint
/// for every new combination of fields a future dashboard view might want.
///
/// A real bug found live, not assumed away: HotChocolate resolvers do NOT share ASP.NET Core's
/// per-HTTP-request DI scope the way a controller action does - HotChocolate's execution engine
/// resolves "pure code first" parameters (SupportHubDbContext, ICurrentTenantService) from its
/// own internal execution scope, created independently of HttpContext.RequestServices (this is
/// deliberate on HotChocolate's part, to let resolver fields execute safely in parallel without
/// unsafely sharing one scope's state across concurrent field resolution). The practical effect:
/// a brand-new CurrentTenantService was being injected into every query, with TenantId always
/// null - TenantResolutionMiddleware's Set() call earlier in the same request was invisible to
/// it. Confirmed directly (ModifyRequestOptions(IncludeExceptionDetails) surfaced the real
/// "No tenant resolved" exception and its stack trace, not guessed from documentation) before
/// writing the fix below: inject IHttpContextAccessor instead (its ambient-via-AsyncLocal
/// HttpContext reference is NOT scope-bound the way normal DI parameter injection is), and pull
/// SupportHubDbContext/ICurrentTenantService explicitly from the *real* HttpContext.RequestServices
/// - the one TenantResolutionMiddleware actually set state on.
/// </summary>
public class Query
{
    public async Task<IReadOnlyList<TicketType>> GetTickets(
        IHttpContextAccessor httpContextAccessor, string? status, CancellationToken cancellationToken)
    {
        var (db, _) = ResolveRequestScopedServices(httpContextAccessor);

        var query = db.Tickets.AsQueryable();
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<TicketStatus>(status, ignoreCase: true, out var parsedStatus))
        {
            query = query.Where(t => t.Status == parsedStatus);
        }

        var tickets = await query.Include(t => t.Comments).AsSplitQuery()
            .OrderByDescending(t => t.LastActivityAtUtc)
            .ToListAsync(cancellationToken);

        return tickets.Select(ToTicketType).ToList();
    }

    public async Task<TicketType?> GetTicket(IHttpContextAccessor httpContextAccessor, Guid id, CancellationToken cancellationToken)
    {
        var (db, _) = ResolveRequestScopedServices(httpContextAccessor);

        var ticket = await db.Tickets.Include(t => t.Comments).AsSplitQuery()
            .FirstOrDefaultAsync(t => t.Id == new TicketId(id), cancellationToken);
        return ticket is null ? null : ToTicketType(ticket);
    }

    public async Task<IReadOnlyList<CustomerType>> GetCustomers(IHttpContextAccessor httpContextAccessor, CancellationToken cancellationToken)
    {
        var (db, _) = ResolveRequestScopedServices(httpContextAccessor);

        return await db.Customers
            .OrderBy(c => c.Name)
            .Select(c => new CustomerType(c.Id.Value, c.Name, c.Email.Value, c.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    private static (SupportHubDbContext Db, ICurrentTenantService CurrentTenant) ResolveRequestScopedServices(IHttpContextAccessor httpContextAccessor)
    {
        var requestServices = httpContextAccessor.HttpContext?.RequestServices
            ?? throw new InvalidOperationException("No HttpContext available - this query must run inside a real HTTP request.");

        var currentTenant = requestServices.GetRequiredService<ICurrentTenantService>();
        if (currentTenant.TenantId is null)
        {
            // HotChocolate wraps any thrown exception into a real GraphQL error response by
            // default - no HotChocolate-specific exception type needed for this to surface
            // correctly to the client. In practice TenantResolutionMiddleware already blocks
            // any non-exempt request (including /graphql) before this point is ever reached -
            // this is defense in depth for if that exempt-path list ever changes, not dead code
            // removed outright, but also not something the current pipeline can actually trigger.
            throw new InvalidOperationException($"No tenant resolved - send the '{Middleware.TenantResolutionMiddleware.TenantSlugHeaderName}' header.");
        }

        return (requestServices.GetRequiredService<SupportHubDbContext>(), currentTenant);
    }

    private static TicketType ToTicketType(Ticket t) => new(
        t.Id.Value, t.CustomerId.Value, t.Subject, t.Description, t.Status.ToString(), t.Priority.ToString(),
        t.CreatedAtUtc, t.LastActivityAtUtc, t.ClosedAtUtc, t.Comments.Count);
}
