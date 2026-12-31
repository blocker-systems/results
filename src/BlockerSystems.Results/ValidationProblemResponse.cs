using System.Text.Json.Serialization;
using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Mvc;

namespace BlockerSystems.Results;

/// <summary>Describes the local HTTP 422 Problem Details response with type <see cref="ValidationProblem.TypeUri"/>.</summary>
public sealed class ValidationProblemResponse : ProblemDetails
{
    /// <summary>Gets the validation issues in the order supplied by the caller.</summary>
    [JsonPropertyName("errors")]
    public required IReadOnlyList<ProblemErrorDetail> Errors { get; init; }
}
