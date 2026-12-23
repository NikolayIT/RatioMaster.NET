# Tools for testing with the real program

The tests in `src` open no window and end no program. These tools do. They need Python 3.10 or later and nothing else, and
`ui.ps1` needs PowerShell 7.

| Tool | What it is for |
|---|---|
| `round.py` | Does with the program what people do with it, and checks how it takes that. |
| `measure.py` | Measures the processor time, the memory and the open files of the program while it has many torrents. |
| `compare_packages.py` | Names what is different between the packages of two versions. |
| `tracker.py` | A tracker on this computer that does what it is told: answer slowly, with an error, or not at all. |
| `torrents.py` | Makes .torrent files with nothing real behind them. |
| `ui.ps1` | Uses the windows of a running program on Windows from the command line, without the mouse. |

## The round

```
python3 tools/round.py <the program>
```

The program is a published one, one of a release, or one that a build has put into `src/RatioMaster.App/bin`. The round opens
torrents, starts the program twice, ends it in every way there is, gives it damaged files and a tracker that does not answer,
and does what is special about each system. It takes about a minute, and its windows open and close on the screen meanwhile.
`--help` lists the steps, `--pictures <folder>` puts pictures of the windows into a folder, and names after the program take
only those steps. On a Linux without a screen, `xvfb-run --auto-servernum` before the command makes one.

On a Mac it also uses the menu bar, the Dock and the keyboard, so nobody else can use the Mac for those ten minutes. It needs the
bundle, `RatioMaster.NET.app`, and the terminal has to be allowed to control the computer: System Settings, Privacy & Security,
Accessibility.

The workflow `round.yml` does all this on GitHub's machines, one for each of the six packages, with those of a release or those
that the release workflow has built when it was started by hand. Its pictures are attached to the run:

```
gh workflow run round.yml -f packages=v1.4.0
gh workflow run round.yml -f packages=<the number of the run>
```

Every step has a temporary folder for the settings and the session, torrents that were made for it, and a tracker of its own.
So your own settings and torrents are left alone, and nothing is sent to the internet: what the program asks for there, such as
the check for a new version, goes to that tracker, which refuses it. Versions before 1.4 cannot be told to use another folder.
The round reads the version from the file of the program and refuses them.

A step is a function in `steps/` that gets a `Stage` (see `stage.py`) and raises a `Problem`. Break the program on purpose once
to see that a new step notices.

## By hand

The same can be done by hand, for what a round cannot judge:

```
python3 tools/torrents.py torrents http://127.0.0.1:18099/announce "first one.iso" "second one.iso"
python3 tools/tracker.py 18099 requests.jsonl orders.json
```

and, in another terminal, the program with `RATIOMASTER_CONFIG_DIR` set to a folder with this `settings.json`, as the website
counts every check for a new version:

```json
{ "checkForUpdatesOnStartup": false }
```
