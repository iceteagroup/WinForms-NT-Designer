// Editor dialogs as windows of the system are modal over Visual Studio: the page passes the dialog's
// handle (nativeDialog); Visual Studio's main window owns it and is blocked until it is gone (NativeWindows, which the
// tests drive with real windows). This is the Visual Studio part: the main window, and the timer that ticks.
using System;
using System.Windows.Threading;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace WinFormsNT.Designer.VisualStudio
{
    internal static class NativeDialogOwner
    {
        private static DispatcherTimer? s_timer;

        /// <summary>Owns the dialog whose handle the page passed, and blocks Visual Studio until it is gone. UI thread.</summary>
        public static void Own(long handle, Action<string> log)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            IntPtr owner = IntPtr.Zero;
            if (Package.GetGlobalService(typeof(SVsUIShell)) is IVsUIShell shell)
            {
                shell.GetDialogOwnerHwnd(out owner);
            }

            if (owner == IntPtr.Zero)
            {
                log("A native editor dialog could not be made modal: Visual Studio's main window was not found.");
                return;
            }

            if (!NativeWindows.Own(new IntPtr(handle), owner))
            {
                return;
            }

            if (s_timer == null)
            {
                s_timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
                s_timer.Tick += (_, _) =>
                {
                    if (!NativeWindows.Tick())
                    {
                        s_timer!.Stop();
                    }
                };
            }

            s_timer.Start();
        }
    }
}
