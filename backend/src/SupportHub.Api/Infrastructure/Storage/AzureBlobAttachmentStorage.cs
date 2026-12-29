using Azure.Storage.Blobs;
using Path = System.IO.Path; // see LocalDiskAttachmentStorage.cs - HotChocolate's own Path type collides project-wide

namespace SupportHub.Api.Infrastructure.Storage;

public sealed class AzureBlobAttachmentStorage(BlobServiceClient blobServiceClient) : IAttachmentStorage
{
    private const string ContainerName = "ticket-attachments";

    public async Task<string> SaveAsync(Guid tenantId, Guid ticketId, string fileName, Stream content, CancellationToken cancellationToken)
    {
        var containerClient = blobServiceClient.GetBlobContainerClient(ContainerName);
        await containerClient.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

        var safeFileName = $"{Guid.NewGuid():N}-{Path.GetFileName(fileName)}";
        var storageKey = $"{tenantId}/{ticketId}/{safeFileName}";

        var blobClient = containerClient.GetBlobClient(storageKey);
        await blobClient.UploadAsync(content, overwrite: false, cancellationToken);

        return storageKey;
    }

    public async Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        var blobClient = blobServiceClient.GetBlobContainerClient(ContainerName).GetBlobClient(storageKey);
        var download = await blobClient.DownloadStreamingAsync(cancellationToken: cancellationToken);
        return download.Value.Content;
    }
}
