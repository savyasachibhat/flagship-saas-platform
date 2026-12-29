namespace SupportHub.Api.Domain.ValueObjects;

public readonly record struct TicketId(Guid Value)
{
    public static TicketId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}
