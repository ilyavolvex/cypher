#!/usr/bin/env python3
"""Writes THIRD-PARTY-NOTICES.md at the repository root. Rerun after any package change.

Sources, in this order of authority:
  - src/Cypher.Win/packages.lock.json: every NuGet package that ships (Cypher.Win references the
    other src projects, so its lock file holds the whole shipped closure) with its exact version.
    The closure of Microsoft.Windows.CsWin32 is build-time only (a source generator) and is
    listed separately; --publish-dir proves none of its files reached the output.
  - tests/*/packages.lock.json: test-only packages, listed short.
  - The pinned SDK (global.json) for the .NET runtime packs that a self-contained publish copies in.
  - The NuGet package folder for each package's metadata and licence file. Packages that declare
    only an SPDX expression get the verbatim file kept in packaging/licenses/, taken from the
    package's own repository at the commit its nuspec names.
  - packaging/velopack-rust-crates.json (scripts/velopack_crates.py) for Velopack's native programs.
  - Hand-kept text: packaging/notices-hand.md, and the notices other parts of the source keep next
    to what they describe (word lists, engine), included verbatim.

Licence texts are included once each (deduplicated by content) in the appendix. Upstream texts
are copied verbatim, never edited.

Run: python3 -I scripts/make_notices.py [--check] [--publish-dir <folder of a win-x64 publish>]
"""
import argparse
import hashlib
import json
import os
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PACKAGES = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget" / "packages"))
TFM = "net10.0-windows7.0"
# CsWin32 is a source generator; ILLink.Tasks is the SDK's trimming and single-file analyzer task.
BUILD_ONLY_ROOTS = ["Microsoft.Windows.CsWin32", "Microsoft.NET.ILLink.Tasks"]

# Packages whose nuspec has only a licence expression: the verbatim text and where it came from.
KEPT_LICENCES = {
    "Velopack": ("packaging/licenses/Velopack.txt",
                 "LICENSE in github.com/velopack/velopack at tag 1.3.39-g8d2844f (commit 8d2844f, unchanged since 1.2.161)"),
    "NAudio.": ("packaging/licenses/NAudio.txt",
                "LICENSE in github.com/naudio/NAudio at commit 4f8889e"),
}
# What each shipped package is for, in one line.
PURPOSE = {
    "Velopack": "Installer hooks (install, update, uninstall events). Never checks for updates.",
    "NAudio.Core": "Audio buffers and wave files.",
    "NAudio.Wasapi": "Microphone capture (WASAPI).",
    "NAudio.WinMM": "Plays the start and stop sounds.",
    "NAudio.Midi": "Dependency of NAudio.WinMM; not used by Cypher.",
    "Microsoft.ML.OnnxRuntime": "Runs the speech model (native onnxruntime.dll).",
    "Microsoft.ML.OnnxRuntime.Managed": "C# interface to ONNX Runtime.",
    "System.Numerics.Tensors": "Dependency of ONNX Runtime and NAudio.",
}
SPDX_TEXT = {i: f"packaging/licenses/spdx-{i}.txt" for i in
             ["MIT", "Apache-2.0", "ISC", "Unicode-3.0", "Zlib", "BSD-3-Clause"]}


class Appendix:
    """Licence texts, each kept once, referred to by a short label."""

    def __init__(self):
        self.items = []  # (label, title, text)
        self.by_hash = {}

    def add(self, title, text):
        h = hashlib.sha256(text.encode()).hexdigest()
        if h not in self.by_hash:
            label = f"L{len(self.items) + 1}"
            self.by_hash[h] = label
            self.items.append((label, title, text))
        return self.by_hash[h]


def read(path):
    # Some upstream files carry a BOM or Windows line ends; neither is part of the text.
    return Path(path).read_text(encoding="utf-8-sig").replace("\r\n", "\n").rstrip() + "\n"


def nuspec(pid, version):
    folder = PACKAGES / pid.lower() / version
    spec = read(next(folder.glob("*.nuspec")))

    def tag(name):
        m = re.search(rf"<{name}(?:\s[^>]*)?>(.*?)</{name}>", spec, re.S)
        return m.group(1).strip() if m else None

    lic = re.search(r'<license type="(\w+)"[^>]*>(.*?)</license>', spec)
    repo = re.search(r'<repository [^>]*url="([^"]+)"', spec)
    return {
        "folder": folder,
        "authors": tag("authors"),
        "copyright": tag("copyright"),
        "license_type": lic.group(1) if lic else None,
        "license": lic.group(2) if lic else None,
        "link": tag("projectUrl") or (repo.group(1) if repo else None),
        "repo": repo.group(1) if repo else None,
    }


