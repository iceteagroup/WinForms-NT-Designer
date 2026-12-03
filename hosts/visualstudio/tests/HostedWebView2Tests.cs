using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Interop;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    /// <summary>
    ///  The window of a designer page's WebView2, built in a real parent window as Visual Studio's main window is
    ///  (a WPF HwndSource): it clips the sibling windows above it, which WebView2's own window does not, so that the tool
    ///  windows Visual Studio slides out over the page are not drawn over by it. It stays a visible child that clips its
    ///  children, as WebView2 makes it.
    /// </summary>
    public sealed class HostedWebView2Tests
    {
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);

        private const int GwlStyle = -16;
        private const int WsChild = 0x40000000, WsVisible = 0x10000000, WsClipSiblings = 0x04000000, WsClipChildren = 0x02000000;

        [Fact]
        public void ThePagesWindow_ClipsTheWindowsAboveIt()
        {
            int style = 0;
            bool childOfTheParent = false;
            Exception? failure = null;
            Thread ui = new(() =>
            {
                try
                {
                    // Not shown: a parent the test makes for itself, never in front of anything.
                    using HwndSource parent = new(new HwndSourceParameters("HostedWebView2Probe") { WindowStyle = WsClipChildren, Width = 400, Height = 300 });
                    using HostedWebView2 view = new();
                    parent.RootVisual = view;
                    style = GetWindowLong(view.Handle, GwlStyle);
                    childOfTheParent = view.Handle != IntPtr.Zero && GetParent(view.Handle) == parent.Handle;
                    parent.RootVisual = null;
                }
                catch (Exception e)
                {
                    failure = e;
                }
            });
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            Assert.True(ui.Join(TimeSpan.FromSeconds(30)));

            Assert.Null(failure);
            Assert.True(childOfTheParent);
            Assert.Equal(WsClipSiblings, style & WsClipSiblings);
            Assert.Equal(WsChild | WsVisible | WsClipChildren, style & (WsChild | WsVisible | WsClipChildren));
        }
    }
}
