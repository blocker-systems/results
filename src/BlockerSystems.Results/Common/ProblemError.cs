using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BlockerSystems.Results.Common;

/// <summary>A local error that can be returned directly or as the failure case of a result.</summary>
public abstract class ProblemError : IResult, IStatusCodeHttpResult
{
    /// <summary>Gets the HTTP error status.</summary>
    public int StatusCode { get; }

    int? IStatusCodeHttpResult.StatusCode => StatusCode;

    /// <summary>Gets the optional safe, public explanation of this occurrence.</summary>
    public string? Detail { get; }

    /// <summary>Gets the optional public title override.</summary>
    public string? Title { get; }

    /// <summary>Gets the optional problem type URI override.</summary>
    public string? Type { get; }

    /// <summary>Creates a local problem. Only explicitly supplied public text is included.</summary>
    protected ProblemError(int statusCode, string? detail, string? title = null, string? type = null)
    {
        if (statusCode is < 400 or > 599)
            throw new ArgumentOutOfRangeException(nameof(statusCode), "A problem requires a 4xx or 5xx status.");

        StatusCode = statusCode;
        Detail = string.IsNullOrWhiteSpace(detail) ? null : detail;
        Title = string.IsNullOrWhiteSpace(title) ? null : title;
        Type = string.IsNullOrWhiteSpace(type) ? null : type;
    }

    Task IResult.ExecuteAsync(HttpContext httpContext)
        => ProblemResponse.WriteAsync(httpContext, CreateProblemDetails());

    internal virtual ProblemDetails CreateProblemDetails() => ProblemResponse.Create(StatusCode, Detail, Title, Type);
}
