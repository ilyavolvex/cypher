#!/usr/bin/env python3
"""Checks one release artifact (the portable zip or the Setup.exe) as a user would receive it.

Never looks at the build folder: the zip is unpacked, and the package Velopack appends to
Setup.exe is cut out and unpacked, into a fresh temporary folder. Then:
  - the .sha256 file next to the artifact validates
  - the file name, the exe's version resource and (Setup.exe) the package metadata all carry the
    expected version
  - every .exe and .dll is a PE for the artifact's CPU, and every .dll is native (managed code
    belongs inside the single-file Cypher.exe)
  - the Visual C++ runtime DLLs pinned in packaging/vcruntime.json are inside, byte for byte, and
    every DLL any shipped PE imports is either inside or part of Windows (see SYSTEM_DLLS)
  - the two sounds, every word list, LICENSE and THIRD-PARTY-NOTICES.md are inside
  - nothing outside an explicit allow-list is inside (no .pdb, tests, dev tools, models, strays)
  - no file contains the home folder path or the user name of whoever runs this check, in UTF-8
    or UTF-16LE, also inside the gzip word lists

Standard library only. Exit 0 when every check passes, 1 otherwise.

Run: python3 -I scripts/verify_artifact.py <artifact> --version <x.y.z> [--keep]
     python3 -I scripts/verify_artifact.py --app-dir <publish folder> --arch x64 --version <x.y.z>
"""
import argparse
import fnmatch
import gzip
import hashlib
import json
import os
import pwd
import re
import shutil
import struct
import sys
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
NAME = re.compile(r"^Cypher-(?P<version>\d+\.\d+\.\d+)-windows-(?P<arch>x64|arm64)(?P<kind>-Setup\.exe|\.zip)$")
MACHINE = {"x64": 0x8664, "arm64": 0xAA64}
MACHINE_NAMES = {0x8664: "x64", 0xAA64: "arm64", 0x14C: "x86"}
# Velopack's setup.rs looks for this 32-byte marker; the 16 bytes before it are the package's
# offset and length (two little-endian int64), patched in by vpk (SetupBundle.cs).
BUNDLE_SIGNATURE = bytes.fromhex("94f0b17b6893e02937eb34ef53aae7d42b54f5707ef5d6f57854983e5e94ed7d")

