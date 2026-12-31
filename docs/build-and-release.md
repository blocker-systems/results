# Build and release

## Build and test from source

Use the stable .NET 11 SDK selected by `global.json`. It selects Microsoft.Testing.Platform; the tests use xUnit, Fluent Assertions pinned to `7.2.2`, seeded Bogus test data, and NSubstitute test doubles. Integration tests run against in-process ASP.NET Core hosts. Test-only dependencies are not included in the package.

```bash
dotnet build BlockerSystems.Results.slnx --configuration Release
dotnet test --solution BlockerSystems.Results.slnx --configuration Release
```

The [CI workflow](../.github/workflows/ci.yml) runs on pull requests targeting `master` and pushes to `master`. It runs the Release tests, packs Results, and compiles the packaged README quick start against that `.nupkg`. CI does not publish packages or request a NuGet token.

This repository uses Git SHA-256 object IDs. Use a Git version that supports SHA-256 repositories. Normal cloning uses the remote's format. If creating an empty repository manually, use `git init --object-format=sha256`. The release workflow sets `GIT_DEFAULT_HASH=sha256` for checkout initialization.

## Install from a local package

To try the current checkout without publishing anything, run these commands from the repository root. A fresh local version avoids reusing a previous build from your NuGet cache.

```bash
packages="$PWD/artifacts/local-packages"
version="0.1.0-local.$(date +%s)"
dotnet pack src/BlockerSystems.Results/BlockerSystems.Results.csproj \
  --configuration Release --output "$packages" -p:Version="$version"
```

For a new sample app, continue in the same shell from the repository root. Create the sample outside the checkout so it does not inherit the repository's NuGet source mapping or central package versions.

```bash
sample="$(mktemp -d)"
cp global.json "$sample/"
cd "$sample"
dotnet new web --framework net11.0 --name ResultsSample --output . --no-restore
dotnet package add BlockerSystems.Results --version "$version" --no-restore
dotnet restore --source "$packages" --source https://api.nuget.org/v3/index.json
```

NuGet.org is included as a restore source so the sample can resolve the Flurl dependency. After restoring, use the [quick start](../README.md#quick-start) for `Program.cs` and run `dotnet run --no-restore` from the sample directory. For an existing app, add `$packages` to its NuGet sources, map `BlockerSystems.Results` to that source if the app uses package source mapping, and reference `$version`.

For the same compile-only check CI runs, execute this from the repository root after packing:

```bash
bash .github/smoke-package.sh "$packages/BlockerSystems.Results.$version.nupkg"
```

## Publish to NuGet.org

The [publish workflow](../.github/workflows/publish-nuget.yml) runs on pushes of `v*` tags, not ordinary branch pushes. It runs two jobs:

- **Build** validates the tag and checks that the tagged commit is in the default branch's history. It uses the SDK selected by `global.json`, runs the Release tests, and strips `v` from the tag to set the package version. It compiles the packaged README quick start against that exact `.nupkg`, then uploads only `BlockerSystems.Results.<version>.nupkg` as the `results-nupkg` artifact. A missing package or failed smoke check fails Build. Build has read-only repository access and no NuGet publishing credentials.
- **Publish** runs only after Build succeeds. It downloads `results-nupkg` from the same run, checks for the expected filename, and pushes that exact package without checking out source or rebuilding. Only Publish uses the `nuget` environment and can request the OIDC token for NuGet Trusted Publishing.

One-time setup:

1. In `blocker-systems/results`, create a GitHub environment named `nuget`. Set its `NUGET_USER` Actions variable to the NuGet.org profile username, not the email address.
2. In NuGet.org, configure a [Trusted Publishing policy](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) for repository `blocker-systems/results`, workflow `publish-nuget.yml`, and environment `nuget`. Use the `BlockerSystems.Results` package scope if available. No long-lived API key is required.
3. Restrict creation and updates of `v*` tags to release maintainers in the repository's ruleset.

For a release, push a new stable or prerelease tag. Wait for the current release run to finish before pushing another release tag; the workflow serializes publishing runs. In GitHub Actions, verify that Build uploaded `results-nupkg` with the expected version, then that Publish passed any `nuget` environment protections, signed in through Trusted Publishing, and pushed the downloaded package. A successful push can precede the package appearing in NuGet search. Do not reuse a published version: NuGet.org does not overwrite existing packages.
