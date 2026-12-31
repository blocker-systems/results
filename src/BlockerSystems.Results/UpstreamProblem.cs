using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.Json;
using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Http;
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

    /// <summary>Creates a local validation result if the upstream response matches this library's 422 contract.</summary>
    /// <remarks>
    /// Only opt in when the downstream issues and detail are safe and meaningful to this API's caller.
    /// If the document declares a status, it must agree with the wire status.
    /// </remarks>
    public bool TryGetValidationProblem([NotNullWhen(true)] out ValidationProblem? validation)
    {
        validation = null;
        if (StatusCode != HttpStatusCode.UnprocessableEntity ||
            ProblemDetails is not { Type: ValidationProblem.TypeUri } problem ||
            problem.Status is not (null or StatusCodes.Status422UnprocessableEntity))
            return false;

        try
        {
            if (!problem.Extensions.TryGetValue("errors", out var errors) ||
                errors is not JsonElement { ValueKind: JsonValueKind.Array } array || array.GetArrayLength() == 0)
                return false;

            var issues = new List<ProblemErrorDetail>();
            foreach (var element in array.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                    return false;

                string? code = null, title = null, detail = null, pointer = null;
                foreach (var member in element.EnumerateObject())
                {
                    if (member.Name is not ("code" or "title" or "detail" or "pointer"))
                        continue;
                    if (member.Value.ValueKind != JsonValueKind.String || member.Value.GetString() is not { } value)
                        return false;

                    switch (member.Name)
                    {
                        case "code" when code is null: code = value; break;
                        case "title" when title is null: title = value; break;
                        case "detail" when detail is null: detail = value; break;
                        case "pointer" when pointer is null: pointer = value; break;
                        default: return false; // Duplicate member in the known contract.
                    }
                }

                if (code is null || title is null || detail is null)
                    return false;
                issues.Add(new ProblemErrorDetail(code, title, detail, pointer));
            }

            validation = new ValidationProblem(issues, problem.Detail);
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // Invalid issue values or malformed JSON strings cannot be relayed.
            return false;
        }
    }

    /// <summary>Maps the upstream failure to a Problem Details response for the current API.</summary>
    /// <param name="forwardClientErrors">
    /// Set to <see langword="true"/> only for trusted 4xx responses whose public details may be relayed to the caller.
    /// Otherwise the result is a generic 502. Upstream 422 and 5xx responses are never forwarded by this method.
    /// </param>
    public IResult ToProblemResult(bool forwardClientErrors = false)
    {
        var status = (int)StatusCode;
        return new UpstreamProblemResult(this,
            forwardClientErrors && status is >= 400 and < 500 and not StatusCodes.Status422UnprocessableEntity ? status : null);
    }

    private ProblemDetails CreateRelayedProblem(int status)
    {
        var type = ProblemDetails?.Type;
        var problem = ProblemResponse.Create(status, ProblemDetails?.Detail, ProblemDetails?.Title,
            type == ValidationProblem.TypeUri ? null : type);
        // Preserve the original downstream ID across relays without replacing this API's correlation ID.
        var upstreamId = GetStringExtension(ProblemDetails, "upstreamCorrelationId") ?? CorrelationId;
        if (upstreamId is not null)
            problem.Extensions["upstreamCorrelationId"] = upstreamId;

        return problem;
    }

    private sealed class UpstreamProblemResult(UpstreamProblem upstream, int? relayStatus)
        : IResult, IStatusCodeHttpResult
    {
        public int? StatusCode => relayStatus ?? StatusCodes.Status502BadGateway;

        public Task ExecuteAsync(HttpContext httpContext)
            => ProblemResponse.WriteAsync(httpContext, relayStatus is int status
                ? upstream.CreateRelayedProblem(status)
                : ProblemResponse.Create(StatusCodes.Status502BadGateway));
    }

    internal static string? GetStringExtension(ProblemDetails? problem, string name)
    {
        try
        {
            return problem?.Extensions.TryGetValue(name, out var value) == true &&
                   value is JsonElement { ValueKind: JsonValueKind.String } element &&
                   element.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
                ? text
                : null;
        }
        catch (InvalidOperationException)
        {
            // An unreadable diagnostic ID must not prevent handling the response.
            return null;
        }
    }
}