# What the app folder may contain, relative to its root. Anything else fails the check.
APP_ALLOWED = [
    "Cypher.exe",
    "*.dll",
    "Assets/start.wav",
    "Assets/stop.wav",
    # The two spoken phrases Cypher.exe --self-test transcribes (Cypher.App/ModelSelfTest.cs).
    # Named one by one: they are the only files allowed to have "test" in their path.
    "Assets/SelfTest/en.wav",
    "Assets/SelfTest/ru.wav",
    "Language/*.words.gz",
    "LICENSE",
    "THIRD-PARTY-NOTICES.md",
]
# Added by vpk around the app inside the Setup.exe package (velopack PackageBuilder.cs and
# WindowsPackCommandRunner.cs): package metadata and the Update.exe. No launcher stub: release.sh
# packs with --noStub (see check_no_stub).
PACKAGE_ALLOWED = [
    "Cypher.nuspec",
    "[[]Content_Types].xml",
    "_rels/.rels",
    "package/services/metadata/core-properties/*.psmdcp",
    "lib/app/sq.version",
    "lib/app/Squirrel.exe",
    "setup.ico",  # added because release.sh passes --icon; Setup.exe uses it
]
SELF_TEST_ASSETS = {"Assets/SelfTest/en.wav", "Assets/SelfTest/ru.wav"}
# The Visual C++ runtime DLLs onnxruntime.dll imports, shipped app-local (Packaging.targets).
VCRUNTIME = json.loads((ROOT / "packaging" / "vcruntime.json").read_text(encoding="utf-8"))
# DLLs that are part of every Windows 10 and 11 installation, in System32. Any other import of a
# shipped PE must be a file in the app folder. API sets (api-ms-win-*, ext-ms-win-*) resolve inside
# Windows, the api-ms-win-crt-* ones to the Universal CRT, which is part of Windows 10 and later
# (Microsoft Learn, "Universal CRT deployment").
SYSTEM_DLLS = {
    "advapi32.dll", "bcrypt.dll", "combase.dll", "comctl32.dll", "comdlg32.dll", "crypt32.dll",
    # d3dcompiler_47.dll: in System32 since Windows 8.1; the arm64 WPF pack ships no _cor3 copy and
    # its wpfgfx_cor3.dll imports the system one.
    "d3d11.dll", "d3d9.dll", "d3dcompiler_47.dll", "dbghelp.dll", "dwmapi.dll", "dwrite.dll", "dxgi.dll", "gdi32.dll",
    "imm32.dll", "iphlpapi.dll", "kernel32.dll", "msctf.dll", "ncrypt.dll", "ntdll.dll",
    "ole32.dll", "oleacc.dll", "oleaut32.dll", "powrprof.dll", "propsys.dll", "rpcrt4.dll",
    "secur32.dll", "setupapi.dll", "shell32.dll", "shlwapi.dll", "ucrtbase.dll", "user32.dll",
    "userenv.dll", "uxtheme.dll", "version.dll", "windowscodecs.dll", "winhttp.dll", "winmm.dll",
    "winspool.drv", "wintrust.dll", "ws2_32.dll", "wtsapi32.dll",
}
# Named reasons for the most likely mistakes, so a failure says what went wrong.
FORBIDDEN = {
    "*.pdb": "debug symbols",
    "*.onnx": "speech model file",
    "*.onnx.data": "speech model file",
    "*tokens.txt": "speech model vocabulary",
    "*test*": "test file",
    "*xunit*": "test framework",
    "createdump.exe": "runtime dev tool",
    "*.winmd": "Windows metadata (build-time only, Windows SDK licence)",
    "*.lib": "import library",
    "*.deps.json": "build metadata",
    "*.runtimeconfig.json": "build metadata",
}


class Report:
    def __init__(self):
        self.failures = 0

    def check(self, ok, name, detail=""):
        print(f"  {'PASS' if ok else 'FAIL'}  {name}{': ' + detail if detail else ''}")
        if not ok:
            self.failures += 1
        return ok


# ---- PE reading -------------------------------------------------------------------------------

def pe_info(data):
    """Machine type, whether it is managed (has a CLR header), and the version resource."""
    if data[:2] != b"MZ":
        return None
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe:pe + 4] != b"PE\0\0":
        return None
    machine, sections_count = struct.unpack_from("<HH", data, pe + 4)
    optional_size = struct.unpack_from("<H", data, pe + 20)[0]
    optional = pe + 24
    magic = struct.unpack_from("<H", data, optional)[0]
    directories = optional + (112 if magic == 0x20B else 96)
    resource_rva = struct.unpack_from("<I", data, directories + 2 * 8)[0]
    clr_rva = struct.unpack_from("<I", data, directories + 14 * 8)[0]
    sections = []
    table = optional + optional_size
    for i in range(sections_count):
        vsize, vaddr, rsize, rptr = struct.unpack_from("<IIII", data, table + i * 40 + 8)
        sections.append((vaddr, max(vsize, rsize), rptr))

    def offset(rva):
        for start, size, raw in sections:
            if start <= rva < start + size:
                return raw + rva - start
        return None

    return {"machine": machine, "managed": clr_rva != 0,
            "version": version_resource(data, offset, resource_rva) if resource_rva else None,
            "imports": imported_dlls(data, offset, directories)}


def imported_dlls(data, offset, directories):
    """Names of the DLLs in the import table and the delay-load import table, lower case."""
    names = []
    # Directory 1: IMAGE_IMPORT_DESCRIPTOR, 20 bytes, name RVA at +12.
    # Directory 13: the delay-load descriptor, 32 bytes, name RVA at +4. Both end with a zero entry.
    for index, size, name_at in ((1, 20, 12), (13, 32, 4)):
        rva = struct.unpack_from("<I", data, directories + index * 8)[0]
        at = offset(rva) if rva else None
        while at is not None:
            name_rva = struct.unpack_from("<I", data, at + name_at)[0]
            name_off = offset(name_rva) if name_rva else None
            if name_off is None:
                break
            names.append(data[name_off:data.index(b"\0", name_off)].decode("ascii", "replace").lower())
            at += size
    return names


