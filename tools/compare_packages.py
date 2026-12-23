#!/usr/bin/env python3
"""Compares the packages of two versions, to see what is in the new ones that was not in the old ones, or is missing there.

    python3 tools/compare_packages.py <folder with the old packages> <folder with the new ones>

It looks for .zip and .tar.gz files with the same names in both, also in folders in them, as they are downloaded from a release
(gh release download) and from a run of the release workflow (gh run download). It names every file that is in only one of two
packages, has other rights, or has changed its size by more than a tenth, and ends with 1 if there is one.
"""

import argparse
import stat
import sys
import tarfile
import zipfile
from pathlib import Path

MUCH = 0.1


def find_packages(folder):
    return {path.name: path for pattern in ("*.zip", "*.tar.gz") for path in sorted(Path(folder).rglob(pattern))}


def read(package):
    """Gets the rights and the size of everything in a package."""
    if package.suffix == ".zip":
        with zipfile.ZipFile(package) as file:
            entries = [(entry.filename.rstrip("/"), entry.external_attr >> 16, entry.file_size) for entry in file.infolist()]
    else:
        with tarfile.open(package) as file:
            entries = [(entry.name, entry.mode, entry.size) for entry in file.getmembers()]
    return {name: (oct(stat.S_IMODE(mode)), size) for name, mode, size in entries}


def compare(old, new):
    """Names what is different between two packages."""
    for name in sorted(old.keys() | new.keys()):
        if name not in new:
            yield f"{name} is not there any more"
        elif name not in old:
            yield f"{name} is new, with {new[name][1]:,} bytes"
        else:
            (old_rights, old_size), (new_rights, new_size) = old[name], new[name]
            if old_rights != new_rights:
                yield f"{name} has the rights {new_rights} and not {old_rights}"
            if abs(new_size - old_size) > MUCH * old_size:
                yield f"{name} has {new_size:,} bytes and not {old_size:,}"


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("old", type=Path)
    parser.add_argument("new", type=Path)
    options = parser.parse_args()
    old, new = find_packages(options.old), find_packages(options.new)
    for folder, packages in ((options.old, old), (options.new, new)):
        if not packages:
            parser.error(f"There are no packages in {folder}.")
    different = False
    for name in sorted(old.keys() | new.keys()):
        if name in old and name in new:
            differences = list(compare(read(old[name]), read(new[name])))
        else:
            differences = [f"only in {options.old if name in old else options.new}"]
        print(f"{name}:" if differences else f"{name}: the same files")
        for difference in differences:
            print(f"  {difference}")
        different |= bool(differences)
    return 1 if different else 0


if __name__ == "__main__":
    sys.exit(main())
