namespace SupportHub.Api.Domain.ValueObjects;

/// <summary>
/// DDD tactical pattern: a strongly-typed id instead of a bare Guid/int. The real bug this
/// prevents isn't hypothetical in this specific project - every tenant-scoped entity has both a
/// TenantId and its own Id, both Guids; a bare `Guid` parameter on a method taking both would let
/// the compiler happily accept them swapped, silently scoping a query to the wrong tenant. A
/// wrapper type makes that a compile error instead of a runtime data leak.
/// </summary>
public readonly record struct TenantId(Guid Value)
{
    public static TenantId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}
