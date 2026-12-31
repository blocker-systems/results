# BlockerSystems.Results

ASP.NET Core helpers for Problem Details responses, exception handling, and request correlation IDs. The library targets .NET 11 and has no NuGet package dependencies.

Created by Londre Blocker and released under the [MIT License](https://github.com/blocker-systems/results/blob/master/LICENSE).

## Installation

Once the alpha is published to NuGet.org, run this from your .NET 11 ASP.NET Core project directory:

```bash
dotnet package add BlockerSystems.Results --version 0.1.0-alpha.1
```

## Quick start

```csharp
using BlockerSystems.Results;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddBlockerSystemsResults();

var app = builder.Build();
app.UseBlockerSystemsResults();
app.MapGet("/status", () => TypedResults.Ok());
app.Run();
```

`ProblemException` maps to HTTP 400. `ValidationProblemException` maps to HTTP 422 with field errors in the Problem Details response. Unexpected exceptions fall through to ASP.NET Core's exception handling. The middleware passes through an incoming `X-Correlation-Id` or generates one. The same ID appears in the response header and in the `correlationId` field of a Problem Details response.

See the [usage guide](https://github.com/blocker-systems/results/blob/master/docs/usage.md) for examples of validation errors, content negotiation, and correlation IDs.

## Build, test, and pack

Use the .NET 11 SDK selected by `global.json`. Unit and integration tests run on .NET 11 with xUnit and Microsoft.Testing.Platform. Integration tests use an in-process ASP.NET Core test server.

```bash
dotnet test --solution BlockerSystems.Results.slnx --configuration Release
dotnet pack src/BlockerSystems.Results/BlockerSystems.Results.csproj --configuration Release
```

This repository uses Git SHA-256 object IDs. Use a Git version that supports SHA-256 repositories. A normal clone uses the remote's format; for an empty repository initialized manually, use `git init --object-format=sha256`. The release workflow sets `GIT_DEFAULT_HASH=sha256` for checkout initialization.

## Release to NuGet.org

The [publish workflow](https://github.com/blocker-systems/results/blob/master/.github/workflows/publish-nuget.yml) runs for `v`-prefixed tags such as `v0.1.0-alpha.1` or `v0.1.0`. It rejects tags with an invalid version or a commit outside the history of the repository's default branch. It tests and packs with the tag-derived version, then publishes using NuGet Trusted Publishing rather than a long-lived API key.

1. In the GitHub repository for Results, create an environment named `nuget` and add an Actions variable `NUGET_USER` containing your NuGet.org username.
2. On NuGet.org, configure a Trusted Publishing policy for that GitHub repository, `publish-nuget.yml`, and the `nuget` environment. Scope it to `BlockerSystems.Results` if package scopes are available.
3. Restrict creation and modification of `v*` tags to release maintainers. Confirm the Git remote points to the Results repository before pushing a release tag.

Push a new version tag for each release. NuGet.org does not overwrite existing package versions.
