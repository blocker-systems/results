# BlockerSystems.Results

An ASP.NET Core library for consistent Problem Details responses and for carrying errors across API calls. It targets **.NET 11** and works with both `HttpClient` and Flurl. It does not use FluentResults.

- **Incoming requests:** Write [RFC 9457 Problem Details](https://www.rfc-editor.org/rfc/rfc9457) for local failures, including automatic binding errors and otherwise empty framework errors. Application validation uses the same fields plus a typed `errors` array at `422`.
- **Outgoing requests:** Return a `Result<T>` for a bare success payload or a generic `502`. An app can explicitly relay checked validation issues from a trusted downstream operation that shares the same contract; raw downstream `errors` are never forwarded.

## Installation

The latest published prerelease is [`0.1.0-alpha.4`](https://www.nuget.org/packages/BlockerSystems.Results/0.1.0-alpha.4). To use it in a .NET 11 ASP.NET Core project:

```bash
dotnet package add BlockerSystems.Results --version 0.1.0-alpha.4
```

See the [alpha.4 usage guide](https://github.com/blocker-systems/results/blob/v0.1.0-alpha.4/docs/usage.md) for that version. The quick start below uses **unreleased changes** in this checkout, not the published package.

## Quick start

From a checkout of this source, follow [Install from a local package](https://github.com/blocker-systems/results/blob/master/docs/build-and-release.md#install-from-a-local-package) to create and restore a .NET 11 sample with the local build. Then replace the sample's `Program.cs` with:

```csharp
using BlockerSystems.Results;
using BlockerSystems.Results.Common;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddResults();

var app = builder.Build();
app.UseResults();

app.MapPost("/greet", IResult (Greeting input) =>
{
    if (string.IsNullOrWhiteSpace(input.Name))
    {
        return new ValidationProblem([
            new("required", "Name", "Supply a name.", pointer: "#/name")
        ]);
    }

    return TypedResults.Ok(new { message = $"Hello, {input.Name}!" });
});

app.Run();

public sealed record Greeting(string? Name);
```

Run `dotnet run --no-restore` from the sample directory and use the base URL printed by ASP.NET Core. For `POST /greet`, send `Content-Type: application/json` and `Accept: application/json, application/problem+json`. The body `{"name":"Ada"}` returns `200` with the bare greeting object; `{"name":""}` returns `422` with an `errors` array containing an issue at `#/name`. Both responses include `X-Correlation-Id`. See [complete problem responses](https://github.com/blocker-systems/results/blob/master/docs/usage.md#response-contract).

## Migrating from alpha.4

- Local `422` responses now use an ordered `errors` array, not an object keyed by field. Pass a nonempty sequence of `ProblemErrorDetail` to `ValidationProblemException` or `ValidationProblem`. Construct each issue with `code`, `title`, and `detail` rather than an object initializer; use the optional `pointer` (for example `#/name`) to identify a location in the JSON body.
- `ProblemException` no longer exposes its message as `detail`. Return `BadRequestError(detail: ...)` for an intentional public explanation, or pass `detail:` to either validation constructor for an overall validation explanation.
- The default `instance` is an opaque `urn:uuid:…`, not the request method and path. Treat it as an identifier rather than parsing a URL from it.
- `AddResults()` no longer imposes string enums, ignored reference cycles, a depth of 1000, or W3C activity IDs on the host. Configure those policies explicitly if your app relied on them.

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
