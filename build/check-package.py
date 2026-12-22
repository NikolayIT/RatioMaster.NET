#!/usr/bin/env python3
"""Starts a finished package as a user would and checks that the program in it works, on Windows, Linux and macOS:

    python3 build/check-package.py <the package, or the program itself> [<file for a picture of the screen>]

The program gets a folder of its own for the settings, a torrent, and a tracker on this computer. It has to open its window,
announce the torrent, say goodbye to the tracker when it is asked to quit, save the session, and end by itself.
"""

import hashlib
import http.server
import json
import os
import shutil
import signal
import subprocess
import sys
import tempfile
import threading
import time
from pathlib import Path

START_SECONDS = 120
QUIT_SECONDS = 60


def bencode(value):
    if isinstance(value, int):
        return b"i%de" % value
    if isinstance(value, dict):
        return b"d" + b"".join(bencode(key) + bencode(value[key]) for key in sorted(value)) + b"e"
    data = value if isinstance(value, bytes) else value.encode()
    return b"%d:%s" % (len(data), data)


class Tracker(http.server.ThreadingHTTPServer):
    """Answers announces and remembers their events, and whether it was asked for the seeders and leechers."""

    def __init__(self):
        super().__init__(("127.0.0.1", 0), Answer)
        self.events = []
        self.scraped = False
        self.url = f"http://127.0.0.1:{self.server_port}/announce"
        threading.Thread(target=self.serve_forever, daemon=True).start()


