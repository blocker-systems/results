using BlockerSystems.Results.Common;

namespace BlockerSystems.Results.Exceptions;

/// <summary>Represents local request validation failures that are returned as a 422 Problem Details response.</summary>
public class ValidationProblemException : Exception
{
    internal ValidationProblem Problem { get; }

    /// <summary>Gets the validation issues in the order supplied by the caller.</summary>
    public IReadOnlyList<ProblemErrorDetail> Errors => Problem.Errors;

    /// <summary>Creates a validation exception with at least one issue and an optional safe, public explanation.</summary>
    public ValidationProblemException(IEnumerable<ProblemErrorDetail> errors, string? detail = null)
        : base("Request validation failed.")
    {
        Problem = new ValidationProblem(errors, detail);
    }
}
