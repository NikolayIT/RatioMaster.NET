"""What a program has on the screen. Each system has a file here with the same functions:

    windows_of(process)          its windows that can be seen, the largest first
    take_picture(window, path)   writes a picture of one, a PNG file
    close(window)                asks one to close, as the button in its corner does; on macOS only the accessibility
                                 features can do that (see steps/mac.py)
    end_session(process)         on Windows: tells the program that somebody signs out

They use nothing but Python and what comes with the system, and neither the mouse nor the keyboard.
"""

import sys

if sys.platform == "win32":
    from .windows import close, end_session, take_picture, windows_of
elif sys.platform == "darwin":
    from .mac import take_picture, windows_of
else:
    from .x11 import close, take_picture, windows_of
