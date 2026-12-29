namespace SupportHub.Api.Domain.ValueObjects;

/// <summary>Strongly-typed id for a tenant's user account - same reasoning as TenantId/CustomerId/TicketId.</summary>
public readonly record struct UserId(Guid Value)
{
    public static UserId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}
