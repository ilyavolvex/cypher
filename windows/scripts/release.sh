#!/usr/bin/env bash
# Cypher for Windows release, one command, on the Mac:
#
#   scripts/release.sh                 every test, then into dist/:
#                                        Cypher-<version>-windows-x64-Setup.exe   (the installer)
#                                        Cypher-<version>-windows-x64.zip         (portable)
#                                        a .sha256 next to each
#   scripts/release.sh --arm64         the same for win-arm64 as well. Off by default: the release
#                                      standard allows an arm64 download only once it was really
#                                      tested on an ARM machine.
#   scripts/release.sh --out <folder>  writes there instead of dist/ (pipeline proofs)
#   --no-tests                         skips the tests; only allowed together with --out, so a
#                                      real release in dist/ always runs every test
#   scripts/release.sh archive <version> [--out <folder>]
#                                      moves that version's files into <out>/archive/<version>/
#
# <version> is <Version> in src/Cypher.Win/Cypher.Win.csproj, the only place it is set.
# Never overwrites a release file and never deletes one: a version that exists stops the run
# before anything is built, and old releases only move, by the explicit archive command.
# Packages restore in locked mode (packages.lock.json), the SDK is pinned by global.json and the
# packer (vpk) by VPK_VERSION below, which must equal the Velopack package version. The speech
# model is never in an artifact; scripts/verify-artifact.sh checks each artifact at the end.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

# A prerelease on purpose: 1.3.39-g8d2844f is the first published Velopack with --noStub (PR #1062).
VPK_VERSION=1.3.39-g8d2844f
VPK="$ROOT/.tools/vpk-$VPK_VERSION/vpk"
CSPROJ="$ROOT/src/Cypher.Win/Cypher.Win.csproj"

fail() { echo "release: $*" >&2; exit 1; }

out="$ROOT/dist"
arches=(x64)
command=release
run_tests=1
archive_version=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --out) out="$(mkdir -p "$2" && cd "$2" && pwd)"; shift 2 ;;
    --arm64) arches=(x64 arm64); shift ;;
    --no-tests) run_tests=0; shift ;;
    archive) command=archive; archive_version="${2:-}"; [[ -n "$archive_version" ]] || fail "archive needs a version"; shift 2 ;;
    *) fail "unknown argument: $1 (see the top of scripts/release.sh)" ;;
  esac
done

