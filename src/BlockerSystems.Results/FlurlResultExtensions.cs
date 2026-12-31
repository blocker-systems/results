using System.Net;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Flurl.Http;

namespace BlockerSystems.Results;

/// <summary>Converts Flurl responses and HTTP errors into typed results.</summary>
public static class FlurlResultExtensions
{
    /// <summary>Reads a successful Flurl response as JSON or returns its upstream HTTP failure.</summary>
    /// <remarks>The caller still owns the response. JSON deserialization uses System.Text.Json.</remarks>
    public static Task<Result<T>> ToResultAsync<T>(this IFlurlResponse response,
        CancellationToken cancellationToken = default, JsonSerializerOptions? jsonOptions = null) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(response);
        return response.ResponseMessage.ToResultAsync<T>(cancellationToken, jsonOptions);
    }

    /// <summary>Returns the success status without reading the response body, or returns its upstream HTTP failure.</summary>
    /// <remarks>The caller still owns the response.</remarks>
    public static Task<Result<HttpStatusCode>> ToResultAsync(this IFlurlResponse response,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        return response.ResponseMessage.ToResultAsync(cancellationToken);
    }

    /// <summary>Reads the failed HTTP response attached to a Flurl exception as an upstream problem.</summary>
    /// <remarks>Disposes the failed response after reading it.</remarks>
    /// <exception cref="FlurlHttpException">The original exception, if there is no failed HTTP response to convert.</exception>
    public static async Task<Result<T>> ToResultAsync<T>(this FlurlHttpException exception,
        CancellationToken cancellationToken = default) where T : notnull
    {
        using var response = GetFailedResponse(exception);
        return await response.ToResultAsync<T>(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the failed HTTP response attached to a Flurl exception without a success payload type.</summary>
    /// <remarks>Disposes the failed response after reading it.</remarks>
    /// <exception cref="FlurlHttpException">The original exception, if there is no failed HTTP response to convert.</exception>
    public static async Task<Result<HttpStatusCode>> ToResultAsync(this FlurlHttpException exception,
        CancellationToken cancellationToken = default)
    {
        using var response = GetFailedResponse(exception);
        return await response.ToResultAsync(cancellationToken).ConfigureAwait(false);
    }

    private static IFlurlResponse GetFailedResponse(FlurlHttpException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception.Call?.Response is { ResponseMessage.IsSuccessStatusCode: false } response)
            return response;

        ExceptionDispatchInfo.Throw(exception);
        throw new InvalidOperationException("Unreachable.");
    }
}