class Answer(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path.startswith("/announce?"):
            query = dict(part.partition("=")[::2] for part in self.path.partition("?")[2].split("&"))
            self.server.events.append(query.get("event", "update"))
            body = bencode({"interval": 1800, "complete": 5, "incomplete": 7, "peers": b""})
        else:
            self.server.scraped = True
            body = bencode({"files": {}})
        self.send_response(200)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


def unpack(package, folder):
    """Unpacks it with what a user of this system has, and returns the path of the program."""
    if sys.platform == "win32":
        shutil.unpack_archive(package, folder)
        return folder / "RatioMaster.NET.exe"
    if sys.platform == "darwin":
        subprocess.run(["ditto", "-x", "-k", package, folder], check=True)
        bundle = folder / "RatioMaster.NET.app"
        subprocess.run(["codesign", "--verify", "--strict", "--verbose", bundle], check=True)
        return bundle / "Contents" / "MacOS" / "RatioMaster.NET"
    subprocess.run(["tar", "-xzf", package, "-C", folder], check=True)
    return folder / "RatioMaster.NET" / "RatioMaster.NET"


def write_torrent(path, tracker):
    piece = 4 * 1024 * 1024
    pieces = 256
    hashes = b"".join(hashlib.sha1(b"%d" % number).digest() for number in range(pieces))
    info = {"length": piece * pieces, "name": path.stem, "piece length": piece, "pieces": hashes}
    path.write_bytes(bencode({"announce": tracker, "info": info}))


def fail(program, problem):
    program.kill()
    sys.exit(problem)


def wait_for(condition, seconds, what, program):
    end = time.monotonic() + seconds
    while not condition():
        if program.poll() is not None:
            sys.exit(f"The program ended with code {program.returncode} before this happened: {what}.")
        if time.monotonic() > end:
            fail(program, f"This did not happen within {seconds} seconds: {what}.")
        time.sleep(0.1)


def windows_of(process):
    """The titles of the visible windows of a process, by handle. Only on Windows."""
    import ctypes
    from ctypes import wintypes

    user32 = ctypes.windll.user32
    found = {}

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def look(window, _):
        owner = wintypes.DWORD()
        user32.GetWindowThreadProcessId(window, ctypes.byref(owner))
        if owner.value == process and user32.IsWindowVisible(window):
            title = ctypes.create_unicode_buffer(200)
            user32.GetWindowTextW(window, title, 200)
            found[window] = title.value
        return True

    user32.EnumWindows(look, 0)
    return found


def ask_to_quit(program):
    if sys.platform != "win32":
        program.send_signal(signal.SIGTERM)
        return
    import ctypes

    WM_CLOSE = 0x0010
    windows = [window for window, title in windows_of(program.pid).items() if title == "RatioMaster.NET"]
    if not windows:
        fail(program, "The program has no window.")
    ctypes.windll.user32.PostMessageW(windows[0], WM_CLOSE, 0, 0)


def take_picture(path):
    if sys.platform == "win32":
        script = (
            "Add-Type -AssemblyName System.Windows.Forms, System.Drawing;"
            "$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds;"
            "$p = New-Object System.Drawing.Bitmap $b.Width, $b.Height;"
            "[System.Drawing.Graphics]::FromImage($p).CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size);"
            f"$p.Save('{path}')"
        )
        command = ["powershell", "-NoProfile", "-Command", script]
    elif sys.platform == "darwin":
        command = ["screencapture", "-x", str(path)]
    else:
        command = ["import", "-window", "root", str(path)]
    try:
        subprocess.run(command, check=True, timeout=60)
    except (OSError, subprocess.SubprocessError) as error:
        # Only for people to look at: the program can be fine all the same.
        print(f"No picture: {error}")


def main():
    executable = Path(sys.argv[1]).resolve()
    picture = Path(sys.argv[2]).resolve() if len(sys.argv) > 2 else None
    with tempfile.TemporaryDirectory(prefix="check package ", ignore_cleanup_errors=True) as folder:
        if executable.name.endswith((".zip", ".tar.gz")):
            unpacked = Path(folder, "unpacked")
            unpacked.mkdir()
            executable = unpack(executable, unpacked)
        config = Path(folder, "config")
        config.mkdir()
        settings = {
            "language": "en",
            "checkForUpdatesOnStartup": False,
            "addTorrentsWithoutDialog": True,
            "startTorrentsImmediately": True,
            "minimizeToTray": False,
            "closeToTray": False,
            "window": {"x": 40, "y": 40, "width": 900, "height": 560},
        }
        Path(config, "settings.json").write_text(json.dumps(settings), encoding="utf-8")
        tracker = Tracker()
        torrent = Path(folder, "Check it.torrent")
        write_torrent(torrent, tracker.url)

        started = time.monotonic()
        program = subprocess.Popen([executable, torrent], env={**os.environ, "RATIOMASTER_CONFIG_DIR": str(config)})

        # The program asks for the seeders and leechers once it has the answer to the announce.
        wait_for(lambda: tracker.scraped, START_SECONDS, "the torrent is announced", program)
        print(f"The torrent was announced after {time.monotonic() - started:.1f} seconds.")

        # What goes wrong while the window opens shows by now.
        time.sleep(5)
        if program.poll() is not None:
            sys.exit(f"The program ended by itself with code {program.returncode}.")
        if tracker.events != ["started"]:
            fail(program, f"The tracker got these events: {tracker.events}.")
        if picture:
            take_picture(picture)

        ask_to_quit(program)
        asked = time.monotonic()
        try:
            code = program.wait(QUIT_SECONDS)
        except subprocess.TimeoutExpired:
            fail(program, f"The program did not end within {QUIT_SECONDS} seconds.")
        print(f"It ended {time.monotonic() - asked:.1f} seconds after it was asked to, with code {code}.")

        problems = []
        if code != 0:
            problems.append(f"The code it ended with is {code}.")
        if tracker.events != ["started", "stopped"]:
            problems.append(f"The tracker got these events: {tracker.events}.")
        session = json.loads(Path(config, "last-session.json").read_text(encoding="utf-8"))
        if [entry["name"] for entry in session["torrents"]] != [torrent.stem]:
            problems.append(f"The session has these torrents: {session['torrents']}.")
        elif session["torrents"][0]["settings"]["finishedPercent"] <= 0:
            problems.append("The session does not have what was downloaded until the program was asked to quit.")
        errors = Path(config, "errors.log")
        if errors.exists():
            problems.append(errors.read_text(encoding="utf-8"))
        if problems:
            sys.exit("\n".join(problems))
        print("Everything is as it should be.")


if __name__ == "__main__":
    main()
