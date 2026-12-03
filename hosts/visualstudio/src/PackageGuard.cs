// When the package is not registered . After a per-user install into a new instance (a new root
// suffix), Visual Studio was seen loading the extension's MEF parts (the badged icons of Solution Explorer) but not its
// package: its pkgdef was not merged until `devenv /updateconfiguration`, so no editor factory, no takeover, and forms
// opened in another designer. The MEF part is the only code that runs then: the first time it badges a form with no
// package loaded, it asks the shell to load the package; when the shell does not know it, it marks the extensions as
// changed (the file Visual Studio checks at start to rebuild its configuration) and tells the user to restart.
using System;
using System.IO;
using System.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace WinFormsNT.Designer.VisualStudio
{
    internal static class PackageGuard
    {
        private static int s_checked;

        /// <summary>Once per process, from the MEF part: loads the package, or has the next start register it.</summary>
        public static void Check()
        {
            if (DesignerPackage.Instance != null || Interlocked.Exchange(ref s_checked, 1) == 1)
            {
                return;
            }

            // Fire and forget on purpose: the MEF part must not wait for the UI thread, and every failure is caught below.
#pragma warning disable VSSDK007
            ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                try
                {
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                    if (DesignerPackage.Instance != null || !(ServiceProvider.GlobalProvider.GetService(typeof(SVsShell)) is IVsShell shell))
                    {
                        return;
                    }

                    Guid package = new Guid(Guids.Package);
                    if (ErrorHandler.Succeeded(shell.IsPackageInstalled(ref package, out int installed)) && installed != 0)
                    {
                        // Registered, not loaded yet (its autoload comes later): load it now, as a form is in view.
                        shell.LoadPackage(ref package, out _);
                        return;
                    }

                    string? marker = ConfigurationMarker();
                    if (marker != null)
                    {
                        File.WriteAllText(marker, string.Empty);
                        File.SetLastWriteTimeUtc(marker, DateTime.UtcNow);
                    }

                    VsShellUtilities.ShowMessageBox(ServiceProvider.GlobalProvider,
                        "WinForms NT Designer is installed, but this instance of Visual Studio has not registered it yet, so forms open in another designer. "
                        + (marker != null ? "Restart Visual Studio to finish the installation." : "Run 'devenv /updateconfiguration' and restart Visual Studio."),
                        "WinForms NT Designer", OLEMSGICON.OLEMSGICON_WARNING, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
                }
                catch (Exception)
                {
                    // Best effort: the check must never break Solution Explorer.
                }
            }).FileAndForget("WinFormsNT.Designer/PackageGuard");
#pragma warning restore VSSDK007
        }

        /// <summary>The <c>extensions.configurationchanged</c> file of a per-user install (the extension's folder's parent is <c>Extensions</c>), or null.</summary>
        internal static string? ConfigurationMarker()
        {
            string? folder = Path.GetDirectoryName(typeof(PackageGuard).Assembly.Location);
            string? extensions = folder == null ? null : Path.GetDirectoryName(folder);
            return extensions != null && string.Equals(Path.GetFileName(extensions), "Extensions", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(extensions, "extensions.configurationchanged")
                : null;
        }
    }
}
