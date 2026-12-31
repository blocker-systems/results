# Outbound HTTP and Flurl

Use these APIs when **your API is the caller** of another service. The result records what happened upstream. Your controller or endpoint still decides what the original caller should receive.

## Choose the right conversion

| What you have | What to call | Success case |
| --- | --- | --- |
| An already-deserialized `Profile` | Return `profile` from a method returning `Result<Profile>` | The same `Profile` |
| An already-read `UpstreamProblem` | Return `problem` from a method returning `Result<Profile>` | Not applicable; the result is an upstream failure |
| A local `ProblemError`, such as `NotFoundError` | Return `new NotFoundError()` from a method returning `Result<Profile>` | Not applicable; the result is a local failure |
| `HttpResponseMessage` or `IFlurlResponse` with a JSON success body | `await response.ToResultAsync<Profile>(ct)` | A deserialized `Profile` |
| `HttpResponseMessage` or `IFlurlResponse` whose success body is not needed | `await response.ToResultAsync(ct)` | The original `HttpStatusCode` |
| `FlurlHttpException` that contains a failed HTTP response | `await error.ToResultAsync<Profile>(ct)` or `await error.ToResultAsync(ct)` | Not applicable; the result is a failure |
| `HttpResponseMessage` and you want to handle the success body yourself | `await response.ReadUpstreamProblemAsync(ct)` | `null`; the success body is untouched |

The extension methods live in `BlockerSystems.Results`. Import `Flurl.Http` when you use Flurl's request, response, or exception types.

## Implicit conversion and synchronous callers

`Result<T>` is a C# discriminated union of a non-null `T`, `UpstreamProblem`, and `ProblemError` for [local errors](usage.md#return-a-local-error-object). Each case converts implicitly to `Result<T>`. The HTTP converters only produce a success value or `UpstreamProblem`. In a synchronous method, return the value directly; in an `async Task<Result<T>>` method, the same conversion applies after awaited operations.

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

Direct return gives **`200 OK` with the success value as JSON**, a **generic `502 Bad Gateway`** without downstream details for `UpstreamProblem`, or the local status for `ProblemError`. It does not preserve the upstream success status: a `Result<HttpStatusCode>` has a status code as its *value*, not as its HTTP execution policy.

### Return 201 Created or 204 No Content

Choose the status that matches the **local endpoint's** contract. Both helpers below change only the success response. A local error still returns its status, and an upstream failure still returns a generic `502`.

```csharp
public async Task<IResult> Create(CreateSponsor request, CancellationToken ct)
{
    var result = await _svc.CreateAsync(request, ct);
    return result.ToCreatedResult(sponsor => $"/sponsors/{sponsor.Id}");
}

public async Task<IResult> Delete(int id, CancellationToken ct)
{
    var result = await _svc.DeleteAsync(id, ct);
    return result.ToNoContentResult();
}
```

`ToCreatedResult` returns `201` with the bare value and a `Location` header. Pass a nonblank location string (validated even on failure) or a non-null selector that returns a nonblank location. The selector runs only on success. `ToNoContentResult` returns `204` with no body, even if the success case holds a value. A status-only `Result<HttpStatusCode>` from `ToResultAsync(ct)` is suitable for a downstream delete that has no body.

For non-HTTP code that just needs the success value, use `if (result.TryGetValue(out var value))`. It returns `false` for either error case and for `default(Result<T>)`. The default result is uninitialized, not an HTTP failure: executing it as `IResult` or mapping it with the helpers above (with valid arguments) throws `InvalidOperationException`.

## HttpClient: complete relay example

This minimal API calls a trusted profiles service. Replace `https://profiles.example.com/` with your downstream service's base URL. The named client uses HTTPS and disables automatic redirects so another destination cannot inherit the forwarding policy. This specific operation opts into validation relay because it shares the public request fields and validation contract. It also allows a trusted `400` to carry public Problem Details fields. Other downstream failures become a generic `502`.

```csharp
using System.Net;
using System.Net.Http.Json;
using BlockerSystems.Results;
using BlockerSystems.Results.Common;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddResults();
builder.Services.AddHttpClient("profiles", client =>
    client.BaseAddress = new Uri("https://profiles.example.com/"))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

var app = builder.Build();
app.UseResults();

app.MapPost("/profile", async Task<IResult> (Profile input, IHttpClientFactory clients, CancellationToken ct) =>
{
    using var client = clients.CreateClient("profiles");
    using var request = new HttpRequestMessage(HttpMethod.Post, "profiles/me") { Content = JsonContent.Create(input) };
    request.Headers.Accept.ParseAdd("application/json");
    request.Headers.Accept.ParseAdd("application/problem+json");

    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    var result = await response.ToResultAsync<Profile>(ct);

    return result switch
    {
        Profile profile => TypedResults.Ok(profile),
        UpstreamProblem problem when problem.TryGetValidationProblem(out var validation) => validation,
        UpstreamProblem problem => problem.ToProblemResult(forwardClientErrors:
            problem.StatusCode == HttpStatusCode.BadRequest),
        ProblemError error => error
    };
});

app.Run();

public sealed record Profile(string Name);
```

