using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results;

/// <summary>Represents a success value, a local HTTP error, or an upstream HTTP failure.</summary>
/// <typeparam name="T">The type of the non-null success value.</typeparam>
/// <remarks>A default-initialized result has no case and cannot be used as an HTTP response.</remarks>
public union Result<T>(T, UpstreamProblem, ProblemError) : IResult where T : notnull
{
    /// <summary>Writes a successful value as HTTP 201 with the given Location, or returns the usual error response.</summary>
    public IResult ToCreatedResult(string location)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        return MapSuccess(value => TypedResults.Created(location, value));
    }

    /// <summary>Writes a successful value as HTTP 201 with a Location computed from the value.</summary>
    /// <remarks>The selector does not run for an error result.</remarks>
    public IResult ToCreatedResult(Func<T, string> locationSelector)
    {
        ArgumentNullException.ThrowIfNull(locationSelector);
        return MapSuccess(value =>
        {
            var location = locationSelector(value);
            ArgumentException.ThrowIfNullOrWhiteSpace(location);
            return TypedResults.Created(location, value);
        });
    }

    /// <summary>Writes a success as HTTP 204 with no body, or returns the usual error response.</summary>
    public IResult ToNoContentResult() => MapSuccess(static _ => TypedResults.NoContent());

    Task IResult.ExecuteAsync(HttpContext httpContext)
        => MapSuccess(static value => TypedResults.Ok(value)).ExecuteAsync(httpContext);

    private IResult MapSuccess(Func<T, IResult> onSuccess) => this switch
    {
        UpstreamProblem problem => problem.ToProblemResult(),
        ProblemError error => error,
        T value => onSuccess(value),
        _ => throw new InvalidOperationException("An uninitialized result cannot be written as an HTTP response.")
    };
}