def licence_text(pid, meta):
    """The verbatim licence of a package and a line saying where the text came from."""
    if meta["license_type"] == "file":
        return read(meta["folder"] / meta["license"]), f"{meta['license']} inside the NuGet package"
    for prefix, (path, origin) in KEPT_LICENCES.items():
        if pid == prefix or (prefix.endswith(".") and pid.startswith(prefix)):
            return read(ROOT / path), origin
    for name in ["LICENSE.TXT", "LICENSE.txt", "LICENSE", "LICENSE.md"]:
        if (meta["folder"] / name).exists():
            return read(meta["folder"] / name), f"{name} inside the NuGet package"
    sys.exit(f"no licence text for {pid}: add one to packaging/licenses and KEPT_LICENCES")


def licence_name(text):
    """For a licence given as a file: its name when the text says it plainly."""
    return "MIT" if "MIT License" in text.split("\n", 3)[0] or text.startswith("MIT License") else "see text"


def title_of(text, fallback):
    """Appendix heading for a licence text: its first line and its first copyright line."""
    lines = [l.strip() for l in text.splitlines() if l.strip()]
    owner = next((l for l in lines[:6] if l.lower().startswith("copyright")), None)
    head = lines[0] if lines else fallback
    return f"{head} ({owner})" if owner and owner != head else head


def upstream_notices(meta):
    for name in ["ThirdPartyNotices.txt", "THIRD-PARTY-NOTICES.TXT", "THIRD-PARTY-NOTICES.txt"]:
        if (meta["folder"] / name).exists():
            return read(meta["folder"] / name)
    return None


def closure(deps, roots):
    seen, todo = set(), list(roots)
    while todo:
        p = todo.pop()
        if p in seen or p not in deps:
            continue
        seen.add(p)
        todo.extend(deps[p].get("dependencies", {}).keys())
    return seen


