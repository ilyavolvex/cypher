#!/usr/bin/env python3
"""Zips a published app folder as the portable download: one top folder, entries sorted.

Python's zipfile instead of `zip` or `ditto` so no macOS metadata (AppleDouble "._" files,
extended attributes) can end up in a Windows download, and the entry order is stable.

Run: python3 -I scripts/zip_app.py <app folder> <zip path> <top folder name>
Refuses to overwrite an existing zip.
"""
import sys
import zipfile
from pathlib import Path


def main():
    src, dest, top = Path(sys.argv[1]), Path(sys.argv[2]), sys.argv[3]
    if dest.exists():
        sys.exit(f"{dest} already exists; release files are never overwritten")
    files = sorted(p for p in src.rglob("*") if p.is_file())
    # "x" mode: fails if the file appeared since the check above.
    with zipfile.ZipFile(dest, "x", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for p in files:
            zf.write(p, f"{top}/{p.relative_to(src).as_posix()}")
    print(f"{dest.name}: {len(files)} files")


if __name__ == "__main__":
    main()
