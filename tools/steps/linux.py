"""Steps for Linux."""

import shutil
import subprocess
import time

import screen
from stage import NAME, NotHere, expect
from steps.everywhere import A_MOMENT

# In a namespace of its own, where it is root, the program finds empty files in the place of the ICU libraries.
HIDE_ICU = """
for library in $(ldconfig -p | sed -n 's/.*libicu.* => //p'); do
    mount --bind /dev/null "$library" || exit 99
done
exec "$@"
"""
WITHOUT_ICU = ["unshare", "--mount", "--map-root-user", "sh", "-c", HIDE_ICU, "sh"]

# dbus-run-session starts the program as a process of its own. This says which one.
WITH_BUS = ["dbus-run-session", "--", "sh", "-c", 'echo $$ > process.txt; exec "$@"', "sh"]


def closed_window(stage):
    """The button that closes the window ends the program: not every desktop has a tray to come back from."""
    program = stage.start(stage.torrent("one.iso"))
    stage.wait_for_events(program, started=1)
    program.wait_until_shown()
    time.sleep(A_MOMENT)
    screen.close(next(window for window in program.windows() if window.title == NAME))
    program.wait_for_end()
    stage.expect_events(started=1, stopped=1)
    stage.expect_names("one.iso")


def no_icu(stage):
    """Without the ICU libraries the program starts with the variable that .NET has for it, in any language (issue #62)."""
    if subprocess.run([*WITHOUT_ICU, "true"], stderr=subprocess.DEVNULL).returncode != 0:
        raise NotHere("the libraries cannot be hidden without the rights for it")
    without_variable = stage.start(wrapper=WITHOUT_ICU)
    expect(without_variable.process.wait(60) != 0, "The program has found the libraries, so this shows nothing.")
    stage.write_settings(language="ar")
    program = stage.start(stage.torrent("one.iso"), wrapper=WITHOUT_ICU, DOTNET_SYSTEM_GLOBALIZATION_INVARIANT="1")
    stage.wait_for_events(program, started=1)
    program.wait_until_shown()
    time.sleep(A_MOMENT)
    stage.take_picture(program, "arabic")
    program.end()
    stage.expect_events(started=1, stopped=1)


def session_bus(stage):
    """With a session bus, over which the program gets its icon in the tray and the colours of the desktop."""
    if not shutil.which("dbus-run-session"):
        raise NotHere("there is no dbus-run-session")
    program = stage.start(stage.torrent("one.iso"), wrapper=WITH_BUS)
    stage.wait_for_events(program, started=1)
    program.pid = int((stage.folder / "process.txt").read_text())
    program.wait_until_shown()
    time.sleep(A_MOMENT)
    program.end()
    stage.expect_events(started=1, stopped=1)


STEPS = [closed_window, no_icu, session_bus]
