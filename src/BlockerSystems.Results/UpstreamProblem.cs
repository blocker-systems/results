using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace BlockerSystems.Results;

/// <summary>Describes a non-success response received from another API.</summary>
public sealed class UpstreamProblem
{
    internal UpstreamProblem(HttpStatusCode statusCode, ProblemDetails? problemDetails, string? correlationId)
    {
        StatusCode = statusCode;
        ProblemDetails = problemDetails;
        CorrelationId = correlationId;
    }

    /// <summary>Gets the actual HTTP status of the upstream response, not the status declared in its body.</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>Gets the upstream problem document, if one could be read. Its contents have not been sanitized.</summary>
    public ProblemDetails? ProblemDetails { get; }

    /// <summary>Gets the correlation ID reported by the immediate upstream API, if available.</summary>
    public string? CorrelationId { get; }

    /// <summary>Maps the upstream failure to a Problem Details response for the current API.</summary>
    /// <param name="forwardClientErrors">
    /// Set to <see langword="true"/> only for trusted 4xx responses whose public details may be relayed to the caller.
    /// Otherwise the result is a generic 502. Upstream 5xx responses are never forwarded by this method.
    /// </param>
    public ProblemHttpResult ToProblemResult(bool forwardClientErrors = false)
    {
        var status = (int)StatusCode;
        if (!forwardClientErrors || status is < 400 or >= 500)
            return TypedResults.Problem(statusCode: StatusCodes.Status502BadGateway);

        var extensions = new Dictionary<string, object?>();
        if (ProblemDetails?.Extensions.TryGetValue("errors", out var errors) == true &&
            errors is JsonElement { ValueKind: JsonValueKind.Object or JsonValueKind.Array })
        {
            extensions["errors"] = errors;
        }

        // Preserve the original downstream ID across relays without replacing this API's correlation ID.
        var upstreamId = GetStringExtension(ProblemDetails, "upstreamCorrelationId") ?? CorrelationId;
        if (upstreamId is not null)
            extensions["upstreamCorrelationId"] = upstreamId;

        return TypedResults.Problem(
            detail: ProblemDetails?.Detail,
            statusCode: status,
            title: ProblemDetails?.Title,
            type: ProblemDetails?.Type,
            extensions: extensions);
    }

    internal static string? GetStringExtension(ProblemDetails? problem, string name)
        => problem?.Extensions.TryGetValue(name, out var value) == true &&
           value is JsonElement { ValueKind: JsonValueKind.String } element &&
           element.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            ? text
            : null;
}
