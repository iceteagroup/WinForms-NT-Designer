package com.winformsnt.designer

// Editor dialogs as windows of the system made modal over Rider, as Visual Studio's NativeWindows does:
// the designer server shows an editor's dialog as a window of its own process; the page passes its handle
// (nativeDialog), and Rider's frame becomes the dialog's owner (it stays above Rider and goes with it), the dialog is
// put in the middle of the frame, the frame is disabled and the dialog brought to the front. A timer finds the end:
// when the dialog no longer exists, or is hidden after it was seen shown, the frame is enabled and brought back to the
// front, so a server that stops with its dialog open does not leave Rider disabled. Windows only (JNA's User32, which
// the IntelliJ Platform ships); elsewhere the dialog is shown unowned, and the log says so.
// The front: Windows lets only the process that had the last input bring a window to the front, and the click that
// opened the editor went to JCEF's process (the page); the thread attaches its input to the foreground window's thread
// and to the dialog's for the moment of the calls, and tries again for about a second and a half only.

import com.intellij.openapi.diagnostic.Logger
import com.intellij.openapi.util.SystemInfo
import com.sun.jna.Native
import com.sun.jna.Pointer
import com.sun.jna.platform.win32.Kernel32
import com.sun.jna.platform.win32.User32
import com.sun.jna.platform.win32.WinDef
import com.sun.jna.platform.win32.WinUser
import com.sun.jna.ptr.IntByReference
import java.awt.Window
import javax.swing.Timer

/** Xlib's transient hint (X11, XWayland): the dialog belongs to Rider's frame and stays above it. */
private interface TransientX11 : com.sun.jna.Library {
    fun XOpenDisplay(name: String?): Pointer?
    fun XSetTransientForHint(display: Pointer, window: com.sun.jna.NativeLong, owner: com.sun.jna.NativeLong): Int
    fun XFlush(display: Pointer): Int
    fun XCloseDisplay(display: Pointer): Int

    companion object {
        val INSTANCE: TransientX11? by lazy { runCatching { Native.load("X11", TransientX11::class.java) }.getOrNull() }
    }
}

/** What JNA's User32 does not declare. */
private interface EnablingUser32 : com.sun.jna.win32.StdCallLibrary {
    fun EnableWindow(hWnd: WinDef.HWND, enable: Boolean): Boolean

    companion object {
        val INSTANCE: EnablingUser32 by lazy { Native.load("user32", EnablingUser32::class.java, com.sun.jna.win32.W32APIOptions.DEFAULT_OPTIONS) }
    }
}

object NativeDialogOwner {
    private val LOG = Logger.getInstance(NativeDialogOwner::class.java)
    private const val GWLP_HWNDPARENT = -8
    private const val FRONT_TRIES = 10

    // The dialogs owned now, each with whether it was seen shown (a window hidden after that is closing).
    private val dialogs = LinkedHashMap<Long, Boolean>()
    private var owner: WinDef.HWND? = null
    private var frontTries = 0
    private var timer: Timer? = null

    // macOS and Linux: the dialogs open now and the frame they block (the page says when each has ended).
    private val blocking = LinkedHashSet<Long>()
    private var blocked: Window? = null

    /** Owns the dialog whose handle the page passed by [frame], and blocks the frame until the dialog is gone. EDT. */
    fun own(handle: Long, frame: Window?) {
        if (!SystemInfo.isWindows) {
            blockWhileOpen(handle, frame)
            return
        }

        val ownerId = frame?.let { runCatching { Native.getWindowID(it) }.getOrNull() } ?: 0L
        if (ownBy(handle, ownerId)) {
            val running = timer ?: Timer(150) { if (!tick()) timer?.stop() }.also { timer = it }
            running.start()
        }
    }

    /**
     * macOS and Linux: Rider cannot watch another process's window there, so the page says when the dialog has
     * ended ([closed]). Until then Rider's frame takes no input, as under a modal dialog of its own; under X11 (also
     * XWayland) the dialog is made transient for the frame, so it stays above it and goes with it. The server keeps the
     * dialog above other windows (macOS has no owner across processes).
     */
    private fun blockWhileOpen(handle: Long, frame: Window?) {
        if (frame == null || handle == 0L || !blocking.add(handle)) {
            return
        }

        if (SystemInfo.isLinux && java.awt.GraphicsEnvironment.getLocalGraphicsEnvironment().javaClass.name.contains("X11")) {
            val ownerId = runCatching { Native.getWindowID(frame) }.getOrNull() ?: 0L
            val x11 = TransientX11.INSTANCE
            val display = x11?.XOpenDisplay(null)
            if (x11 != null && display != null && ownerId != 0L) {
                x11.XSetTransientForHint(display, com.sun.jna.NativeLong(handle), com.sun.jna.NativeLong(ownerId))
                x11.XFlush(display)
                x11.XCloseDisplay(display)
            }
        }

        blocked = frame
        frame.isEnabled = false
    }

