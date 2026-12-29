namespace SupportHub.Api.Infrastructure.Identity.Options;

/// <summary>
/// "Ready to connect, not pre-connected" - same convention as this project's Blob Storage and
/// Elasticsearch config. Every value below is blank by design; a provider is only actually wired
/// up in Program.cs once its own ClientId/ClientSecret (or Authority, for OIDC) is non-empty.
/// </summary>
public class ExternalAuthOptions
{
    public const string SectionName = "ExternalAuth";

    public ProviderCredentials Google { get; set; } = new();
    public ProviderCredentials GitHub { get; set; } = new();

    /// <summary>
    /// One generic OpenID Connect configuration - Keycloak and Microsoft Entra ID are both
    /// standards-compliant OIDC providers, so the same handler works for either; only
    /// Authority/ClientId/ClientSecret differ.
    /// </summary>
    public OidcCredentials Oidc { get; set; } = new();
}

public class ProviderCredentials
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
}

public class OidcCredentials
{
    public string DisplayName { get; set; } = "Oidc";
    public string Authority { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
}
