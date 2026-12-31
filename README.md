# BlockerSystems.Results

An ASP.NET Core library for consistent Problem Details responses and for carrying errors across API calls. It targets **.NET 11** and works with both `HttpClient` and Flurl. It does not use FluentResults.

- **Incoming requests:** Map known exceptions to Problem Details and put the same correlation ID in the response header and error body.
- **Outgoing requests:** Convert a response to `Result<T>` and return it directly from an ASP.NET Core endpoint for `200` with the value or a generic `502`. Map the result explicitly when you need a different success status or want to relay trusted downstream errors.

## Installation

Install the published `0.1.0-alpha.2` from your .NET 11 ASP.NET Core project:

```bash
dotnet package add BlockerSystems.Results --version 0.1.0-alpha.2
```

These docs describe the **current source**. Returning `Result<T>` directly as an ASP.NET Core `IResult` is newer than `0.1.0-alpha.2`. To try that feature before the next release, follow [Install from a local package](https://github.com/blocker-systems/results/blob/master/docs/build-and-release.md#install-from-a-local-package). The `0.1.0-alpha.1` release uses `AddBlockerSystemsResults()` instead of `AddResults()` and does not have `Result<T>` or `ToResultAsync()`.

## Quick start

Replace `Program.cs` in a .NET 11 ASP.NET Core minimal API with:

```csharp
using BlockerSystems.Results;
using BlockerSystems.Results.Common;
using BlockerSystems.Results.Exceptions;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddResults();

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

Run `dotnet run` and use the base URL printed by ASP.NET Core. `/greet?name=Ada` returns `200`. `/greet` returns `422` with the field-level `errors.name` entry. Both responses have an `X-Correlation-Id` header. To see the Problem Details response, send `Accept: application/problem+json`.

## Documentation

| If you need to… | Read |
| --- | --- |
| Set up a minimal API or controllers, handle local exceptions, or understand the error JSON | [ASP.NET Core setup and Problem Details](https://github.com/blocker-systems/results/blob/master/docs/usage.md) |
| Use `Result<T>`, `HttpClient`, Flurl responses or exceptions, or relay errors across APIs | [Outbound HTTP and Flurl](https://github.com/blocker-systems/results/blob/master/docs/http-clients.md) |
| Look up an overload, its return type, or who disposes a response | [API reference](https://github.com/blocker-systems/results/blob/master/docs/api-reference.md) |
| Build, test, install a local package, or publish using a version tag | [Build and release](https://github.com/blocker-systems/results/blob/master/docs/build-and-release.md) |

## Build and test

From the repository root, using the SDK selected by `global.json`:

```bash
dotnet test --solution BlockerSystems.Results.slnx --configuration Release
```

The integration tests use in-process ASP.NET Core hosts. No database, Docker container, or external service is required.

## License

Created by Londre Blocker and released under the [MIT License](https://github.com/blocker-systems/results/blob/master/LICENSE).
