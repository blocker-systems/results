namespace BlockerSystems.Results.Exceptions;

/// <summary>Represents a client error that is returned as a 400 Problem Details response.</summary>
public class ProblemException : Exception
{
    /// <summary>Gets the application error code. The handler does not serialize this code.</summary>
    public string Error { get; }

    /// <summary>Creates a client error with an application code and an in-process exception message.</summary>
    public ProblemException(string error, string message) : base(message)
    {
        Error = error;
    }
}
