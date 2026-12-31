using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Middle.Middleware;

/// <summary>Uses an incoming correlation ID or creates one and returns it on the response.</summary>
public class CorrelationIdMiddleware
{
    private const string HeaderName = "X-Correlation-Id";
    private static readonly object CorrelationIdKey = new();
    private readonly RequestDelegate _next;

    /// <summary>Creates middleware for the given next step in the pipeline.</summary>
    public CorrelationIdMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    internal static string? GetCorrelationId(HttpContext context)
        => context.Items.TryGetValue(CorrelationIdKey, out var value) ? value as string : null;

    /// <summary>Assigns a correlation ID for this request and continues the pipeline.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(correlationId))
            correlationId = Guid.NewGuid().ToString();

        // Exception handling can clear response headers before writing Problem Details.
        context.Items[CorrelationIdKey] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        await _next(context);
    }
}