`ResponseHeadersRead` lets the converter read the body without `HttpClient` buffering it first. Don't call `EnsureSuccessStatusCode()` before conversion: the converter needs the unsuccessful response to read its body. Dispose the original response after conversion. The parsed value or problem remains usable after disposal.

### Status-only success, including 204

Use the non-generic overload for `HEAD`, `204 No Content`, or when the success body is intentionally ignored. It returns `Result<HttpStatusCode>`. The converter skips the success body and still tries to read Problem Details on failure.

```csharp
using BlockerSystems.Results;
using System.Net;

static async Task<Result<HttpStatusCode>> DeleteProfileAsync(HttpClient client, CancellationToken ct)
{
    using var request = new HttpRequestMessage(HttpMethod.Delete, "profiles/me");
    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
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

`UpstreamProblem.StatusCode` comes from the HTTP response, not a `status` value claimed in the body. `ProblemDetails` is optional and unsanitized. The converter attempts to parse UTF-8 `application/problem+json`, or UTF-8 `application/json` with recognizable problem fields, up to 64 KiB (65,536 bytes). Missing, unreadable, malformed, oversized, or unsupported bodies leave `ProblemDetails` null without losing the HTTP status. `CorrelationId` comes from the immediate upstream response header, or the `correlationId` string in the parsed problem body if the header is unavailable.

A known `Content-Length` above 64 KiB skips the read; otherwise the converter bounds its own error-body buffering and checks the size before parsing. This is not a cap on the HTTP transfer, content the client already buffered, or success bodies. Use `ResponseHeadersRead` as shown above to avoid `HttpClient` buffering the entire body first; Flurl requests also accept a `completionOption` argument.

`ToProblemResult()` returns an ASP.NET Core `IResult` that writes through the same Problem Details service as local errors. If the service is registered but no writer can satisfy the request's `Accept` header, the mapped status is preserved without a Problem Details body. If the service is not registered, ASP.NET Core's built-in problem result writes the mapped response without the library's diagnostic fields. The mapping policy is:

| Downstream response | Mapping |
| --- | --- |
| Any failure, with default `forwardClientErrors: false` | Generic `502`; no upstream problem details or ID exposed |
| Trusted `4xx` other than `422`, with `forwardClientErrors: true` | Original HTTP status and available public `type`, `title`, and `detail`; never `errors` |
| `422`, `5xx`, or any other non-`4xx`, even with forwarding enabled | Generic `502`; no upstream problem details exposed |

Opt in only for trusted operations and statuses that are part of your public API contract. The regular relay does not forward arbitrary extensions, upstream `instance` or trace IDs, headers such as `WWW-Authenticate` or `Retry-After`, or the raw body. Its optional `upstreamCorrelationId` is separate from the current API's diagnostic fields. Do not expose unsanitized `UpstreamProblem.ProblemDetails` directly.

### Relay validation between trusted APIs

Call `TryGetValidationProblem(out var validation)` **only where your app trusts the specific downstream operation** and knows the issues apply to its caller's request. The helper checks for HTTP `422`, `ValidationProblem.TypeUri`, and a valid nonempty array of our issues. It constructs a new `ValidationProblem` from the standard issue fields rather than copying the downstream JSON. The calling API generates its own `instance` and diagnostics. Matching JSON is not proof of trust: each service independently decides which named client and operation may relay validation; never make that decision from a request flag or from values in the downstream response.

Every hop can opt in when the public issue text and JSON pointers still apply. If a trusted service uses a different error format or request schema, map the relevant public issues and pointers explicitly. If there is no trusted mapping, return the original result or call `ToProblemResult()` for a regular `502` without `errors`.

## Cancellation, timeouts, and network failures

Cancellation tokens are optional; omit the token or pass `CancellationToken.None` when you don't have one. Passing a request token lets the HTTP call and subsequent body read observe cancellation; pass it to **both** operations. `CancellationToken` is a value type, so these overloads do not take `null`.

With `ResponseHeadersRead`, `HttpClient.Timeout` only covers the send through receipt of the headers. For a deadline that includes the body read, create a linked token source with `CancellationTokenSource.CreateLinkedTokenSource(ct)`, call `CancelAfter` on it, and pass its token to both `SendAsync` and the converter. Dispose the token source after both operations.

The converter handles **HTTP responses**, not failed sends. DNS failures, connection errors, and timeouts may occur before a response exists. `HttpClient` can throw from `SendAsync()` before `ToResultAsync()` is called; a Flurl exception without a failed response is rethrown. Handle transport failures separately if you want to return a specific status, such as `504` for a downstream timeout. Don't classify a caller-aborted request as an upstream failure.
