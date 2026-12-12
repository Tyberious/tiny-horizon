"""Verify two local flash dumps before installing Tiny Horizon. Never opens a port."""
import argparse
import hashlib
from pathlib import Path
import struct

APP = 0xEC0000
SIZE = 0x120000
TABLE = 0x8000
ENTRY = struct.Struct("<HBBII16sI")


def check(first, second, build):
    if first.samefile(second):
        raise ValueError("Use two independent reads of the same board")
    original = first.read_bytes()
    if len(original) != 0x1000000 or original != second.read_bytes():
        raise ValueError("Expected identical 16 MiB backups")
    if original[0] != 0xE9 or original[12:14] != b"\x09\x00" or original[3] >> 4 != 4:
        raise ValueError("Expected a 16 MiB ESP32-S3 bootloader at 0")
    table = original[TABLE:TABLE+4096]
    factory = False
    for offset in range(0, 0xC00, ENTRY.size):
        magic, kind, sub, start, size, name, flags = ENTRY.unpack_from(table, offset)
        if magic == 0xEBEB:
            if table[offset+16:offset+32] != hashlib.md5(table[:offset]).digest():
                raise ValueError("Factory partition table checksum mismatch")
            break
        if magic != 0x50AA or start < 0x9000 or not size or start+size > APP or flags:
            raise ValueError("Unsupported factory partition, flags or overlap")
        if kind == sub == 0 and original[start] == 0xE9:
            factory = b"ESP32-S3-Touch-LCD-3.49-Factory" in original[start+80:start+112]
    else:
        raise ValueError("Missing partition table checksum")
    if not factory or original[APP:].count(255) != len(original)-APP:
        raise ValueError("Expected the Waveshare factory app and a blank flash tail")

    image = (build / "Horizon.ino.bin").read_bytes()
    if not 32 < len(image) <= SIZE or image[0] != 0xE9 or image[12:14] != b"\x09\x00":
        raise ValueError("Invalid or oversized ESP32-S3 app")
    new = (build / "Horizon.ino.partitions.bin").read_bytes()
    expected = [(0, 0, APP, SIZE), (1, 2, 0xFE0000, 0x6000), (1, 3, 0xFF0000, 0x10000)]
    if len(new) != 3072 or new[96:98] != b"\xeb\xeb" or new[112:128] != hashlib.md5(new[:96]).digest():
        raise ValueError("Unexpected build partition table or checksum")
    for i, fields in enumerate(expected):
        entry = ENTRY.unpack_from(new, i*ENTRY.size)
        if entry[0] != 0x50AA or entry[1:5] != fields or entry[-1]:
            raise ValueError("Build does not use the supplied partitions.csv")
    return table, hashlib.sha256(original).hexdigest()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("first", type=Path)
    parser.add_argument("second", type=Path)
    parser.add_argument("build", type=Path)
    args = parser.parse_args()
    try:
        table, digest = check(args.first, args.second, args.build)
        destination = args.first.with_name("factory-table.bin")
        if destination.exists():
            if destination.read_bytes() != table:
                raise ValueError("Existing factory-table.bin belongs to a different layout")
        else:
            with destination.open("xb") as output:
                output.write(table)
    except (ValueError, OSError) as exc:
        parser.error(str(exc))
    print("Backups match. SHA-256", digest)
    print("Layout verified. Recovery table:", destination)
    print("Confirm V2, device identity, secure boot off and flash encryption off before writing.")
