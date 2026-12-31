# API reference

Unless otherwise noted, these types and extension methods are in `BlockerSystems.Results`. Start with [ASP.NET Core setup](usage.md) or [Outbound HTTP and Flurl](http-clients.md) for runnable examples.

## Registration and server errors

| API | Purpose |
| --- | --- |
| `services.AddResults()` | Registers Problem Details services and the exception handler, and composes request diagnostics with the host's Problem Details customization. Does not change host HTTP JSON or activity ID policy. Call it before building the app. |
| `app.UseResults()` | Installs correlation IDs, exception handling, and Problem Details for otherwise empty errors. Call it before authentication, authorization, and endpoints. |
| `BadRequestError`, `UnauthorizedError`, `ForbiddenError`, `NotFoundError`, `ConflictError`, `InternalServerError` | In `BlockerSystems.Results.Errors`. Return these objects with an optional safe `detail`; ASP.NET Core supplies the status-specific title and type. |
| `CustomError(int statusCode, string? detail = null, string? title = null, string? type = null)` | In `BlockerSystems.Results.Errors`. A local `4xx` or `5xx` problem. Use `ValidationProblem` for `422`. Optional overrides are public; no raw extensions are accepted. |
| `ProblemException(string error, string message)` | In `BlockerSystems.Results.Exceptions`. Maps to a generic HTTP `400`. Neither `Error` nor the exception message is serialized. |
| `ValidationProblemException(IEnumerable<ProblemErrorDetail> errors, string? detail = null)` | In `BlockerSystems.Results.Exceptions`. Maps to HTTP `422` with `ValidationProblem.TypeUri`, an `errors` array, and optional safe overall `detail`. |
| `ValidationProblem(IEnumerable<ProblemErrorDetail> errors, string? detail = null)` | A `ProblemError` for returning the same local HTTP `422` instead of throwing. Return it directly as `IResult` or through the `ProblemError` case of `Result<T>`. |
| `ProblemErrorDetail(string code, string title, string detail, string? pointer = null)` | In `BlockerSystems.Results.Common`. A validation issue with a stable code, a human-readable label, an actionable message, and an optional caller-supplied RFC 6901 URI-fragment pointer. |
| `.ProducesValidationProblem()` | Declares the HTTP `422` Problem Details schema on a minimal API endpoint. MVC actions can declare `ValidationProblemResponse` using `[ProducesResponseType]`. Neither changes runtime responses. |

Both validation entry points require at least one issue and preserve issue order. See the [response contract](usage.md#response-contract) for the Problem Details type URIs and response examples.

`ProblemExceptionHandler` (in `BlockerSystems.Results.Handlers`) implements ASP.NET Core's `IExceptionHandler`. It leaves unknown exceptions for the framework or another registered handler. `CorrelationIdMiddleware` (currently in `BlockerSystems.Middle.Middleware`) sets the request's correlation ID and writes the response header. Normally use the registration methods rather than constructing these types yourself.

The former `ValidationProblemError` is now `ValidationProblem`; pass an array or list of `ProblemErrorDetail` rather than a field dictionary. For an unexpected exception, let the exception middleware write a safe `500`, or return `new InternalServerError()` after logging it; the former `ExceptionError` could expose stack traces and is not restored. Use `ToResultAsync()` for Flurl failures instead of `FlurlError`; the `UpstreamProblem` case keeps downstream details private by default.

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

The caller owns `HttpResponseMessage` and `IFlurlResponse` inputs. The exception overloads own and dispose the attached failed response they convert. All cancellation tokens are optional. Generic `ToResultAsync<T>()` expects a success JSON payload; use the status-only overload for operations such as `204 No Content`. Optional upstream Problem Details JSON must be UTF-8 and no more than 64 KiB; the [error-reading limit](http-clients.md#decide-which-upstream-error-details-to-relay) is not a limit on client buffering or success bodies.

## Result and upstream problem types

- **`Result<T>`** is a C# union of `T`, `UpstreamProblem`, and `ProblemError` (in `BlockerSystems.Results.Common`), with implicit conversions from each case. It implements `IResult`: direct return writes the bare value with `200`, a generic `502` for an upstream failure, or the chosen local status. Existing exhaustive switches must handle the `ProblemError` case, even when a particular converter produces only success or upstream failure.
- **`result.TryGetValue(out T value)`** is an extension in `BlockerSystems.Results` that returns `true` and the success value, or `false` and the default value for either error case or an uninitialized result. Use the boolean to distinguish a successful default value (such as `0`) from no value.
- **`Result<T>.ToCreatedResult(string location)`** or **`ToCreatedResult(Func<T, string> locationSelector)`** returns `201` with the bare success value and a `Location` header. Supply a nonblank string or a non-null selector; the selector runs only on success and must return a nonblank location.
- **`Result<T>.ToNoContentResult()`** returns `204` with no body on success. Both HTTP helpers leave local and upstream error handling unchanged.
- **`default(Result<T>)`** is uninitialized and is not a valid HTTP result. Executing it as `IResult`, or calling `ToCreatedResult` (with valid arguments) or `ToNoContentResult` on it, throws `InvalidOperationException`.
- **`UpstreamProblem.StatusCode`** is the status on the actual upstream response.
- **`UpstreamProblem.ProblemDetails`** is the parsed document when available. It is optional and unsanitized.
- **`UpstreamProblem.CorrelationId`** is the immediate upstream correlation ID when available. An already-relayed document may separately contain the original `upstreamCorrelationId`.
- **`UpstreamProblem.ToProblemResult(bool forwardClientErrors = false)`** returns an `IResult`. The default is a generic `502`. Opting in can relay approved public fields from a trusted `4xx` other than `422`; it never forwards `errors`.
- **`UpstreamProblem.TryGetValidationProblem(out ValidationProblem? validation)`** constructs a new validation result from an upstream HTTP `422` that matches `ValidationProblem.TypeUri` and contains a valid issue array. It does not verify trust or whether pointers refer to the caller's request. Call it only for a trusted operation where those issues apply. Neither mapper reads or disposes the original response.
