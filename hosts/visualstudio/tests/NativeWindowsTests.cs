using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    /// <summary>
    ///  A native editor dialog made modal over the IDE, with real windows: an owner window of this process (the
    ///  IDE's) and a dialog of another process (the designer server's). The dialog is owned by the owner, the owner is
    ///  disabled, the dialog comes to the front, and the owner is enabled again when the dialog closes.
    /// </summary>
    public sealed class NativeWindowsTests
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? className, string windowName);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr w, IntPtr l);

        private const uint GwOwner = 4;
        private const uint WmClose = 0x0010;

        [Fact]
        public void ADialogOfAnotherProcess_IsOwnedModalAndInFront_UntilItCloses()
        {
            string title = "NativeWindowsProbe-" + Guid.NewGuid().ToString("N");
            using ManualResetEventSlim ready = new();
            IntPtr owner = IntPtr.Zero;
            System.Windows.Forms.Form? ide = null;
            Thread ui = new(() =>
            {
                ide = new System.Windows.Forms.Form { Text = "IDE " + title, Width = 800, Height = 600, StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen };
                ide.Shown += (_, _) =>
                {
                    owner = ide.Handle;
                    ready.Set();
                };
                System.Windows.Forms.Application.Run(ide);
            });
            ui.SetApartmentState(ApartmentState.STA);
            ui.IsBackground = true;
            ui.Start();
            Assert.True(ready.Wait(TimeSpan.FromSeconds(20)));

            using Process server = Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -Command \"Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.Form; $f.Text = '{title}'; $f.Width = 300; $f.Height = 200; [void]$f.ShowDialog()\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;
            try
            {
                IntPtr dialog = IntPtr.Zero;
                for (int i = 0; i < 300 && dialog == IntPtr.Zero; i++)
                {
                    Thread.Sleep(100);
                    dialog = FindWindow(null, title);
                }

                Assert.NotEqual(IntPtr.Zero, dialog);
                Assert.True(NativeWindows.Own(dialog, owner));

                // Owned by the IDE's window, the IDE disabled.
                Assert.Equal(owner, GetWindow(dialog, GwOwner));
                Assert.False(IsWindowEnabled(owner));

                // In front, as the ticks bring it there if the first try did not.
                for (int i = 0; i < 12 && GetForegroundWindow() != dialog; i++)
                {
                    Thread.Sleep(150);
                    NativeWindows.Tick();
                }

                Assert.Equal(dialog, GetForegroundWindow());

                // Owned once: a second Own of the same dialog does nothing.
                Assert.False(NativeWindows.Own(dialog, owner));

                // The dialog closes: the next ticks enable the IDE again and end.
                PostMessage(dialog, WmClose, IntPtr.Zero, IntPtr.Zero);
                bool owning = true;
                for (int i = 0; i < 100 && owning; i++)
                {
                    Thread.Sleep(100);
                    owning = NativeWindows.Tick();
                }

                Assert.False(owning);
                Assert.True(IsWindowEnabled(owner));
            }
            finally
            {
                if (!server.HasExited)
                {
                    server.Kill();
                }

                ide?.BeginInvoke(new Action(() => ide.Close()));
            }
        }
    
        /// <summary>
        ///  VS Code's helper (hosts/vscode/resources/native-dialog.ps1), with real windows: run with an owner and a
        ///  dialog of another process, it owns the dialog, disables the owner and brings the dialog to the front; when the
        ///  dialog closes, it enables the owner again and ends.
        /// </summary>
        [Fact]
        public void VsCodesScript_OwnsTheDialog_UntilItCloses()
        {
            string title = "VsCodeScriptProbe-" + Guid.NewGuid().ToString("N");
            string root = AppContext.BaseDirectory;
            while (!System.IO.File.Exists(System.IO.Path.Combine(root, "hosts", "vscode", "resources", "native-dialog.ps1")))
            {
                root = System.IO.Path.GetDirectoryName(root.TrimEnd(System.IO.Path.DirectorySeparatorChar))!;
            }

            string script = System.IO.Path.Combine(root, "hosts", "vscode", "resources", "native-dialog.ps1");
            using ManualResetEventSlim ready = new();
            IntPtr owner = IntPtr.Zero;
            System.Windows.Forms.Form? ide = null;
            Thread ui = new(() =>
            {
                ide = new System.Windows.Forms.Form { Text = "Code " + title, Width = 800, Height = 600, StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen };
                ide.Shown += (_, _) =>
                {
                    owner = ide.Handle;
                    ready.Set();
                };
                System.Windows.Forms.Application.Run(ide);
            });
            ui.SetApartmentState(ApartmentState.STA);
            ui.IsBackground = true;
            ui.Start();
            Assert.True(ready.Wait(TimeSpan.FromSeconds(20)));

            using Process server = Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -Command \"Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.Form; $f.Text = '{title}'; $f.Width = 300; $f.Height = 200; [void]$f.ShowDialog()\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;
            Process? helper = null;
            try
            {
                IntPtr dialog = IntPtr.Zero;
                for (int i = 0; i < 300 && dialog == IntPtr.Zero; i++)
                {
                    Thread.Sleep(100);
                    dialog = FindWindow(null, title);
                }

                Assert.NotEqual(IntPtr.Zero, dialog);
                helper = Process.Start(new ProcessStartInfo("powershell.exe",
                    $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\" -Dialog {dialog.ToInt64()} -Owner {owner.ToInt64()}")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                })!;

                // Owned and modal once the script has compiled and run (a second or two).
                for (int i = 0; i < 150 && (GetWindow(dialog, GwOwner) != owner || IsWindowEnabled(owner)); i++)
                {
                    Thread.Sleep(100);
                }

                Assert.Equal(owner, GetWindow(dialog, GwOwner));
                Assert.False(IsWindowEnabled(owner));
                for (int i = 0; i < 30 && GetForegroundWindow() != dialog; i++)
                {
                    Thread.Sleep(100);
                }

                Assert.Equal(dialog, GetForegroundWindow());

                PostMessage(dialog, WmClose, IntPtr.Zero, IntPtr.Zero);
                Assert.True(helper.WaitForExit(15000));
                Assert.Equal(0, helper.ExitCode);
                Assert.True(IsWindowEnabled(owner));
            }
            finally
            {
                if (helper is { HasExited: false })
                {
                    helper.Kill();
                }

                if (!server.HasExited)
                {
                    server.Kill();
                }

                ide?.BeginInvoke(new Action(() => ide.Close()));
            }
        }
}
}