def version_resource(data, offset, resource_rva):
    """VS_VERSIONINFO of the exe itself (RT_VERSION, first entry), parsed from the resource tree.

    Reading the tree, not searching for the VS_FIXEDFILEINFO marker, matters: a single-file
    Cypher.exe carries dozens of bundled assemblies, each with a version block of its own."""
    root = offset(resource_rva)
    if root is None:
        return None

    def entries(directory):
        named, ids = struct.unpack_from("<HH", data, directory + 12)
        for i in range(named + ids):
            yield struct.unpack_from("<II", data, directory + 16 + i * 8)

    for type_id, type_target in entries(root):
        if type_id != 16 or not type_target & 0x80000000:  # RT_VERSION
            continue
        for _, name_target in entries(root + (type_target & 0x7FFFFFFF)):
            for _, leaf in entries(root + (name_target & 0x7FFFFFFF)):
                rva, size = struct.unpack_from("<II", data, root + leaf)
                start = offset(rva)
                return parse_versioninfo(data[start:start + size])
    return None


def parse_versioninfo(block):
    fixed = block.find(struct.pack("<I", 0xFEEF04BD))
    result = {}
    if fixed >= 0:
        fms, fls, pms, pls = struct.unpack_from("<IIII", block, fixed + 8)
        result["FileVersion(fixed)"] = f"{fms >> 16}.{fms & 0xFFFF}.{fls >> 16}.{fls & 0xFFFF}"
        result["ProductVersion(fixed)"] = f"{pms >> 16}.{pms & 0xFFFF}.{pls >> 16}.{pls & 0xFFFF}"
    # StringFileInfo: each String is wLength, wValueLength, wType, key (UTF-16, NUL), padding to
    # 4 bytes, value (UTF-16, NUL). Keys are few and fixed, so find each one by name.
    for key in ["CompanyName", "FileDescription", "FileVersion", "ProductName", "ProductVersion", "LegalCopyright"]:
        k = (key + "\0").encode("utf-16-le")
        i = block.find(k)
        if i < 6:
            continue
        length, value_length = struct.unpack_from("<HH", block, i - 6)
        v = i + len(k)
        v += (4 - (v - (i - 6)) % 4) % 4
        result[key] = block[v:v + value_length * 2].decode("utf-16-le", "replace").rstrip("\0")
    return result


# ---- unpacking ----------------------------------------------------------------------------------

def safe_extract(zf, dest):
    """Unzips refusing absolute paths and .. parts, so a broken archive cannot write elsewhere."""
    for info in zf.infolist():
        parts = Path(info.filename).parts
        if info.filename.startswith(("/", "\\")) or ".." in parts:
            raise ValueError(f"unsafe path in archive: {info.filename}")
    zf.extractall(dest)


def setup_payload(data):
    at = data.find(BUNDLE_SIGNATURE)
    if at < 16:
        return None, "bundle signature not found"
    off, length = struct.unpack_from("<qq", data, at - 16)
    if off <= 0 or length <= 0 or off + length > len(data):
        return None, f"bundle offset {off} and length {length} are outside the file"
    return data[off:off + length], f"package of {length} bytes at offset {off}"


def files_under(folder):
    return sorted(p.relative_to(folder).as_posix() for p in folder.rglob("*") if p.is_file())


def matches(rel, patterns):
    # fnmatch's * crosses "/", so a pattern without a folder only matches top-level names.
    return any(fnmatch.fnmatchcase(rel, p) and rel.count("/") == p.count("/") for p in patterns)


# ---- checks -------------------------------------------------------------------------------------

def check_checksum(r, artifact):
    sha = artifact.with_name(artifact.name + ".sha256")
    if not r.check(sha.exists(), "checksum file present", sha.name):
        return
    line = sha.read_text()
    m = re.fullmatch(r"([0-9a-f]{64})  (\S.*)\n", line)
    if not r.check(bool(m), "checksum file format", "'<sha256>  <file name>' plus newline, as shasum -a 256 writes it"):
        return
    r.check(m.group(2) == artifact.name, "checksum file names the artifact", m.group(2))
    actual = hashlib.sha256(artifact.read_bytes()).hexdigest()
    r.check(actual == m.group(1), "checksum matches", actual)


