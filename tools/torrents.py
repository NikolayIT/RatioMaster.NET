#!/usr/bin/env python3
"""Makes .torrent files with nothing real behind them:

    python3 tools/torrents.py <folder> <announce address> <name>...
    python3 tools/torrents.py <folder> <announce address> --many <number>

For example, with the tracker of tracker.py on port 18099:

    python3 tools/torrents.py /tmp/torrents http://127.0.0.1:18099/announce "alpha one.iso" "beta two.iso"
"""

import argparse
import hashlib
from pathlib import Path

LENGTH = 700_000_000
PIECES = 4


def bencode(value):
    if isinstance(value, int):
        return b"i%de" % value
    if isinstance(value, dict):
        return b"d" + b"".join(bencode(key) + bencode(value[key]) for key in sorted(value)) + b"e"
    if isinstance(value, list):
        return b"l" + b"".join(bencode(item) for item in value) + b"e"
    data = value if isinstance(value, bytes) else value.encode()
    return b"%d:%s" % (len(data), data)


def write_torrent(folder, name, announce, length=LENGTH):
    """Writes "<name>.torrent" and returns its path. It has few pieces, whose hashes are made up, so the file is small."""
    piece = 16 * 1024
    while piece * PIECES < length:
        piece *= 2
    count = -(-length // piece)
    hashes = b"".join(hashlib.sha1(f"{name} {number}".encode()).digest() for number in range(count))
    path = Path(folder, name + ".torrent")
    path.write_bytes(bencode({"announce": announce, "info": {"length": length, "name": name, "piece length": piece, "pieces": hashes}}))
    return path


def main():
    parser = argparse.ArgumentParser(description="Makes .torrent files with nothing real behind them.")
    parser.add_argument("folder", type=Path)
    parser.add_argument("announce", help="the address of the tracker")
    parser.add_argument("names", nargs="*")
    parser.add_argument("--many", type=int, default=0, metavar="NUMBER", help="as many torrents with numbers for names")
    parser.add_argument("--length", type=int, default=LENGTH, help="the size of what a torrent is said to have, in bytes")
    options = parser.parse_args()
    names = options.names + [f"number {number:04}.iso" for number in range(1, options.many + 1)]
    options.folder.mkdir(parents=True, exist_ok=True)
    for name in names:
        write_torrent(options.folder, name, options.announce, options.length)
    print(f"{len(names)} torrents in {options.folder}")


if __name__ == "__main__":
    main()
