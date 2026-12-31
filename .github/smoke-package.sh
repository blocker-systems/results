#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 1 || ! -f "$1" ]]; then
  echo 'Usage: smoke-package.sh <path-to-nupkg>' >&2
  exit 1
fi

scratch=$(mktemp -d)
trap 'rm -rf -- "$scratch"' EXIT
smoke_app="$scratch/app"
mkdir "$smoke_app" "$scratch/feed"
cp -- "$1" "$scratch/feed/"

# Isolate the feed and cache so only this artifact can supply Results.
cat > "$smoke_app/Smoke.csproj" <<'EOF'
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="BlockerSystems.Results" Version="*-*" />
  </ItemGroup>
</Project>
EOF
cat > "$smoke_app/NuGet.Config" <<'EOF'
<configuration>
  <packageSources>
    <clear />
    <add key="packed-artifact" value="../feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="packed-artifact">
      <package pattern="BlockerSystems.Results" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
EOF
python3 - "$1" > "$smoke_app/Program.cs" <<'PY'
import sys
from zipfile import ZipFile

with ZipFile(sys.argv[1]) as package:
    readme = package.read("README.md").decode("utf-8-sig").replace("\r\n", "\n")
_, heading, section = readme.partition("\n## Quick start\n")
_, opening, block = section.split("\n## ", 1)[0].partition("\n```csharp\n")
example, closing, _ = block.partition("\n```")
if not (heading and opening and closing and example.strip()):
    sys.exit("The packaged README must include a fenced C# example under Quick start.")
print(example)
PY
NUGET_PACKAGES="$scratch/packages" dotnet build "$smoke_app/Smoke.csproj" \
  --configuration Release -p:RestoreConfigFile="$smoke_app/NuGet.Config"
