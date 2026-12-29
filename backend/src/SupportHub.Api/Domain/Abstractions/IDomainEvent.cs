namespace SupportHub.Api.Domain.Abstractions;

/// <summary>
/// Marker interface for something that happened in the domain worth reacting to (an audit log
/// entry, a notification) - but that the aggregate raising it doesn't itself know or care who's
/// listening. See AggregateRoot's _domainEvents and
/// Infrastructure/Persistence/DomainEventDispatchInterceptor for how these actually get handled.
/// </summary>
public interface IDomainEvent
{
    DateTime OccurredAtUtc { get; }
}
