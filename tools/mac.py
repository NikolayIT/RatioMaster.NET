"""Uses the program on a Mac as its user does: with the menu bar, the Dock, the keyboard and the mouse, by System Events. The
terminal this runs in needs the permission for the accessibility features (System Settings, Privacy & Security), and nobody can
use the Mac meanwhile.
"""

import os
import subprocess
import time
from contextlib import contextmanager

from stage import NAME, NotHere, Problem, Program, expect

RETURN = 36
ESCAPE = 53

# The Dock cannot be asked while it is starting, and a window not while it moves to the Dock or to a screen of its own.
PATIENCE = 20

# Types of events: 5 moves the mouse, 1 presses its button, 2 lets go of it. The second field of an event counts the clicks.
DOUBLE_CLICK = """
ObjC.import('CoreGraphics');
function run([x, y]) {
  for (const [type, clicks] of [[5, 0], [1, 1], [2, 1], [1, 2], [2, 2]]) {
    const event = $.CGEventCreateMouseEvent($(), type, $.CGPointMake(Number(x), Number(y)), 0);
    if (clicks) $.CGEventSetIntegerValueField(event, 1, clicks);
    $.CGEventPost(0, event);
    delay(0.05);
  }
}
"""


def ask(script, patience=0):
    """Runs a line of AppleScript, and gets the answer. With patience it tries again for so many seconds when there is none."""
    end = time.monotonic() + patience
    while True:
        result = subprocess.run(["osascript", "-e", script], capture_output=True, encoding="utf-8", timeout=60)
        if result.returncode == 0:
            return result.stdout.strip()
        if time.monotonic() > end:
            raise Problem(f"{script}: {result.stderr.strip()}")
        time.sleep(0.5)


def tell_system(script, patience=PATIENCE):
    return ask(f'tell application "System Events" to {script}', patience)


@contextmanager
def stopped_dock():
    """Keeps the Dock from answering, as it does on a slow Mac. A window that goes to the full screen waits for it."""
    subprocess.run(["pkill", "-STOP", "-x", "Dock"], check=True)
    try:
        yield
    finally:
        subprocess.run(["pkill", "-CONT", "-x", "Dock"], check=True)


def processes_of(executable):
    lines = subprocess.run(["ps", "-axo", "pid=,comm="], capture_output=True, encoding="utf-8", check=True).stdout.splitlines()
    return [int(process) for process, path in (line.split(maxsplit=1) for line in lines) if path == str(executable)]


