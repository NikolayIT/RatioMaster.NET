"""What the files for the systems have in common."""

import struct
import zlib
from typing import NamedTuple


class Window(NamedTuple):
    handle: int
    title: str
    width: int
    height: int


def largest_first(windows):
    return sorted(windows, key=lambda window: -window.width * window.height)


def write_png(path, width, height, pixels, stride):
    """Writes pixels of four bytes, blue, green, red and one that does not matter, with this many bytes in a line."""
    lines = bytearray()
    for y in range(height):
        line = pixels[y * stride : y * stride + width * 4]
        colours = bytearray(width * 3)
        colours[0::3], colours[1::3], colours[2::3] = line[2::4], line[1::4], line[0::4]
        lines += b"\0" + colours

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    head = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    with open(path, "wb") as file:
        file.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", head) + chunk(b"IDAT", zlib.compress(bytes(lines), 6)) + chunk(b"IEND", b""))
