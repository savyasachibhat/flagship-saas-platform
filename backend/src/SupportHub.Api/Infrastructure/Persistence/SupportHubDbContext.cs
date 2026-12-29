using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Abstractions;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.Entities.Billing;
using SupportHub.Api.Domain.Entities.Identity;
using SupportHub.Api.Domain.Entities.Messaging;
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

    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();

    public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
    public DbSet<TenantSubscription> TenantSubscriptions => Set<TenantSubscription>();
    public DbSet<IdempotentRequest> IdempotentRequests => Set<IdempotentRequest>();
    public DbSet<ProcessedWebhookEvent> ProcessedWebhookEvents => Set<ProcessedWebhookEvent>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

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

        modelBuilder.Entity<User>(builder =>
        {
            builder.Property(u => u.Id).HasConversion(id => id.Value, value => new UserId(value)).ValueGeneratedNever();
            builder.Property(u => u.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
            builder.Property(u => u.Email).HasConversion(e => e.Value, v => new Domain.ValueObjects.EmailAddress(v));

            // Unique per tenant, not globally - two different tenants are allowed to each have
            // their own "priya@acme.test" user; this is a different uniqueness shape than
            // 01-auth-rbac's single-tenant version, which had a plain global unique index.
            builder.HasIndex(u => new { u.TenantId, u.Email }).IsUnique();
        });

        modelBuilder.Entity<Role>(builder =>
        {
            builder.HasIndex(r => r.Name).IsUnique();
        });

        modelBuilder.Entity<Permission>(builder =>
        {
            builder.HasIndex(p => p.Name).IsUnique();
        });

        modelBuilder.Entity<UserRole>(builder =>
        {
            builder.Property(ur => ur.UserId).HasConversion(id => id.Value, value => new UserId(value));
            builder.HasKey(ur => new { ur.UserId, ur.RoleId });
            // IsRequired(false): User carries a tenant+soft-delete query filter but UserRole does
            // not - EF Core warns at startup that a "required" dependent-to-principal navigation
            // combined with a filtered principal can silently inner-join away rows. Marking the
            // relationship optional (independent of the C# non-nullable `User` property, which
            // stays accurate - a UserRole conceptually always has a User) tells EF not to assume
            // that join is always safe, which is the officially documented fix; every actual
            // query here goes through db.Users directly; nothing queries UserRole.Include(User).
            builder.HasOne(ur => ur.User).WithMany(u => u.UserRoles).HasForeignKey(ur => ur.UserId).IsRequired(false);
            builder.HasOne(ur => ur.Role).WithMany(r => r.UserRoles).HasForeignKey(ur => ur.RoleId);
        });

        modelBuilder.Entity<RolePermission>(builder =>
        {
            builder.HasKey(rp => new { rp.RoleId, rp.PermissionId });
            builder.HasOne(rp => rp.Role).WithMany(r => r.RolePermissions).HasForeignKey(rp => rp.RoleId);
            builder.HasOne(rp => rp.Permission).WithMany(p => p.RolePermissions).HasForeignKey(rp => rp.PermissionId);
        });

        modelBuilder.Entity<RefreshToken>(builder =>
        {
            builder.Property(rt => rt.UserId).HasConversion(id => id.Value, value => new UserId(value));
            builder.HasIndex(rt => rt.TokenHash).IsUnique();
            builder.HasOne(rt => rt.User).WithMany(u => u.RefreshTokens).HasForeignKey(rt => rt.UserId).IsRequired(false);
        });

        modelBuilder.Entity<ExternalLogin>(builder =>
        {
            builder.Property(el => el.UserId).HasConversion(id => id.Value, value => new UserId(value));
            builder.Property(el => el.TenantId).HasConversion(id => id.Value, value => new TenantId(value));

            // The same external account can only be linked once per tenant - not globally, so
            // the same Google account can have a separate User (and link) in each tenant it's
            // invited into. See ExternalLogin's own doc comment.
            builder.HasIndex(el => new { el.Provider, el.ProviderKey, el.TenantId }).IsUnique();
            builder.HasOne(el => el.User).WithMany(u => u.ExternalLogins).HasForeignKey(el => el.UserId).IsRequired(false);
        });

        modelBuilder.Entity<SubscriptionPlan>(builder =>
        {
            builder.HasIndex(p => p.Name).IsUnique();
        });

        modelBuilder.Entity<TenantSubscription>(builder =>
        {
            builder.Property(s => s.TenantId).HasConversion(id => id.Value, value => new TenantId(value));
            builder.HasIndex(s => s.StripeCheckoutSessionId);
        });

        modelBuilder.Entity<IdempotentRequest>(builder =>
        {
            builder.HasIndex(r => r.IdempotencyKey).IsUnique();
        });

        modelBuilder.Entity<ProcessedWebhookEvent>(builder =>
        {
            builder.HasIndex(e => e.StripeEventId).IsUnique();
        });

        modelBuilder.Entity<OutboxMessage>(builder =>
        {
            builder.HasIndex(m => m.PublishedAtUtc);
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
