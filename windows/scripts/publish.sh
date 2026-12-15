#!/usr/bin/env bash
# Publishes Cypher.Win self-contained for both Windows targets:
#   scripts/publish.sh <out folder>     writes <out folder>/win-x64/ and <out folder>/win-arm64/
#   scripts/publish.sh                  the same into a fresh temporary folder, printed at the end
# Managed code is one single-file Cypher.exe; native DLLs (WPF's own, ONNX Runtime and the Visual
# C++ runtime it needs) sit next to it instead of being unpacked to %TEMP% at start. The
# single-file and native settings live in src/Cypher.Win/Cypher.Win.csproj and
# Packaging/Packaging.targets, so a plain `dotnet publish -r <rid>` gives the same.
# Never writes into the repository's own publish/ folder (old, stale output) and never deletes
# anything: a <rid> folder that already exists stops the run, so no file from an earlier run can
# mix into a new one. Build intermediates go to <out folder>/artifacts.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
export PATH="$HOME/.dotnet:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1

if [[ $# -ge 1 ]]; then
  mkdir -p "$1"
  out_root="$(cd "$1" && pwd)"
else
  out_root="$(mktemp -d "${TMPDIR:-/tmp}/cypher-publish.XXXXXX")"
fi
[[ "$out_root" != "$ROOT/publish"* ]] || { echo "publish: $ROOT/publish is stale old output; give another folder" >&2; exit 1; }

for rid in win-x64 win-arm64; do
  [[ ! -e "$out_root/$rid" ]] || { echo "publish: $out_root/$rid already exists; give an empty folder" >&2; exit 1; }
done

for rid in win-x64 win-arm64; do
  echo "== publish $rid"
  dotnet publish "$ROOT/src/Cypher.Win/Cypher.Win.csproj" \
    -c Release -r "$rid" --artifacts-path "$out_root/artifacts" -o "$out_root/$rid" --nologo -v quiet
done
echo "$out_root"
