// The windows a WebView2 lives in: diagnostics of the control's own window and its ancestors, with what WebView2 cares
// about when it creates its controller (visibility, thread, process, DPI awareness), and the control's window
// made to clip the windows above it.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;

namespace WinFormsNT.Designer.VisualStudio
{
    internal static class HostWindows
    {
        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
        [DllImport("user32.dll")] private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] private static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

        private const int GwlStyle = -16;
        private const int WsClipSiblings = 0x04000000;

        /// <summary>
        ///  The window no longer draws over the sibling windows above it. WebView2 makes its control's window
        ///  without WS_CLIPSIBLINGS, and the page then covered the windows Visual Studio shows above it: a tool window that
        ///  slides out from a side of Visual Studio (an auto-hidden Toolbox) showed only its title bar over the designer.
        ///  Visual Studio makes its own windows with WS_CLIPSIBLINGS, and brings such a tool window to the top.
        /// </summary>
        public static void ClipSiblings(IntPtr hwnd)
        {
            if (hwnd != IntPtr.Zero)
            {
                SetWindowLong(hwnd, GwlStyle, GetWindowLong(hwnd, GwlStyle) | WsClipSiblings);
            }
        }

        /// <summary>
        ///  The calling thread takes the DPI awareness of <paramref name="window"/> until the scope ends: Visual
        ///  Studio runs tool window code system-aware, and WebView2 refuses (0x8007139F) a controller made from a thread
        ///  whose awareness is not its window's.
        /// </summary>
        public static IDisposable DpiScopeOf(IntPtr window)
        {
            IntPtr context = window == IntPtr.Zero ? IntPtr.Zero : GetWindowDpiAwarenessContext(window);
            IntPtr previous = context == IntPtr.Zero ? IntPtr.Zero : SetThreadDpiAwarenessContext(context);
            return new Restore(previous);
        }

        private sealed class Restore : IDisposable
        {
            private IntPtr _previous;

            public Restore(IntPtr previous) => _previous = previous;

            public void Dispose()
            {
                if (_previous != IntPtr.Zero)
                {
                    SetThreadDpiAwarenessContext(_previous);
                    _previous = IntPtr.Zero;
                }
            }
        }

        public static string Describe(HwndHost host)
        {
            try
            {
                IntPtr hwnd = host.Handle;
                if (hwnd == IntPtr.Zero)
                {
                    return "no window yet";
                }

                List<string> chain = new List<string>();
                for (IntPtr h = hwnd; h != IntPtr.Zero && chain.Count < 12; h = GetParent(h))
                {
                    chain.Add(Window(h));
                }

                IntPtr root = GetAncestor(hwnd, 2);
                return $"thread {GetCurrentThreadId()} (awareness {Awareness(GetThreadDpiAwarenessContext())}); chain: {string.Join(" < ", chain)}; root {Window(root)}";
            }
            catch (Exception e)
            {
                return "(not described: " + e.Message + ")";
            }
        }

        private static string Window(IntPtr hwnd)
        {
            StringBuilder name = new StringBuilder(128);
            GetClassName(hwnd, name, name.Capacity);
            uint thread = GetWindowThreadProcessId(hwnd, out uint process);
            return $"[{hwnd.ToInt64():X} {name} visible={IsWindowVisible(hwnd)} thread={thread} pid={process} awareness={Awareness(GetWindowDpiAwarenessContext(hwnd))} dpi={GetDpiForWindow(hwnd)}]";
        }

        private static string Awareness(IntPtr context) => GetAwarenessFromDpiAwarenessContext(context) switch
        {
            0 => "unaware",
            1 => "system",
            2 => "per-monitor",
            int other => other.ToString(),
        };
    }
}
