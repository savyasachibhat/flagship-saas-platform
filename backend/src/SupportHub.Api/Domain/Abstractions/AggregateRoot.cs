namespace SupportHub.Api.Domain.Abstractions;

/// <summary>
/// DDD tactical pattern: an aggregate root is the one entity within a cluster of related objects
/// (e.g. Ticket + its Comments + its Attachments) that outside code is allowed to load/save/talk
/// to directly - everything else in the cluster is reached only through it, so invariants that
/// span the whole cluster (e.g. "can't add a comment to a closed ticket") have exactly one place
/// they can be enforced, instead of being re-checked (or forgotten) at every call site.
/// </summary>
public abstract class AggregateRoot<TId> : Entity<TId>, IHasDomainEvents
    where TId : notnull
{
    private readonly List<IDomainEvent> _domainEvents = [];

    protected AggregateRoot() { }

    protected AggregateRoot(TId id) : base(id) { }

    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    /// <summary>
    /// Called by DomainEventDispatchInterceptor right after SaveChangesAsync - domain events are
    /// dispatched only once the state change that raised them has actually persisted, so a
    /// notification can never go out for something that got rolled back.
    /// </summary>
    public void ClearDomainEvents() => _domainEvents.Clear();
}
