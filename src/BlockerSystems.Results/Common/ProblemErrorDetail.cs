namespace BlockerSystems.Results.Common;

/// <summary>Describes an individual error in a Problem Details response.</summary>
public class ProblemErrorDetail
{
    /// <summary>Gets or sets the application error code.</summary>
    public string? Code { get; set; } = null!;

    /// <summary>Gets or sets the short label for the error.</summary>
    public string? Title { get; set; } = null!;

    /// <summary>Gets or sets the public-facing error description.</summary>
    public string? Detail { get; set; } = null!;

    /// <summary>Creates an empty error detail.</summary>
    public ProblemErrorDetail() { }

    /// <summary>Creates an error detail with a code, title, and description.</summary>
    public ProblemErrorDetail(string code, string title, string detail)
    {
        Code = code;
        Title = title;
        Detail = detail;
    }
}
