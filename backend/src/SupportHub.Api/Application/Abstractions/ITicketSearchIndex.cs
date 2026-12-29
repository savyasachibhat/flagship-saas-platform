using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Application.Abstractions;

/// <summary>
/// Two implementations, same "ready to connect, not pre-connected" shape as attachment storage
/// and notifications: SqlLikeTicketSearchIndex (default - a real, working `LIKE`-based search
/// against the same SQL Server/Sqlite/InMemory database everything else uses, zero extra
/// infrastructure) and ElasticsearchTicketSearchIndex (used once Elasticsearch:Uri is
/// configured - a real external search engine, genuine full-text relevance ranking, but needs
/// a running Elasticsearch instance this environment doesn't have - see this project's README).
/// </summary>
public interface ITicketSearchIndex
{
    Task IndexAsync(Ticket ticket, CancellationToken cancellationToken);

    Task<IReadOnlyList<TicketId>> SearchAsync(TenantId tenantId, string query, CancellationToken cancellationToken);
}
