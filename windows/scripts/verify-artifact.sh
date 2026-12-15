#!/usr/bin/env bash
# Verifies one release artifact itself (never the build folder):
#   scripts/verify-artifact.sh dist/Cypher-1.0.0-windows-x64-Setup.exe
#   scripts/verify-artifact.sh dist/Cypher-1.0.0-windows-x64.zip
# The expected version is the one in src/Cypher.Win/Cypher.Win.csproj; the checks themselves are
# in scripts/verify_artifact.py. Exits non-zero on any failure.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

[[ $# -ge 1 ]] || { echo "usage: scripts/verify-artifact.sh <artifact> [--keep]" >&2; exit 2; }
artifact="$1"; shift

version="$(dotnet msbuild "$ROOT/src/Cypher.Win/Cypher.Win.csproj" -getProperty:Version)"
# -I: the checker does not import anything from the folder it runs in or from the environment.
exec python3 -I "$ROOT/scripts/verify_artifact.py" "$artifact" --version "$version" "$@"
