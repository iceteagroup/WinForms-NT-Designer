// The extension's menu commands (Phase 12), declared in vsix/Commands.vsct: "Open in WinForms NT Designer" on a
// form in Solution Explorer, View > Other Windows > WinForms NT Toolbox and WinForms NT Properties, and Rewrite in
// Modern C# (Tools and Format menus) on the designer in front.
using System;
using System.ComponentModel.Design;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace WinFormsNT.Designer.VisualStudio
{
    internal static class Commands
    {
        public const int OpenInDesigner = 0x0100;
        public const int ShowToolbox = 0x0101;
        public const int ShowProperties = 0x0102;
        public const int RewriteModern = 0x0103;
        public const int RewriteModernShort = 0x0104;

        private static readonly Guid s_set = new Guid(Guids.CommandSet);

        public static async Task InitializeAsync(DesignerPackage package)
        {
            await package.JoinableTaskFactory.SwitchToMainThreadAsync();
            if (await package.GetServiceAsync(typeof(IMenuCommandService)) is not OleMenuCommandService service)
            {
                package.Log("The menu commands are not available (no menu command service).");
                return;
            }

            OleMenuCommand open = new OleMenuCommand((_, _) => Open(package), new CommandID(s_set, OpenInDesigner));
            open.BeforeQueryStatus += (_, _) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                open.Visible = open.Enabled = SelectedForm(package) != null;
            };
            service.AddCommand(open);
            service.AddCommand(new MenuCommand((_, _) => package.ShowToolWindow("toolbox"), new CommandID(s_set, ShowToolbox)));
            service.AddCommand(new MenuCommand((_, _) => package.ShowToolWindow("properties"), new CommandID(s_set, ShowProperties)));

            // Rewrite in Modern C#: the designer server's command, run in the designer in front; shown only there.
            foreach ((int id, string commandId) in new[] { (RewriteModern, "code.rewriteModern"), (RewriteModernShort, "code.rewriteModernShort") })
            {
                OleMenuCommand rewrite = new OleMenuCommand((_, _) =>
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    package.FrontPane?.Post(Messages.Command(commandId));
                }, new CommandID(s_set, id));
                rewrite.BeforeQueryStatus += (_, _) =>
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    rewrite.Visible = rewrite.Enabled = package.FrontPane != null;
                };
                service.AddCommand(rewrite);
            }
        }

        /// <summary>The form's .cs in the designer (also for its .Designer.cs, whose double-click opens its code).</summary>
        private static void Open(DesignerPackage package)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (SelectedForm(package) is not string path)
            {
                return;
            }

            try
            {
                // The primary view, as the takeover opens it: with the Designer view Visual Studio answered E_FAIL.
                VsShellUtilities.OpenDocumentWithSpecificEditor(package, Messages.CodeFile(path), new Guid(Guids.EditorFactory), VSConstants.LOGVIEWID_Primary,
                    out _, out _, out IVsWindowFrame frame);
                frame?.Show();
            }
            catch (Exception e)
            {
                package.Log($"{Path.GetFileName(path)} could not be opened in the designer: {e.Message}");
            }
        }

        /// <summary>The one item selected in Solution Explorer, when it is a winforms-nt form's file; else null.</summary>
        private static string? SelectedForm(DesignerPackage package)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (package.GetServiceOnMain(typeof(SVsShellMonitorSelection)) is not IVsMonitorSelection selection
                || ErrorHandler.Failed(selection.GetCurrentSelection(out IntPtr hierarchyPointer, out uint item, out IVsMultiItemSelect multiple, out IntPtr containerPointer)))
            {
                return null;
            }

            try
            {
                if (multiple != null || hierarchyPointer == IntPtr.Zero || item == VSConstants.VSITEMID_NIL || item == VSConstants.VSITEMID_ROOT)
                {
                    return null;
                }

                if (Marshal.GetObjectForIUnknown(hierarchyPointer) is not IVsHierarchy hierarchy)
                {
                    return null;
                }

                // The document's path as the project spells it (the canonical name is in lower case).
                string? path = null;
                if (hierarchy is IVsProject project && ErrorHandler.Succeeded(project.GetMkDocument(item, out string document)))
                {
                    path = document;
                }
                else if (ErrorHandler.Succeeded(hierarchy.GetCanonicalName(item, out string canonical)))
                {
                    path = canonical;
                }

                return path is string file && file.Length > 0 && DesignerEditorFactory.IsWinFormsNTForm(hierarchy, file) ? file : null;
            }
            finally
            {
                if (hierarchyPointer != IntPtr.Zero)
                {
                    Marshal.Release(hierarchyPointer);
                }

                if (containerPointer != IntPtr.Zero)
                {
                    Marshal.Release(containerPointer);
                }
            }
        }
    }
}
