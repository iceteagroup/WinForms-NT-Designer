"""Editor dialogs as windows of the system owned by VS Code's window on Linux under X11 or XWayland.

The designer server shows an editor's dialog as an X window of its own process (it keeps it above other windows); this
makes it transient for VS Code's window, the active one when the editor opened (the user's click was in it): the window
manager keeps the dialog above VS Code and moves it with it. VS Code's extension host has no X11 of its own, so it runs
this script: python3 native-dialog-x11.py <dialog window id> [<owner window id>]. Exit 0 when done, 1 without X.
"""

import ctypes
import ctypes.util
import sys


def main() -> int:
    dialog = int(sys.argv[1])
    owner = int(sys.argv[2]) if len(sys.argv) > 2 else 0
    path = ctypes.util.find_library("X11")
    if path is None:
        return 1

    x = ctypes.cdll.LoadLibrary(path)
    x.XOpenDisplay.restype = ctypes.c_void_p
    x.XOpenDisplay.argtypes = [ctypes.c_char_p]
    x.XDefaultRootWindow.restype = ctypes.c_ulong
    x.XDefaultRootWindow.argtypes = [ctypes.c_void_p]
    x.XInternAtom.restype = ctypes.c_ulong
    x.XInternAtom.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_int]
    x.XGetWindowProperty.argtypes = [
        ctypes.c_void_p, ctypes.c_ulong, ctypes.c_ulong, ctypes.c_long, ctypes.c_long, ctypes.c_int, ctypes.c_ulong,
        ctypes.POINTER(ctypes.c_ulong), ctypes.POINTER(ctypes.c_int), ctypes.POINTER(ctypes.c_ulong),
        ctypes.POINTER(ctypes.c_ulong), ctypes.POINTER(ctypes.c_void_p),
    ]
    x.XSetTransientForHint.argtypes = [ctypes.c_void_p, ctypes.c_ulong, ctypes.c_ulong]
    x.XFlush.argtypes = [ctypes.c_void_p]
    x.XFree.argtypes = [ctypes.c_void_p]
    x.XCloseDisplay.argtypes = [ctypes.c_void_p]

    display = x.XOpenDisplay(None)
    if not display:
        return 1

    try:
        if owner == 0:
            # The window manager's active window: VS Code's, where the editor was opened from.
            atom = x.XInternAtom(display, b"_NET_ACTIVE_WINDOW", 0)
            actual_type, actual_format = ctypes.c_ulong(), ctypes.c_int()
            count, after, data = ctypes.c_ulong(), ctypes.c_ulong(), ctypes.c_void_p()
            if x.XGetWindowProperty(display, x.XDefaultRootWindow(display), atom, 0, 1, 0, 33,  # 33: XA_WINDOW
                                    ctypes.byref(actual_type), ctypes.byref(actual_format), ctypes.byref(count),
                                    ctypes.byref(after), ctypes.byref(data)) == 0 and count.value == 1 and data.value:
                owner = ctypes.cast(data, ctypes.POINTER(ctypes.c_ulong))[0]
                x.XFree(data)

        if owner == 0 or owner == dialog:
            return 1

        x.XSetTransientForHint(display, dialog, owner)
        x.XFlush(display)
        return 0
    finally:
        x.XCloseDisplay(display)


if __name__ == "__main__":
    sys.exit(main())
