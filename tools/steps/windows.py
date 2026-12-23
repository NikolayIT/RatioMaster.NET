"""Steps for Windows."""

import json
import subprocess
import time
from pathlib import Path

import screen
from stage import NAME, Problem, expect
from steps.everywhere import A_MOMENT, AT_MOST

UI = Path(__file__).resolve().parent.parent / "ui.ps1"
SESSION = json.dumps({"version": 2, "torrents": []})


def ui(program, *steps):
    """Uses the windows of the program with ui.ps1, and gets its answers."""
    command = ["pwsh", "-NoProfile", "-File", UI, str(program.pid), *steps]
    result = subprocess.run(command, capture_output=True, encoding="utf-8", timeout=120)
    if result.returncode != 0:
        raise Problem(result.stderr.strip())
    return [json.loads(line) for line in result.stdout.splitlines()]


def exit_in_tray(program, tries=5):
    """Chooses Exit in the menu of the icon. The menu closes when the window of another program comes to the front."""
    try:
        ui(program, "tray", "wait:700", "invoke:MenuItem~Exit")
    except Problem:
        if tries == 1:
            raise
        exit_in_tray(program, tries - 1)


def signing_out(stage):
    """The program lets Windows shut down, also with "Close to tray" on, and says goodbye to the trackers before (issue #58)."""
    stage.write_settings(closeToTray=True, minimizeToTray=True)
    program = stage.start(stage.torrent("one.iso"), stage.torrent("two.iso"))
    stage.wait_for_events(program, started=2)
    time.sleep(A_MOMENT)
    seconds = program.end_with_session()
    expect(seconds < 5, f"It took {seconds:.1f} seconds, and Windows does not wait longer than five.")
    stage.expect_events(started=2, stopped=2)
    stage.expect_names("one.iso", "two.iso")


def signing_out_slowly(stage):
    """With a tracker that does not answer it takes no longer than the five seconds Windows waits."""
    program = stage.start(stage.torrent("one.iso"))
    stage.wait_for_events(program, started=1)
    time.sleep(A_MOMENT)
    stage.tracker.orders = {"silent": True, "only": "stopped"}
    seconds = program.end_with_session()
    expect(seconds < 5, f"It took {seconds:.1f} seconds, and Windows does not wait longer than five.")
    stage.expect_events(started=1, stopped=1)
    stage.expect_names("one.iso")


def tray(stage):
    """Closed to the tray, the program goes on. Starting it again brings the window back, and Exit in the tray ends it."""
    stage.write_settings(closeToTray=True, minimizeToTray=True)
    program = stage.start(stage.torrent("one.iso"))
    stage.wait_for_events(program, started=1)
    program.wait_until_shown()
    time.sleep(A_MOMENT)
    for _ in range(2):
        screen.close(program.windows()[0])
        program.wait_for(lambda: not program.windows(), "the window is in the tray")
        time.sleep(1)
        stage.expect_events(started=1)
        stage.start().wait_for_end()
        program.wait_until_shown()
    screen.close(program.windows()[0])
    program.wait_for(lambda: not program.windows(), "the window is in the tray")
    exit_in_tray(program)
    program.wait_for_end()
    stage.expect_events(started=1, stopped=1)


def exit_with_dialog(stage):
    """Exit in the tray ends the program also while a dialog is open, and no other dialog comes up in its last seconds."""
    stage.write_settings(closeToTray=True, minimizeToTray=True)
    sessions = [stage.folder / "one.session", stage.folder / "two.session"]
    for session in sessions:
        session.write_text(SESSION, encoding="utf-8")
    program = stage.start(stage.torrent("one.iso"), *sessions)
    stage.wait_for_events(program, started=1)
    program.wait_for(lambda: len(program.windows()) == 2, "the program asks about the first session")
    time.sleep(A_MOMENT)
    stage.tracker.orders = {"silent": True, "only": "stopped"}
    exit_in_tray(program)
    stage.wait_for_events(program, stopped=1)
    time.sleep(1)
    expect(not program.windows(), f"There is still this on the screen: {[window.title for window in program.windows()]}.")
    seconds = program.wait_for_end()
    expect(seconds < AT_MOST, f"The program needed {seconds:.1f} seconds to end.")


def columns(stage):
    """A column is as wide as it was dragged, the others stay as they are, and the next start has the same widths."""
    program = stage.start(stage.torrent("one.iso"))
    before, after = ui(program, "wait-for:HeaderItem~Status", "columns", "drag:Status|60", "drag:Client|-30", "columns")
    stage.take_picture(program, "dragged")
    program.end()
    changes = {name: after[name][1] - before[name][1] for name in before}
    wanted = {"Status": 60, "Client": -30}

    # The widths are whole numbers before the scaling of the screen, and it rounds the edges.
    expect(all(abs(change - wanted.get(name, 0)) <= 2 for name, change in changes.items()), f"The widths changed by {changes}.")
    program = stage.start()
    again = ui(program, "wait-for:HeaderItem~Status", "columns")[0]
    program.end()
    expect(again == after, f"The columns were {after} and are {again} at the next start.")


STEPS = [signing_out, signing_out_slowly, tray, exit_with_dialog, columns]
