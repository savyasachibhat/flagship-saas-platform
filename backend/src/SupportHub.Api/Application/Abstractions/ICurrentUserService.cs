namespace SupportHub.Api.Application.Abstractions;

/// <summary>
/// Deliberately lightweight - this project isn't where SSO/authentication lives (see the
/// backend portfolio's 01-auth-rbac, which already covers JWT/RBAC and is being extended with
/// federated login). A name read from a header is enough to make AuditLogEntry.PerformedBy
/// meaningfully attributable without duplicating real auth infrastructure here.
/// </summary>
public interface ICurrentUserService
{
    string UserName { get; }

    void Set(string userName);
}
