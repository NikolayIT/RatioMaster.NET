"""Steps for macOS. They use the keyboard and the Dock, so each has the screen for itself."""

import subprocess
import time
from pathlib import Path

from mac import App, tell_system
from stage import NAME, SETTINGS, expect
from steps.everywhere import A_MOMENT, AT_MOST

# A zoomed window ends at the Dock, which gets a little lower with every picture in it.
DOCK_CHANGES = 10

REPORTS = Path.home() / "Library" / "Logs" / "DiagnosticReports"

ABOUT = "About " + NAME
SETTINGS_DIALOG = "Settings"
ADD_DIALOG = "Add torrent"


def start(stage, *files):
    """Starts the program on a clean screen."""
    app = App(stage, *files)
    time.sleep(A_MOMENT)
    return app


def take_picture(stage, name):
    """A picture of the whole screen, with the menu bar and the Dock."""
    if stage.pictures:
        subprocess.run(["screencapture", "-x", stage.pictures / f"{stage.name} {name}.png"], check=True, timeout=60)


def slow_goodbye(stage):
    stage.tracker.orders = {"silent": True, "only": "stopped"}


def menu(stage):
    """The menu of the program has what every Mac program has there, and About and the settings open from it."""
    app = start(stage)
    bar = "menu 1 of menu bar item 2 of menu bar 1"
    items = [item for item in app.tell(f"get name of every menu item of {bar}").split(", ") if item != "missing value"]
    wanted = [ABOUT, "Settings...", "Services", "Hide " + NAME, "Hide Others", "Show All"]
    expect(items[:-1] == wanted and items[-1].startswith("Quit"), f"The menu has {items}.")
    app.tell(f'click menu item "{ABOUT}" of {bar}')
    app.expect_windows(ABOUT, NAME)
    take_picture(stage, "about")
    app.escape()
    app.expect_windows(NAME)
    app.press(",")
    app.expect_windows(SETTINGS_DIALOG, NAME)
    take_picture(stage, "settings")
    app.escape()
    app.expect_windows(NAME)
    app.quit()


def finder(stage):
    """Torrents opened in the Finder are added, whether the program is running or not."""
    names = ["one.iso", "two.iso", "three.iso"]
    first, *others = map(stage.torrent, names)
    app = start(stage, first)
    stage.wait_for_events(app, started=1)
    app.open(*others)
    stage.wait_for_events(app, started=3)
    time.sleep(A_MOMENT)
    take_picture(stage, "added")
    app.quit()
    stage.expect_events(started=3, stopped=3)
    saved = sorted(torrent["name"] for torrent in stage.session())
    expect(saved == sorted(names), f"The session has {saved}.")


def dock(stage):
    """A click in the Dock brings the window back where it was, after it was minimized and after it was closed."""
    app = start(stage, stage.torrent("one.iso"))
    stage.wait_for_events(app, started=1)
    place = app.place()
    for _ in range(2):
        app.minimize()
        app.click_picture_in_dock()
        app.wait_for_attribute("AXMinimized", "false")
        app.expect_place(place)
    take_picture(stage, "back from its picture")
    app.press("m")
    app.wait_for_attribute("AXMinimized", "true")
    time.sleep(1)
    app.click_in_dock()
    app.wait_for_attribute("AXMinimized", "false")
    app.press("w")
    app.expect_windows()
    time.sleep(1)
    stage.expect_events(started=1)
    app.click_in_dock()
    app.expect_windows(NAME)
    app.expect_place(place)
    app.quit()
    stage.expect_events(started=1, stopped=1)


def dialogs(stage):
    """An open dialog stays in front of the window and keeps the keyboard, whatever is clicked in the Dock or opened."""
    stage.write_settings(addTorrentsWithoutDialog=False)
    app = start(stage, stage.torrent("one.iso"))
    app.expect_in_front(ADD_DIALOG)
    app.click_in_dock()
    app.expect_in_front(ADD_DIALOG)
    tell_system('set frontmost of process "Finder" to true')
    time.sleep(1)
    app.click_in_dock()
    app.expect_in_front(ADD_DIALOG)
    take_picture(stage, "add")
    app.escape()
    app.expect_windows(NAME)
    app.press(",")
    app.expect_in_front(SETTINGS_DIALOG)
    app.click_in_dock()
    app.expect_in_front(SETTINGS_DIALOG)

    # A torrent that is opened meanwhile waits until the settings are closed.
    app.open(stage.torrent("two.iso"))
    app.expect_in_front(SETTINGS_DIALOG)
    app.escape()
    app.expect_in_front(ADD_DIALOG)
    app.escape()
    app.expect_windows(NAME)
    app.quit()


def hidden(stage):
    """Hidden with Command+H, the program comes back with a click in the Dock, also when a dialog is open."""
    app = start(stage)
    for dialog in (False, True):
        if dialog:
            app.press(",")
            app.expect_in_front(SETTINGS_DIALOG)
        for _ in range(3):
            app.press("h")
            app.wait_for(lambda: app.tell("get visible") == "false", "the program is hidden", seconds=20)
            time.sleep(1)
            app.click_in_dock()
            app.wait_for(lambda: app.tell("get visible") == "true", "the program is back", seconds=20)
            time.sleep(1)
    app.expect_in_front(SETTINGS_DIALOG)
    app.escape()
    app.expect_windows(NAME)
    app.quit()


