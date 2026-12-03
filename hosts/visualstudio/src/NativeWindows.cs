// Editor dialogs as windows of the system made modal over the IDE: the Win32 part, without Visual
// Studio's types (the tests link this file and drive it with real windows). The designer server shows an editor's
// dialog as a window of its own process; Own makes the IDE's window its owner (it stays above the IDE and goes with it),
// puts it in the middle of the IDE, disables the IDE and brings the dialog to the front: what a modal dialog of the
// IDE's own does. Tick, called every 150 ms, finds the end itself: when the dialog no longer exists, or is hidden after
// it was seen shown, the IDE is enabled and brought back to the front. A server that stops with its dialog open does
// not leave the IDE disabled.
// The front: Windows lets only the process that had the last input bring a window to the front, and the click that
// opened the editor went to WebView2's process (the page), so the IDE's SetForegroundWindow alone is refused. The
// thread attaches its input to the foreground window's thread and to the dialog's for the moment of the calls
// (Activate), which Windows allows; it is tried again on the next ticks while the dialog is not in front, for about a
// second and a half only, so that it never takes the front back from a window the user turned to.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WinFormsNT.Designer.VisualStudio
{
    internal static class NativeWindows
    {
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool EnableWindow(IntPtr hwnd, bool enable);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr64(IntPtr hwnd, int index, IntPtr value);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong32(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach, uint attachTo, bool on);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr SetActiveWindow(IntPtr hwnd);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        private const int GwlpHwndParent = -8;
        private const uint SwpNoSize = 0x0001, SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010;
        private const int FrontTries = 10;

        // The dialogs owned now, each with whether it was seen shown (a window hidden after that is closing).
        private static readonly Dictionary<IntPtr, bool> s_dialogs = new Dictionary<IntPtr, bool>();
        private static IntPtr s_owner;
        private static int s_frontTries;

        /// <summary>Whether a dialog is owned now (the IDE is disabled until it is gone).</summary>
        public static bool Owning => s_dialogs.Count > 0;

        /// <summary>
        ///  Owns the dialog by the IDE's window and blocks the IDE until it is gone; false (and nothing done) for a handle
        ///  that is no window, a window of this process, or one owned already. Call <see cref="Tick"/> every 150 ms after.
        /// </summary>
        public static bool Own(IntPtr dialog, IntPtr owner)
        {
            if (dialog == IntPtr.Zero || owner == IntPtr.Zero || !IsWindow(dialog) || s_dialogs.ContainsKey(dialog))
            {
                return false;
            }

            // Only another process's window (the designer server's): never one of the IDE's own.
            GetWindowThreadProcessId(dialog, out uint process);
            if (process == (uint)Process.GetCurrentProcess().Id)
            {
                return false;
            }

            if (IntPtr.Size == 8)
            {
                SetWindowLongPtr64(dialog, GwlpHwndParent, owner);
            }
            else
            {
                SetWindowLong32(dialog, GwlpHwndParent, owner.ToInt32());
            }

            // In the middle of the IDE's window, as its own dialogs are (the server put it in the middle of its screen).
            if (GetWindowRect(owner, out Rect o) && GetWindowRect(dialog, out Rect d))
            {
                int width = d.Right - d.Left, height = d.Bottom - d.Top;
                int x = o.Left + Math.Max(0, ((o.Right - o.Left) - width) / 2);
                int y = o.Top + Math.Max(0, ((o.Bottom - o.Top) - height) / 2);
                SetWindowPos(dialog, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
            }

            s_owner = owner;
            s_dialogs[dialog] = IsWindowVisible(dialog);
            EnableWindow(owner, false);
            Activate(dialog);
            s_frontTries = FrontTries;
            return true;
        }

        /// <summary>
        ///  Forgets the dialogs that are gone and brings a new one to the front; when none is left, the IDE is enabled and
        ///  active again. True while a dialog is owned (keep ticking).
        /// </summary>
        public static bool Tick()
        {
            IntPtr front = IntPtr.Zero;
            foreach (IntPtr dialog in new List<IntPtr>(s_dialogs.Keys))
            {
                bool exists = IsWindow(dialog), shown = exists && IsWindowVisible(dialog);
                if (!exists || (s_dialogs[dialog] && !shown))
                {
                    s_dialogs.Remove(dialog);
                }
                else if (shown)
                {
                    s_dialogs[dialog] = true;
                    front = dialog;
                }
            }

            // The newest dialog shown, not in front yet: brought there, for a moment after it opened.
            if (front != IntPtr.Zero && s_frontTries > 0)
            {
                s_frontTries--;
                if (GetForegroundWindow() != front)
                {
                    Activate(front);
                }
                else
                {
                    s_frontTries = 0;
                }
            }

            if (s_dialogs.Count > 0)
            {
                return true;
            }

            if (s_owner != IntPtr.Zero)
            {
                EnableWindow(s_owner, true);
                Activate(s_owner);
                s_owner = IntPtr.Zero;
            }

            return false;
        }

        /// <summary>
        ///  Brings a window to the front and activates it, also a window of another process: this thread's input is
        ///  attached to the foreground window's thread and to the window's own for the moment of the calls (see above).
        /// </summary>
        public static void Activate(IntPtr window)
        {
            uint self = GetCurrentThreadId();
            uint foreground = GetWindowThreadProcessId(GetForegroundWindow(), out _);
            uint target = GetWindowThreadProcessId(window, out _);
            bool toForeground = foreground != 0 && foreground != self && AttachThreadInput(self, foreground, true);
            bool toTarget = target != 0 && target != self && target != foreground && AttachThreadInput(self, target, true);
            try
            {
                BringWindowToTop(window);
                SetForegroundWindow(window);
                SetActiveWindow(window);
            }
            finally
            {
                if (toTarget)
                {
                    AttachThreadInput(self, target, false);
                }

                if (toForeground)
                {
                    AttachThreadInput(self, foreground, false);
                }
            }
        }
    }
}
