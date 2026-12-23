"""The windows of a program on Windows, by user32."""

import ctypes
from ctypes import wintypes

from .window import Window, largest_first, write_png

WM_CLOSE = 0x0010
WM_QUERYENDSESSION = 0x0011
WM_ENDSESSION = 0x0016
ENDSESSION_LOGOFF = -0x80000000
PW_RENDERFULLCONTENT = 2
PER_MONITOR_AWARE = ctypes.c_void_p(-4)

user32 = ctypes.WinDLL("user32")
gdi32 = ctypes.WinDLL("gdi32")
visit = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

user32.EnumWindows.argtypes = [visit, wintypes.LPARAM]
user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
user32.IsWindow.argtypes = [wintypes.HWND]
user32.IsWindowVisible.argtypes = [wintypes.HWND]
user32.GetWindowTextW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
user32.GetWindowRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]
user32.PostMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
user32.SendMessageTimeoutW.argtypes = [
    wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM, wintypes.UINT, wintypes.UINT, ctypes.POINTER(ctypes.c_size_t),
]
user32.PrintWindow.argtypes = [wintypes.HWND, wintypes.HDC, wintypes.UINT]
user32.GetDC.argtypes = [wintypes.HWND]
user32.GetDC.restype = wintypes.HDC
user32.ReleaseDC.argtypes = [wintypes.HWND, wintypes.HDC]
user32.SetThreadDpiAwarenessContext.argtypes = [ctypes.c_void_p]
user32.SetThreadDpiAwarenessContext.restype = ctypes.c_void_p
gdi32.CreateCompatibleDC.argtypes = [wintypes.HDC]
gdi32.CreateCompatibleDC.restype = wintypes.HDC
gdi32.CreateCompatibleBitmap.argtypes = [wintypes.HDC, ctypes.c_int, ctypes.c_int]
gdi32.CreateCompatibleBitmap.restype = wintypes.HBITMAP
gdi32.SelectObject.argtypes = [wintypes.HDC, wintypes.HGDIOBJ]
gdi32.SelectObject.restype = wintypes.HGDIOBJ
gdi32.GetDIBits.argtypes = [
    wintypes.HDC, wintypes.HBITMAP, wintypes.UINT, wintypes.UINT, ctypes.c_void_p, ctypes.c_void_p, wintypes.UINT,
]
gdi32.DeleteObject.argtypes = [wintypes.HGDIOBJ]
gdi32.DeleteDC.argtypes = [wintypes.HDC]


def handles_of(process):
    """All windows of a process, also the hidden ones."""
    found = []

    @visit
    def look(handle, _):
        owner = wintypes.DWORD()
        user32.GetWindowThreadProcessId(handle, ctypes.byref(owner))
        if owner.value == process:
            found.append(handle)
        return True

    user32.EnumWindows(look, 0)
    return found


def windows_of(process):
    user32.SetThreadDpiAwarenessContext(PER_MONITOR_AWARE)
    found = []
    for handle in filter(user32.IsWindowVisible, handles_of(process)):
        title = ctypes.create_unicode_buffer(300)
        user32.GetWindowTextW(handle, title, 300)
        place = wintypes.RECT()
        user32.GetWindowRect(handle, ctypes.byref(place))
        found.append(Window(handle, title.value, place.right - place.left, place.bottom - place.top))
    return largest_first(found)


def close(window):
    user32.PostMessageW(window.handle, WM_CLOSE, 0, 0)


def end_session(process):
    """Sends all windows of a program what Windows sends them when somebody signs out: first the question whether it may, and
    then that it does. Gets False when one of them says no.
    """
    windows = handles_of(process)
    for window in windows:
        # The program ends as soon as one of them has agreed, and the others are gone.
        if not send(window, WM_QUERYENDSESSION, 0) and user32.IsWindow(window):
            return False
    for window in windows:
        send(window, WM_ENDSESSION, 1)
    return True


def send(window, message, first):
    result = ctypes.c_size_t()
    user32.SendMessageTimeoutW(window, message, first, ENDSESSION_LOGOFF, 0, 30000, ctypes.byref(result))
    return result.value


def take_picture(window, path):
    """The window draws itself for it, so it does not matter whether others are in front of it."""
    user32.SetThreadDpiAwarenessContext(PER_MONITOR_AWARE)
    width, height = window.width, window.height
    screen = user32.GetDC(None)
    memory = gdi32.CreateCompatibleDC(screen)
    bitmap = gdi32.CreateCompatibleBitmap(screen, width, height)
    before = gdi32.SelectObject(memory, bitmap)
    try:
        user32.PrintWindow(window.handle, memory, PW_RENDERFULLCONTENT)

        # BITMAPINFOHEADER: 32 bits a pixel, and a negative height for the first line first.
        head = (ctypes.c_int32 * 10)(40, width, -height, 1 | 32 << 16)
        pixels = ctypes.create_string_buffer(width * height * 4)
        gdi32.GetDIBits(memory, bitmap, 0, height, pixels, head, 0)
    finally:
        gdi32.SelectObject(memory, before)
        gdi32.DeleteObject(bitmap)
        gdi32.DeleteDC(memory)
        user32.ReleaseDC(None, screen)
    write_png(path, width, height, pixels.raw, width * 4)
