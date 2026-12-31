using BlockerSystems.Results.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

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
        var problem = exception switch
        {
            ValidationProblemException validation => validation.Problem.CreateProblemDetails(),
            ProblemException => ProblemResponse.Create(StatusCodes.Status400BadRequest),
            _ => null
        };
        if (problem is null)
            return false;

        await ProblemResponse.WriteAsync(_problemDetailsService, httpContext, problem);
        return true;
    }
}
