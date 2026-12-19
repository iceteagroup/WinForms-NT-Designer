// The WebView2 control of the designer's pages, without Visual Studio's types (the tests link this file
// and build its window in a real one).
using System.Runtime.InteropServices;
using System.Windows.Input;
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
        /// <summary>
        ///  Home, End, Page Up and Page Down (alone, with Shift or with Ctrl) stay the page's. WebView2 hands them to WPF
        ///  as accelerator keys, and Visual Studio ran them as its own commands (End showed the Toolbox and put the focus
        ///  in its search box) instead of a text box moving its caret. Raising no KeyDown leaves the key unhandled, so
        ///  the browser takes it.
        /// </summary>
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (!PageKey(e))
            {
                base.OnPreviewKeyDown(e);
            }
        }

        /// <summary>See <see cref="OnPreviewKeyDown"/>.</summary>
        protected override void OnPreviewKeyUp(KeyEventArgs e)
        {
            if (!PageKey(e))
            {
                base.OnPreviewKeyUp(e);
            }
        }

        /// <summary>
        ///  Whether the arrows and Delete stay the page's too: the outline's (its tree moves the selection with the arrows
        ///  and deletes it with Delete). Visual Studio ran them as its commands instead, which the outline's window does
        ///  not take (the Document Outline window passed them to the designer, whose arrows move the control).
        /// </summary>
        public bool TreeKeys { get; set; }

        private bool PageKey(KeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0)
            {
                return false;
            }

            if (e.Key is Key.Home or Key.End or Key.PageUp or Key.PageDown)
            {
                return true;
            }

            return TreeKeys && (Keyboard.Modifiers & ModifierKeys.Control) == 0 && e.Key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Delete;
        }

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
