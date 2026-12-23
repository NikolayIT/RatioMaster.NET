"""The windows of a program on macOS, by CoreGraphics. For the titles and the pictures, the terminal this runs in needs the
permission to record the screen (System Settings, Privacy & Security).
"""

import ctypes
import subprocess
from ctypes import byref, c_bool, c_char_p, c_double, c_int, c_int64, c_long, c_uint32, c_void_p

from .window import Window, largest_first

ON_SCREEN_ONLY = 1
WITHOUT_DESKTOP = 16
SIGNED_64 = 4
UTF_8 = 0x08000100

FRAMEWORKS = "/System/Library/Frameworks/{0}.framework/{0}"
foundation = ctypes.CDLL(FRAMEWORKS.format("CoreFoundation"))
graphics = ctypes.CDLL(FRAMEWORKS.format("CoreGraphics"))

foundation.CFArrayGetCount.argtypes = [c_void_p]
foundation.CFArrayGetCount.restype = c_long
foundation.CFArrayGetValueAtIndex.argtypes = [c_void_p, c_long]
foundation.CFArrayGetValueAtIndex.restype = c_void_p
foundation.CFDictionaryGetValue.argtypes = [c_void_p, c_void_p]
foundation.CFDictionaryGetValue.restype = c_void_p
foundation.CFNumberGetValue.argtypes = [c_void_p, c_int, c_void_p]
foundation.CFNumberGetValue.restype = c_bool
foundation.CFStringGetCString.argtypes = [c_void_p, c_char_p, c_long, c_uint32]
foundation.CFStringGetCString.restype = c_bool
foundation.CFRelease.argtypes = [c_void_p]
graphics.CGWindowListCopyWindowInfo.argtypes = [c_uint32, c_uint32]
graphics.CGWindowListCopyWindowInfo.restype = c_void_p
graphics.CGRectMakeWithDictionaryRepresentation.argtypes = [c_void_p, c_void_p]
graphics.CGRectMakeWithDictionaryRepresentation.restype = c_bool


def value_of(entry, name):
    return foundation.CFDictionaryGetValue(entry, c_void_p.in_dll(graphics, name))


def number_of(entry, name):
    number, value = c_int64(), value_of(entry, name)
    if value:
        foundation.CFNumberGetValue(value, SIGNED_64, byref(number))
    return number.value


def windows_of(process):
    found = []
    entries = graphics.CGWindowListCopyWindowInfo(ON_SCREEN_ONLY | WITHOUT_DESKTOP, 0)
    if not entries:
        return found
    for index in range(foundation.CFArrayGetCount(entries)):
        entry = foundation.CFArrayGetValueAtIndex(entries, index)

        # What is not on the layer 0 is no window but a menu, or the icon in the menu bar.
        if number_of(entry, "kCGWindowOwnerPID") == process and number_of(entry, "kCGWindowLayer") == 0:
            place = (c_double * 4)()
            graphics.CGRectMakeWithDictionaryRepresentation(value_of(entry, "kCGWindowBounds"), place)
            title, name = ctypes.create_string_buffer(300), value_of(entry, "kCGWindowName")
            if name:
                foundation.CFStringGetCString(name, title, 300, UTF_8)
            handle = number_of(entry, "kCGWindowNumber")
            found.append(Window(handle, title.value.decode("utf-8", "replace"), int(place[2]), int(place[3])))
    foundation.CFRelease(entries)
    return largest_first(found)


def take_picture(window, path):
    subprocess.run(["screencapture", "-x", "-o", f"-l{window.handle}", str(path)], check=True, timeout=60)
