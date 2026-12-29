using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Infrastructure.Search;

/// <summary>
/// NOT LIVE-VERIFIED - no Docker/Elasticsearch instance available in the environment this was
/// written in (see docker-compose.yml and this project's README). Compiles against the real,
/// installed Elastic.Clients.Elasticsearch 9.6.2 package (checked directly, not guessed), but a
/// real Elasticsearch instance is needed to confirm the actual indexing/query behavior at
/// runtime, the same category of gap as this portfolio's RabbitMQ retry topology and Kubernetes
/// manifests elsewhere - written carefully, flagged honestly, needs a real run before trusting it.
/// </summary>
public sealed class ElasticsearchTicketSearchIndex(ElasticsearchClient client) : ITicketSearchIndex
{
    private const string IndexName = "tickets";

    private sealed record TicketDocument(string Id, string TenantId, string Subject, string Description);

    public async Task IndexAsync(Ticket ticket, CancellationToken cancellationToken)
    {
        var document = new TicketDocument(ticket.Id.Value.ToString(), ticket.TenantId.Value.ToString(), ticket.Subject, ticket.Description);
        await client.IndexAsync(document, request => request.Index(IndexName).Id(document.Id), cancellationToken);
    }

    public async Task<IReadOnlyList<TicketId>> SearchAsync(TenantId tenantId, string query, CancellationToken cancellationToken)
    {
        var response = await client.SearchAsync<TicketDocument>(search => search
            .Indices(IndexName)
            .Query(q => q
                .Bool(b => b
                    // Filter (not Must) for the tenant check - filters don't contribute to
                    // relevance scoring the way a Must clause would, which is correct here:
                    // tenant isolation is a hard requirement, not a relevance signal.
                    .Filter(f => f.Term(t => t.Field(d => d.TenantId).Value(tenantId.Value.ToString())))
                    .Must(m => m
                        .MultiMatch(mm => mm
                            .Fields(new[] { "subject", "description" })
                            .Query(query))))),
            cancellationToken);

        return response.Documents.Select(d => new TicketId(Guid.Parse(d.Id))).ToList();
    }
}
