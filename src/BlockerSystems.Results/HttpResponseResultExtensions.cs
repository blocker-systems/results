using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BlockerSystems.Results;

/// <summary>Converts HTTP responses to typed results without requiring an HTTP client library.</summary>
public static class HttpResponseResultExtensions
{
    /// <summary>Reads a successful JSON response into a value or returns the upstream HTTP failure.</summary>
    /// <remarks>The caller still owns the response. A success body must contain a non-null JSON value.</remarks>
    /// <exception cref="JsonException">The success response does not contain a usable non-null JSON value.</exception>
    public static async Task<Result<T>> ToResultAsync<T>(this HttpResponseMessage response,
        CancellationToken cancellationToken = default, JsonSerializerOptions? jsonOptions = null) where T : notnull
    {
        if (await response.ReadUpstreamProblemAsync(cancellationToken).ConfigureAwait(false) is { } problem)
            return problem;

        var value = await response.Content.ReadFromJsonAsync<T>(jsonOptions, cancellationToken).ConfigureAwait(false);
        if (value is null)
            throw new JsonException("Expected a non-null JSON value in the successful HTTP response.");

        return value;
    }

    /// <summary>Returns the success status code without reading the body, or returns the upstream HTTP failure.</summary>
    /// <remarks>Use this overload for operations with no response body or when the success payload is not needed.</remarks>
    public static async Task<Result<HttpStatusCode>> ToResultAsync(this HttpResponseMessage response,
        CancellationToken cancellationToken = default)
    {
        if (await response.ReadUpstreamProblemAsync(cancellationToken).ConfigureAwait(false) is { } problem)
            return problem;

        return response.StatusCode;
    }
}
