using System.Diagnostics;
using System.Text.Json.Serialization;
using BlockerSystems.Middle.Middleware;
using BlockerSystems.Results.Handlers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;

namespace BlockerSystems.Results;

/// <summary>Registers the ASP.NET Core services and middleware provided by BlockerSystems.Results.</summary>
public static class Startup
{
    /// <summary>Registers Problem Details customization and the handler for known client exceptions.</summary>
    public static IServiceCollection AddBlockerSystemsResults(this IServiceCollection services)
    {
        services.Configure<JsonOptions>(options =>
        {
            // options.SerializerOptions.Converters.Add(new TimeSpanConverter());
            // options.SerializerOptions.Converters.Add(new JsonDateTimeConverter());
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            options.SerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
            options.SerializerOptions.MaxDepth = 1000;
        });

        Activity.DefaultIdFormat = ActivityIdFormat.W3C;
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                // make sure errors is always the last extension
                context.ProblemDetails.Extensions.TryGetValue("errors", out var errors);
                if (errors is not null)
                    context.ProblemDetails.Extensions.Remove("errors");

                var activity = context.HttpContext.Features.Get<IHttpActivityFeature>()?.Activity;
                context.ProblemDetails.Instance =
                    $"{context.HttpContext.Request.Method} {context.HttpContext.Request.Path}";
                context.ProblemDetails.Extensions.TryAdd("traceId", activity?.Id);
                context.ProblemDetails.Extensions["requestId"] = context.HttpContext.TraceIdentifier;

                if (CorrelationIdMiddleware.GetCorrelationId(context.HttpContext) is { } correlationId)
                    context.ProblemDetails.Extensions["correlationId"] = correlationId;

                if (errors is not null)
                    context.ProblemDetails.Extensions["errors"] = errors;
            };
        });

        services.AddExceptionHandler<ProblemExceptionHandler>();

        return services;
    }

    /// <summary>Adds correlation ID and exception handling middleware to the request pipeline.</summary>
    public static IApplicationBuilder UseBlockerSystemsResults(this IApplicationBuilder app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseExceptionHandler();

        return app;
    }
}
