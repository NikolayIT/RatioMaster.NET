"""Steps for every system."""

import time

from stage import expect

# In this time the torrents have downloaded something.
A_MOMENT = 2.5

# How long the program waits for the goodbyes of its torrents when it ends is five seconds; the rest is for a slow computer.
AT_MOST = 9


def files(stage):
    """Torrents on the command line are added and announced, and say goodbye to the tracker when the program is closed."""
    names = ["first one.iso", "второй.iso"]
    program = stage.start(*map(stage.torrent, names))
    stage.wait_for_events(program, started=2)
    program.wait_until_shown()
    time.sleep(A_MOMENT)
    stage.take_picture(program, "running")
    program.end()
    stage.expect_events(started=2, stopped=2)
    stage.expect_names(*names)
    progress = [torrent["settings"]["finishedPercent"] for torrent in stage.session()]
    expect(min(progress) > 0, f"The session does not have what was downloaded: {progress} percent.")


def second_start(stage):
    """Started a second time, the program hands its files to the one that is running, and ends."""
    first = stage.start(stage.torrent("one.iso"))
    stage.wait_for_events(first, started=1)
    second = stage.start(stage.torrent("two.iso"))
    stage.wait_for_events(first, started=2)
    second.wait_for_end()
    time.sleep(A_MOMENT)
    expect(first.is_running(), "The first one has ended as well.")
    first.end()
    stage.expect_events(started=2, stopped=2)
    stage.expect_names("one.iso", "two.iso")


def next_start(stage):
    """The next start has the torrents again, as they were, and starts none of them."""
    names = ["one.iso", "two.iso"]
    program = stage.start(*map(stage.torrent, names))
    stage.wait_for_events(program, started=2)
    time.sleep(A_MOMENT)
    program.end()
    before = stage.session()
    stage.expect_names(*names)
    program = stage.start()
    program.wait_until_shown()
    time.sleep(A_MOMENT)
    stage.take_picture(program, "session")
    program.end()
    stage.expect_events(started=2, stopped=2)
    expect(stage.session() == before, f"The session was {before} and is {stage.session()} now.")


def broken_session(stage):
    """A session that cannot be read is kept beside the new one, and the program works."""
    broken = b'{"version": 2, "torrents": [{"name": "half of a fi'
    stage.session_file.write_bytes(broken)
    program = stage.start(stage.torrent("one.iso"))
    stage.wait_for_events(program, started=1)
    program.wait_until_shown()
    time.sleep(A_MOMENT)
    stage.take_picture(program, "notice")
    program.end()
    copy = stage.config / "last-session.json.broken"
    expect(copy.exists() and copy.read_bytes() == broken, "The broken session is lost.")
    stage.expect_names("one.iso")


def broken_settings(stage):
    """Settings that cannot be read are kept beside the new ones, and the program works with the default ones."""
    broken = b'{"language": "en", "checkForUpdatesOnStartup": fal'
    stage.settings_file.write_bytes(broken)
    program = stage.start()
    program.wait_until_shown()
    time.sleep(A_MOMENT)
    stage.take_picture(program, "notice")
    program.end_with_session()
    copy = stage.config / "settings.json.broken"
    expect(copy.exists() and copy.read_bytes() == broken, "The broken settings are lost.")
    expect(stage.settings()["window"]["width"] > 0, "The new settings have no place for the window.")


# The default settings have the check for a new version on. The tracker refuses to pass it on.
broken_settings.updates = 1


def not_torrents(stage):
    """A damaged file, one that is not there and an empty folder do not keep the torrent beside them from being added."""
    damaged, empty = stage.folder / "damaged.torrent", stage.folder / "empty"
    damaged.write_bytes(b"d8:announce3:abc")
    empty.mkdir()
    program = stage.start(damaged, stage.folder / "gone.torrent", empty, stage.torrent("one.iso"))
    stage.wait_for_events(program, started=1)
    program.wait_until_shown()
    time.sleep(A_MOMENT)
    stage.take_picture(program, "notices")
    program.end()
    stage.expect_events(started=1, stopped=1)
    stage.expect_names("one.iso")


def slow_tracker(stage):
    """A tracker that does not answer the goodbye holds up the end of the program for a few seconds only."""
    program = stage.start(stage.torrent("one.iso"), stage.torrent("two.iso"))
    stage.wait_for_events(program, started=2)
    program.wait_until_shown()
    time.sleep(A_MOMENT)
    stage.tracker.orders = {"silent": True, "only": "stopped"}
    seconds = program.end()
    expect(seconds < AT_MOST, f"The program needed {seconds:.1f} seconds to end.")
    stage.expect_events(started=2, stopped=2)
    progress = [torrent["settings"]["finishedPercent"] for torrent in stage.session()]
    expect(min(progress) > 0, f"The session does not have what was downloaded: {progress} percent.")


def killed(stage):
    """After a crash or a power cut the torrents are there again."""
    names = ["one.iso", "two.iso"]
    program = stage.start(*map(stage.torrent, names))
    stage.wait_for_events(program, started=2)
    time.sleep(A_MOMENT)
    program.kill()
    program = stage.start()
    program.wait_until_shown()
    program.end()
    stage.expect_events(started=2)
    stage.expect_names(*names)


def many(stage):
    """All 300 torrents of a folder are announced, and all of them say goodbye in the few seconds the program has for it."""
    folder = stage.folder / "many"
    folder.mkdir()
    for number in range(300):
        stage.torrent(f"number {number:03}.iso", folder)
    program = stage.start(folder)
    stage.wait_for_events(program, started=300)
    program.wait_until_shown()
    time.sleep(A_MOMENT)
    stage.take_picture(program, "running")
    seconds = program.end()
    stage.expect_events(started=300, stopped=300)
    expect(seconds < AT_MOST, f"The program needed {seconds:.1f} seconds to end.")
    expect(len(stage.session()) == 300, f"The session has {len(stage.session())} torrents.")


STEPS = [files, second_start, next_start, broken_session, broken_settings, not_torrents, slow_tracker, killed, many]
