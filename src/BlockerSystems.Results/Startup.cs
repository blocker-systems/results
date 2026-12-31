using BlockerSystems.Middle.Middleware;
using BlockerSystems.Results.Handlers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BlockerSystems.Results;

/// <summary>Registers the ASP.NET Core services and middleware provided by BlockerSystems.Results.</summary>
public static class Startup
{
    /// <summary>Registers Problem Details customization for framework errors and known client exceptions.</summary>
    public static IServiceCollection AddResults(this IServiceCollection services)
    {
        services.AddProblemDetails();
        ReplaceFrameworkService<IProblemDetailsService, FrameworkProblemDetailsService>(services, typeof(ProblemDetailsOptions));
        services.PostConfigure<ProblemDetailsOptions>(options =>
        {
            var customize = options.CustomizeProblemDetails;
            options.CustomizeProblemDetails = context =>
            {
                customize?.Invoke(context);
                ProblemResponse.AddRequestContext(context);
            };
        });

        services.AddExceptionHandler<ProblemExceptionHandler>();
        services.PostConfigure<ApiBehaviorOptions>(options =>
        {
            // Replace MVC's default factory, not a host-supplied model state response.
            if (options.InvalidModelStateResponseFactory?.Method.DeclaringType?.Assembly == typeof(ApiBehaviorOptions).Assembly)
                options.InvalidModelStateResponseFactory = _ => new BadRequestResult();
        });

        ReplaceFrameworkService<IClientErrorFactory, StatusCodePagesClientErrorFactory>(services, typeof(ApiBehaviorOptions));

        return services;
    }

    /// <summary>Adds correlation ID, exception handling, and Problem Details status code pages to the request pipeline.</summary>
    public static IApplicationBuilder UseResults(this IApplicationBuilder app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseExceptionHandler();
        app.UseStatusCodePages(status => ProblemResponse.WriteAsync(status.HttpContext,
            ProblemResponse.Create(status.HttpContext.Response.StatusCode)));

        return app;
    }

    private static void ReplaceFrameworkService<TService, TImplementation>(IServiceCollection services, Type frameworkType)
        where TService : class where TImplementation : class, TService
    {
        var frameworkService = services.FirstOrDefault(service => service.ServiceType == typeof(TService)
            && service.ImplementationType?.Assembly == frameworkType.Assembly);
        if (frameworkService is not null)
            services.Remove(frameworkService);
        services.TryAddSingleton<TService, TImplementation>();
    }

    private sealed class StatusCodePagesClientErrorFactory : IClientErrorFactory
    {
        public IActionResult? GetClientError(ActionContext actionContext, IClientErrorActionResult clientError) => null;
    }
}
