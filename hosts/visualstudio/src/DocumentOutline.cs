// The designer's outline in Visual Studio's Document Outline window: the window asks the active editor for an
// outline (IVsDocOutlineProvider) and hosts the window it returns. The designer pane returns a native window (an
// HwndSource) with a WebView2 that shows the outline panel attached to the designer's document.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.Web.WebView2.Wpf;
using Newtonsoft.Json.Linq;

namespace WinFormsNT.Designer.VisualStudio
{
    internal sealed class DocumentOutline : IDisposable
    {
        private const int WS_CHILD = 0x40000000;
        private const int WS_VISIBLE = 0x10000000;
        private const int WS_CLIPCHILDREN = 0x02000000;

        private readonly DesignerPane _pane;
        private readonly HwndSource _source;
        private readonly Grid _root = new Grid();
        private readonly TextBlock _hint = new TextBlock { Text = "The outline shows when the designer is ready.", Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap };
        private WebView2? _view;
        private string? _url;

        public DocumentOutline(DesignerPane pane, IntPtr parent)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _pane = pane;
            _hint.SetResourceReference(TextBlock.ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
            _root.SetResourceReference(Panel.BackgroundProperty, EnvironmentColors.ToolWindowBackgroundBrushKey);
            _root.Children.Add(_hint);
            _source = new HwndSource(new HwndSourceParameters("WinFormsNTDocumentOutline")
            {
                WindowStyle = WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN,
                ParentWindow = parent,
                Width = 300,
                Height = 400,
            })
            {
                RootVisual = _root,
                SizeToContent = SizeToContent.Manual,
            };
            Update();
        }

        public IntPtr Handle => _source.Handle;

        /// <summary>Shows the outline of the designer's document (once its client is ready).</summary>
        public void Update()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string? url = _pane.ToolWindowUrl("outline");
            if (url == null || url == _url)
            {
                return;
            }

            _url = url;
            if (_view == null)
            {
                // The arrows and Delete are the outline tree's, not Visual Studio's commands.
                _view = WebViews.Create(OnMessage, "Document Outline", treeKeys: true);
                _root.Children.Add(_view);
            }

            _hint.Visibility = Visibility.Collapsed;
            WebViews.Navigate(_view, url, "Document Outline");
        }

        /// <summary>Posts a message to the outline's page (a theme change).</summary>
        public void Post(string json) => WebViews.Post(_view, json);

        private void OnMessage(string json)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            JObject? message = Messages.ToHost(json);
            if ((string?)message?["type"] == "openFile")
            {
                _pane.OpenFile((string)message!["path"]!, (int?)message["line"]);
            }
            else if ((string?)message?["type"] == "viewReady")
            {
                // The page listens for theme changes from now on: it gets the current theme.
                Post(WebViews.ThemeMessage());
            }
        }

        public void Dispose()
        {
            _view?.Dispose();
            _view = null;
            _source.Dispose();
        }
    }
}
