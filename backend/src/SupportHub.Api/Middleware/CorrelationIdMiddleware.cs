using System.Diagnostics;
using Serilog.Context;

namespace SupportHub.Api.Middleware;

/// <summary>
/// Ported from 08-payments-webhooks - every log line for a request carries both a correlation id
/// (round-trips across services if the caller sent one, or a fresh one is minted) and the real
/// OpenTelemetry trace id, so a single request can be traced through logs and traces together.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[HeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            correlationId = $"req-{Guid.NewGuid():N}"[..16];
            context.Request.Headers[HeaderName] = correlationId;
        }

        context.Items[HeaderName] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (LogContext.PushProperty("TraceId", Activity.Current?.TraceId.ToString() ?? "none"))
        {
            await next(context);
        }
    }
}
