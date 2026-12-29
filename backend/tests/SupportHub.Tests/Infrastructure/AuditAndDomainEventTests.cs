using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.Events;
using SupportHub.Api.Domain.ValueObjects;
using SupportHub.Api.Infrastructure.DomainEvents;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Infrastructure.Tenancy;

namespace SupportHub.Tests.Infrastructure;

public class AuditAndDomainEventTests
{
    private sealed class RecordingTicketCreatedHandler : IDomainEventHandler<TicketCreatedDomainEvent>
    {
        public List<TicketCreatedDomainEvent> Handled { get; } = [];

        public Task HandleAsync(TicketCreatedDomainEvent domainEvent, CancellationToken cancellationToken)
        {
            Handled.Add(domainEvent);
            return Task.CompletedTask;
        }
    }

    private static async Task<(SupportHubDbContext Db, CurrentTenantService TenantService, CurrentUserService UserService, SqliteConnection Connection, RecordingTicketCreatedHandler Handler)>
        CreateContextAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var tenantService = new CurrentTenantService();
        var userService = new CurrentUserService();
        var handler = new RecordingTicketCreatedHandler();

        // A real ServiceCollection, not a hand-rolled IServiceProvider fake - the ASP.NET Core
        // container has a real, specific behavior for IEnumerable<T> that a naive hand-written
        // fake doesn't replicate: asking for IEnumerable<IDomainEventHandler<SomeEventWithNoHandlers>>
        // returns an *empty* collection, it doesn't throw. A first version of this test used a
        // fake IServiceProvider returning null for unregistered types, which made GetServices()
        // throw instead - not a DomainEventDispatcher bug, a test-double-doesn't-match-the-real-
        // container bug, fixed by using the real container here instead of reimplementing its
        // IEnumerable<T> special case by hand.
        var services = new ServiceCollection();
        services.AddSingleton<IDomainEventHandler<TicketCreatedDomainEvent>>(handler);
        var serviceProvider = services.BuildServiceProvider();

        var dispatcher = new DomainEventDispatcher(serviceProvider, NullLogger<DomainEventDispatcher>.Instance);

        var options = new DbContextOptionsBuilder<SupportHubDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(
                new AuditSaveChangesInterceptor(userService),
                new SoftDeleteSaveChangesInterceptor(),
                new DomainEventDispatchInterceptor(dispatcher))
            .Options;

        var db = new SupportHubDbContext(options, tenantService);
        await db.Database.EnsureCreatedAsync();

        return (db, tenantService, userService, connection, handler);
    }

    [Fact]
    public async Task CreatingATicket_WritesAnAuditEntry_AndDispatchesTheDomainEventAfterSaveCompletes()
    {
        var (db, tenantService, userService, connection, handler) = await CreateContextAsync();
        await using var _ = connection;
        await using var __ = db;

        var tenant = Tenant.Create("Acme Corp", "acme");
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        tenantService.Set(tenant.Id);
        userService.Set("priya.sharma@acme.test");
        var customer = Customer.Create(tenant.Id, "Priya Sharma", new EmailAddress("priya@acme.test"));
        db.Customers.Add(customer);
        var ticket = Ticket.Open(tenant.Id, customer.Id, "Printer broken", "desc", TicketPriority.Low);
        db.Tickets.Add(ticket);

        await db.SaveChangesAsync();

        var auditEntries = await db.AuditLogEntries.ToListAsync();
        auditEntries.Should().Contain(a =>
            a.EntityName == nameof(Ticket) && a.Action == "Added" && a.PerformedBy == "priya.sharma@acme.test");

        handler.Handled.Should().ContainSingle(e => e.TicketId == ticket.Id);
    }

    [Fact]
    public async Task AddingACommentOnly_StillProducesAnAuditEntry_BecauseLastActivityChanged()
    {
        var (db, tenantService, userService, connection, _) = await CreateContextAsync();
        await using var _ = connection;
        await using var __ = db;

        var tenant = Tenant.Create("Acme Corp", "acme");
        db.Tenants.Add(tenant);
        tenantService.Set(tenant.Id);
        var customer = Customer.Create(tenant.Id, "Priya Sharma", new EmailAddress("priya@acme.test"));
        db.Customers.Add(customer);
        var ticket = Ticket.Open(tenant.Id, customer.Id, "Printer broken", "desc", TicketPriority.Low);
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();

        userService.Set("rohan.verma@acme.test");
        ticket.AddComment("Rohan Verma", "Have you tried turning it off and on again?");
        await db.SaveChangesAsync();

        var commentAudit = await db.AuditLogEntries
            .Where(a => a.EntityName == nameof(Ticket) && a.Action == "Modified")
            .ToListAsync();

        // This is the real assertion: a comment-only change producing NO audit entry at all
        // would be a silent gap in the audit trail (see Ticket.LastActivityAtUtc's own comment
        // for why) - this proves the fix actually closes it, not just that the code compiles.
        commentAudit.Should().ContainSingle(a => a.PerformedBy == "rohan.verma@acme.test");
        commentAudit.Single().ChangesJson.Should().Contain("LastActivityAtUtc");
    }

    [Fact]
    public async Task DeletingATicket_IsRecordedAsDeletedInTheAuditLog_NotModified()
    {
        var (db, tenantService, userService, connection, _) = await CreateContextAsync();
        await using var _ = connection;
        await using var __ = db;

        var tenant = Tenant.Create("Acme Corp", "acme");
        db.Tenants.Add(tenant);
        tenantService.Set(tenant.Id);
        var customer = Customer.Create(tenant.Id, "Priya Sharma", new EmailAddress("priya@acme.test"));
        db.Customers.Add(customer);
        var ticket = Ticket.Open(tenant.Id, customer.Id, "Printer broken", "desc", TicketPriority.Low);
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();

        userService.Set("admin@acme.test");
        db.Tickets.Remove(ticket); // soft-deleted under the hood by SoftDeleteSaveChangesInterceptor
        await db.SaveChangesAsync();

        // Confirms AuditSaveChangesInterceptor really does run before SoftDeleteSaveChangesInterceptor
        // flips the EntityState - if the order were reversed, this would read "Modified" instead.
        // There are two audit rows for this same ticket by now (an "Added" one from creation,
        // this "Deleted" one) - filtering by Action, not just entity/id, is deliberate.
        var auditEntry = await db.AuditLogEntries.SingleAsync(a =>
            a.EntityName == nameof(Ticket) && a.EntityId == ticket.Id.ToString() && a.Action == "Deleted");
        auditEntry.Action.Should().Be("Deleted");
        ticket.IsDeleted.Should().BeTrue();
    }
}
