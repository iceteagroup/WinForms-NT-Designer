# Editor dialogs as windows of the system made modal over VS Code, as Visual Studio's NativeWindows does:
# the designer server shows an editor's dialog as a window of its own process; the page passes its handle
# (nativeDialog), and VS Code's window becomes its owner (it stays above VS Code and goes with it), the dialog is put in
# the middle of that window, the window is disabled and the dialog brought to the front. The script runs until the dialog
# is gone (it no longer exists, or is hidden after it was seen shown), then enables VS Code's window again, so a server
# that stops with its dialog open does not leave VS Code disabled. The extension host (Node) has no Win32 of its own:
# it starts this script. -Owner names the window (tests); without it, VS Code's: the foreground window when it is of the
# process -HostPid (VS Code's main process, whose windows they are), else that process's main window.
param([long]$Dialog, [int]$HostPid = 0, [long]$Owner = 0)

Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

public static class WinFormsNTNativeDialog
{
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool EnableWindow(IntPtr hwnd, bool enable);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr64(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong32(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint attach, uint attachTo, bool on);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hwnd);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    /// <summary>VS Code's window: the foreground one when it is of its main process, else that process's main window.</summary>
    public static IntPtr FindOwner(int hostPid)
    {
        IntPtr foreground = GetAncestor(GetForegroundWindow(), 2);
        uint process;
        GetWindowThreadProcessId(foreground, out process);
        if (hostPid == 0 || process == (uint)hostPid)
        {
            return foreground;
        }

        try
        {
            return Process.GetProcessById(hostPid).MainWindowHandle;
        }
        catch (ArgumentException)
        {
            return IntPtr.Zero;
        }
    }

    /// <summary>Owns the dialog by the owner, disables the owner until the dialog is gone; returns then.</summary>
    public static int Run(IntPtr dialog, IntPtr owner)
    {
        if (dialog == IntPtr.Zero || owner == IntPtr.Zero || !IsWindow(dialog))
        {
            return 1;
        }

        if (IntPtr.Size == 8)
        {
            SetWindowLongPtr64(dialog, -8, owner);
        }
        else
        {
            SetWindowLong32(dialog, -8, owner.ToInt32());
        }

        Rect o, d;
        if (GetWindowRect(owner, out o) && GetWindowRect(dialog, out d))
        {
            int width = d.Right - d.Left, height = d.Bottom - d.Top;
            int x = o.Left + Math.Max(0, ((o.Right - o.Left) - width) / 2);
            int y = o.Top + Math.Max(0, ((o.Bottom - o.Top) - height) / 2);
            SetWindowPos(dialog, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }

        bool seen = IsWindowVisible(dialog);
        EnableWindow(owner, false);
        try
        {
            Activate(dialog);
            for (int tick = 0; ; tick++)
            {
                Thread.Sleep(150);
                bool exists = IsWindow(dialog), shown = exists && IsWindowVisible(dialog);
                if (!exists || (seen && !shown))
                {
                    break;
                }

                seen |= shown;
                if (shown && tick < 10 && GetForegroundWindow() != dialog)
                {
                    Activate(dialog);
                }
            }
        }
        finally
        {
            EnableWindow(owner, true);
            Activate(owner);
        }

        return 0;
    }

    static void Activate(IntPtr window)
    {
        uint self = GetCurrentThreadId(), ignored;
        uint foreground = GetWindowThreadProcessId(GetForegroundWindow(), out ignored);
        uint target = GetWindowThreadProcessId(window, out ignored);
        bool toForeground = foreground != 0 && foreground != self && AttachThreadInput(self, foreground, true);
        bool toTarget = target != 0 && target != self && target != foreground && AttachThreadInput(self, target, true);
        try
        {
            BringWindowToTop(window);
            SetForegroundWindow(window);
        }
        finally
        {
            if (toTarget) AttachThreadInput(self, target, false);
            if (toForeground) AttachThreadInput(self, foreground, false);
        }
    }
}
"@

$ownerWindow = if ($Owner -ne 0) { [IntPtr]$Owner } else { [WinFormsNTNativeDialog]::FindOwner($HostPid) }
exit [WinFormsNTNativeDialog]::Run([IntPtr]$Dialog, $ownerWindow)
