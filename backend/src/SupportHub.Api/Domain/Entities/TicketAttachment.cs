using SupportHub.Api.Domain.Abstractions;

namespace SupportHub.Api.Domain.Entities;

/// <summary>
/// Metadata only - the actual file bytes live wherever IAttachmentStorage put them (local disk
/// or Blob Storage, see Infrastructure/Storage), identified by StorageKey. Keeping the DB row
/// and the file content in two different places is deliberate (the same shape as
/// 05-report-jobs's IReportExportStorage) - a 50MB attachment has no business bloating the
/// database that also stores every ticket's hot, frequently-queried data.
/// </summary>
public sealed class TicketAttachment : Entity<Guid>
{
    public string FileName { get; private set; } = null!;
    public string ContentType { get; private set; } = null!;
    public long SizeInBytes { get; private set; }
    public string StorageKey { get; private set; } = null!;
    public DateTime UploadedAtUtc { get; private set; }

    private TicketAttachment() { } // EF Core

    internal TicketAttachment(string fileName, string contentType, long sizeInBytes, string storageKey)
        : base(Guid.NewGuid())
    {
        FileName = fileName;
        ContentType = contentType;
        SizeInBytes = sizeInBytes;
        StorageKey = storageKey;
        UploadedAtUtc = DateTime.UtcNow;
    }
}
