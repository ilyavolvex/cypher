#!/usr/bin/env python3
"""Prints the embedded application manifest (RT_MANIFEST resource) of a Windows PE file.

Used by check.sh, so the manifest is read from the exe that ships, not trusted from the csproj.
Standard library only, because the Mac has no Windows resource tools. Exits 1 when the file
has no manifest resource.
"""
import struct
import sys

RT_MANIFEST = 24


def main(path: str) -> int:
    data = open(path, "rb").read()
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe:pe + 4] != b"PE\0\0":
        sys.exit(f"{path}: not a PE file")
    sections_count = struct.unpack_from("<H", data, pe + 6)[0]
    optional_size = struct.unpack_from("<H", data, pe + 20)[0]
    optional = pe + 24
    magic = struct.unpack_from("<H", data, optional)[0]
    # The data directory table starts later in PE32+ (64-bit) headers than in PE32.
    directories = optional + (112 if magic == 0x20B else 96)
    resource_rva = struct.unpack_from("<I", data, directories + 2 * 8)[0]
    if resource_rva == 0:
        return 1

    sections = []
    table = optional + optional_size
    for i in range(sections_count):
        virtual_size, virtual_address, raw_size, raw_pointer = struct.unpack_from("<IIII", data, table + i * 40 + 8)
        sections.append((virtual_address, max(virtual_size, raw_size), raw_pointer))

    def offset(rva: int) -> int:
        for start, size, raw in sections:
            if start <= rva < start + size:
                return raw + rva - start
        sys.exit(f"{path}: RVA {rva:#x} is outside every section")

    root = offset(resource_rva)

    def entries(directory: int):
        named, ids = struct.unpack_from("<HH", data, directory + 12)
        for i in range(named + ids):
            name, target = struct.unpack_from("<II", data, directory + 16 + i * 8)
            yield name, target

    # Resource tree: type, then name, then language. Only the manifest type is followed.
    for type_id, type_target in entries(root):
        if type_id != RT_MANIFEST or not type_target & 0x80000000:
            continue
        for _, name_target in entries(root + (type_target & 0x7FFFFFFF)):
            for _, leaf in entries(root + (name_target & 0x7FFFFFFF)):
                data_rva, size = struct.unpack_from("<II", data, root + leaf)
                start = offset(data_rva)
                sys.stdout.write(data[start:start + size].decode("utf-8-sig"))
                return 0
    return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1]))
