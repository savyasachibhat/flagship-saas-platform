using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Abstractions;

namespace SupportHub.Api.Infrastructure.DomainEvents;

/// <summary>
/// Resolves IDomainEventHandler&lt;TConcreteEvent&gt; by the event's *runtime* type via
/// reflection (MakeGenericType) - the dispatcher itself only ever sees IDomainEvent statically,
/// since DomainEventDispatchInterceptor collects events from several different aggregate types
/// into one flat list. Each event type can have zero, one, or several handlers; all of them run,
/// and one handler throwing doesn't stop the others from running (logged, not swallowed) -
/// a misbehaving notification handler shouldn't also break audit-adjacent handling of the same
/// event, or vice versa.
/// </summary>
public sealed class DomainEventDispatcher(IServiceProvider serviceProvider, ILogger<DomainEventDispatcher> logger)
    : IDomainEventDispatcher
{
    public async Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken)
    {
        foreach (var domainEvent in domainEvents)
        {
            var handlerType = typeof(IDomainEventHandler<>).MakeGenericType(domainEvent.GetType());
            var handlers = (IEnumerable<object>)serviceProvider.GetServices(handlerType);

            foreach (var handler in handlers)
            {
                try
                {
                    var handleMethod = handlerType.GetMethod(nameof(IDomainEventHandler<IDomainEvent>.HandleAsync))!;
                    await (Task)handleMethod.Invoke(handler, [domainEvent, cancellationToken])!;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Domain event handler {HandlerType} failed while handling {EventType}",
                        handler.GetType().Name, domainEvent.GetType().Name);
                }
            }
        }
    }
}