def check_app(r, app, arch, version, expected_lists, velopack_files=()):
    """velopack_files: Velopack's own files that sit in the app folder inside the package."""
    files = [f for f in files_under(app) if f not in velopack_files]
    print(f"  ({len(files)} app files)")
    stray = [f for f in files if not matches(f, APP_ALLOWED)]
    r.check(not stray, "only allow-listed files", ", ".join(stray) or f"{len(files)} files, all allowed")
    for f in files:
        if f in SELF_TEST_ASSETS:
            continue
        for pattern, why in FORBIDDEN.items():
            if fnmatch.fnmatchcase(f.lower(), pattern) or fnmatch.fnmatchcase(Path(f).name.lower(), pattern):
                r.check(False, "forbidden file", f"{f} ({why})")

    # wpfgfx_cor3.dll: WPF's renderer, the one native DLL every WPF app needs beside the exe.
    # onnxruntime.dll: the speech engine; without it no dictation can run.
    for need in ["Cypher.exe", "wpfgfx_cor3.dll", "onnxruntime.dll", "Assets/start.wav", "Assets/stop.wav", "LICENSE", "THIRD-PARTY-NOTICES.md"]:
        r.check((app / need).is_file(), f"present: {need}")
    for need in sorted(SELF_TEST_ASSETS):
        r.check((app / need).is_file(), f"present: {need}")
    for wav in ["start.wav", "stop.wav"]:
        p = app / "Assets" / wav
        if p.is_file():
            head = p.read_bytes()[:12]
            r.check(head[:4] == b"RIFF" and head[8:12] == b"WAVE", f"{wav} is a WAVE file")
    present = sorted(f.split("/")[1] for f in files if f.startswith("Language/"))
    r.check(present == expected_lists, "word lists", ", ".join(present) or "none")
    for f in present:
        try:
            with gzip.open(app / "Language" / f) as g:
                g.read()
        except OSError as e:
            r.check(False, f"{f} unpacks", str(e))

    exe = (app / "Cypher.exe").read_bytes() if (app / "Cypher.exe").exists() else b""
    info = pe_info(exe)
    if r.check(info is not None, "Cypher.exe is a PE file"):
        r.check(info["machine"] == MACHINE[arch], "Cypher.exe architecture", MACHINE_NAMES.get(info["machine"], hex(info["machine"])))
        v = info["version"] or {}
        r.check(v.get("FileVersion(fixed)") == version + ".0", "Cypher.exe file version", str(v.get("FileVersion(fixed)")))
        r.check(v.get("ProductVersion") == version, "Cypher.exe product version", str(v.get("ProductVersion")))
        r.check(v.get("CompanyName") == "Volvex AI Oy", "Cypher.exe company", str(v.get("CompanyName")))
        r.check(v.get("ProductName") == "Cypher", "Cypher.exe product name", str(v.get("ProductName")))
    for f in files:
        if f.lower().endswith(".dll"):
            i = pe_info((app / f).read_bytes())
            ok = i is not None and i["machine"] == MACHINE[arch] and not i["managed"]
            what = "not a PE" if i is None else f"{MACHINE_NAMES.get(i['machine'], hex(i['machine']))}{', managed' if i['managed'] else ', native'}"
            r.check(ok, f"{f}", what)
    check_vcruntime(r, app, arch)
    check_imports(r, app, files)


def check_vcruntime(r, app, arch):
    """The pinned Visual C++ runtime DLLs: each present and identical to the pinned file."""
    pin = VCRUNTIME["rids"][f"win-{arch}"]
    for name, want in sorted(pin["files"].items()):
        p = app / name
        if r.check(p.is_file(), f"present: {name} (Visual C++ runtime {VCRUNTIME['version']})"):
            got = hashlib.sha256(p.read_bytes()).hexdigest()
            r.check(got == want, f"{name} is the pinned file", got)


