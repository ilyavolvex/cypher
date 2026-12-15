#!/usr/bin/env bash
# The Mac-side gate for the Windows build: every test in the solution, then both publishes,
# then checks on the published files themselves (not on what the project files promise):
#   - Cypher.exe exists and is a GUI PE for the right CPU (x86-64 or Aarch64), per `file`
#   - its embedded manifest (read out of the exe) declares PerMonitorV2 and asInvoker
#   - the folder passes scripts/verify_artifact.py --app-dir: allow-listed files only, every DLL
#     native for the same CPU (managed code must be inside the single-file exe), version
#     resource, sounds, word lists, notices, no home folder path inside any file
# Idempotent; exits non-zero on the first failure.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
export PATH="$HOME/.dotnet:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1

fail() { echo "FAIL: $*" >&2; exit 1; }

echo "== tests"
dotnet test "$ROOT/Cypher.sln" --nologo -v quiet

# A fresh folder of this run's own, removed when it ends. Never the repository's publish/ folder,
# which holds stale output from before the assets were added.
pub="$(mktemp -d "${TMPDIR:-/tmp}/cypher-check.XXXXXX")"
trap 'rm -rf "$pub"' EXIT
"$ROOT/scripts/publish.sh" "$pub"

version="$(dotnet msbuild "$ROOT/src/Cypher.Win/Cypher.Win.csproj" -getProperty:Version)"

for rid in win-x64 win-arm64; do
  out="$pub/$rid"
  case "$rid" in
    win-x64) arch="x86-64" ;;
    win-arm64) arch="Aarch64" ;;
  esac
  echo "== check $rid"

  exe="$out/Cypher.exe"
  [[ -f "$exe" ]] || fail "$exe missing"
  kind="$(file -b "$exe")"
  [[ "$kind" == "PE32+ executable (GUI) $arch, for MS Windows"* ]] || fail "Cypher.exe is '$kind', expected a GUI $arch PE"
  echo "Cypher.exe: $kind ($(du -h "$exe" | cut -f1))"

  # Single-file: the app's own managed assembly must not sit beside the exe.
  [[ ! -e "$out/Cypher.dll" ]] || fail "Cypher.dll beside the exe: single-file publish did not happen"

  manifest="$(python3 "$ROOT/scripts/pe_manifest.py" "$exe")" || fail "no manifest resource in $exe"
  grep -q '<dpiAwareness[^>]*>PerMonitorV2' <<<"$manifest" || fail "manifest lacks PerMonitorV2"
  grep -q 'requestedExecutionLevel level="asInvoker"' <<<"$manifest" || fail "manifest lacks asInvoker"
  echo "manifest: PerMonitorV2 and asInvoker present"

  # What may be in the folder, DLL architecture and managed or native, versions, sounds, word
  # lists, notices and the home folder scan: the same rules the release artifacts are checked
  # against (scripts/verify_artifact.py), so the two never disagree.
  python3 -I "$ROOT/scripts/verify_artifact.py" --app-dir "$out" --arch "${rid#win-}" --version "$version" || fail "publish folder check failed"
done

echo "== all checks passed"
