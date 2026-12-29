using SupportHub.Api.Domain.Abstractions;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Domain.Entities;

public sealed class Customer : Entity<CustomerId>, ITenantScoped, ISoftDeletable
{
    public TenantId TenantId { get; private set; }
    public string Name { get; private set; } = null!;
    public EmailAddress Email { get; private set; } = null!;
    public DateTime CreatedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTime? DeletedAtUtc { get; private set; }

    private Customer() { } // EF Core

    public static Customer Create(TenantId tenantId, string name, EmailAddress email)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A customer needs a name.", nameof(name));
        }

        return new Customer
        {
            Id = CustomerId.New(),
            TenantId = tenantId,
            Name = name,
            Email = email,
            CreatedAtUtc = DateTime.UtcNow,
        };
    }

    public void MarkDeleted()
    {
        IsDeleted = true;
        DeletedAtUtc = DateTime.UtcNow;
    }
}