if [[ "$command" == archive ]]; then
  shopt -s nullglob
  files=("$out"/Cypher-"$archive_version"-windows-*)
  shopt -u nullglob
  (( ${#files[@]} > 0 )) || fail "no files for version $archive_version in $out"
  dest="$out/archive/$archive_version"
  [[ ! -e "$dest" ]] || fail "$dest already exists; nothing moved"
  mkdir -p "$dest"
  # -n: never replace a file at the destination, even in a race.
  mv -n "${files[@]}" "$dest/"
  echo "Moved ${#files[@]} files to $dest"
  exit 0
fi

[[ $run_tests == 1 || "$out" != "$ROOT/dist" ]] || fail "--no-tests is only for proofs with --out; a release in dist/ runs every test"

version="$(dotnet msbuild "$CSPROJ" -getProperty:Version)"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || fail "csproj Version '$version' is not x.y.z"

# Every output name is checked before any work, as the Mac Makefile's dist target does.
outputs=()
for arch in "${arches[@]}"; do
  outputs+=("Cypher-$version-windows-$arch-Setup.exe" "Cypher-$version-windows-$arch.zip")
done
for f in "${outputs[@]}"; do
  [[ ! -e "$out/$f" && ! -e "$out/$f.sha256" ]] || fail "$out/$f already exists; raise <Version> in $CSPROJ for a new release (old files move with: scripts/release.sh archive $version)"
done

[[ -x "$VPK" ]] || dotnet tool install vpk --version "$VPK_VERSION" --tool-path "$ROOT/.tools/vpk-$VPK_VERSION"
"$VPK" --help | grep -qE "Velopack CLI $VPK_VERSION[ ,]" || fail "vpk in .tools is not version $VPK_VERSION"
grep -q "<PackageReference Include=\"Velopack\" Version=\"$VPK_VERSION\"" "$CSPROJ" || fail "Velopack package and vpk differ; set both to one version"

# A fresh staging folder per run, so nothing from an earlier build can end up in a release.
# It is this run's own scratch space and is removed when the run ends.
stage="$(mktemp -d "${TMPDIR:-/tmp}/cypher-release.XXXXXX")"
trap 'rm -rf "$stage"' EXIT

echo "== Cypher $version: notices"
python3 -I "$ROOT/scripts/make_notices.py" --check

# The publish (Packaging.targets) copies these in; fetched here first so a download or hash
# failure stops the run before any build, with its own message.
echo "== Visual C++ runtime (pinned in packaging/vcruntime.json)"
python3 -I "$ROOT/scripts/fetch_vcruntime.py"

echo "== restore (locked)"
dotnet restore "$ROOT/Cypher.sln" --locked-mode -v quiet

echo "== tests"
# Default output folders: the tests find the repository (models/, Cypher.sln) by walking up
# from their own bin folder.
if [[ $run_tests == 1 ]]; then
  dotnet test "$ROOT/Cypher.sln" --no-restore --nologo -v quiet
else
  echo "SKIPPED (--no-tests): this output is not a release"
fi

for arch in "${arches[@]}"; do
  rid="win-$arch"
  pub="$stage/publish-$rid"
  echo "== publish $rid"
  dotnet publish "$CSPROJ" -c Release -r "$rid" -p:RestoreLockedMode=true \
    --artifacts-path "$stage/artifacts" -o "$pub" --nologo -v quiet
  python3 -I "$ROOT/scripts/make_notices.py" --check --publish-dir "$pub"

  echo "== installer $rid"
  # "[win]" must be vpk's first argument: it is what makes vpk on macOS build the Windows
  # package (otherwise it runs its macOS pack command).
  # --shortcuts StartMenuRoot: a Start menu entry and no desktop icon (Velopack's default adds
  # one). --aumid matches AppIdentity.AppUserModelId so the taskbar groups the app with its
  # shortcut. No --framework: the app is self-contained, so Setup.exe downloads nothing.
  # --noStub: no launcher stub anywhere (package, Setup.exe, install root). The stub is the file
  # antivirus engines flag in Velopack installs (velopack issues #1201, #1059, #1060); the Start
  # menu shortcut and the Installed apps icon point at current\Cypher.exe either way.
  # --noPortable: the portable zip is the plain app folder, made below. --skip-updates: vpk would otherwise ask NuGet for a newer vpk.
  "$VPK" "[win]" --skip-updates --legacyConsole pack \
    --packId Cypher --packVersion "$version" --packDir "$pub" --mainExe Cypher.exe \
    --packTitle Cypher --packAuthors "Volvex AI Oy" \
    --icon "$ROOT/src/Cypher.Win/Assets/Icons/Cypher.ico" \
    --runtime "$rid" --aumid VolvexAI.Cypher --shortcuts StartMenuRoot \
    --delta None --noStub --noPortable --outputDir "$stage/vpk-$rid"

  setup="$out/Cypher-$version-windows-$arch-Setup.exe"
  zip="$out/Cypher-$version-windows-$arch.zip"
  # cp -n and the zip helper's own "x" mode: an existing file is never replaced.
  cp -n "$stage/vpk-$rid/Cypher-win-Setup.exe" "$setup"
  python3 -I "$ROOT/scripts/zip_app.py" "$pub" "$zip" Cypher
  for f in "$setup" "$zip"; do
    (cd "$out" && shasum -a 256 "$(basename "$f")" > "$(basename "$f").sha256")
  done
done

echo "== verify the artifacts"
for f in "${outputs[@]}"; do
  python3 -I "$ROOT/scripts/verify_artifact.py" "$out/$f" --version "$version"
done

echo "== done"
for f in "${outputs[@]}"; do
  printf '%s  %s\n' "$(du -h "$out/$f" | cut -f1)" "$out/$f"
  cat "$out/$f.sha256"
done
