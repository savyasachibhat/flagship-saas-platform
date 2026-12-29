using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Polly;
using Polly.Registry;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Api.Infrastructure.Caching;

// Same resilience/fail-safe reasoning as DistributedTenantLookupCache - see its own doc comment
// and CacheResiliencePipeline for the real bug (a cache operation crashing the whole request
// when Redis is unreachable) this design exists to prevent.
public class DistributedSubscriptionPlanCatalogCache(IDistributedCache cache, ResiliencePipelineProvider<string> pipelineProvider, ILogger<DistributedSubscriptionPlanCatalogCache> logger)
    : ISubscriptionPlanCatalogCache
{
    private const string Key = "billing:plans";

    public async Task<IReadOnlyList<PlanResponse>?> GetAsync()
    {
        try
        {
            var pipeline = pipelineProvider.GetPipeline(CacheResiliencePipelineNames.Default);
            var json = await pipeline.ExecuteAsync(async ct => await cache.GetStringAsync(Key, ct));
            return json is null ? null : JsonSerializer.Deserialize<IReadOnlyList<PlanResponse>>(json);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Cache read failed for the plan catalog - falling through to the database.");
            return null;
        }
    }

    public async Task SetAsync(IReadOnlyList<PlanResponse> plans, TimeSpan ttl)
    {
        try
        {
            var pipeline = pipelineProvider.GetPipeline(CacheResiliencePipelineNames.Default);
            var json = JsonSerializer.Serialize(plans);
            await pipeline.ExecuteAsync(async ct =>
                await cache.SetStringAsync(Key, json, new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl }, ct));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Cache write failed for the plan catalog - continuing without caching it.");
        }
    }
}
