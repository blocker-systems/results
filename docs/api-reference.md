# API reference

Unless otherwise noted, these types and extension methods are in `BlockerSystems.Results`. Start with [ASP.NET Core setup](usage.md) or [Outbound HTTP and Flurl](http-clients.md) for runnable examples.

## Registration and server errors

| API | Purpose |
| --- | --- |
| `services.AddResults()` | Registers Problem Details customization, the exception handler, and HTTP JSON options. Call it before building the app. |
| `app.UseBlockerSystemsResults()` | Installs correlation ID and exception middleware. Call it before endpoints execute. |
| `ProblemException(string error, string message)` | In `BlockerSystems.Results.Exceptions`. Maps to HTTP `400`; `message` is the public `detail`. `Error` is available to app code, not serialized. |
| `ValidationProblemException(Dictionary<string, IEnumerable<ProblemErrorDetail>> errors)` | In `BlockerSystems.Results.Exceptions`. Maps to HTTP `422`; `Errors` is serialized under the `errors` extension, grouped by field name. |
| `ProblemErrorDetail(string code, string title, string detail)` | In `BlockerSystems.Results.Common`. A field error with public `Code`, `Title`, and `Detail` properties. The parameterless constructor also supports object initializers. |

`ProblemExceptionHandler` (in `BlockerSystems.Results.Handlers`) implements ASP.NET Core's `IExceptionHandler`. It leaves unknown exceptions for the framework or another registered handler. `CorrelationIdMiddleware` (currently in `BlockerSystems.Middle.Middleware`) sets the request's correlation ID and writes the response header. Normally use the registration methods rather than constructing these types yourself.

## Result conversion

| Receiver | Method | Returns |
| --- | --- | --- |
| `HttpResponseMessage` | `ToResultAsync<T>(CancellationToken cancellationToken = default, JsonSerializerOptions? jsonOptions = null)` | `Task<Result<T>>`: success JSON value or an upstream HTTP failure |
| `HttpResponseMessage` | `ToResultAsync(CancellationToken cancellationToken = default)` | `Task<Result<HttpStatusCode>>`: success status or an upstream HTTP failure |
| `IFlurlResponse` | `ToResultAsync<T>(CancellationToken cancellationToken = default, JsonSerializerOptions? jsonOptions = null)` | Same JSON conversion as `HttpResponseMessage` |
| `IFlurlResponse` | `ToResultAsync(CancellationToken cancellationToken = default)` | Same status-only conversion as `HttpResponseMessage` |
| `FlurlHttpException` | `ToResultAsync<T>(CancellationToken cancellationToken = default)` | `Task<Result<T>>` containing the attached HTTP failure; rethrows the original if there is no failed response |
| `FlurlHttpException` | `ToResultAsync(CancellationToken cancellationToken = default)` | Same exception conversion without requiring a success payload type |
| `HttpResponseMessage` | `ReadUpstreamProblemAsync(CancellationToken cancellationToken = default)` | `Task<UpstreamProblem?>`; returns `null` on success and does not read its body |

The caller owns `HttpResponseMessage` and `IFlurlResponse` inputs. The exception overloads own and dispose the attached failed response they convert. All cancellation tokens are optional. Generic `ToResultAsync<T>()` expects a success JSON payload; use the status-only overload for operations such as `204 No Content`.

## Result and upstream problem types

- **`Result<T>`** is a C# union of `T` and `UpstreamProblem`, with implicit conversions from both cases. It implements `IResult`: return it directly from a controller or endpoint for a JSON `200` on success or a generic Problem Details `502` on failure. Switch on the cases when you need a custom HTTP status or explicit trusted-error forwarding.
- **`UpstreamProblem.StatusCode`** is the status on the actual upstream response.
- **`UpstreamProblem.ProblemDetails`** is the parsed document when available. It is optional and unsanitized.
- **`UpstreamProblem.CorrelationId`** is the immediate upstream correlation ID when available. An already-relayed document may separately contain the original `upstreamCorrelationId`.
- **`UpstreamProblem.ToProblemResult(bool forwardClientErrors = false)`** creates a `ProblemHttpResult` for your API. The default is a generic `502`. Enable forwarding only for trusted `4xx` responses. It does not read or dispose an HTTP response; it maps the already-read data.
