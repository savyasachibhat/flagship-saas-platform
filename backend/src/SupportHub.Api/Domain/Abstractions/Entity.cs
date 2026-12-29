namespace SupportHub.Api.Domain.Abstractions;

/// <summary>
/// DDD tactical pattern: an entity with an identity. Equality is by Id, not by value - two
/// Ticket instances with the same Id are the same ticket even if every other field differs
/// (one might just be a stale in-memory copy of the other).
/// </summary>
public abstract class Entity<TId> : IEquatable<Entity<TId>>
    where TId : notnull
{
    public TId Id { get; protected set; } = default!;

    protected Entity() { }

    protected Entity(TId id) => Id = id;

    public bool Equals(Entity<TId>? other) =>
        other is not null && (ReferenceEquals(this, other) || EqualityComparer<TId>.Default.Equals(Id, other.Id));

    public override bool Equals(object? obj) => Equals(obj as Entity<TId>);

    public override int GetHashCode() => EqualityComparer<TId>.Default.GetHashCode(Id);
}
