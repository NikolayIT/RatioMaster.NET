"""Starts the real program on a stage of its own: with settings in a temporary folder, made torrents, and a tracker on this
computer. Every test with the program goes through here, so that none of them touches the settings and the torrents of whoever
runs it, and nothing is sent to the internet.
"""

import json
import mmap
import os
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import time
from pathlib import Path

import screen
from torrents import write_torrent
from tracker import Tracker

NAME = "RatioMaster.NET"

# The versions before it do not know RATIOMASTER_CONFIG_DIR: they would load the torrents of whoever runs the test.
FIRST_VERSION = (1, 4)

SETTINGS = {
    "language": "en",
    "checkForUpdatesOnStartup": False,
    "addTorrentsWithoutDialog": True,
    "startTorrentsImmediately": True,
    "window": {"x": 40, "y": 60, "width": 940, "height": 600},
    # With a port for the peers, the firewalls of Windows and macOS ask whether it may be open.
    "defaultTorrentSettings": {"useTcpListener": False},
}
if sys.platform != "darwin":
    # Closing the window ends the program. On a Mac nothing here closes it but the steps for the menu bar.
    SETTINGS |= {"minimizeToTray": False, "closeToTray": False}

PROXIES = ("http_proxy", "https_proxy", "all_proxy", "no_proxy")


class Problem(Exception):
    """Something is not as it should be."""


class NotHere(Exception):
    """This computer cannot do the test."""


def expect(condition, problem):
    if not condition:
        raise Problem(problem)


def find_executable(path):
    """Gets the program itself from its path, from that of its folder, or from that of the bundle on a Mac."""
    path = Path(path).resolve()
    for place in (path, path / (NAME + ".exe"), path / NAME, path / "Contents" / "MacOS" / NAME):
        if place.is_file():
            return place
    raise FileNotFoundError(f"{path} is not the program, and there is none in it.")


def version_of(executable):
    """Reads which version a program is, without starting it. One that is not published has the list of its parts beside it."""
    parts = executable.parent / (NAME + ".deps.json")
    with open(parts if parts.exists() else executable, "rb") as file:
        with mmap.mmap(file.fileno(), 0, access=mmap.ACCESS_READ) as data:
            found = re.search(rb'"RatioMaster\.NET/(\d+)\.(\d+)\.(\d+)', data)
            return tuple(map(int, found.groups())) if found else None


def refuse_old_version(executable):
    version = version_of(executable)
    if version is None:
        raise ValueError(f"{executable} does not say which version it is.")
    if version < FIRST_VERSION:
        raise ValueError(
            f"{executable} is version {'.'.join(map(str, version))}. Versions before 1.4 cannot be tested like this: they would"
            " work with the settings and torrents of the one who tests."
        )
    return version


