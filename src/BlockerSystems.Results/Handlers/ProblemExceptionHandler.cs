using BlockerSystems.Results.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BlockerSystems.Results.Handlers;

/// <summary>Writes Problem Details for known client exceptions and leaves other exceptions to ASP.NET Core.</summary>
public class ProblemExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;

    /// <summary>Creates a handler using the registered Problem Details service.</summary>
    public ProblemExceptionHandler(IProblemDetailsService problemDetailsService)
    {
        _problemDetailsService = problemDetailsService;
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not (ProblemException or ValidationProblemException))
            return false;

        var extensions = new Dictionary<string, object?>();
        var validation = exception as ValidationProblemException;
        if (validation != null)
            extensions["errors"] = validation.Errors;

        var status = validation is not null
            ? StatusCodes.Status422UnprocessableEntity
            : StatusCodes.Status400BadRequest;
        var problem = new ProblemDetails
        {
            Status = status,
            Detail = exception.Message,
            Extensions = extensions
        };

        httpContext.Response.StatusCode = status;
        return await _problemDetailsService.TryWriteAsync(
            new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = problem,
            });
    }
}
