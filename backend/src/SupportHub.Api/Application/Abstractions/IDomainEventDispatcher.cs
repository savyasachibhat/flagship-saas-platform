using SupportHub.Api.Domain.Abstractions;

namespace SupportHub.Api.Application.Abstractions;

public interface IDomainEventDispatcher
{
    Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken);
}
