namespace SupportHub.Api.Domain.Abstractions;

/// <summary>
/// Same generic-query-filter mechanism as ITenantScoped, for the "soft delete" concern -
/// SupportHubDbContext's SaveChanges override intercepts any tracked entity implementing this
/// interface and marked for physical deletion, and converts that into setting IsDeleted/
/// DeletedAtUtc instead of letting EF Core issue a real DELETE. See
/// Infrastructure/Persistence/SoftDeleteSaveChangesInterceptor.
/// </summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; }
    DateTime? DeletedAtUtc { get; }

    void MarkDeleted();
}
