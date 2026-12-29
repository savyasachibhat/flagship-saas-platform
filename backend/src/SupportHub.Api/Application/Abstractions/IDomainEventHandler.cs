using SupportHub.Api.Domain.Abstractions;

namespace SupportHub.Api.Application.Abstractions;

/// <summary>
/// One handler per (event type, concern) - e.g. TicketClosedDomainEvent has a handler that
/// writes a notification and a separate one that could log analytics, each independent, each
/// resolved and invoked by DomainEventDispatcher. Not MediatR - 10-microservices already
/// demonstrates that package elsewhere in this portfolio; this hand-rolled dispatcher shows the
/// same "decouple the thing that happened from whoever reacts to it" idea a different way, for
/// portfolio breadth rather than redundant coverage of the same library twice.
/// </summary>
public interface IDomainEventHandler<in TEvent> where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent, CancellationToken cancellationToken);
}
