using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Infrastructure.Tenancy;

namespace SupportHub.Tests.Infrastructure;

/// <summary>
/// Deliberately Sqlite, not EF Core's InMemory provider - 08-payments-webhooks (a different
/// project in this same portfolio) found that InMemory doesn't enforce unique constraints the
/// way a real relational database does; the equivalent risk here is InMemory evaluating a query
/// filter expression client-side even if the exact same expression wouldn't actually translate
/// to real SQL against SQL Server. Sqlite is a real relational engine that forces EF Core to
/// genuinely translate the HasQueryFilter expressions in SupportHubDbContext, so a passing test
/// here is real evidence the filters work, not just evidence they didn't crash against a
/// provider lenient enough to paper over a translation gap.
/// </summary>
public class MultiTenancyIsolationTests
{
    private static async Task<(SupportHubDbContext Db, CurrentTenantService TenantService, SqliteConnection Connection)> CreateContextAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var tenantService = new CurrentTenantService();
        var options = new DbContextOptionsBuilder<SupportHubDbContext>().UseSqlite(connection).Options;
        var db = new SupportHubDbContext(options, tenantService);
        await db.Database.EnsureCreatedAsync();

        return (db, tenantService, connection);
    }

    [Fact]
    public async Task QueryingTickets_OnlyReturnsTheCurrentTenants_NotAnotherTenants()
    {
        var (db, tenantService, connection) = await CreateContextAsync();
        await using var _ = connection;
        await using var __ = db;

        var tenantA = Tenant.Create("Acme Corp", "acme");
        var tenantB = Tenant.Create("Globex Corp", "globex");
        db.Tenants.AddRange(tenantA, tenantB);

        var customerA = Customer.Create(tenantA.Id, "Priya Sharma", new EmailAddress("priya@acme.test"));
        var customerB = Customer.Create(tenantB.Id, "Rohan Verma", new EmailAddress("rohan@globex.test"));
        db.Customers.AddRange(customerA, customerB);

        var ticketA = Ticket.Open(tenantA.Id, customerA.Id, "Acme's printer is broken", "desc", TicketPriority.Low);
        var ticketB = Ticket.Open(tenantB.Id, customerB.Id, "Globex's VPN is down", "desc", TicketPriority.Low);
        db.Tickets.AddRange(ticketA, ticketB);

        await db.SaveChangesAsync();

        tenantService.Set(tenantA.Id);
        var visibleTickets = await db.Tickets.ToListAsync();
        var visibleCustomers = await db.Customers.ToListAsync();

        visibleTickets.Should().ContainSingle(t => t.Id == ticketA.Id);
        visibleTickets.Should().NotContain(t => t.Id == ticketB.Id);
        visibleCustomers.Should().ContainSingle(c => c.Id == customerA.Id);
        visibleCustomers.Should().NotContain(c => c.Id == customerB.Id);
    }

    [Fact]
    public async Task QueryingWithNoTenantSet_ReturnsNothing_FailsClosedRatherThanLeakingEveryTenant()
    {
        var (db, tenantService, connection) = await CreateContextAsync();
        await using var _ = connection;
        await using var __ = db;

        var tenant = Tenant.Create("Acme Corp", "acme");
        db.Tenants.Add(tenant);
        var customer = Customer.Create(tenant.Id, "Priya Sharma", new EmailAddress("priya@acme.test"));
        db.Customers.Add(customer);
        db.Tickets.Add(Ticket.Open(tenant.Id, customer.Id, "Subject", "desc", TicketPriority.Low));
        await db.SaveChangesAsync();

        // tenantService.TenantId was never Set() - simulates a request that somehow reached the
        // database layer before TenantResolutionMiddleware ran, or a bug in that middleware.
        var visibleTickets = await db.Tickets.ToListAsync();

        visibleTickets.Should().BeEmpty();
    }

    [Fact]
    public async Task SoftDeletedTicket_IsExcludedFromNormalQueries_EvenForItsOwnTenant()
    {
        var (db, tenantService, connection) = await CreateContextAsync();
        await using var _ = connection;
        await using var __ = db;

        var tenant = Tenant.Create("Acme Corp", "acme");
        db.Tenants.Add(tenant);
        var customer = Customer.Create(tenant.Id, "Priya Sharma", new EmailAddress("priya@acme.test"));
        db.Customers.Add(customer);
        var ticket = Ticket.Open(tenant.Id, customer.Id, "Subject", "desc", TicketPriority.Low);
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();

        tenantService.Set(tenant.Id);
        ticket.MarkDeleted();
        await db.SaveChangesAsync();

        var visibleTickets = await db.Tickets.ToListAsync();

        visibleTickets.Should().BeEmpty();
    }
}