class Stage:
    """A temporary folder with settings and torrents, and a tracker. What was started on it ends with it."""

    def __init__(self, executable, pictures=None, name=""):
        self.executable = executable
        self.pictures = pictures
        self.name = name

        # Many people have a space in the path of their folder.
        self.folder = Path(tempfile.mkdtemp(prefix="ratiomaster test ")).resolve()
        self.config = self.folder / "config"
        self.config.mkdir()
        self.settings_file = self.config / "settings.json"
        self.session_file = self.config / "last-session.json"
        self.tracker = Tracker()
        self.programs = []
        self.write_settings()

    def __enter__(self):
        return self

    def __exit__(self, *_):
        for program in self.programs:
            program.kill()
        self.tracker.shutdown()
        self.tracker.server_close()
        shutil.rmtree(self.folder, ignore_errors=True)

    def write_settings(self, **settings):
        """Writes the settings for the tests, with these changes."""
        self.settings_file.write_text(json.dumps({**SETTINGS, **settings}), encoding="utf-8")

    def settings(self):
        return json.loads(self.settings_file.read_text(encoding="utf-8"))

    def session(self):
        """Gets the torrents of the session that the program has saved."""
        return json.loads(self.session_file.read_text(encoding="utf-8"))["torrents"]

    def torrent(self, name, folder=None):
        """Makes a torrent of the tracker, and gets the path of its file."""
        return write_torrent(folder or self.folder, name, self.tracker.url)

    def folder_of_torrents(self, count):
        """Makes a folder with so many torrents, and gets its path."""
        folder = self.folder / "many"
        folder.mkdir()
        for number in range(1, count + 1):
            self.torrent(f"number {number:04}.iso", folder)
        return folder

    def variables(self):
        """What the program wants from the internet goes to the tracker, which refuses it and remembers that it was asked."""
        proxy = {"http_proxy": self.tracker.address, "https_proxy": self.tracker.address}
        return {**proxy, "RATIOMASTER_CONFIG_DIR": str(self.config)}

    def start(self, *arguments, wrapper=(), **environment):
        """Starts the program, through another one if there is a wrapper, and does not wait for anything."""
        command = [*wrapper, self.executable, *arguments]
        usual = {name: value for name, value in os.environ.items() if name.lower() not in PROXIES}
        output = self.folder / f"output {len(self.programs)}.txt"
        program = Program(command, {**usual, **self.variables(), **environment}, self.folder, output)
        self.programs.append(program)
        return program

    def wait_for_events(self, program, **events):
        """Waits until the tracker has had at least so many announces with these events."""
        program.wait_for(
            lambda: all(self.tracker.events().get(event, 0) >= count for event, count in events.items()),
            lambda: f"the tracker has had {events}, not only {self.tracker.events()}",
        )

    def expect_events(self, **events):
        expect(self.tracker.events() == events, f"The tracker had {self.tracker.events()} and not {events}.")

    def expect_names(self, *names):
        saved = [torrent["name"] for torrent in self.session()]
        expect(saved == list(names), f"The session has {saved} and not {list(names)}.")

    def take_picture(self, program, name):
        """Takes a picture of the largest window for people to look at, if there is a folder for them."""
        windows = screen.windows_of(program.pid) if self.pictures else []
        if windows:
            screen.take_picture(windows[0], self.pictures / f"{self.name} {name}.png")

    def check(self, updates=0):
        """Looks for what must not be there after any test."""
        errors = self.config / "errors.log"
        expect(not errors.exists(), f"The program has written an errors.log: {errors.read_text('utf-8') if errors.exists() else ''}")
        asked = self.tracker.elsewhere
        expect(len(asked) == updates, f"The program asked for {asked}, and that should have been {updates} addresses.")


class Program:
    """The program while it runs."""

    def __init__(self, command, environment, folder, output):
        self.output = output
        with open(output, "wb") as file:
            self.process = subprocess.Popen(
                [str(part) for part in command], env=environment, cwd=folder, stdin=subprocess.DEVNULL, stdout=file, stderr=file
            )
        self.pid = self.process.pid

    def is_running(self):
        return self.process.poll() is None

    def windows(self):
        return screen.windows_of(self.pid)

    def wait_for(self, condition, what, seconds=120):
        """Waits for something the program does. The text says what, for the problem when it does not. The first start of a new
        program can take a minute: the system looks for viruses in it.
        """
        end = time.monotonic() + seconds
        while not condition():
            what_now = what() if callable(what) else what
            if not self.is_running():
                raise Problem(f"The program ended {self.how_it_ended()} before {what_now}. {self.read_output()}")
            if time.monotonic() > end:
                raise Problem(f"It took more than {seconds} seconds until {what_now}.")
            time.sleep(0.05)

    def wait_until_shown(self, title=NAME):
        self.wait_for(lambda: any(window.title == title for window in self.windows()), f"the window {title} is there")

    def send(self, number):
        os.kill(self.pid, number)

    def end(self):
        """Ends the program as people do, and gets how many seconds it took."""
        if sys.platform == "win32":
            self.wait_until_shown()
            screen.close(next(window for window in self.windows() if window.title == NAME))
        else:
            self.send(signal.SIGTERM)
        return self.wait_for_end()

    def end_with_session(self):
        """Ends the program as the system does when somebody signs out or shuts down, and gets how many seconds it took."""
        if sys.platform != "win32":
            return self.end()
        started = time.monotonic()
        expect(screen.end_session(self.pid), "The program does not let Windows go on.")
        self.wait_for_end()
        return time.monotonic() - started

    def wait_for_end(self, seconds=30, code=0):
        started = time.monotonic()
        while self.is_running():
            if time.monotonic() - started > seconds:
                raise Problem(f"The program did not end within {seconds} seconds.")
            time.sleep(0.02)
        ended_with = self.process.returncode
        expect(ended_with == code, f"The program ended with code {ended_with} and not {code}. {self.read_output()}")
        return time.monotonic() - started

    def kill(self):
        if self.is_running():
            self.process.kill()
            self.process.wait()

    def how_it_ended(self):
        return f"with code {self.process.returncode}"

    def read_output(self):
        text = self.output.read_text(encoding="utf-8", errors="replace").strip()
        return f"It said: {text}" if text else ""
