namespace SupportHub.Api.Domain.Abstractions;

/// <summary>
/// Non-generic on purpose - AggregateRoot&lt;TId&gt; is generic over its id type, so
/// ChangeTracker.Entries() (which only knows about `object`) can't pattern-match against
/// `AggregateRoot&lt;&gt;` directly without reflecting over an open generic type. This interface
/// is what DomainEventDispatchInterceptor actually checks for instead.
/// </summary>
public interface IHasDomainEvents
{
    IReadOnlyList<IDomainEvent> DomainEvents { get; }
    void ClearDomainEvents();
}
