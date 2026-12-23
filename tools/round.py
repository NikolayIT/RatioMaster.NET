#!/usr/bin/env python3
"""Does with the real program what people do with it, and checks how it takes that: opening files, starting it twice, ending it
in several ways, a tracker that does not answer, damaged files, and what is special about each system.

    python3 tools/round.py <the program> [<step>...]

The program is a published one, one of a release, or one that a build has put into src/RatioMaster.App/bin. Its windows open on
the screen and close again. It has settings and torrents of its own, and a tracker on this computer.
"""

import argparse
import signal
import sys
import time
import traceback
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from stage import NotHere, Problem, Stage, find_executable, refuse_old_version
from steps import everywhere


def steps_here():
    modules = [everywhere]
    if sys.platform == "win32":
        from steps import windows

        modules += [windows]
    elif sys.platform == "darwin":
        from steps import mac, signals

        modules += [signals, mac]
    else:
        from steps import linux, signals

        modules += [signals, linux]
    return {step.__name__.replace("_", "-"): step for module in modules for step in module.STEPS}


def take(name, step, executable, pictures):
    """Takes one step, and gets what went wrong, or nothing."""
    started = time.monotonic()
    result, problem = "ok", None
    try:
        with Stage(executable, pictures, name) as stage:
            try:
                step(stage)
                stage.check(updates=getattr(step, "updates", 0))
            except Exception:
                for program in stage.programs:
                    if program.is_running():
                        stage.take_picture(program, "problem")
                raise
    except NotHere as reason:
        result = f"not here: {reason}"
    except Problem as error:
        result = problem = f"FAILED: {error}"
    except Exception:
        result = problem = f"FAILED: {traceback.format_exc()}"
    print(f"{name:18} {time.monotonic() - started:5.1f} s  {result}", flush=True)
    return problem


def main():
    steps = steps_here()
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter, epilog="\n".join(
        ["The steps:", *(f"  {name:18} {step.__doc__}" for name, step in steps.items())]))
    parser.add_argument("program")
    parser.add_argument("steps", nargs="*", metavar="step", help="without this all of them")
    parser.add_argument("--at-once", type=int, default=3, metavar="NUMBER", help="how many steps to take at the same time; without this 3")
    parser.add_argument("--pictures", type=Path, metavar="FOLDER", help="where to put pictures of the windows")
    options = parser.parse_args()
    unknown = [name for name in options.steps if name not in steps]
    if unknown:
        parser.error(f"There is no step {unknown[0]}. There are {', '.join(steps)}.")
    try:
        executable = find_executable(options.program)
        version = refuse_old_version(executable)
    except (OSError, ValueError) as error:
        parser.error(str(error))
    if options.pictures:
        options.pictures.mkdir(parents=True, exist_ok=True)

    # A script that was started in the background ignores Ctrl+C, and what it starts does so as well.
    signal.signal(signal.SIGINT, signal.default_int_handler)

    print(f"RatioMaster.NET {'.'.join(map(str, version))}: {executable}")
    chosen = [(name, step) for name, step in steps.items() if name in (options.steps or steps)]
    alone = [item for item in chosen if getattr(item[1], "alone", False)]
    together = [item for item in chosen if item not in alone]
    with ThreadPoolExecutor(options.at_once) as pool:
        problems = list(pool.map(lambda item: take(*item, executable, options.pictures), together))
    problems += [take(*item, executable, options.pictures) for item in alone]
    failed = sum(problem is not None for problem in problems)
    print(f"{failed} of {len(problems)} steps failed." if failed else f"Everything is as it should be after {len(problems)} steps.")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
