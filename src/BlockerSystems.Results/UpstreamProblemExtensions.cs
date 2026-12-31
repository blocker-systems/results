using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace BlockerSystems.Results;

/// <summary>Reads Problem Details from outbound HTTP responses without a client-library dependency.</summary>
public static class UpstreamProblemExtensions
{
    // Error details are optional; limit their buffering and parsing to 64 KiB.
    private const int MaxProblemBodyBytes = 64 * 1024;

    /// <summary>
    /// Returns <see langword="null"/> for a successful response without reading its content. For a failure,
    /// returns its HTTP status and, when available, a JSON Problem Details document and correlation ID.
    /// </summary>
    /// <remarks>
    /// The caller still owns the response. Reading a problem consumes its response content.
    /// Oversized or unreadable bodies are ignored. Caller cancellation during a body read is propagated.
    /// </remarks>
    public static async Task<UpstreamProblem?> ReadUpstreamProblemAsync(
        this HttpResponseMessage response,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.IsSuccessStatusCode)
            return null;

        ProblemDetails? problem = null;
        var content = response.Content;
        var mediaType = content.Headers.ContentType?.MediaType;
        var isProblemJson = string.Equals(mediaType, "application/problem+json", StringComparison.OrdinalIgnoreCase);
        if (isProblemJson || string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            problem = await TryReadProblemDetailsAsync(content, cancellationToken).ConfigureAwait(false);
            if (!isProblemJson && problem is not null && !HasProblemFields(problem))
                problem = null;
        }

        var correlationId = response.Headers.TryGetValues("X-Correlation-Id", out var ids)
            ? ids.FirstOrDefault(id => !string.IsNullOrWhiteSpace(id))
            : null;
        return new UpstreamProblem(response.StatusCode, problem,
            correlationId ?? UpstreamProblem.GetStringExtension(problem, "correlationId"));
    }

    private static async Task<ProblemDetails?> TryReadProblemDetailsAsync(HttpContent content,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (content.Headers.ContentLength > MaxProblemBodyBytes)
                return null;

            // ReadAsStreamAsync can buffer custom content without a limit; bound that work first.
            await content.LoadIntoBufferAsync(MaxProblemBodyBytes, cancellationToken).ConfigureAwait(false);
            var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            // LoadIntoBufferAsync does not apply its limit to content already buffered by HttpClient.
            if (!stream.CanSeek || stream.Length > MaxProblemBodyBytes)
                return null;

            return await JsonSerializer.DeserializeAsync<ProblemDetails>(stream, JsonSerializerOptions.Web,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is JsonException or IOException or HttpRequestException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static bool HasProblemFields(ProblemDetails problem)
        => problem.Type is not null || problem.Title is not null || problem.Status is not null ||
           problem.Detail is not null || problem.Instance is not null || problem.Extensions.ContainsKey("errors");
}
