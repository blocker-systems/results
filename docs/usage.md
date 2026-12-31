# ASP.NET Core setup and Problem Details

This guide covers **incoming requests** to your API. For errors from APIs that your service calls, see [Outbound HTTP and Flurl](http-clients.md).

## Register and install the middleware

In a .NET 11 ASP.NET Core app, add `using BlockerSystems.Results;`, then:

1. Call `builder.Services.AddResults()` before `builder.Build()`.
2. Call `app.UseBlockerSystemsResults()` before endpoints execute. Keep it early enough to wrap the middleware and handlers whose exceptions it should handle.
3. Map minimal API endpoints or controllers normally. You don't need a `Result<T>` in order to use the middleware.

See the [README quick start](../README.md#quick-start) for a complete minimal API. For controllers, the app setup is:

```csharp
using BlockerSystems.Results;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddResults();

var app = builder.Build();
app.UseBlockerSystemsResults();
app.MapControllers();
app.Run();
```

Use `UseBlockerSystemsResults()` once. It registers correlation ID middleware followed by ASP.NET Core exception handling. You normally don't need another `UseExceptionHandler()` for the same part of the pipeline. If the app configures other exception handlers or uses the developer exception page, middleware ordering and the environment determine which response is written. Don't enable the developer exception page in production.

### Configuration side effects

`AddResults()` registers an ASP.NET Core `IExceptionHandler` and configures `AddProblemDetails()`. It also sets `Activity.DefaultIdFormat` to W3C and configures ASP.NET Core's **HTTP JSON** options: string enum conversion, ignored reference cycles, and a maximum depth of 1000. These settings apply to HTTP JSON serialization in the host, not just the custom exception handler. MVC controller JSON formatter options are separate. If your app already configures those services, review the combined configuration rather than assuming the defaults are unchanged.

## Return the right kind of error

| Situation | What to do | Default behavior |
| --- | --- | --- |
| A request cannot be accepted | Throw `ProblemException` | `400`, with the public message as `detail` |
| One or more fields failed validation | Throw `ValidationProblemException` | `422`, with entries grouped by field under `errors` |
| A different outcome is part of the endpoint contract | Return a typed ASP.NET Core HTTP result or a controller action result | The status you choose, such as `404` or `409` |
| An unexpected exception escapes the endpoint | Let the framework handle it | With the standard production setup, a generic `500`; no exception message or stack trace in the response |

`ProblemException.Error` retains the code supplied to the constructor **in process**. It is not emitted as a JSON field. `ProblemException.Message` is exposed to the caller; do not put secrets, internal exception messages, or diagnostics in it.

The following controller works with the controller setup above. It illustrates both exception types and an ordinary `404`:

```csharp
using BlockerSystems.Results.Common;
using BlockerSystems.Results.Exceptions;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("profiles")]
public sealed class ProfilesController : ControllerBase
{
    [HttpGet("{id:int}")]
    public IActionResult Get(int id)
    {
        if (id <= 0)
            throw new ProblemException("invalid_id", "The profile ID must be positive.");

        return NotFound();
    }

    [HttpPost]
    public IActionResult Create(ProfileInput input)
    {
        var errors = new Dictionary<string, IEnumerable<ProblemErrorDetail>>();
        if (string.IsNullOrWhiteSpace(input.Name))
            errors["name"] = [new("required", "Name", "Supply a name.")];
        if (string.IsNullOrWhiteSpace(input.Email))
            errors["email"] = [new("required", "Email", "Supply an email address.")];

        if (errors.Count > 0)
            throw new ValidationProblemException(errors);

        return NoContent();
    }
}

public sealed record ProfileInput(string? Name, string? Email);
```

Each field can hold more than one `ProblemErrorDetail`. `code` is an application-defined identifier, `title` is a short label, and `detail` is the client-facing explanation. These extensions are for local exception handling; they do not change MVC model binding or automatically turn ordinary empty `404` responses into Problem Details.

## Read the HTTP response

Example request to the README's minimal API using the URL it printed:

```bash
curl -i -H 'Accept: application/problem+json' \
  -H 'X-Correlation-Id: demo-request-42' \
  http://localhost:5000/greet
```

The HTTP status is `422`, the content type is `application/problem+json`, and the response header is `X-Correlation-Id: demo-request-42`. The key fields in the body look like this (ASP.NET Core can add standard fields such as `type` and `title`):

```json
{
  "status": 422,
  "detail": "Validation Errors",
  "instance": "GET /greet",
  "correlationId": "demo-request-42",
  "errors": {
    "name": [
      { "code": "required", "title": "Name", "detail": "Supply a name." }
    ]
  }
}
```

`instance` is set from the current method and request path, without the query string. The library also adds `requestId` from ASP.NET Core and uses the request activity for `traceId` when available. Treat Problem Details as JSON data, not as an ordered list of fields.

### Forwarding errors from another API

When the failure comes from an API you called rather than from a local exception, use [the outbound HTTP guide](http-clients.md). It covers `HttpClient`, direct Flurl response and exception overloads, and deciding which errors to expose to callers.

## Correlation IDs

- A nonblank incoming `X-Correlation-Id` is used as the current request's ID. Otherwise the middleware generates a GUID.
- The ID is returned in the `X-Correlation-Id` response header on both successful and failed requests. When Problem Details is written, the body contains the same string in `correlationId`.
- The middleware does not add headers to outgoing HTTP calls. If you want a downstream service to receive the same ID, propagate it explicitly. If a relayed problem includes `upstreamCorrelationId`, it identifies the upstream error separately from the current request.
- Correlation IDs are for diagnostics, not proof of identity. Do not use a client-supplied ID for authorization or as a trusted log value without your application's normal controls.

### Content negotiation and troubleshooting

- **Status is correct but the body is empty:** Send `Accept: application/problem+json`. When the client asks for an unsupported representation such as `text/html`, the status is preserved even if no Problem Details body is written.
- **An ordinary `404` has no JSON document:** The handler maps exceptions; it does not fill in every response that only sets a status. Return a Problem Details result explicitly or configure ASP.NET Core status-code pages according to your API contract.
- **No `X-Correlation-Id` response header:** Make sure `UseBlockerSystemsResults()` runs before the component generating the response. Registering `AddResults()` alone does not install the middleware.
- **`AddResults()` isn't found:** Add `using BlockerSystems.Results;` and check the installed version. The `0.1.0-alpha.1` release uses `AddBlockerSystemsResults()` instead.
