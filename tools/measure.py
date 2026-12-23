#!/usr/bin/env python3
"""Measures what the program needs while it has many torrents and nobody touches it.

    python3 tools/measure.py <the program>... [--torrents 300] [--seconds 50]

Every ten seconds it writes how much of one processor core the program has used since the last line, how much memory it has for
itself, and how many handles (on Windows) or files it has open. What only ever goes up is a leak. With two programs, the last
release and the next one, it measures one after the other.
"""

import argparse
import ctypes
import os
import subprocess
import sys
import time
from pathlib import Path
from typing import NamedTuple

from stage import Problem, Stage, find_executable, refuse_old_version

EVERY = 10


class Usage(NamedTuple):
    """What a process has used: seconds of the processor since its start, bytes of memory, handles or open files."""

    seconds: float
    memory: int
    handles: int


def usage_on_windows(process):
    from ctypes import wintypes

    class Memory(ctypes.Structure):
        """PROCESS_MEMORY_COUNTERS_EX, of which only the first and the last field are needed."""

        _fields_ = [("size", wintypes.DWORD), ("faults", wintypes.DWORD), ("others", ctypes.c_size_t * 8), ("private", ctypes.c_size_t)]

    query_limited_information = 0x1000
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel32.OpenProcess.restype = wintypes.HANDLE
    kernel32.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(ctypes.c_uint64)] * 4
    kernel32.K32GetProcessMemoryInfo.argtypes = [wintypes.HANDLE, ctypes.POINTER(Memory), wintypes.DWORD]
    kernel32.GetProcessHandleCount.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
    kernel32.CloseHandle.argtypes = [wintypes.HANDLE]
    handle = kernel32.OpenProcess(query_limited_information, False, process)
    if not handle:
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        created, ended, system, user = (ctypes.c_uint64() for _ in range(4))
        memory = Memory(ctypes.sizeof(Memory))
        handles = wintypes.DWORD()
        for worked in (
            kernel32.GetProcessTimes(handle, created, ended, system, user),
            kernel32.K32GetProcessMemoryInfo(handle, memory, memory.size),
            kernel32.GetProcessHandleCount(handle, handles),
        ):
            if not worked:
                raise ctypes.WinError(ctypes.get_last_error())
        return Usage((system.value + user.value) / 1e7, memory.private, handles.value)
    finally:
        kernel32.CloseHandle(handle)


def usage_on_linux(process):
    folder = Path("/proc", str(process))

    # The name of the program is in brackets and may have spaces, so the fields are counted from the bracket after it.
    fields = (folder / "stat").read_text().rpartition(")")[2].split()
    status = dict(line.split(":", 1) for line in (folder / "status").read_text().splitlines())
    seconds = (int(fields[11]) + int(fields[12])) / os.sysconf("SC_CLK_TCK")
    return Usage(seconds, int(status["RssAnon"].split()[0]) * 1024, len(list((folder / "fd").iterdir())))


def usage_on_mac(process):
    command = ["ps", "-o", "time=,rss=", "-p", str(process)]
    used, memory = subprocess.run(command, capture_output=True, encoding="utf-8", check=True).stdout.split()
    seconds = 0.0
    for part in used.split(":"):
        seconds = seconds * 60 + float(part)
    list_files, size_of_entry = 1, 8
    entries = ctypes.create_string_buffer(size_of_entry * 10_000)
    system = ctypes.CDLL("/usr/lib/libSystem.B.dylib")
    length = system.proc_pidinfo(process, list_files, ctypes.c_uint64(0), entries, len(entries))
    return Usage(seconds, int(memory) * 1024, length // size_of_entry)


usage_of = {"win32": usage_on_windows, "darwin": usage_on_mac}.get(sys.platform, usage_on_linux)


def measure(executable, torrents, seconds):
    with Stage(executable) as stage:
        folder = stage.folder_of_torrents(torrents)
        started = time.monotonic()
        program = stage.start(folder)
        stage.wait_for_events(program, started=torrents)
        print(f"  {torrents} torrents were announced after {time.monotonic() - started:.1f} s")
        started = now = time.monotonic()
        usage = usage_of(program.pid)
        while now - started < seconds:
            time.sleep(EVERY)
            before, then = usage, now
            usage, now = usage_of(program.pid), time.monotonic()
            core = 100 * (usage.seconds - before.seconds) / (now - then)
            print(f"  {now - started:5.0f} s  {core:5.1f} % of a core  {usage.memory / 2**20:6.0f} MB  {usage.handles} handles", flush=True)
        print(f"  ended after {program.end():.1f} s")
        stage.expect_events(started=torrents, stopped=torrents)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("programs", nargs="+", metavar="program")
    parser.add_argument("--torrents", type=int, default=300, metavar="NUMBER", help="how many torrents it has; without this 300")
    parser.add_argument("--seconds", type=int, default=50, metavar="NUMBER", help="how long to measure each; without this 50")
    options = parser.parse_args()
    try:
        executables = [find_executable(program) for program in options.programs]
        versions = [refuse_old_version(executable) for executable in executables]
    except (OSError, ValueError) as error:
        parser.error(str(error))
    for executable, version in zip(executables, versions):
        print(f"RatioMaster.NET {'.'.join(map(str, version))}: {executable}")
        try:
            measure(executable, options.torrents, options.seconds)
        except Problem as problem:
            print(f"  FAILED: {problem}")
            return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
