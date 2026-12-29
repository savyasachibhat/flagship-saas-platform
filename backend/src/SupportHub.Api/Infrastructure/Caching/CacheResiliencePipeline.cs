using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;
using StackExchange.Redis;

namespace SupportHub.Api.Infrastructure.Caching;

/// <summary>
/// Two real bugs found live here, not in any test (the in-memory cache used for `dotnet test`
/// has no network calls to fail or hang in the first place):
///
/// 1. AddStackExchangeRedisCache's "abortConnect=false" (see Program.cs) only stops the
///    *initial* connection attempt from throwing at startup - it does NOT stop an individual
///    cache operation from throwing RedisConnectionException once actually attempted against a
///    genuinely unreachable Redis. Confirmed by curling the live app with no Redis running:
///    POST /api/auth/register crashed with a real RedisConnectionException from inside
///    TenantResolutionMiddleware - breaking every single register/login/refresh/revoke call, the
///    exact opposite of this project's "ready to connect, not pre-connected" design for every
///    other optional dependency.
/// 2. Polly v8's AddTimeout is *cooperative* cancellation only - it races a Task.Delay against
///    the wrapped callback and returns control to the caller when the delay wins, but it cannot
///    forcibly abort an operation that doesn't itself observe the cancellation token. A first
///    attempt at this pipeline set AddTimeout(300ms) expecting that to bound the wait - it
///    didn't: curling the live app again showed the actual call still blocking for 5-14 real
///    seconds (StackExchange.Redis's own internal connect/backlog timeout), because
///    RedisCache's blocking wait isn't written to race against an externally-supplied token. The
///    real fix is the Redis *client's own* connectTimeout/syncTimeout settings (see the
///    connection string in appsettings.json) - the client's own timeout is what genuinely bounds
///    a blocking socket operation; Polly can only ever be a backstop on top of that, never a
///    substitute for it.
///
/// The circuit breaker is still real, independent value on top of the client's own short
/// timeouts: after a handful of failures, further calls fail instantly for a cooldown window
/// instead of each one separately paying even the now-short 1-second client timeout.
/// </summary>
public static class CacheResiliencePipeline
{
    public static void Configure(ResiliencePipelineBuilder pipelineBuilder)
    {
        var transientPredicate = new PredicateBuilder()
            .Handle<RedisConnectionException>()
            .Handle<RedisTimeoutException>()
            .Handle<TimeoutRejectedException>();

        pipelineBuilder.AddCircuitBreaker(new CircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,
            MinimumThroughput = 3,
            SamplingDuration = TimeSpan.FromSeconds(10),
            BreakDuration = TimeSpan.FromSeconds(15),
            ShouldHandle = transientPredicate,
        });

        // A backstop, not the primary defense - see this class's own doc comment for why this
        // cannot forcibly interrupt a blocking StackExchange.Redis call on its own. Set above the
        // Redis client's own 1-second connectTimeout/syncTimeout so the client's real timeout
        // fires first in the normal case.
        pipelineBuilder.AddTimeout(TimeSpan.FromSeconds(2));
    }
}
