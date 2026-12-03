package com.winformsnt.designer

import com.sun.jna.Pointer
import com.sun.jna.platform.win32.User32
import com.sun.jna.platform.win32.WinDef
import com.sun.jna.platform.win32.WinUser
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test

/**
 * A native editor dialog made modal over Rider, with real windows of two other processes: one in the IDE's
 * place, one in the designer server's. The dialog is owned by the IDE's window, which is disabled until the dialog
 * closes, and the dialog comes to the front.
 */
class NativeDialogOwnerTest {
    private fun window(title: String): Pair<Process, WinDef.HWND> {
        val process = ProcessBuilder(
            "powershell.exe", "-NoProfile", "-Command",
            "Add-Type -AssemblyName System.Windows.Forms; \$f = New-Object System.Windows.Forms.Form; \$f.Text = '$title'; \$f.Width = 400; \$f.Height = 300; [void]\$f.ShowDialog()",
        ).start()
        var hwnd: WinDef.HWND? = null
        repeat(300) {
            if (hwnd == null) {
                Thread.sleep(100)
                hwnd = User32.INSTANCE.FindWindow(null, title)
            }
        }

        assertNotNull("the window $title", hwnd)
        return process to hwnd!!
    }

    @Test
    fun aDialogOfAnotherProcess_IsOwnedModalAndInFront_UntilItCloses() {
        assumeTrue(System.getProperty("os.name").startsWith("Windows"))
        val id = java.util.UUID.randomUUID().toString().replace("-", "")
        val (ideProcess, ide) = window("RiderProbe-$id")
        val (serverProcess, dialog) = window("DialogProbe-$id")
        try {
            val user32 = User32.INSTANCE
            assertTrue(NativeDialogOwner.ownBy(Pointer.nativeValue(dialog.pointer), Pointer.nativeValue(ide.pointer)))
            assertEquals(Pointer.nativeValue(ide.pointer), Pointer.nativeValue(user32.GetWindow(dialog, WinDef.DWORD(WinUser.GW_OWNER.toLong())).pointer))
            assertFalse(user32.IsWindowEnabled(ide))

            var tries = 0
            while (Pointer.nativeValue(user32.GetForegroundWindow()?.pointer) != Pointer.nativeValue(dialog.pointer) && tries++ < 12) {
                Thread.sleep(150)
                NativeDialogOwner.tick()
            }
            assertEquals(Pointer.nativeValue(dialog.pointer), Pointer.nativeValue(user32.GetForegroundWindow()?.pointer))

            user32.PostMessage(dialog, WinUser.WM_CLOSE, null, null)
            var owning = true
            repeat(100) {
                if (owning) {
                    Thread.sleep(100)
                    owning = NativeDialogOwner.tick()
                }
            }
            assertFalse(owning)
            assertTrue(user32.IsWindowEnabled(ide))
        } finally {
            serverProcess.destroyForcibly()
            ideProcess.destroyForcibly()
        }
    }
}
