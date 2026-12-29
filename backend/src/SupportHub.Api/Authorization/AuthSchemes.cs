namespace SupportHub.Api.Authorization;

public static class AuthSchemes
{
    /// <summary>
    /// A temporary cookie that only ever holds the external provider's claims between the
    /// Challenge redirect and the callback - never used to authenticate a normal API request
    /// (JwtBearer stays the one real auth scheme for that).
    /// </summary>
    public const string ExternalCookie = "ExternalCookie";

    public const string Google = "Google";
    public const string GitHub = "GitHub";

    /// <summary>Keycloak or Microsoft Entra ID - whichever Oidc:Authority points at.</summary>
    public const string Oidc = "Oidc";
}
