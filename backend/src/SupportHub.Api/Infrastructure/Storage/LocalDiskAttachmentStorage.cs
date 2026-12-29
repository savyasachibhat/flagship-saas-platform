// HotChocolate (added for the GraphQL query surface - see GraphQL/) ships its own `Path` type
// in the `HotChocolate` namespace, and brings it in via a project-wide implicit global using -
// an explicit alias here is what resolves the resulting ambiguity with System.IO.Path, found by
// the compiler immediately after adding the GraphQL package, not anticipated in advance.
using Path = System.IO.Path;

namespace SupportHub.Api.Infrastructure.Storage;

public sealed class LocalDiskAttachmentStorage(IWebHostEnvironment environment) : IAttachmentStorage
{
    private string RootPath => Path.Combine(environment.ContentRootPath, "App_Data", "attachments");

    public async Task<string> SaveAsync(Guid tenantId, Guid ticketId, string fileName, Stream content, CancellationToken cancellationToken)
    {
        // storageKey layout mirrors the tenant/ticket hierarchy - partly for human-readability
        // while developing locally, partly so a tenant's attachments are physically grouped
        // together (useful if a tenant ever needs to be fully exported or deleted). Always "/"
        // as the separator, never Path.Combine for the key itself - this same string is also
        // used as-is for an Azure Blob name in the Blob Storage implementation, and Blob names
        // are forward-slash-delimited regardless of what OS wrote them.
        var safeFileName = $"{Guid.NewGuid():N}-{Path.GetFileName(fileName)}";
        var storageKey = $"{tenantId}/{ticketId}/{safeFileName}";
        var fullPath = Path.Combine(RootPath, storageKey.Replace('/', Path.DirectorySeparatorChar));

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        await using var fileStream = File.Create(fullPath);
        await content.CopyToAsync(fileStream, cancellationToken);

        return storageKey;
    }

    public Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        var fullPath = Path.Combine(RootPath, storageKey.Replace('/', Path.DirectorySeparatorChar));
        return Task.FromResult<Stream>(File.OpenRead(fullPath));
    }
}
