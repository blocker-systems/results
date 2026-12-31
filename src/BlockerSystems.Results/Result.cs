namespace BlockerSystems.Results;

/// <summary>Represents a success value or an upstream HTTP failure.</summary>
/// <typeparam name="T">The type of the non-null success value.</typeparam>
public union Result<T>(T, UpstreamProblem) where T : notnull;
