# BlockerSystems.Results usage guide

Start with the [installation and registration example](../README.md#quick-start). Register `AddBlockerSystemsResults()` on the service collection and call `UseBlockerSystemsResults()` before mapping endpoints. The library handles HTTP responses; it does not require a result type or a discriminated union in application code.

## Client and validation errors

`ProblemException` produces HTTP `400 Bad Request`. Its message is sent as the Problem Details `detail`, so use a public-facing message. The `Error` code is available on the exception itself but is not included in the HTTP response.

`ValidationProblemException` produces HTTP `422 Unprocessable Entity`. Pass a dictionary keyed by field name, with one or more `ProblemErrorDetail` entries per field:

```csharp
using BlockerSystems.Results;
using BlockerSystems.Results.Common;
using BlockerSystems.Results.Exceptions;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddBlockerSystemsResults();

var app = builder.Build();
app.UseBlockerSystemsResults();
app.MapGet("/greet", (string? name) =>
{
    if (string.IsNullOrWhiteSpace(name))
    {
        throw new ValidationProblemException(new Dictionary<string, IEnumerable<ProblemErrorDetail>>
        {
            ["name"] = [new("required", "Name", "Supply a name.")]
        });
    }

    return TypedResults.Ok(new { message = $"Hello, {name}!" });
});
app.Run();
```

Calling `/greet` without a `name` returns `422` with a Problem Details `errors` extension of this shape:

```json
{
  "name": [
    { "code": "required", "title": "Name", "detail": "Supply a name." }
  ]
}
```

Use ASP.NET Core typed responses for other expected outcomes, such as `TypedResults.NotFound()`. Unexpected exceptions are left to ASP.NET Core's exception handling; with this middleware alone in production, they return a generic `500` without the exception message or stack trace in the response.

## Content negotiation

Clients that need the Problem Details document should send `Accept: application/problem+json`. If the client requests an unsupported representation such as `text/html`, the HTTP status is retained even when no Problem Details body can be written.

## Correlation IDs

Set `X-Correlation-Id` on a request if you already have an ID for it. Otherwise, the middleware generates one. It returns the ID in the `X-Correlation-Id` response header, including on successful responses. When the response has a Problem Details body, its `correlationId` extension contains the same string. Use the ID for diagnostics, not as proof of identity or authorization.
