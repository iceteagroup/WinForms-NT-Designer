// The WebView2 control of the designer's pages, without Visual Studio's types (the tests link this file
// and build its window in a real one).
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Wpf;

namespace WinFormsNT.Designer.VisualStudio
{
    /// <summary>
    ///  The WebView2 control of the designer's pages. Its window is made in its parent's DPI awareness: Visual
    ///  Studio lays out tool windows system-aware, which made a system-aware child of the per-monitor main window. And the
    ///  window clips the sibling windows above it, which WebView2's own does not: the page drew over the windows
    ///  Visual Studio puts above it, the tool windows that slide out from its sides above all (an auto-hidden Toolbox
    ///  showed only its title bar over the designer).
    /// </summary>
    internal sealed class HostedWebView2 : WebView2
    {
        protected override HandleRef BuildWindowCore(HandleRef hwndParent)
        {
            using (HostWindows.DpiScopeOf(hwndParent.Handle))
            {
                HandleRef window = base.BuildWindowCore(hwndParent);
                HostWindows.ClipSiblings(window.Handle);
                return window;
            }
        }
    }
}
