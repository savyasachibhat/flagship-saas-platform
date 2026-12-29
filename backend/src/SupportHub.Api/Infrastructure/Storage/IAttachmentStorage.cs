namespace SupportHub.Api.Infrastructure.Storage;

/// <summary>
/// Two implementations - local disk (default, zero setup) and Azure Blob Storage (used once a
/// connection string is configured) - same "ready to connect, not pre-connected" shape as the
/// backend portfolio's 08-payments-webhooks (Stripe) and the cloud portfolio's 05-report-jobs
/// (IReportExportStorage). Only metadata (file name, content type, size, this storage key) lives
/// in the database - see TicketAttachment; the actual bytes live wherever this interface put
/// them.
/// </summary>
public interface IAttachmentStorage
{
    Task<string> SaveAsync(Guid tenantId, Guid ticketId, string fileName, Stream content, CancellationToken cancellationToken);

    Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken);
}
