using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results;

/// <summary>Represents a success value or an upstream HTTP failure and can be returned as an ASP.NET Core result.</summary>
/// <typeparam name="T">The type of the non-null success value.</typeparam>
public union Result<T>(T, UpstreamProblem) : IResult where T : notnull
{
    Task IResult.ExecuteAsync(HttpContext httpContext)
    {
        IResult response = this switch
        {
            T value => TypedResults.Ok(value),
            UpstreamProblem problem => problem.ToProblemResult()
        };
        return response.ExecuteAsync(httpContext);
    }
}