def full_screen(stage):
    """Closed or ended in full screen, the window is at its old place when it comes back, and the next time."""
    app = start(stage)
    place = app.place()
    app.enter_full_screen()
    take_picture(stage, "full")
    app.press("w")
    app.expect_windows()
    time.sleep(1)
    app.click_in_dock()
    app.expect_windows(NAME)
    app.expect_place(place)
    app.enter_full_screen()
    app.quit()
    expect_saved(stage, zoomed=False)
    app = start(stage)
    app.expect_place(place)
    take_picture(stage, "next start")
    app.quit()


def slow_full_screen(stage):
    """Ended in full screen on a Mac that takes long to get there, the window has its old size the next time."""
    app = start(stage)
    app.enter_full_screen(wait=6)
    take_picture(stage, "full")
    app.quit()
    expect_saved(stage, zoomed=False)


def file_pickers(stage):
    """A chosen torrent is added, the session is saved in the chosen place, and a closed file picker does not go on working."""
    stage.write_settings(lastSessionDirectory=str(stage.folder))
    app = start(stage)
    app.open_file_picker()
    app.choose_file(stage.torrent("one.iso"))
    stage.wait_for_events(app, started=1)
    expect_rest(app)
    app.open_file_picker("s")
    time.sleep(1)
    take_picture(stage, "saving")
    app.close_file_picker()
    app.wait_for((stage.folder / "ratiomaster.session").exists, "the session is saved", seconds=20)
    expect_rest(app)
    app.quit()


def expect_rest(app):
    """The system went on arranging what was in a closed picker. For it, one that opens files is a special one that saves them."""
    time.sleep(A_MOMENT)
    expect("NSSavePanel" not in app.profile(), "The file picker goes on working after it was closed.")


def zoomed(stage):
    """A zoomed window is zoomed as well when it comes back from the Dock and the next time, and still has its old size."""
    app = start(stage)
    before = app.place()
    app.zoom()
    app.wait_for(lambda: app.place() != before, "the window is zoomed", seconds=20)
    time.sleep(1)
    large = app.place()
    app.minimize()
    app.click_picture_in_dock()
    app.expect_place(large, DOCK_CHANGES)
    app.quit()
    expect_saved(stage, zoomed=True)
    app = start(stage)
    app.expect_place(large, DOCK_CHANGES)
    take_picture(stage, "next start")
    app.zoom()
    app.expect_place(before)
    app.quit()
    expect_saved(stage, zoomed=False)


def expect_saved(stage, zoomed):
    saved = stage.settings()["window"]
    wanted = {**SETTINGS["window"], "isMaximized": zoomed}
    expect(saved == wanted, f"The saved window is {saved} and not {wanted}.")


def quit_slowly(stage, prepare):
    """Ends the program with Command+Q in the state that is prepared, with a tracker that does not answer the goodbye."""
    app = start(stage, stage.torrent("one.iso"))
    stage.wait_for_events(app, started=1)
    prepare(app)
    time.sleep(A_MOMENT)
    slow_goodbye(stage)
    seconds = app.quit()
    expect(seconds < AT_MOST, f"The program needed {seconds:.1f} seconds to end.")
    stage.expect_events(started=1, stopped=1)
    stage.expect_names("one.iso")
    expect_saved(stage, zoomed=False)


def quitting(stage):
    """Command+Q ends the program in a few seconds, also when a tracker does not answer the goodbye."""
    quit_slowly(stage, lambda app: None)


def quitting_with_dialog(stage):
    """The same while the settings are open."""

    def open_settings(app):
        app.press(",")
        app.expect_windows(SETTINGS_DIALOG, NAME)

    quit_slowly(stage, open_settings)


def quitting_with_file_picker(stage):
    """The same while the file picker is open."""
    quit_slowly(stage, App.open_file_picker)


def quitting_in_full_screen(stage):
    """The same in full screen. The next start has the window at its old place."""
    quit_slowly(stage, App.enter_full_screen)


def menu_bar_icon(stage):
    """Closed to the menu bar, the program goes on, and Exit in the menu of its icon there ends it."""
    app = start(stage, stage.torrent("one.iso"))
    stage.wait_for_events(app, started=1)
    app.press("w")
    app.expect_windows()
    icon = "menu bar item 1 of menu bar 2"

    # The click is over when the menu is closed again.
    opening = app.begin(f"click {icon}")
    time.sleep(2)
    take_picture(stage, "menu")
    app.tell(f"click last menu item of menu 1 of {icon}")
    app.wait_for_end()
    opening.wait(60)
    stage.expect_events(started=1, stopped=1)


def logging_out(stage):
    """The program lets its user log out, and says goodbye to the trackers before, also to one that does not answer."""
    for number, dialog in enumerate((False, True), 1):
        stage.tracker.orders = {}
        app = start(stage, stage.torrent(f"number {number}.iso"))
        stage.wait_for_events(app, started=number)
        if dialog:
            app.press(",")
            app.expect_windows(SETTINGS_DIALOG, NAME)
        time.sleep(A_MOMENT)
        slow_goodbye(stage)
        seconds = app.log_out()
        expect(seconds < 6, f"The program needed {seconds:.1f} seconds to end.")
        stage.expect_events(started=number, stopped=number)
        expect(len(stage.session()) == number, f"The session has {len(stage.session())} torrents.")


def crash_reports(stage):
    """The system has written no report about the program."""
    reports = [report.name for report in REPORTS.glob(f"{NAME}*")]
    expect(not reports, f"There are reports in {REPORTS}: {reports}.")


STEPS = [
    menu, finder, dock, dialogs, hidden, full_screen, slow_full_screen, zoomed, file_pickers, menu_bar_icon, quitting,
    quitting_with_dialog, quitting_with_file_picker, quitting_in_full_screen, logging_out, crash_reports,
]
for step in STEPS:
    step.alone = True
