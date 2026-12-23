"""The windows of a program on Linux, by Xlib. A desktop with Wayland shows the program through Xwayland, which is an X server
as well.
"""

import ctypes
from ctypes import POINTER, byref, c_char_p, c_int, c_long, c_ubyte, c_uint, c_ulong, c_void_p

from .window import Window, largest_first, write_png

IS_VIEWABLE = 2
Z_PIXMAP = 2
ALL_PLANES = 0xFFFFFFFF
CLIENT_MESSAGE = 33


class Attributes(ctypes.Structure):
    _fields_ = [
        ("x", c_int), ("y", c_int), ("width", c_int), ("height", c_int), ("border_width", c_int), ("depth", c_int),
        ("visual", c_void_p), ("root", c_ulong), ("window_class", c_int), ("bit_gravity", c_int), ("win_gravity", c_int),
        ("backing_store", c_int), ("backing_planes", c_ulong), ("backing_pixel", c_ulong), ("save_under", c_int),
        ("colormap", c_ulong), ("map_installed", c_int), ("map_state", c_int), ("all_event_masks", c_long),
        ("your_event_mask", c_long), ("do_not_propagate_mask", c_long), ("override_redirect", c_int), ("screen", c_void_p),
    ]


class Image(ctypes.Structure):
    _fields_ = [
        ("width", c_int), ("height", c_int), ("xoffset", c_int), ("format", c_int), ("data", c_void_p), ("byte_order", c_int),
        ("bitmap_unit", c_int), ("bitmap_bit_order", c_int), ("bitmap_pad", c_int), ("depth", c_int), ("bytes_per_line", c_int),
        ("bits_per_pixel", c_int),
    ]


class ClientMessage(ctypes.Structure):
    _fields_ = [
        ("type", c_int), ("serial", c_ulong), ("send_event", c_int), ("display", c_void_p), ("window", c_ulong),
        ("message_type", c_ulong), ("format", c_int), ("data", c_long * 5), ("room_for_other_events", c_long * 12),
    ]


xlib = ctypes.CDLL("libX11.so.6")
xlib.XOpenDisplay.argtypes = [c_char_p]
xlib.XOpenDisplay.restype = c_void_p
xlib.XCloseDisplay.argtypes = [c_void_p]
xlib.XDefaultRootWindow.argtypes = [c_void_p]
xlib.XDefaultRootWindow.restype = c_ulong
xlib.XInternAtom.argtypes = [c_void_p, c_char_p, c_int]
xlib.XInternAtom.restype = c_ulong
xlib.XQueryTree.argtypes = [c_void_p, c_ulong, POINTER(c_ulong), POINTER(c_ulong), POINTER(POINTER(c_ulong)), POINTER(c_uint)]
xlib.XGetWindowProperty.argtypes = [
    c_void_p, c_ulong, c_ulong, c_long, c_long, c_int, c_ulong,
    POINTER(c_ulong), POINTER(c_int), POINTER(c_ulong), POINTER(c_ulong), POINTER(POINTER(c_ulong)),
]
xlib.XGetWindowAttributes.argtypes = [c_void_p, c_ulong, POINTER(Attributes)]
xlib.XFetchName.argtypes = [c_void_p, c_ulong, POINTER(c_void_p)]
xlib.XFree.argtypes = [c_void_p]
xlib.XGetImage.argtypes = [c_void_p, c_ulong, c_int, c_int, c_uint, c_uint, c_ulong, c_int]
xlib.XGetImage.restype = POINTER(Image)
xlib.XDestroyImage.argtypes = [POINTER(Image)]
xlib.XSendEvent.argtypes = [c_void_p, c_ulong, c_int, c_long, c_void_p]
xlib.XSync.argtypes = [c_void_p, c_int]
xlib.XInitThreads()

# A window can be gone between two questions about it. Without this, Xlib ends the whole of Python then.
ignore_error = ctypes.CFUNCTYPE(c_int, c_void_p, c_void_p)(lambda display, error: 0)
xlib.XSetErrorHandler(ignore_error)


class Display:
    def __enter__(self):
        self.handle = xlib.XOpenDisplay(None)
        if not self.handle:
            raise RuntimeError("There is no screen here. xvfb-run makes one: xvfb-run --auto-servernum python3 tools/round.py ...")
        return self.handle

    def __exit__(self, *_):
        xlib.XCloseDisplay(self.handle)


def children_of(display, window):
    root, parent, children, count = c_ulong(), c_ulong(), POINTER(c_ulong)(), c_uint()
    if not xlib.XQueryTree(display, window, byref(root), byref(parent), byref(children), byref(count)) or not children:
        return []
    found = children[: count.value]
    xlib.XFree(children)
    return found


def process_of(display, window):
    kind, size, count, rest, value = c_ulong(), c_int(), c_ulong(), c_ulong(), POINTER(c_ulong)()
    name = xlib.XInternAtom(display, b"_NET_WM_PID", 0)
    xlib.XGetWindowProperty(
        display, window, name, 0, 1, 0, 0, byref(kind), byref(size), byref(count), byref(rest), byref(value)
    )
    if not value:
        return None
    process = value[0] if count.value else None
    xlib.XFree(value)
    return process


def title_of(display, window):
    name = c_void_p()
    xlib.XFetchName(display, window, byref(name))
    if not name:
        return ""
    title = ctypes.string_at(name).decode("utf-8", "replace")
    xlib.XFree(name)
    return title


def windows_of(process):
    found = []
    with Display() as display:
        rest = [xlib.XDefaultRootWindow(display)]
        while rest:
            window = rest.pop()
            rest += children_of(display, window)
            if process_of(display, window) == process:
                place = Attributes()
                xlib.XGetWindowAttributes(display, window, byref(place))

                # The program also has windows of a few pixels that are not for people.
                if place.map_state == IS_VIEWABLE and place.width > 50:
                    found.append(Window(window, title_of(display, window), place.width, place.height))
    return largest_first(found)


def close(window):
    with Display() as display:
        message = ClientMessage(type=CLIENT_MESSAGE, window=window.handle, format=32)
        message.message_type = xlib.XInternAtom(display, b"WM_PROTOCOLS", 0)
        message.data[0] = xlib.XInternAtom(display, b"WM_DELETE_WINDOW", 0)
        xlib.XSendEvent(display, window.handle, 0, 0, byref(message))
        xlib.XSync(display, 0)


def take_picture(window, path):
    """What is in front of the window is in the picture as well, unless the desktop has a compositor."""
    with Display() as display:
        image = xlib.XGetImage(display, window.handle, 0, 0, window.width, window.height, ALL_PLANES, Z_PIXMAP)
        if not image:
            raise RuntimeError(f"There is no picture of the window {window.title}.")
        stride = image.contents.bytes_per_line
        pixels = ctypes.string_at(image.contents.data, stride * window.height)
        xlib.XDestroyImage(image)
    write_png(path, window.width, window.height, pixels, stride)
