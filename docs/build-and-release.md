# Build and release

## Build and test from source

Use the stable .NET 11 SDK selected by `global.json`. It selects Microsoft.Testing.Platform; the tests use xUnit, Fluent Assertions pinned to `7.2.2`, seeded Bogus test data, and NSubstitute test doubles. Integration tests run against in-process ASP.NET Core hosts. Test-only dependencies are not included in the package.

```bash
dotnet build BlockerSystems.Results.slnx --configuration Release
dotnet test --solution BlockerSystems.Results.slnx --configuration Release
```

This repository uses Git SHA-256 object IDs. Use a Git version that supports SHA-256 repositories. Normal cloning uses the remote's format. If creating an empty repository manually, use `git init --object-format=sha256`. The release workflow sets `GIT_DEFAULT_HASH=sha256` for checkout initialization.

## Install from a local package

From the repository root, pack a test version. Choose a version that won't conflict with a published version in your package cache:

```bash
packages="$PWD/artifacts/local-packages"
dotnet pack src/BlockerSystems.Results/BlockerSystems.Results.csproj \
  --configuration Release --output "$packages" -p:Version=0.1.0-local.1
```

For a new sample app, run the following in the same shell so `$packages` still points to the output directory. For an existing .NET 11 app, skip project creation and run the package and restore commands from that project's directory instead.

```bash
sample="$(mktemp -d)"
dotnet new web --framework net11.0 --output "$sample" --no-restore
cd "$sample"
dotnet package add BlockerSystems.Results --version 0.1.0-local.1 --no-restore
dotnet restore --source "$packages" --source https://api.nuget.org/v3/index.json
```

NuGet.org is included as a restore source so the sample can resolve the Flurl dependency. After restoring, use the [quick start](../README.md#quick-start) for `Program.cs` and run `dotnet run --no-restore`.

## Publish to NuGet.org

The [publish workflow](../.github/workflows/publish-nuget.yml) runs on pushes of `v*` tags, not ordinary branch pushes. It validates the version and checks that the tagged commit is in the history of the default branch. It installs the SDK, runs both test projects, packs the library, and publishes to NuGet.org with Trusted Publishing. The `.csproj` does not pin a release version; the workflow strips the leading `v` from the tag and passes the version to build and pack.

One-time setup:

1. In `blocker-systems/results`, create a GitHub environment named `nuget`. Set its `NUGET_USER` Actions variable to the NuGet.org profile username, not the email address.
2. In NuGet.org, configure a [Trusted Publishing policy](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) for repository `blocker-systems/results`, workflow `publish-nuget.yml`, and environment `nuget`. Use the `BlockerSystems.Results` package scope if available. No long-lived API key is required.
3. Restrict creation and updates of `v*` tags to release maintainers in the repository's ruleset.

For a release, use a new stable or prerelease tag such as `v0.1.0` or `v0.1.0-alpha.2`. Check the publish workflow after the tag reaches GitHub. A successful push step can precede the package appearing in NuGet search. Do not reuse a version or republish under the same tag: NuGet.org does not overwrite existing package versions.