class App(Program):
    """The program, started as a double click on it does, or on a torrent."""

    def __init__(self, stage, *files):
        self.stage = stage
        self.bundle = stage.executable.parents[2]
        if self.bundle.suffix != ".app":
            raise NotHere("this needs the bundle, RatioMaster.NET.app")
        if processes_of(stage.executable):
            raise NotHere("the program is running already")
        self.open(*files, variables=stage.variables())
        end = time.monotonic() + 120
        while not (found := processes_of(stage.executable)):
            expect(time.monotonic() < end, "The program has not started within two minutes.")
            time.sleep(0.1)
        self.pid = found[0]
        stage.programs.append(self)
        self.expect_windows(NAME, only=False)

    def open(self, *files, variables=()):
        """Opens files with the program, or the program itself. When it is running, that brings it to the front."""
        environment = [part for name in variables for part in ("--env", f"{name}={variables[name]}")]
        subprocess.run(["open", *environment, "-a", self.bundle, *files], check=True, timeout=120)

    def is_running(self):
        try:
            os.kill(self.pid, 0)
        except ProcessLookupError:
            return False
        return True

    def wait_for_end(self, seconds=30):
        started = time.monotonic()
        while self.is_running():
            expect(time.monotonic() - started < seconds, f"The program did not end within {seconds} seconds.")
            time.sleep(0.02)
        return time.monotonic() - started

    def kill(self):
        if self.is_running():
            os.kill(self.pid, 9)

    def how_it_ended(self):
        return "by itself"

    def read_output(self):
        return ""

    def tell(self, script, patience=PATIENCE):
        return tell_system(f"tell (first process whose unix id is {self.pid}) to {script}", patience)

    def begin(self, script):
        """Starts something that is answered at its end only, and gets what waits for that."""
        line = f'tell application "System Events" to tell (first process whose unix id is {self.pid}) to {script}'
        return subprocess.Popen(["osascript", "-e", line], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    def names(self):
        """The titles of its windows, the one in front first."""
        return [name for name in self.tell("get name of every window").split(", ") if name]

    def expect_windows(self, *names, only=True):
        """Waits until these windows are open, the one in front first, and no others if there are to be only these."""
        found = []

        def are_there():
            found[:] = self.names()
            return found == list(names) if only else set(names) <= set(found)

        self.wait_for(are_there, lambda: f"it has the windows {list(names)}, not {found}", seconds=20)

    def expect_in_front(self, title):
        """A moment later, a dialog is still in front of the window and has the keyboard."""
        time.sleep(1.5)
        self.expect_windows(title, NAME)
        focused = self.tell('get name of value of attribute "AXFocusedWindow"')
        front = tell_system("get name of first process whose frontmost is true")
        expect(focused == title, f"The keyboard goes to {focused} and not to {title}.")
        expect(front == NAME, f"{front} is the program in front.")

    def wait_until_in_front(self):
        """Every key goes to the program in front, and Command+Q must not end the browser of whoever runs this."""
        front = "get unix id of first process whose frontmost is true"
        self.wait_for(lambda: tell_system(front) == str(self.pid), "it is in front", seconds=20)

    def press(self, key, modifier="command down"):
        self.wait_until_in_front()
        tell_system(f'keystroke "{key}" using {modifier}', patience=0)

    def press_key(self, code):
        self.wait_until_in_front()
        tell_system(f"key code {code}", patience=0)

    def escape(self):
        self.press_key(ESCAPE)

    def click_button(self, kind):
        self.tell(f'click (first button of window "{NAME}" whose subrole is "{kind}")')

    def attribute(self, name):
        return self.tell(f'get value of attribute "{name}" of window "{NAME}"')

    def wait_for_attribute(self, name, value):
        self.wait_for(lambda: self.attribute(name) == value, f"{name} of the window is {value}", seconds=20)

    def place(self):
        """The left and upper edge, the width and the height of the window."""
        return [int(number) for number in self.tell(f'get {{position, size}} of window "{NAME}"').split(", ")]

    def expect_place(self, place, tolerance=0):
        """Waits until the window is there, with an edge that may be some pixels away."""

        def is_there():
            return all(abs(now - wanted) <= tolerance for now, wanted in zip(self.place(), place))

        self.wait_for(is_there, lambda: f"the window is at {place} and not at {self.place()}", seconds=20)

    def minimize(self):
        self.click_button("AXMinimizeButton")
        self.wait_for_attribute("AXMinimized", "true")
        time.sleep(1)

    def enter_full_screen(self, wait=0):
        """Goes to the full screen, and takes as many seconds longer for it as it is told to."""
        script = f'set value of attribute "AXFullScreen" of window "{NAME}" to true'
        if wait:
            with stopped_dock():
                entering = self.begin(script)
                time.sleep(wait)
            entering.wait(60)
        else:
            self.tell(script)
        self.wait_for_attribute("AXFullScreen", "true")

        # The move to a screen of its own takes a while.
        time.sleep(3)

    def zoom(self):
        """Double-clicks the title bar."""
        left, top, width, _ = self.place()
        subprocess.run(["osascript", "-l", "JavaScript", "-e", DOUBLE_CLICK, str(left + width // 2), str(top + 14)], check=True, timeout=60)

    def click_in_dock(self):
        tell_system(f'tell process "Dock" to click (first UI element of list 1 whose name is "{NAME}")')

    def click_picture_in_dock(self):
        tell_system('tell process "Dock" to click (first UI element of list 1 whose subrole is "AXMinimizedWindowDockItem")')

    def has_file_picker(self):
        return self.tell(f'exists sheet 1 of window "{NAME}"') == "true"

    def open_file_picker(self, key="o"):
        """Opens the one for torrents, or with "s" the one that asks where to save the session."""
        self.press(key, "control down")
        self.wait_for(self.has_file_picker, "the file picker is there", seconds=20)

    def choose_file(self, path):
        """Chooses a file in the open picker: Command+Shift+G lets everybody write a path, and Return goes there."""
        time.sleep(1)
        self.press("g", "{command down, shift down}")
        time.sleep(2)
        tell_system(f'keystroke "{path}"', patience=0)
        time.sleep(1.5)
        self.press_key(RETURN)
        time.sleep(2)
        self.close_file_picker()

    def close_file_picker(self):
        """Presses Open or Save, whichever it has."""
        self.press_key(RETURN)
        self.wait_for(lambda: not self.has_file_picker(), "the file picker is closed", seconds=20)

    def profile(self):
        """What the program does in three seconds, as the profiler of the system sees it."""
        file = self.stage.folder / "profile.txt"
        subprocess.run(["sample", str(self.pid), "3", "-file", file], check=True, capture_output=True, timeout=90)
        return file.read_text(encoding="utf-8", errors="replace")

    def quit(self):
        """Presses Command+Q, and gets how many seconds the program took to end."""
        self.press("q")
        return self.wait_for_end()

    def log_out(self):
        """Sends what the system sends to every program when its user logs out, and gets how many seconds the program took."""
        started = time.monotonic()
        ask(f'tell application "{self.bundle}" to «event aevtquit» given «class why?»:«constant ****rlgo»')
        self.wait_for_end()
        return time.monotonic() - started
