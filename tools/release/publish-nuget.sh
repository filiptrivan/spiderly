#!/usr/bin/env bash
# semantic-release's publish step for the five NuGet packages (release.config.mjs). It runs in
# tools/release after semantic-release made the tag `v<version>`, so MinVer reads that tag.
#
#   ./publish-nuget.sh <version>      NUGET_API_KEY from the NuGet/login step (Trusted Publishing)
set -euo pipefail

version="$1"
root="$(git rev-parse --show-toplevel)"
out="$PWD/nupkg"
packages=(Spiderly.Shared Spiderly.SourceGenerators Spiderly.Security Spiderly.Infrastructure Spiderly.CLI)

rm -rf "$out"
for package in "${packages[@]}"; do
  # Build, then pack: --no-build would drop the analyzer DLLs that Spiderly.SourceGenerators packs at build.
  dotnet build -c Release "$root/$package/$package.csproj"
  dotnet pack -c Release -o "$out" "$root/$package/$package.csproj"
  if [ ! -f "$out/$package.$version.nupkg" ]; then
    echo "::error::MinVer did not give $package the version $version: $(ls "$out")"
    exit 1
  fi
done

# --skip-duplicate: a run again after a red one pushes only the packages NuGet does not hold yet.
for package in "${packages[@]}"; do
  dotnet nuget push "$out/$package.$version.nupkg" \
    --api-key "$NUGET_API_KEY" \
    --source https://api.nuget.org/v3/index.json \
    --timeout 900 \
    --skip-duplicate
done
