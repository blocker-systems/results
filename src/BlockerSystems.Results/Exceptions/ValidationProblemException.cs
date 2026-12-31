using BlockerSystems.Results.Common;

namespace BlockerSystems.Results.Exceptions;

/// <summary>Represents field validation failures that are returned as a 422 Problem Details response.</summary>
public class ValidationProblemException : Exception
{
    /// <summary>Gets the validation details grouped by field name.</summary>
    public Dictionary<string, IEnumerable<ProblemErrorDetail>> Errors { get; }

    /// <summary>Creates a validation error with details grouped by field name.</summary>
    public ValidationProblemException(Dictionary<string, IEnumerable<ProblemErrorDetail>> errors) : base("Validation Errors")
    {
        Errors = errors;
    }
}
