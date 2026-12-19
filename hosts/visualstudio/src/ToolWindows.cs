// The toolbox, properties and outline as Visual Studio tool windows (Phase 12): each one shows its panel of the
// web client, attached to the active designer's document; the toolbox's choices go to that designer.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.Web.WebView2.Wpf;
using Newtonsoft.Json.Linq;

namespace WinFormsNT.Designer.VisualStudio
{
    public abstract class DesignerToolWindow : ToolWindowPane
    {
        private readonly TextBlock _empty = new TextBlock { Text = ToolWindowFollow.EmptyHint(null), Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap };
        private WebView2? _view;
        private string? _url;

        protected DesignerToolWindow(string kind, string caption)
            : base(null)
        {
            Kind = kind;
            Caption = caption;
            // The tool's glyph with the WinForms NT badge, so the window tells itself apart from WPF NT's and Visual Studio's.
            BitmapImageMoniker = FormImages.ToolWindow(kind);
            // The hint in the theme's text color (the default black does not show on the dark theme).
            _empty.SetResourceReference(TextBlock.ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
            Grid grid = new Grid();
            grid.SetResourceReference(Panel.BackgroundProperty, EnvironmentColors.ToolWindowBackgroundBrushKey);
            grid.Children.Add(_empty);
            Content = grid;
        }

        public string Kind { get; }

        /// <summary>Shows the panel of the designer (or the hint without one).</summary>
        internal void Attach(DesignerPane? pane)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                AttachCore(pane);
            }
            catch (Exception e)
            {
                DesignerPackage.Instance?.Log($"{Caption}: could not show the designer's {Kind}: {e}");
            }
        }

        private void AttachCore(DesignerPane? pane)
        {
            string? url = pane?.ToolWindowUrl(Kind);
            if (url == null)
            {
                // A designer without its form names its file, also when the hint was up already.
                _empty.Text = ToolWindowFollow.EmptyHint(pane?.File);
            }

            if (url == _url)
            {
                return;
            }

            _url = url;
            DesignerPackage.Instance?.Log(url == null
                ? $"{Caption}: no designer {(pane == null ? "is open" : "is ready yet")}."
                : $"{Caption}: the {Kind} of {System.IO.Path.GetFileName(pane!.File)} (document {pane.DocumentId}).");
            if (url == null)
            {
                if (_view != null)
                {
                    _view.Visibility = Visibility.Collapsed;
                }

                _empty.Visibility = Visibility.Visible;
                return;
            }

            if (_view == null)
            {
                // The outline's arrows and Delete are its tree's, not Visual Studio's commands.
                _view = WebViews.Create(OnMessage, Caption, treeKeys: Kind == "outline");
                ((Grid)Content).Children.Add(_view);
            }

            _empty.Visibility = Visibility.Collapsed;
            _view.Visibility = Visibility.Visible;
            WebViews.Navigate(_view, url, Caption);
        }

        /// <summary>Posts a message to the tool window's page (a theme change).</summary>
        internal void Post(string json) => WebViews.Post(_view, json);

        private void OnMessage(string json)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            JObject? message = Messages.ToHost(json);
            // What a tool window's page has to say is shown whether a designer is active or not.
            if (message != null && (string?)message["type"] == "notice")
            {
                DesignerPackage.Instance?.ShowNotice((string)message["message"]!);
                return;
            }

            // An editor's dialog opened from a tool window as a window of the system: modal over Visual Studio
            //, whether a designer is active or not.
            if (message != null && (string?)message["type"] == "nativeDialog")
            {
                NativeDialogOwner.Own((long)message["handle"]!, line => DesignerPackage.Instance?.Log(line));
                return;
            }

            DesignerPane? active = DesignerPackage.Instance?.ActivePane;
            if (message == null || active == null)
            {
                return;
            }

            switch ((string?)message["type"])
            {
                case "viewReady":
                    // The page listens for theme changes from now on: it gets the current theme.
                    Post(WebViews.ThemeMessage());
                    break;
                case "tool":
                    active.Post(Messages.Tool((string?)message["itemId"]));
                    break;
                case "addTool":
                    active.Post(Messages.AddTool((string)message["itemId"]!));
                    break;
                case "openFile":
                    active.OpenFile((string)message["path"]!, (int?)message["line"], (int?)message["column"]);
                    break;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _view?.Dispose();
                _view = null;
            }

            base.Dispose(disposing);
        }
    }

    [Guid(Guids.ToolboxWindow)]
    public sealed class ToolboxToolWindow : DesignerToolWindow
    {
        public ToolboxToolWindow()
            : base("toolbox", "WinForms NT Toolbox")
        {
            // An icon on the tab, as Visual Studio's own tool windows have: not only the title tells them apart.
            BitmapImageMoniker = KnownMonikers.WindowsFormToolBox;
        }
    }

    [Guid(Guids.PropertiesWindow)]
    public sealed class PropertiesToolWindow : DesignerToolWindow
    {
        public PropertiesToolWindow()
            : base("properties", "WinForms NT Properties")
        {
            // An icon on the tab, as Visual Studio's own tool windows have: not only the title tells them apart.
            BitmapImageMoniker = KnownMonikers.Property;
        }
    }

    [Guid(Guids.OutlineWindow)]
    public sealed class OutlineToolWindow : DesignerToolWindow
    {
        public OutlineToolWindow()
            : base("outline", "WinForms NT Outline")
        {
            // An icon on the tab, as Visual Studio's own tool windows have: not only the title tells them apart.
            BitmapImageMoniker = KnownMonikers.DocumentOutline;
        }
    }
}
