using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace SupportHub.Tests.Integration;

public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _testDatabaseName = $"SupportHubTest_{Guid.NewGuid():N}";

    /// <summary>A fixed secret so tests can sign their own fake Stripe webhook payloads with Stripe's real test helper.</summary>
    public const string TestWebhookSecret = "whsec_test_secret_for_signature_checks_only";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["TestDatabaseName"] = _testDatabaseName,
                ["Stripe:WebhookSecret"] = TestWebhookSecret,
            });
        });

        // Swaps Redis for AddDistributedMemoryCache() - a real in-process IDistributedCache (same
        // TTL semantics, same get/set/remove behavior), so the cache-aside logic under test is
        // identical to what runs against real Redis. No live Redis needed to run `dotnet test`.
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDistributedCache>();
            services.AddDistributedMemoryCache();
        });
    }
}
