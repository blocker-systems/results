using System.Diagnostics.CodeAnalysis;

namespace BlockerSystems.Results;

/// <summary>Reads success values from results without writing an HTTP response.</summary>
public static class ResultValueExtensions
{
    /// <summary>Gets the value on success. On failure, returns false and sets <paramref name="value"/> to its default.</summary>
    public static bool TryGetValue<T>(this Result<T> result, [MaybeNullWhen(false)] out T value) where T : notnull
    {
        if (result is not (UpstreamProblem or Common.ProblemError) && result is T success)
        {
            value = success;
            return true;
        }

        value = default;
        return false;
    }
}
