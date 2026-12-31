# ASP.NET Core setup and Problem Details

This guide covers **incoming requests** to your API. For errors from APIs that your service calls, see [Outbound HTTP and Flurl](http-clients.md).

## Register and install the middleware

In a .NET 11 ASP.NET Core app, add `using BlockerSystems.Results;`, then:

1. Call `builder.Services.AddResults()` before `builder.Build()`.
2. Call `app.UseResults()` before endpoints execute. Keep it early enough to wrap the middleware and handlers whose exceptions it should handle.
3. Map minimal API endpoints or controllers normally. You don't need a `Result<T>` in order to use the middleware.

See the [README quick start](../README.md#quick-start) for a complete minimal API. For controllers, the app setup is:

```csharp
using BlockerSystems.Results;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddResults();

var app = builder.Build();
app.UseResults();
app.MapControllers();
app.Run();
```

Call `UseResults()` once, before authentication, authorization, and endpoint execution. It installs correlation ID middleware, exception handling, and ASP.NET Core status-code pages for otherwise empty errors. You normally don't need another `UseExceptionHandler()` for the same part of the pipeline. If the app configures other exception handlers or uses the developer exception page, middleware ordering and the environment determine which response is written. Don't enable the developer exception page in production.

### Problem Details and host configuration

`AddResults()` registers ASP.NET Core Problem Details and an `IExceptionHandler`. It routes the default framework error responses through a shared writer policy so minimal APIs and MVC negotiate the same way. The host's `CustomizeProblemDetails` callback runs first, then the library adds request diagnostics and supplies an `instance` if the host did not set one. Host-supplied error factories, services, or writers can still choose their own behavior.

`AddResults()` does not change the app's HTTP or MVC JSON options or its activity ID format. Configure serializer settings such as enum conversion, reference handling, and depth in the host if your app needs them.

## Return the right kind of error

| Situation | What to do | Default behavior |
| --- | --- | --- |
| A request cannot be accepted | Return `new BadRequestError()` or throw `ProblemException` | `400`; exception messages stay on the server |
| A local resource is missing or a request conflicts with current state | Return `new NotFoundError()` or `new ConflictError()` | `404` or `409` with framework-supplied type and title |
| Well-formed input fails application validation | Return `new ValidationProblem(errors)` or throw `new ValidationProblemException(errors)` | `422`, with an `errors` array |
| A different outcome is part of the endpoint contract | Return a typed ASP.NET Core HTTP result or a controller action result | The status you choose, such as `404` or `409` |
| An unexpected exception escapes the endpoint | Let the framework handle it | With the standard production setup, a generic `500`; no exception message or stack trace in the response |

`ProblemException.Error` and `ProblemException.Message` remain available **in process**. Neither is sent to the caller. Malformed JSON and binding failures in minimal APIs and `[ApiController]` actions return regular `400` Problem Details without `errors`. Empty errors such as a missing route or an authentication challenge receive regular Problem Details with their original status and headers. The middleware does not replace bodies written explicitly by your app or another component; return the library's error results if you want those endpoints to use this contract.

## Return a local error object

Import `BlockerSystems.Results.Errors` to return `BadRequestError`, `UnauthorizedError`, `ForbiddenError`, `NotFoundError`, `ConflictError`, or `InternalServerError`. Use `CustomError(statusCode, detail: ..., title: ..., type: ...)` for another `4xx` or `5xx` status or to deliberately override the public title or type. For `422`, use `ValidationProblem` with at least one issue. Omitted values use ASP.NET Core's defaults; for a status with no framework type, the default is `about:blank`. Only give these objects public, safe text. They don't accept exceptions or arbitrary metadata, and regular errors have no `errors` array. A `401` result supplies a problem body, not an authentication challenge.

An endpoint can return the error object as `IResult`, or a service can return it implicitly as the local `ProblemError` case of `Result<T>`:

```csharp
using BlockerSystems.Results;
using BlockerSystems.Results.Errors;
using Microsoft.AspNetCore.Http;

static Result<Sponsor> FindSponsor(Sponsor? sponsor)
{
    if (sponsor is null)
        return new NotFoundError();

    return sponsor;
}

static IResult GetSponsor(Sponsor? sponsor) => FindSponsor(sponsor);

public sealed record Sponsor(string Name);
```

## Supply validation issues

Use a `ProblemErrorDetail` for each issue. `code` is a stable, application-defined identifier that clients can branch on. `title` is the human-readable field label (or an issue label for a request-wide error). `detail` is a public, actionable explanation of the issue. Repeat the same pointer for multiple issues at one location.

Supply `pointer` using the [RFC 6901 URI-fragment form](https://www.rfc-editor.org/rfc/rfc6901#section-6) and the **public JSON names**, not CLR property names. Array indexes are zero-based. Escape `~` as `~0` and `/` as `~1` within a member name; percent-encode characters not allowed in a URI fragment, for example a space as `%20`. Use `#` for the document root, or omit `pointer` when the issue has no particular location in the body. The library does not infer pointers or check them against the body.

This controller returns a validation problem explicitly. To throw instead, add `using BlockerSystems.Results.Exceptions;` and replace `return new ValidationProblem(errors);` with `throw new ValidationProblemException(errors);`. Both paths use the same formatter and accept an optional `detail:` for a safe explanation of the **overall** problem. A method returning `Result<T>` can also return a `ValidationProblem` through the `ProblemError` case.

```csharp
using BlockerSystems.Results;
using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("orders")]
public sealed class OrdersController : ControllerBase
{
    [HttpPost]
    public IResult Create(OrderInput input)
    {
        var errors = new List<ProblemErrorDetail>();
        for (var i = 0; i < input.Items.Count; i++)
        {
            if (input.Items[i].Quantity < 1)
                errors.Add(new("out_of_range", "Quantity", "Quantity must be at least 1.",
                    pointer: $"#/items/{i}/quantity"));
        }

        if (!input.Items.Any(item => item.Quantity > 0))
            errors.Add(new("empty_selection", "Order", "Select at least one item with a positive quantity."));

        if (errors.Count > 0)
            return new ValidationProblem(errors);

        return TypedResults.NoContent();
    }
}

public sealed record OrderInput(List<OrderItemInput> Items);
public sealed record OrderItemInput(int Quantity);
```

## Response contract

With ASP.NET Core's default writer, the library writes [RFC 9457 Problem Details](https://www.rfc-editor.org/rfc/rfc9457) as `application/problem+json` when the request accepts it. The body's `status` matches the HTTP status. Both regular and validation problems include these common members:

- `type` identifies the problem category. Regular problems default to the framework's status-based URIs. Validation problems use `ValidationProblem.TypeUri`, which identifies the issue-array contract below.
- `title` is a short summary of the category. An optional `detail` explains the specific problem when there is safe, useful information to add.
- `instance` identifies the specific occurrence. The library supplies an opaque `urn:uuid:…` when no instance is set; this is not the request URL and is not intended to be fetched. If your app constructs its own Problem Details, supply an occurrence URI reference to override that default.
- `requestId` is ASP.NET Core's request identifier. `traceId` is the request activity ID, falling back to `requestId` if there is no activity ID.
- `correlationId` matches the response's `X-Correlation-Id` header.

| Category | HTTP status | Type URI |
| --- | --- | --- |
| Rejected request (`ProblemException`) | `400` | `https://tools.ietf.org/html/rfc9110#section-15.5.1` |
| Application validation | `422` | `https://github.com/blocker-systems/results/blob/master/docs/usage.md#validation-problem` |
| Unexpected failure (default exception handler) | `500` | `https://tools.ietf.org/html/rfc9110#section-15.6.1` |
| Untrusted upstream failure | `502` | `https://tools.ietf.org/html/rfc9110#section-15.6.3` |

### Regular problem

For a `ProblemException`, the status is `400 Bad Request`. There is no `errors` member, and the response does not expose exception messages, stack traces, or private downstream details.

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Bad Request",
  "status": 400,
  "instance": "urn:uuid:d8fe4a5b-ac2b-4d73-9d2e-3a7d8b8b5b15",
  "requestId": "0HNABC12345:00000001",
  "traceId": "00-0123456789abcdef0123456789abcdef-0123456789abcdef-00",
  "correlationId": "demo-request-41"
}
```

### Validation problem

Send `POST /orders` with `Content-Type: application/json` and body `{"items":[{"quantity":0}]}` to the controller above. The status is `422`, the content type is `application/problem+json`, and the response header is `X-Correlation-Id: demo-request-42` if that ID was sent with the request. There is no top-level `detail` in this example because the issues already explain how to fix the request.

```json
{
  "type": "https://github.com/blocker-systems/results/blob/master/docs/usage.md#validation-problem",
  "title": "Unprocessable Entity",
  "status": 422,
  "instance": "urn:uuid:40f7259d-2f7e-4818-a68c-d4aa673a260a",
  "requestId": "0HNABC12345:00000002",
  "traceId": "00-abcdef0123456789abcdef0123456789-abcdef0123456789-00",
  "correlationId": "demo-request-42",
  "errors": [
    {
      "pointer": "#/items/0/quantity",
      "title": "Quantity",
      "code": "out_of_range",
      "detail": "Quantity must be at least 1."
    },
    {
      "title": "Order",
      "code": "empty_selection",
      "detail": "Select at least one item with a positive quantity."
    }
  ]
}
```

### Forwarding errors from another API

When the failure comes from an API you called rather than from a local exception, use [the outbound HTTP guide](http-clients.md). It covers `HttpClient`, direct Flurl response and exception overloads, and deciding which errors to expose to callers.

## Document responses in OpenAPI

Declare the outcomes the endpoint actually returns. Use ASP.NET Core's `Produces` for success, `ProducesProblem` for regular errors, and `ProducesValidationProblem` for the `422` issue-array contract:

```csharp
app.MapPost("/orders", CreateOrder)
    .Produces<Order>(StatusCodes.Status201Created)
    .ProducesProblem(StatusCodes.Status400BadRequest)
    .ProducesValidationProblem();
```

For an MVC action, use `[ProducesResponseType<ValidationProblemResponse>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]` alongside its success and regular-error response attributes. This metadata describes responses; it does not change what the endpoint returns.

## Correlation IDs

- A nonblank incoming `X-Correlation-Id` is used as the current request's ID. Otherwise the middleware generates a GUID.
- The ID is returned in the `X-Correlation-Id` response header on both successful and failed requests. When Problem Details is written, the body contains the same string in `correlationId`.
- The middleware does not add headers to outgoing HTTP calls. If you want a downstream service to receive the same ID, propagate it explicitly. If a relayed problem includes `upstreamCorrelationId`, it identifies the upstream error separately from the current request.
- Correlation IDs are for diagnostics, not proof of identity. Do not use a client-supplied ID for authorization or as a trusted log value without your application's normal controls.

### Content negotiation and troubleshooting

- **Status is correct but the body is empty:** Send `Accept: application/problem+json`. If the registered Problem Details service cannot write the requested format, the status is preserved without a body. Known exceptions still count as handled, so a later exception handler does not replace that response.
- **An ordinary `404` has no JSON document:** Check that `UseResults()` runs before the component that sets the status and that `Accept` permits Problem Details. Status-code pages do not replace an explicitly written response.
- **No `X-Correlation-Id` response header:** Make sure `UseResults()` runs before the component generating the response. Registering `AddResults()` alone does not install the middleware.
- **`AddResults()` or `UseResults()` isn't found:** Add `using BlockerSystems.Results;` and check the installed package version. These examples use [the current checkout](build-and-release.md#install-from-a-local-package).
