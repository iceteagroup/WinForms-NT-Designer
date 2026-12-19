// WebView2 for the designer pages: one user-data folder for the extension, the loader from the extension's
// folder, messages as JSON, and navigation kept to the designer server.
using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace WinFormsNT.Designer.VisualStudio
{
    internal static class WebViews
    {
        private static bool s_loaderSet;
        private static System.Threading.Tasks.Task<CoreWebView2Environment>? s_environment;

        /// <summary>
        ///  The one WebView2 environment of the extension's pages, as WebView2 recommends for several views on one
        ///  user-data folder (each page made its own through CreationProperties).
        /// </summary>
        private static async System.Threading.Tasks.Task<CoreWebView2Environment> SharedEnvironmentAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            SetLoader();
            if (s_environment == null || s_environment.IsFaulted || s_environment.IsCanceled)
            {
                s_environment = CoreWebView2Environment.CreateAsync(null, DataFolder());
            }

            return await s_environment;
        }

        /// <summary>
        ///  The pages' WebView2 data folder, one per instance of Visual Studio: in the instance's own local data
        ///  folder (%LocalAppData%\Microsoft\VisualStudio\18.0_xxxxxxxx, ...Exp for the experimental one). Instances that
        ///  shared one folder could not both start their pages (WebView2 takes a folder for one browser process at a
        ///  time, with the options of the first). Without the shell's answer, the user's folder as before.
        /// </summary>
        private static string DataFolder()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string? instance = null;
            try
            {
                if (ServiceProvider.GlobalProvider.GetService(typeof(SVsShell)) is IVsShell shell
                    && ErrorHandler.Succeeded(shell.GetProperty((int)__VSSPROPID4.VSSPROPID_LocalAppDataDir, out object value)))
                {
                    instance = value as string;
                }
            }
            catch (Exception)
            {
                // The user's folder below.
            }

            return string.IsNullOrEmpty(instance)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinFormsNT.Designer", "WebView2")
                : Path.Combine(instance, "WinFormsNT.Designer", "WebView2");
        }

        /// <summary>Shows a page: the view starts in the shared environment first (setting Source alone would make its own).</summary>
        public static void Navigate(WebView2 view, string url, string name)
        {
            if (DesignerPackage.Instance is not DesignerPackage package)
            {
                return;
            }

            package.JoinableTaskFactory.RunAsync(async () =>
            {
                try
                {
                    CoreWebView2Environment environment = await SharedEnvironmentAsync();
                    await package.JoinableTaskFactory.SwitchToMainThreadAsync();
                    // When the view's window exists (a tool window's), the controller is created in this call, on a
                    // thread Visual Studio leaves system-aware: WebView2 refuses it (0x8007139F) for the per-monitor window,
                    // so the call is made in the window's own DPI awareness. (A window built later makes it in BuildWindowCore.)
                    System.Threading.Tasks.Task started;
                    using (HostWindows.DpiScopeOf(view.Handle))
                    {
                        started = view.EnsureCoreWebView2Async(environment);
                    }

                    // A view whose window never comes (closed while starting, a tool window never shown) would hold this
                    // task, and Visual Studio's shutdown joins the package's tasks: the wait ends with the package.
                    await started.WithCancellation(package.DisposalToken);
                    // No Inspect in the page's context menu (the text boxes'), and no F12: the developer tools are the
                    // browser's, not the designer's.
                    view.CoreWebView2.Settings.AreDevToolsEnabled = false;
                    view.Source = new Uri(url);
                }
                catch (OperationCanceledException) when (package.DisposalToken.IsCancellationRequested)
                {
                    // Visual Studio is closing.
                }
                catch (Exception e)
                {
                    package.Log($"{name}: the page could not be shown: {e.Message} Host: {HostWindows.Describe(view)}.");
                }
            }).FileAndForget("WinFormsNT.Designer/WebView");
        }

        public static WebView2 Create(Action<string> onMessage, string name = "Designer", bool treeKeys = false)
        {
            // Its window in its parent's DPI awareness, clipping the windows above it.
            WebView2 view = new HostedWebView2 { TreeKeys = treeKeys };
            view.WebMessageReceived += (_, e) => onMessage(e.WebMessageAsJson);
            // The theme's background until the page draws (not WebView2's white, nor black).
            System.Drawing.Color background = VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowBackgroundColorKey);
            view.DefaultBackgroundColor = background;
            view.CoreWebView2InitializationCompleted += (_, e) =>
            {
                if (!e.IsSuccess || view.CoreWebView2 == null)
                {
                    DesignerPackage.Instance?.Log($"{name}: WebView2 did not start: {e.InitializationException}");
                    return;
                }

                view.CoreWebView2.NavigationCompleted += (_, n) =>
                {
                    if (!n.IsSuccess)
                    {
                        DesignerPackage.Instance?.Log($"{name}: the page did not load ({n.WebErrorStatus}).");
                    }
                };
                view.CoreWebView2.ProcessFailed += (_, f) => DesignerPackage.Instance?.Log($"{name}: the WebView2 process failed ({f.ProcessFailedKind}).");

                // Links and window.open stay out of the designer (the client opens nothing outside it).
                view.CoreWebView2.NewWindowRequested += (_, n) => n.Handled = true;
                view.CoreWebView2.NavigationStarting += (_, n) =>
                {
                    if (!Uri.TryCreate(n.Uri, UriKind.Absolute, out Uri? uri) || uri.Host != "127.0.0.1")
                    {
                        n.Cancel = true;
                    }
                };
            };
            return view;
        }

        /// <summary>Posts a JSON message to the page (dropped while the page is not loaded).</summary>
        public static void Post(WebView2? view, string json)
        {
            try
            {
                view?.CoreWebView2?.PostWebMessageAsJson(json);
            }
            catch (InvalidOperationException)
            {
            }
            catch (COMException)
            {
            }
        }

        /// <summary>Visual Studio's theme: dark when its tool windows' background is dark.</summary>
        public static string Theme()
        {
            System.Drawing.Color c = VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowBackgroundColorKey);
            return (c.R * 299 + c.G * 587 + c.B * 114) / 1000 < 128 ? "dark" : "light";
        }

        /// <summary>
        ///  The theme message of the bridge: Visual Studio's theme, its colors by their own names
        ///  (ThemeColors.Names, read from the color service) and the environment font. On the UI thread.
        /// </summary>
        public static string ThemeMessage()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            // Built once for a theme and font: every page that asks, and every page told of a change, gets the same.
            return s_themeMessage ??= BuildThemeMessage();
        }

        /// <summary>The theme or the environment font changed: the next <see cref="ThemeMessage"/> reads them again.</summary>
        public static void InvalidateThemeMessage()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            s_themeMessage = null;
        }

        private static string? s_themeMessage;

        private static string BuildThemeMessage()
        {
            string? family = null;
            int? size = null;
            try
            {
                System.Windows.Application? application = System.Windows.Application.Current;
                family = (application?.TryFindResource(VsFonts.EnvironmentFontFamilyKey) as System.Windows.Media.FontFamily)?.Source;
                if (application?.TryFindResource(VsFonts.EnvironmentFontSizeKey) is double points)
                {
                    size = ThemeColors.FontSize(points);
                }
            }
            catch (InvalidOperationException)
            {
                // No environment font: the page keeps its own.
            }

            return Messages.Theme(Theme(), ThemeColors.Read(ThemedColor, s_hasShellColors.Value), family, size);
        }

        /// <summary>A theme color's ARGB from Visual Studio's color service; 0 for a color the theme does not have.</summary>
        private static uint? ThemedColor(Guid category, string name, bool foreground)
        {
            var key = new ThemeResourceKey(category, name, foreground ? ThemeResourceKeyType.ForegroundColor : ThemeResourceKeyType.BackgroundColor);
            return unchecked((uint)VSColorTheme.GetThemedColor(key).ToArgb());
        }

        /// <summary>
        ///  Whether this Visual Studio has the Shell colors (2026, version 18, on): an earlier one is not asked for them.
        ///  Read once: the process's version does not change.
        /// </summary>
        private static readonly Lazy<bool> s_hasShellColors = new Lazy<bool>(HasShellColors);

        private static bool HasShellColors()
        {
            try
            {
                using (var process = System.Diagnostics.Process.GetCurrentProcess())
                {
                    return process.MainModule.FileVersionInfo.FileMajorPart >= 18;
                }
            }
            catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception || e is NotSupportedException)
            {
                return false;
            }
        }

        private static void SetLoader()
        {
            if (s_loaderSet)
            {
                return;
            }

            s_loaderSet = true;
            string arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";
            string folder = Path.Combine(Path.GetDirectoryName(typeof(WebViews).Assembly.Location)!, "runtimes", arch, "native");
            try
            {
                if (File.Exists(Path.Combine(folder, "WebView2Loader.dll")))
                {
                    CoreWebView2Environment.SetLoaderDllFolderPath(folder);
                }
            }
            catch (InvalidOperationException)
            {
                // A WebView2 environment exists already in this process: its loader is used.
            }
        }
    }
}
