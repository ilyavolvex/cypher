#!/usr/bin/env python3
"""Puts the Microsoft Visual C++ runtime DLLs that onnxruntime.dll imports into
.tools/vcruntime-<version>/<rid>/, pinned and hash-checked. Idempotent: files already there with
the right SHA-256 are kept and nothing is downloaded.

Why: onnxruntime.dll (both RIDs) imports MSVCP140.dll, MSVCP140_1.dll and VCRUNTIME140.dll, and on
x64 also VCRUNTIME140_1.dll. Windows does not ship them; without them the speech engine cannot
load on a PC that never installed the Visual C++ Redistributable. They ship app-local, next to
Cypher.exe, where the loader looks first.

Source, version and every hash are in packaging/vcruntime.json: the Visual Studio 2022 channel's
"CRT.Redist" payload for each CPU, downloaded from Microsoft's own download host and checked
against the SHA-256 the Visual Studio manifest gives for it. Only the named DLLs are taken out of
the package, each checked against its own pinned SHA-256.

Standard library only. Run: python3 -I scripts/fetch_vcruntime.py [--rid win-x64|win-arm64] [--print-dir]
Packaging.targets runs it before every RID publish.
"""
import argparse
import hashlib
import io
import json
import os
import sys
import tempfile
import urllib.request
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PIN = json.loads((ROOT / "packaging" / "vcruntime.json").read_text(encoding="utf-8"))


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def folder_for(rid):
    return ROOT / ".tools" / f"vcruntime-{PIN['version']}" / rid


def is_complete(rid):
    target = folder_for(rid)
    files = PIN["rids"][rid]["files"]
    return all((target / name).is_file() and sha256((target / name).read_bytes()) == want for name, want in files.items())


def fetch(rid):
    spec = PIN["rids"][rid]
    target = folder_for(rid)
    if is_complete(rid):
        return target
    print(f"vcruntime: downloading {spec['package']} ({PIN['version']})", file=sys.stderr)
    request = urllib.request.Request(spec["url"], headers={"User-Agent": "cypher-build"})
    with urllib.request.urlopen(request, timeout=120) as response:
        package = response.read()
    got = sha256(package)
    if got != spec["sha256"]:
        sys.exit(f"vcruntime: {spec['package']} has SHA-256 {got}, pinned {spec['sha256']}; nothing written")
    target.mkdir(parents=True, exist_ok=True)
    inner = f"{PIN['redistFolder']}/{spec['arch']}/Microsoft.VC143.CRT/"
    with zipfile.ZipFile(io.BytesIO(package)) as zf:
        for name, want in spec["files"].items():
            data = zf.read(inner + name)
            if sha256(data) != want:
                sys.exit(f"vcruntime: {name} in {spec['package']} has SHA-256 {sha256(data)}, pinned {want}")
            # Written beside the target and renamed, so a cut-off run never leaves half a DLL.
            fd, temp = tempfile.mkstemp(dir=target, prefix=name + ".")
            with os.fdopen(fd, "wb") as f:
                f.write(data)
            # mkstemp creates 0600; the zip helper copies modes, so give the usual 0644.
            os.chmod(temp, 0o644)
            os.replace(temp, target / name)
    if not is_complete(rid):
        sys.exit(f"vcruntime: {target} is still incomplete after the download")
    return target


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--rid", choices=sorted(PIN["rids"]), action="append",
                    help="one RID (repeatable); default every RID")
    ap.add_argument("--print-dir", action="store_true", help="print the folder of each RID")
    args = ap.parse_args()
    for rid in args.rid or sorted(PIN["rids"]):
        folder = fetch(rid)
        if args.print_dir:
            print(folder)


if __name__ == "__main__":
    main()