def sdk_runtime_version():
    sdk = json.loads(read(ROOT / "global.json"))["sdk"]["version"]
    dotnet = Path(os.environ.get("DOTNET_ROOT", Path.home() / ".dotnet"))
    props = read(dotnet / "sdk" / sdk / "Microsoft.NETCoreSdk.BundledVersions.props")
    return sdk, re.search(r"<BundledNETCoreAppPackageVersion>([^<]+)<", props).group(1)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--publish-dir", help="a win-x64 publish folder, to prove build-only files are absent")
    ap.add_argument("--check", action="store_true", help="write nothing; exit 1 when the file is out of date")
    args = ap.parse_args()

    lock = json.loads(read(ROOT / "src/Cypher.Win/packages.lock.json"))["dependencies"][TFM]
    packages = {k: v for k, v in lock.items() if v["type"] in ("Direct", "Transitive")}
    build_only = closure(packages, BUILD_ONLY_ROOTS)
    shipped = sorted(set(packages) - build_only, key=str.lower)

    tests = {}
    for f in sorted((ROOT / "tests").glob("*/packages.lock.json")):
        for k, v in json.loads(read(f))["dependencies"].items():
            for pid, d in v.items():
                if d["type"] in ("Direct", "Transitive") and pid not in packages:
                    tests[pid] = d["resolved"]

    if args.publish_dir:
        out = Path(args.publish_dir)
        names = {p.name.lower() for p in out.rglob("*") if p.is_file()}
        for pid in build_only:
            meta = nuspec(pid, packages[pid]["resolved"])
            for f in meta["folder"].rglob("*"):
                if f.is_file() and f.suffix.lower() in (".winmd", ".dll", ".msgpack", ".json") and f.name.lower() in names:
                    sys.exit(f"build-only file {f.name} from {pid} is in the publish output")

    appendix = Appendix()
    md = []
    w = md.append
    w("# Third-party notices\n")
    w("Cypher is MIT licensed (see [LICENSE](LICENSE)). It is built on the software, data and model "
      "below. Their licences apply to those parts. This file is generated by "
      "`scripts/make_notices.py` from the lock files; versions here are the versions that ship.\n")

    w("## Shipped inside the app\n")
    w("NuGet packages compiled into `Cypher.exe` or copied next to it.\n")
    upstream = []
    for pid in shipped:
        version = packages[pid]["resolved"]
        meta = nuspec(pid, version)
        text, origin = licence_text(pid, meta)
        label = appendix.add(title_of(text, f"{pid} licence"), text)
        w(f"### {pid} {version}\n")
        w(f"- Author: {meta['authors']}")
        if meta["copyright"]:
            w(f"- Copyright: {meta['copyright']}")
        w(f"- Licence: {meta['license'] if meta['license_type'] == 'expression' else licence_name(text)}, "
          f"full text in [{label}](#{label.lower()}) (from {origin})")
        w(f"- Link: {meta['link']}")
        if pid in PURPOSE:
            w(f"- Used for: {PURPOSE[pid]}")
        notes = upstream_notices(meta)
        if notes:
            ulabel = appendix.add(f"{pid} third-party notices (upstream file, verbatim)", notes)
            w(f"- Third-party notices of this package: [{ulabel}](#{ulabel.lower()})")
        w("")

    sdk, rt = sdk_runtime_version()
    w("## .NET runtime\n")
    w(f"The app is self-contained: the .NET runtime and its Windows desktop libraries (WPF, "
      f"Windows Forms) ship inside the download, so the user installs nothing else. Version {rt}, "
      f"from the runtime packs that .NET SDK {sdk} (pinned in `global.json`) selects.\n")
    for pack, notices_name in [("Microsoft.NETCore.App.Runtime.win-x64", "THIRD-PARTY-NOTICES.TXT"),
                               ("Microsoft.NETCore.App.Host.win-x64", None),
                               ("Microsoft.WindowsDesktop.App.Runtime.win-x64", None)]:
        folder = PACKAGES / pack.lower() / rt
        if not folder.exists():
            sys.exit(f"{folder} missing: publish once so the runtime packs are restored")
        lic = next(p for p in [folder / "LICENSE.TXT", folder / "LICENSE"] if p.exists())
        label = appendix.add(title_of(read(lic), f"{pack} licence"), read(lic))
        w(f"### {pack} {rt}\n")
        w("- Author: Microsoft and the .NET Foundation contributors")
        w(f"- Licence: MIT, full text in [{label}](#{label.lower()})")
        w("- Link: https://github.com/dotnet/runtime" if "NETCore" in pack else "- Link: https://github.com/dotnet/wpf and https://github.com/dotnet/winforms")
        if notices_name:
            ulabel = appendix.add(f"{pack} third-party notices (upstream file, verbatim)", read(folder / notices_name))
            w(f"- Third-party notices of the runtime: [{ulabel}](#{ulabel.lower()})")
        w("")

    vc = json.loads(read(ROOT / "packaging/vcruntime.json"))
    w("## Microsoft Visual C++ runtime\n")
    w("`onnxruntime.dll` is a C++ program and needs Microsoft's Visual C++ runtime, which Windows "
      "does not include. Cypher ships the DLLs it needs next to `Cypher.exe` (app-local), unmodified, "
      "so the user installs nothing else.\n")
    w(f"### Microsoft Visual C++ runtime {vc['version']}\n")
    w("- Author: Microsoft Corporation")
    for rid, spec in sorted(vc["rids"].items()):
        w(f"- Files ({rid}): {', '.join(sorted(spec['files']))}")
    w(f"- Source: the `{vc['rids']['win-x64']['package']}` and `{vc['rids']['win-arm64']['package']}` "
      f"packages of Visual Studio 2022 {vc['manifest']['productDisplayVersion']}, which are the "
      f"`VC\\Redist\\MSVC` folder a Visual Studio installation contains; downloaded from Microsoft "
      f"and checked against the SHA-256 in `packaging/vcruntime.json`.")
    w("- Licence: Microsoft Software License Terms for Visual Studio 2022, \"Distributable Code\". "
      "The Visual Studio 2022 Distributable List names the files in `[VisualStudioFolder]\\VC\\redist` "
      "as code a licensee \"may copy and distribute with your program\", unmodified "
      "(https://learn.microsoft.com/en-us/visualstudio/releases/2022/redistribution). Licence terms: "
      "https://visualstudio.microsoft.com/license-terms/vs2022-ga-community/")
    w("- Link: https://learn.microsoft.com/en-us/cpp/windows/redistributing-visual-cpp-files\n")

    crates = json.loads(read(ROOT / "packaging/velopack-rust-crates.json"))
    w("## Velopack installer programs (installer only)\n")
    w(f"`Cypher-<version>-windows-x64-Setup.exe` and the installed `Update.exe` are Velopack's "
      f"prebuilt programs (Velopack "
      f"{crates['velopack']}, MIT, see the Velopack entry above). They are written in Rust and "
      f"statically link the crates below. The list is read from the programs themselves "
      f"(`scripts/velopack_crates.py`), so a crate that leaves no trace in the binary can be "
      f"missing; Velopack's `Cargo.lock` at tag {crates['velopack']} is the complete list. Where a "
      f"crate offers a choice of licences, Cypher uses it under the first permissive one listed. "
      f"The portable zip contains none of these programs.\n")
    used = set()
    for c in crates["crates"]:
        w(f"- {c['name']} {c['version']}: {c['license']}, {c['link']}")
        for spdx in re.split(r"\s+(?:OR|AND)\s+|/", c["license"] or ""):
            if spdx in SPDX_TEXT:
                used.add(spdx)
    w("")
    w("Standard licence texts for these crates (each crate's copyright line is in its repository): " +
      ", ".join(f"[{appendix.add(f'{s} (SPDX standard text)', read(ROOT / SPDX_TEXT[s]))}]"
                f"(#{appendix.by_hash[hashlib.sha256(read(ROOT / SPDX_TEXT[s]).encode()).hexdigest()].lower()}) {s}"
                for s in sorted(used)) + ".\n")

    w("## Data and models\n")
    w(read(ROOT / "packaging/notices-hand.md"))
    w("### Word lists (shipped in `Language\\`)\n")
    w("The text below is `src/Cypher.Logic/Language/THIRD-PARTY-NOTICES`, verbatim.\n")
    w("```\n" + read(ROOT / "src/Cypher.Logic/Language/THIRD-PARTY-NOTICES") + "```\n")

    w("## Code that follows other projects\n")
    w("The text below is `src/Cypher.Engine/THIRD-PARTY-NOTICES`, verbatim.\n")
    w("```\n" + read(ROOT / "src/Cypher.Engine/THIRD-PARTY-NOTICES") + "```\n")

    w("## Build-time only (not shipped)\n")
    w("Used to compile Cypher; no file of theirs is in either download "
      "(checked against the publish output by `scripts/make_notices.py --publish-dir`).\n")
    for pid in sorted(build_only, key=str.lower):
        meta = nuspec(pid, packages[pid]["resolved"])
        lic = meta["license"] if meta["license_type"] == "expression" else (
            # Win32Docs declares no licence file, only Microsoft's Windows SDK licence URL.
            "Microsoft Windows SDK licence (not open source)" if pid.startswith("Microsoft.Windows.") and meta["license"] in ("sdk_license.txt", None)
            else f"see {meta['link']}")
        w(f"- {pid} {packages[pid]['resolved']}, {meta['authors']}, {lic}, {meta['link']}")
    w("\nMicrosoft.NET.ILLink.Tasks runs the single-file analyzer during the build. The Win32 metadata packages are read by the CsWin32 source generator while compiling; "
      "only the C# code it generates (Microsoft, MIT) becomes part of `Cypher.exe`.\n")

    w("## Test only (not shipped)\n")
    for pid in sorted(tests, key=str.lower):
        try:
            meta = nuspec(pid, tests[pid])
            lic = meta["license"] if meta["license_type"] == "expression" else f"see {meta['link']}"
            w(f"- {pid} {tests[pid]}, {meta['authors']}, {lic}")
        except StopIteration:
            w(f"- {pid} {tests[pid]}")
    w("")

    w("## Licence texts\n")
    for label, title, text in appendix.items:
        w(f'<a id="{label.lower()}"></a>\n')
        w(f"### {label}: {title}\n")
        w("```\n" + text + "```\n")

    target = ROOT / "THIRD-PARTY-NOTICES.md"
    if args.check:
        if not target.exists() or target.read_text() != "\n".join(md):
            sys.exit("THIRD-PARTY-NOTICES.md is out of date: run python3 -I scripts/make_notices.py")
        print("THIRD-PARTY-NOTICES.md is current")
        return
    target.write_text("\n".join(md))
    print(f"THIRD-PARTY-NOTICES.md: {len(shipped)} shipped packages, {len(build_only)} build-only, "
          f"{len(tests)} test-only, {len(crates['crates'])} Rust crates, {len(appendix.items)} licence texts")


if __name__ == "__main__":
    main()
