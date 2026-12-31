# Outbound HTTP and Flurl

Use these APIs when **your API is the caller** of another service. The result records what happened upstream. Your controller or endpoint still decides what the original caller should receive.

## Choose the right conversion

| What you have | What to call | Success case |
| --- | --- | --- |
| An already-deserialized `Profile` | Return `profile` from a method returning `Result<Profile>` | The same `Profile` |
| An already-read `UpstreamProblem` | Return `problem` from a method returning `Result<Profile>` | Not applicable; the result is a failure |
| `HttpResponseMessage` or `IFlurlResponse` with a JSON success body | `await response.ToResultAsync<Profile>(ct)` | A deserialized `Profile` |
| `HttpResponseMessage` or `IFlurlResponse` whose success body is not needed | `await response.ToResultAsync(ct)` | The original `HttpStatusCode` |
| `FlurlHttpException` that contains a failed HTTP response | `await error.ToResultAsync<Profile>(ct)` or `await error.ToResultAsync(ct)` | Not applicable; the result is a failure |
| `HttpResponseMessage` and you want to handle the success body yourself | `await response.ReadUpstreamProblemAsync(ct)` | `null`; the success body is untouched |

The extension methods live in `BlockerSystems.Results`. Import `Flurl.Http` when you use Flurl's request, response, or exception types.

## Implicit conversion and synchronous callers

`Result<T>` is a C# discriminated union of a non-null `T` and `UpstreamProblem`. Either value converts implicitly to `Result<T>`. In a synchronous method, return the value directly. In an `async Task<Result<T>>` method, returning the value directly also works after you finish any awaited operations.

```csharp
using BlockerSystems.Results;

static Result<Profile> FromCache(Profile profile) => profile;
static Result<Profile> FromKnownFailure(UpstreamProblem problem) => problem;

public sealed record Profile(string Name);
```

A raw HTTP response or Flurl exception cannot convert implicitly: the body might require I/O. Use `await ToResultAsync()` rather than `.Result` or `.GetAwaiter().GetResult()`.

## Return a result directly from a controller

`Result<T>` implements ASP.NET Core's `IResult`. When your controller action returns `Task<IResult>`, you can return the result directly. ASP.NET Core executes it rather than serializing the union itself:

```csharp
public async Task<IResult> Index(CancellationToken ct)
{
    await LogIdentityInformationAsync();
    var result = await _svc.GetImagesAsync(ct);
    return result;
}
```

The default is **`200 OK` with the success value as JSON**, or a **generic `502 Bad Gateway`** without downstream details on failure. This does not preserve upstream success status codes: for example, a status-only `Result<HttpStatusCode>` has a status code as its *value*, not as its HTTP execution policy. Use an explicit mapping for responses such as `201` or `204`, or to forward selected trusted downstream errors. This direct return behavior is not available in `0.1.0-alpha.2`.

## HttpClient: complete relay example

This minimal API calls a trusted profiles service. Replace `https://profiles.example.com/` with your downstream service's base URL. `400` and `422` with public details are relayed; other downstream failures turn into a generic `502` through this policy.

```csharp
using System.Net;
using BlockerSystems.Results;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddResults();
builder.Services.AddHttpClient("profiles", client =>
    client.BaseAddress = new Uri("https://profiles.example.com/"));

var app = builder.Build();
app.UseBlockerSystemsResults();

app.MapGet("/profile", async Task<IResult> (IHttpClientFactory clients, CancellationToken ct) =>
{
    using var client = clients.CreateClient("profiles");
    using var request = new HttpRequestMessage(HttpMethod.Get, "profiles/me");
    request.Headers.Accept.ParseAdd("application/json");
    request.Headers.Accept.ParseAdd("application/problem+json");

    using var response = await client.SendAsync(request, ct);
    var result = await response.ToResultAsync<Profile>(ct);

    return result switch
    {
        Profile profile => TypedResults.Ok(profile),
        UpstreamProblem problem => problem.ToProblemResult(forwardClientErrors:
            problem.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
    };
});

app.Run();

public sealed record Profile(string Name);
```

Don't call `EnsureSuccessStatusCode()` before conversion: the converter needs the unsuccessful response to read its body. Dispose the original response after conversion. The parsed value or problem remains usable after disposal.

### Status-only success, including 204

Use the non-generic overload for `HEAD`, `204 No Content`, or when the success body is intentionally ignored. It returns `Result<HttpStatusCode>`. On success, the response body is not read; on failure, the converter still tries to read Problem Details.

```csharp
using BlockerSystems.Results;
using System.Net;

static async Task<Result<HttpStatusCode>> DeleteProfileAsync(HttpClient client, CancellationToken ct)
{
    using var response = await client.DeleteAsync("profiles/me", ct);
    return await response.ToResultAsync(ct);
}
```

The generic overload keeps the **value**, not the original success status. For example, the relay example returns `200` on success because it calls `TypedResults.Ok`, not because the converter forwards a status. Select the appropriate local status yourself, or use the status-only overload when that is what matters.

### Custom JSON and manual success handling

`ToResultAsync<T>()` uses `System.Text.Json` web defaults unless you provide `jsonOptions`. Those options apply to the **success body**, not to Problem Details parsing or global server JSON options. For a null or malformed success payload, conversion throws instead of fabricating an upstream HTTP error. Use the non-generic overload when no success payload is expected.