    /** The page says a dialog has ended (macOS, Linux): the frame takes input again when none is left. EDT. */
    fun closed(handle: Long) {
        if (blocking.remove(handle) && blocking.isEmpty()) {
            release()
        }
    }

    /** The designer or its server went away: whatever it blocked takes input again. EDT. */
    fun releaseAll() {
        blocking.clear()
        release()
    }

    private fun release() {
        blocked?.let {
            it.isEnabled = true
            it.toFront()
        }
        blocked = null
    }

    /**
     * Owns the dialog by the window [ownerId] and disables that window; false (and nothing done) for a handle that is no
     * window, a window of this process, or one owned already. [tick] every 150 ms after. Windows only.
     */
    internal fun ownBy(handle: Long, ownerId: Long): Boolean {
        if (ownerId == 0L || handle == 0L || dialogs.containsKey(handle)) {
            return false
        }

        val user32 = User32.INSTANCE
        val dialog = WinDef.HWND(Pointer(handle))
        val ownerWindow = WinDef.HWND(Pointer(ownerId))
        if (!user32.IsWindow(dialog)) {
            return false
        }

        // Only another process's window (the designer server's): never one of Rider's own.
        val process = IntByReference()
        user32.GetWindowThreadProcessId(dialog, process)
        if (process.value.toLong() == ProcessHandle.current().pid()) {
            return false
        }

        user32.SetWindowLongPtr(dialog, GWLP_HWNDPARENT, ownerWindow.pointer)
        val o = WinDef.RECT()
        val d = WinDef.RECT()
        if (user32.GetWindowRect(ownerWindow, o) && user32.GetWindowRect(dialog, d)) {
            val width = d.right - d.left
            val height = d.bottom - d.top
            val x = o.left + maxOf(0, ((o.right - o.left) - width) / 2)
            val y = o.top + maxOf(0, ((o.bottom - o.top) - height) / 2)
            user32.SetWindowPos(dialog, null, x, y, 0, 0, WinUser.SWP_NOSIZE or WinUser.SWP_NOZORDER or WinUser.SWP_NOACTIVATE)
        }

        owner = ownerWindow
        dialogs[handle] = user32.IsWindowVisible(dialog)
        EnablingUser32.INSTANCE.EnableWindow(ownerWindow, false)
        activate(dialog)
        frontTries = FRONT_TRIES
        return true
    }

    /** Forgets the dialogs that are gone and brings a new one to the front; enables the frame when none is left. */
    internal fun tick(): Boolean {
        val user32 = User32.INSTANCE
        var front: WinDef.HWND? = null
        for (handle in dialogs.keys.toList()) {
            val dialog = WinDef.HWND(Pointer(handle))
            val exists = user32.IsWindow(dialog)
            val shown = exists && user32.IsWindowVisible(dialog)
            if (!exists || (dialogs[handle] == true && !shown)) {
                dialogs.remove(handle)
            } else if (shown) {
                dialogs[handle] = true
                front = dialog
            }
        }

        if (front != null && frontTries > 0) {
            frontTries--
            if (user32.GetForegroundWindow()?.pointer != front.pointer) {
                activate(front)
            } else {
                frontTries = 0
            }
        }

        if (dialogs.isNotEmpty()) {
            return true
        }

        owner?.let {
            EnablingUser32.INSTANCE.EnableWindow(it, true)
            activate(it)
        }
        owner = null
        return false
    }

    /** Brings a window to the front and activates it, also a window of another process (see above). */
    private fun activate(window: WinDef.HWND) {
        val user32 = User32.INSTANCE
        val self = Kernel32.INSTANCE.GetCurrentThreadId()
        val foreground = user32.GetWindowThreadProcessId(user32.GetForegroundWindow(), null)
        val target = user32.GetWindowThreadProcessId(window, null)
        val toForeground = foreground != 0 && foreground != self && user32.AttachThreadInput(WinDef.DWORD(self.toLong()), WinDef.DWORD(foreground.toLong()), true)
        val toTarget = target != 0 && target != self && target != foreground && user32.AttachThreadInput(WinDef.DWORD(self.toLong()), WinDef.DWORD(target.toLong()), true)
        try {
            user32.BringWindowToTop(window)
            user32.SetForegroundWindow(window)
        } finally {
            if (toTarget) user32.AttachThreadInput(WinDef.DWORD(self.toLong()), WinDef.DWORD(target.toLong()), false)
            if (toForeground) user32.AttachThreadInput(WinDef.DWORD(self.toLong()), WinDef.DWORD(foreground.toLong()), false)
        }
    }
}
