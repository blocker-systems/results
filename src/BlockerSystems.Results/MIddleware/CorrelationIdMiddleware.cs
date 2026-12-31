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

    internal static string GetOrCreateCorrelationId(HttpContext context)
    {
        if (context.Items.TryGetValue(CorrelationIdKey, out var value) && value is string existing)
            return existing;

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

        return correlationId;
    }

    /// <summary>Assigns a correlation ID for this request and continues the pipeline.</summary>
    public Task InvokeAsync(HttpContext context)
    {
        GetOrCreateCorrelationId(context);
        return _next(context);
    }
}
