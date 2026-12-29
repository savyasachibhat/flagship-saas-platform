using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Polly;
using Polly.Registry;

namespace SupportHub.Api.Infrastructure.Caching;

// A thin wrapper over IDistributedCache - in production this is backed by Redis
// (Microsoft.Extensions.Caching.StackExchangeRedis); in tests it's AddDistributedMemoryCache(),
// the exact same interface and TTL semantics without needing a real Redis instance. The
// cache-aside logic in TenantResolutionMiddleware doesn't know or care which one it's talking to.
//
// Every operation runs through the resilience pipeline (see CacheResiliencePipeline's own doc
// comment for the real bug this exists to fix) and is wrapped in a try/catch that treats ANY
// failure - a timeout, an open circuit, a genuine Redis outage - as a cache miss / no-op. A
// caching layer must never be allowed to turn into the reason a request fails; the DB fallback
// in TenantResolutionMiddleware is always there regardless of why the cache didn't answer.
public class DistributedTenantLookupCache(IDistributedCache cache, ResiliencePipelineProvider<string> pipelineProvider, ILogger<DistributedTenantLookupCache> logger)
    : ITenantLookupCache
{
    private static string Key(string slug) => $"tenant:slug:{slug}";

    public async Task<CachedTenant?> GetAsync(string slug)
    {
        try
        {
            var pipeline = pipelineProvider.GetPipeline(CacheResiliencePipelineNames.Default);
            var json = await pipeline.ExecuteAsync(async ct => await cache.GetStringAsync(Key(slug), ct));
            return json is null ? null : JsonSerializer.Deserialize<CachedTenant>(json);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Cache read failed for tenant lookup '{Slug}' - falling through to the database.", slug);
            return null;
        }
    }

    public async Task SetAsync(string slug, CachedTenant tenant, TimeSpan ttl)
    {
        try
        {
            var pipeline = pipelineProvider.GetPipeline(CacheResiliencePipelineNames.Default);
            var json = JsonSerializer.Serialize(tenant);
            await pipeline.ExecuteAsync(async ct =>
                await cache.SetStringAsync(Key(slug), json, new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl }, ct));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Cache write failed for tenant lookup '{Slug}' - continuing without caching it.", slug);
        }
    }
}
