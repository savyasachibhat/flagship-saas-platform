using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Abstractions;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Infrastructure.Persistence;

public class SupportHubDbContext(DbContextOptions<SupportHubDbContext> options, ICurrentTenantService currentTenant)
    : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<NotificationRecord> Notifications => Set<NotificationRecord>();

    private static readonly MethodInfo SetTenantAndSoftDeleteFilterMethod =
        typeof(SupportHubDbContext).GetMethod(nameof(SetTenantAndSoftDeleteFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo SetTenantOnlyFilterMethod =
        typeof(SupportHubDbContext).GetMethod(nameof(SetTenantOnlyFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tenant>(builder =>
        {
            builder.Property(t => t.Id).HasConversion(id => id.Value, value => new TenantId(value)).ValueGeneratedNever();
            builder.HasIndex(t => t.Slug).IsUnique();
        });

        modelBuilder.Entity<Customer>(builder =>
        {
            builder.Property(c => c.Id).HasConversion(id => id.Value, value => new CustomerId(value)).ValueGeneratedNever();
            builder.Property(c => c.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
            builder.Property(c => c.Email).HasConversion(e => e.Value, v => new Domain.ValueObjects.EmailAddress(v));
        });

        modelBuilder.Entity<Ticket>(builder =>
        {
            builder.Property(t => t.Id).HasConversion(id => id.Value, value => new TicketId(value)).ValueGeneratedNever();
            builder.Property(t => t.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
            builder.Property(t => t.CustomerId).HasConversion(id => id.Value, value => new CustomerId(value));

            // Comments/Attachments are part of the Ticket aggregate, not separately loadable -
            // mapped straight to the private backing fields (EF Core's convention-based field
            // access picks up "_comments"/"_attachments" automatically for a read-only
            // IReadOnlyList property with no public setter), so nothing outside Ticket itself
            // can add to either collection except through Ticket.AddComment/AddAttachment.
            builder.OwnsMany(t => t.Comments, comments =>
            {
                comments.WithOwner().HasForeignKey("TicketId");
                comments.Property<Guid>("Id").ValueGeneratedNever();
                comments.HasKey("Id");
            });

            builder.OwnsMany(t => t.Attachments, attachments =>
            {
                attachments.WithOwner().HasForeignKey("TicketId");
                attachments.Property<Guid>("Id").ValueGeneratedNever();
                attachments.HasKey("Id");
            });
        });

        modelBuilder.Entity<AuditLogEntry>(builder =>
        {
            builder.Property(a => a.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        });

        modelBuilder.Entity<NotificationRecord>(builder =>
        {
            builder.Property(n => n.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
        });

        // Generic, reflection-driven query filters: any entity implementing ITenantScoped (+
        // ISoftDeletable, where applicable) gets the isolation filter automatically, rather than
        // one hand-written HasQueryFilter call per entity that someone has to remember to add
        // for every new tenant-scoped type. Both conditions are combined into a single filter
        // expression per entity - EF Core only supports one HasQueryFilter call per entity type,
        // calling it a second time silently replaces the first rather than combining them.
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var clrType = entityType.ClrType;

            if (typeof(ITenantScoped).IsAssignableFrom(clrType) && typeof(ISoftDeletable).IsAssignableFrom(clrType))
            {
                SetTenantAndSoftDeleteFilterMethod.MakeGenericMethod(clrType).Invoke(this, [modelBuilder]);
            }
            else if (typeof(ITenantScoped).IsAssignableFrom(clrType))
            {
                SetTenantOnlyFilterMethod.MakeGenericMethod(clrType).Invoke(this, [modelBuilder]);
            }
        }
    }

    // ReSharper disable once UnusedMember.Local - invoked via reflection above, not directly
    private void SetTenantAndSoftDeleteFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, ITenantScoped, ISoftDeletable
    {
        // currentTenant.TenantId is TenantId? (nullable) - e.TenantId is TenantId (not nullable,
        // since every row genuinely belongs to some tenant). Comparing a value-converted struct
        // directly against its own Nullable<T> wrapper inside a query-filter expression is a
        // real EF Core translation risk (the lifted-equality the raw C# would use isn't
        // automatically how EF's SQL translator reads the same expression tree) - unwrapped
        // here with GetValueOrDefault() BEFORE the comparison specifically to keep both sides
        // the same non-nullable CLR type, which is the case EF Core's converter-aware equality
        // translation is actually documented to support. The HasValue check first is what makes
        // "no tenant resolved yet" fail closed (matches nothing) instead of matching every row
        // whose TenantId happens to equal `default`.
        modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
            currentTenant.TenantId.HasValue
            && e.TenantId == currentTenant.TenantId.GetValueOrDefault()
            && !e.IsDeleted);
    }

    // ReSharper disable once UnusedMember.Local - invoked via reflection above, not directly
    private void SetTenantOnlyFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, ITenantScoped
    {
        modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
            currentTenant.TenantId.HasValue
            && e.TenantId == currentTenant.TenantId.GetValueOrDefault());
    }
}