def check_imports(r, app, files):
    """Every DLL a shipped PE imports is in the folder or part of Windows, so no DLL is missing at load time."""
    local = {Path(f).name.lower() for f in files}
    missing = {}
    for f in files:
        if not f.lower().endswith((".dll", ".exe")):
            continue
        info = pe_info((app / f).read_bytes())
        for dll in (info or {}).get("imports", []):
            if dll in local or dll in SYSTEM_DLLS or dll.startswith(("api-ms-win-", "ext-ms-")):
                continue
            missing.setdefault(dll, []).append(f)
    r.check(not missing, "every imported DLL is inside or part of Windows",
            "; ".join(f"{d} (needed by {', '.join(sorted(by))})" for d, by in sorted(missing.items())) or "all resolved")


def check_package(r, pkg, arch, version):
    """The Velopack package inside Setup.exe: metadata, its own programs, then the app."""
    files = files_under(pkg)
    outside = [f for f in files if not f.startswith("lib/app/") and not matches(f, PACKAGE_ALLOWED)]
    r.check(not outside, "package: only allow-listed files outside lib/app/", ", ".join(outside) or "ok")
    spec_path = pkg / "Cypher.nuspec"
    if r.check(spec_path.exists(), "package: Cypher.nuspec present"):
        spec = spec_path.read_text(encoding="utf-8-sig")

        def tag(name):
            m = re.search(rf"<{name}>(.*?)</{name}>", spec, re.S)
            return m.group(1).strip() if m else None

        for name, want in [("id", "Cypher"), ("version", version), ("title", "Cypher"),
                           ("authors", "Volvex AI Oy"), ("mainExe", "Cypher.exe"),
                           ("rid", f"win-{arch}"), ("shortcutAumid", "VolvexAI.Cypher"),
                           ("shortcutLocations", "StartMenuRoot"), ("runtimeDependencies", "")]:
            got = tag(name)
            r.check((got or "") == want, f"package metadata {name}", repr(got))
    for prog in ["Squirrel.exe"]:
        p = pkg / "lib" / "app" / prog
        if r.check(p.exists(), f"package: {prog} present"):
            i = pe_info(p.read_bytes())
            r.check(i is not None and i["machine"] == MACHINE[arch], f"package: {prog} architecture",
                    MACHINE_NAMES.get(i["machine"], "?") if i else "not a PE")
    return pkg / "lib" / "app"


def check_no_stub(r, folder, allowed_exes):
    """Velopack's launcher stub (<App>_ExecutionStub.exe in the package, <App>.exe in the install
    root) is the file antivirus engines flag; release.sh packs with --noStub. Fails on the stub's
    name anywhere, and on any .exe other than the expected ones, wherever it sits."""
    files = files_under(folder)
    stubs = [f for f in files if f.lower().endswith("_executionstub.exe")]
    r.check(not stubs, "no Velopack launcher stub", ", ".join(stubs) or "none")
    exes = sorted(f for f in files if f.lower().endswith(".exe"))
    r.check(exes == sorted(allowed_exes), "the only programs inside", ", ".join(exes))


