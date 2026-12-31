using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BlockerSystems.Results;

/// <summary>An explicit HTTP 422 result for local request validation failures.</summary>
public sealed class ValidationProblem : ProblemError
{
    /// <summary>Identifies the BlockerSystems.Results validation problem contract.</summary>
    public const string TypeUri = "https://github.com/blocker-systems/results/blob/master/docs/usage.md#validation-problem";

    /// <summary>Gets the issues in the order supplied by the caller.</summary>
    public IReadOnlyList<ProblemErrorDetail> Errors { get; }

    /// <summary>Creates a validation problem with at least one issue and an optional safe, public explanation.</summary>
    public ValidationProblem(IEnumerable<ProblemErrorDetail> errors, string? detail = null)
        : base(StatusCodes.Status422UnprocessableEntity, detail)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var issues = errors.ToArray();
        if (issues.Length == 0 || Array.IndexOf<ProblemErrorDetail?>(issues, null) >= 0)
            throw new ArgumentException("Supply at least one validation issue and no null entries.", nameof(errors));

        Errors = Array.AsReadOnly(issues);
    }

    internal override ProblemDetails CreateProblemDetails() => ProblemResponse.Validation(Errors, Detail);
}
