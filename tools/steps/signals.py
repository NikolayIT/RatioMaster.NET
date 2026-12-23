"""Steps for Linux and macOS: the signals that end a program, and folders it may not write to."""

import os
import signal
import time

from stage import NotHere, expect
from steps.everywhere import A_MOMENT


def ctrl_c(stage):
    """Ctrl+C in the terminal the program was started from ends it as closing its window does."""
    end_with(stage, signal.SIGINT)


def closed_terminal(stage):
    """Closing that terminal does so as well."""
    end_with(stage, signal.SIGHUP)


def end_with(stage, number):
    program = stage.start(stage.torrent("one.iso"))
    stage.wait_for_events(program, started=1)
    time.sleep(A_MOMENT)
    program.send(number)
    program.wait_for_end()
    stage.expect_events(started=1, stopped=1)
    stage.expect_names("one.iso")


def nohup(stage):
    """Started with nohup, the program goes on when its terminal is closed."""
    program = stage.start(stage.torrent("one.iso"), wrapper=["nohup"])
    stage.wait_for_events(program, started=1)
    program.send(signal.SIGHUP)
    time.sleep(A_MOMENT)
    expect(program.is_running(), "The program has ended.")
    program.end()
    stage.expect_events(started=1, stopped=1)


def second_signal(stage):
    """While the program waits for the answers to its goodbyes, a second signal ends it at once."""
    program = stage.start(stage.torrent("one.iso"))
    stage.wait_for_events(program, started=1)
    time.sleep(A_MOMENT)
    stage.tracker.orders = {"silent": True, "only": "stopped"}
    program.send(signal.SIGTERM)
    stage.wait_for_events(program, stopped=1)
    program.send(signal.SIGTERM)
    seconds = program.wait_for_end(code=-signal.SIGTERM)
    expect(seconds < 1, f"The program ended only {seconds:.1f} seconds later.")
    stage.expect_names("one.iso")


def read_only_folder(stage):
    """Where the program may not save its settings and torrents, it works all the same."""
    if os.geteuid() == 0:
        raise NotHere("root may write everywhere")
    stage.config.chmod(0o500)
    try:
        program = stage.start(stage.torrent("one.iso"))
        stage.wait_for_events(program, started=1)
        program.wait_until_shown()
        time.sleep(A_MOMENT)
        stage.take_picture(program, "notice")
        program.end()
        stage.expect_events(started=1, stopped=1)
    finally:
        stage.config.chmod(0o700)


STEPS = [ctrl_c, closed_terminal, nohup, second_signal, read_only_folder]