def scan_for_identity(r, folder, raw_files):
    """No file may contain the home folder or the user name, in either common encoding."""
    user = pwd.getpwuid(os.getuid()).pw_name
    home = str(Path.home())
    needles = set()
    for s in {user, home, home.replace("/", "\\")}:
        needles.add(s.lower().encode("utf-8"))
        needles.add(s.lower().encode("utf-16-le"))
    hits = []
    targets = [(p, p.relative_to(folder).as_posix()) for p in folder.rglob("*") if p.is_file()]
    targets += [(p, p.name + " (raw artifact)") for p in raw_files]
    for path, label in targets:
        blobs = [path.read_bytes()]
        if path.suffix == ".gz":
            blobs.append(gzip.decompress(blobs[0]))
        for blob in blobs:
            low = blob.lower()
            for n in needles:
                if n in low:
                    hits.append(label)
                    break
    r.check(not hits, "no home folder or user name inside any file (UTF-8 and UTF-16LE)",
            ", ".join(sorted(set(hits))) or f"{len(targets)} files scanned")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("artifact", nargs="?")
    ap.add_argument("--version", required=True, help="the version in the csproj, e.g. 1.0.0")
    ap.add_argument("--keep", action="store_true", help="keep the unpacked temporary folder")
    # Development gate (scripts/check.sh): the same app-folder checks on a publish folder, so the
    # rules live in one place. Not a release check: releases are verified as artifacts.
    ap.add_argument("--app-dir", help="check a publish folder instead of an artifact")
    ap.add_argument("--arch", choices=sorted(MACHINE), help="CPU of --app-dir")
    args = ap.parse_args()

    if args.app_dir:
        if not args.arch:
            ap.error("--app-dir needs --arch")
        r = Report()
        app = Path(args.app_dir).resolve()
        print(f"Checking publish folder {app}")
        lists = sorted(p.name for p in (ROOT / "src/Cypher.Logic/Language/Data").glob("*.words.gz"))
        check_app(r, app, args.arch, args.version, lists)
        scan_for_identity(r, app, [])
        print(f"{'OK' if r.failures == 0 else 'FAILED'}: {app.name}, {r.failures} failure(s)")
        sys.exit(0 if r.failures == 0 else 1)
    if not args.artifact:
        ap.error("give an artifact or --app-dir")

    artifact = Path(args.artifact).resolve()
    r = Report()
    print(f"Verifying {artifact.name}")
    m = NAME.match(artifact.name)
    if not r.check(bool(m) and artifact.is_file(), "artifact name and file", artifact.name):
        sys.exit(1)
    arch, kind = m.group("arch"), m.group("kind")
    r.check(m.group("version") == args.version, "version in file name", f"{m.group('version')} (csproj {args.version})")
    expected_lists = sorted(p.name for p in (ROOT / "src/Cypher.Logic/Language/Data").glob("*.words.gz"))

    check_checksum(r, artifact)

    temp = Path(tempfile.mkdtemp(prefix="cypher-verify-"))
    try:
        if kind == ".zip":
            with zipfile.ZipFile(artifact) as zf:
                r.check(zf.testzip() is None, "zip CRCs")
                tops = {n.split("/")[0] for n in zf.namelist()}
                r.check(tops == {"Cypher"}, "zip has one top folder 'Cypher'", ", ".join(sorted(tops)))
                safe_extract(zf, temp)
            check_app(r, temp / "Cypher", arch, args.version, expected_lists)
            check_no_stub(r, temp, ["Cypher/Cypher.exe"])
        else:
            data = artifact.read_bytes()
            info = pe_info(data)
            if r.check(info is not None, "Setup.exe is a PE file"):
                r.check(info["machine"] == MACHINE[arch], "Setup.exe architecture", MACHINE_NAMES.get(info["machine"], hex(info["machine"])))
                v = info["version"] or {}
                r.check(v.get("ProductVersion") == args.version, "Setup.exe product version", str(v.get("ProductVersion")))
                r.check(v.get("ProductName") == "Cypher", "Setup.exe product name", str(v.get("ProductName")))
                print(f"  (Setup.exe version resource: {v})")
            payload, detail = setup_payload(data)
            if r.check(payload is not None, "Setup.exe carries a package", detail):
                nupkg = temp / "package.nupkg"
                nupkg.write_bytes(payload)
                with zipfile.ZipFile(nupkg) as zf:
                    r.check(zf.testzip() is None, "package CRCs")
                    safe_extract(zf, temp / "package")
                nupkg.unlink()
                app = check_package(r, temp / "package", arch, args.version)
                check_app(r, app, arch, args.version, expected_lists,
                          velopack_files=("sq.version", "Squirrel.exe"))
                check_no_stub(r, temp / "package", ["lib/app/Cypher.exe", "lib/app/Squirrel.exe"])
        scan_for_identity(r, temp, [artifact])
    finally:
        if args.keep:
            print(f"  (unpacked into {temp})")
        else:
            shutil.rmtree(temp)  # the temporary folder this run created, nothing else

    print(f"{'OK' if r.failures == 0 else 'FAILED'}: {artifact.name}, {r.failures} failure(s)")
    sys.exit(0 if r.failures == 0 else 1)


if __name__ == "__main__":
    main()
