#!/usr/bin/env python3
"""Lists the Rust crates compiled into Velopack's Windows binaries that ship (Setup.exe and
Update.exe) and their licences, for THIRD-PARTY-NOTICES.md.

Velopack ships those three programs prebuilt inside the vpk tool, so there is no Cargo build here
to ask. Rust embeds the source path of every crate that can panic, of the form
.../registry/src/<index>/<crate>-<version>/..., so scanning the binaries gives the crates that are
really linked in. A crate with no panic site leaves no path, so this is a lower bound; Velopack's
Cargo.lock at the same tag is the complete list, and the notices say so.

Licences come from the crates.io API (one request per crate, version-exact). Rerun only when the
Velopack version changes; the output is committed as packaging/velopack-rust-crates.json.

Run: python3 -I scripts/velopack_crates.py <vpk vendor folder> <velopack version> <output json>
"""
import json
import re
import sys
import time
import urllib.request
from pathlib import Path

# The launcher stub is not listed: release.sh packs with --noStub, so it never ships.
BINARIES = ["setup_x64.exe", "update_x64.exe", "setup_arm64.exe", "update_arm64.exe"]
CRATE_PATH = re.compile(rb"registry[/\\]src[/\\][^/\\]+[/\\]([A-Za-z0-9_-]+?)-(\d+\.\d+\.\d+[A-Za-z0-9.+-]*?)[/\\]")


def crates_in(path):
    return {(m.group(1).decode(), m.group(2).decode()) for m in CRATE_PATH.finditer(path.read_bytes())}


def licence(name, version):
    # crates.io asks API clients for a descriptive User-Agent; a generic one is enough.
    req = urllib.request.Request(f"https://crates.io/api/v1/crates/{name}/{version}",
                                 headers={"User-Agent": "cypher-notices-script"})
    with urllib.request.urlopen(req, timeout=30) as r:
        v = json.load(r)["version"]
    return v.get("license"), v.get("repository") or f"https://crates.io/crates/{name}"


def main():
    vendor, velopack_version, out = Path(sys.argv[1]), sys.argv[2], Path(sys.argv[3])
    per_binary = {b: sorted(crates_in(vendor / b)) for b in BINARIES if (vendor / b).exists()}
    everything = sorted({c for cs in per_binary.values() for c in cs})
    crates = []
    for name, version in everything:
        lic, link = licence(name, version)
        crates.append({"name": name, "version": version, "license": lic, "link": link,
                       "in": [b for b, cs in per_binary.items() if (name, version) in cs]})
        time.sleep(1)  # crates.io's crawler policy: at most one request per second
    out.write_text(json.dumps({"velopack": velopack_version, "crates": crates}, indent=1) + "\n")
    print(f"{len(crates)} crates written to {out}")


if __name__ == "__main__":
    main()