```csharp
using BlockerSystems.Results;
using System.Text.Json;
using System.Text.Json.Serialization;

static Task<Result<Profile>> ReadProfileAsync(HttpResponseMessage response, CancellationToken ct)
{
    var options = new JsonSerializerOptions(JsonSerializerOptions.Web);
    options.Converters.Add(new JsonStringEnumConverter());
    return response.ToResultAsync<Profile>(ct, jsonOptions: options);
}

public sealed record Profile(string Name, ProfileState State);
public enum ProfileState { Active, Disabled }
```

Use `ReadUpstreamProblemAsync()` when you want to stream a success body, use a different serializer, or inspect metadata without committing to an HTTP mapping:

```csharp
using BlockerSystems.Results;

static async Task<UpstreamProblem?> ReadFailureOnlyAsync(HttpResponseMessage response)
    => await response.ReadUpstreamProblemAsync();
```

A `null` result means the response was successful and its body was not consumed. A non-null result contains the actual HTTP status and, if available, the parsed problem document. Don't try to consume the same error body again after conversion.

## Flurl: call the extension directly

Choose either approach below. Both return the same union and use the same HTTP conversion as `HttpClient`. `ToResultAsync<T>()` uses `System.Text.Json`, not the serializer configured on the Flurl client. If you need Flurl's own serializer on success, use the failure-only converter on `response.ResponseMessage`, then call `response.GetJsonAsync<T>()` on the success path.

```csharp
using BlockerSystems.Results;
using Flurl.Http;

public static class ProfileRequests
{
    // Handle all HTTP status codes through the response.
    public static async Task<Result<Profile>> UsingResponseAsync(IFlurlRequest request, CancellationToken ct)
    {
        using var response = await request.AllowAnyHttpStatus().GetAsync(cancellationToken: ct);
        return await response.ToResultAsync<Profile>(ct);
    }

    // Keep Flurl's default behavior of throwing on unsuccessful HTTP calls.
    public static async Task<Result<Profile>> UsingExceptionAsync(IFlurlRequest request, CancellationToken ct)
    {
        try
        {
            using var response = await request.GetAsync(cancellationToken: ct);
            return await response.ToResultAsync<Profile>(ct);
        }
        catch (FlurlHttpException error)
        {
            return await error.ToResultAsync<Profile>(ct);
        }
    }
}

public sealed record Profile(string Name);
```

- On an `IFlurlResponse`, the caller owns and disposes the response.
- On a `FlurlHttpException`, the extension reads and disposes the attached **failed** response. Don't read it again afterward. If there's no failed HTTP response, it rethrows the original exception. That includes a timeout without a response and a Flurl parsing exception attached to a successful response.
- The non-generic `ToResultAsync()` overload is available on both Flurl types when you don't need a success payload type.

## Decide which upstream error details to relay

`UpstreamProblem` preserves what was observed. `StatusCode` comes from the HTTP response, not a `status` value claimed in the body. `ProblemDetails` may be `null`; if present it has **not** been sanitized. The adapter reads `application/problem+json` and `application/json` bodies that have recognizable problem fields. Missing, malformed, or non-JSON errors still retain their status. `CorrelationId` comes from the immediate upstream response header, or the `correlationId` string in the parsed problem body if the header is unavailable.

`ToProblemResult()` then applies a forwarding policy:

| Downstream response | Mapping |
| --- | --- |
| Any failure, with default `forwardClientErrors: false` | Generic `502`; no upstream problem details or ID exposed |
| Trusted `4xx`, with `forwardClientErrors: true` | Original HTTP status and available `type`, `title`, `detail`, and structured `errors` |
| `5xx` or any other non-`4xx` failure, even with forwarding enabled | Generic `502`; no upstream problem details exposed |

Opt in only when that service and the selected statuses are part of your public API contract. Validation details can carry information you don't want to expose. The helper does not relay arbitrary JSON extensions, upstream `instance`, trace IDs, headers such as `WWW-Authenticate` or `Retry-After`, or the raw response body. Map those behaviors explicitly if your API requires them. Do not construct a public response directly from unsanitized `UpstreamProblem.ProblemDetails`.

On a trusted forwarded error, `upstreamCorrelationId` uses an existing upstream value if the error was already relayed, otherwise the immediate upstream correlation ID. The current API's `correlationId`, `requestId`, and `instance` are supplied by its own [middleware](usage.md), not copied from the downstream service.

## Cancellation, timeouts, and network failures

Cancellation tokens are optional; omit the token or pass `CancellationToken.None` when you don't have one. Passing a request token lets the HTTP call and subsequent body read observe cancellation; pass it to **both** operations. `CancellationToken` is a value type, so these overloads do not take `null`.

The converter handles **HTTP responses**, not failed sends. DNS failures, connection errors, and timeouts may occur before a response exists. `HttpClient` can throw from `SendAsync()` before `ToResultAsync()` is called; a Flurl exception without a failed response is rethrown. Handle transport failures separately if you want to return a specific status, such as `504` for a downstream timeout. Don't classify a caller-aborted request as an upstream failure.
