// The designer's editor factory (Phase 12): the editor of a winforms-nt form's .cs (double-click, View
// Designer, Open With). Its priority is above the code editor's; for any other file it answers VS_E_UNSUPPORTEDFORMAT
// and Visual Studio opens the next editor (the code editor, or another designer in a UseWindowsForms project).
// Visual Studio does not try the next editor for a window it bound to this one without trying it (a file opened while
// the solution loads): the factory chooses the editor first (IVsEditorFactoryChooser).
// The document data is the file's text buffer (the code editor shares it); the view is a DesignerPane.
using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;

namespace WinFormsNT.Designer.VisualStudio
{
    [Guid(Guids.EditorFactory)]
    internal sealed class DesignerEditorFactory : IVsEditorFactory, IVsEditorFactoryChooser
    {
        private readonly DesignerPackage _package;
        private IOleServiceProvider? _site;

        public DesignerEditorFactory(DesignerPackage package) => _package = package;

        public int SetSite(IOleServiceProvider psp)
        {
            _site = psp;
            return VSConstants.S_OK;
        }

        public int Close() => VSConstants.S_OK;

        public int MapLogicalView(ref Guid rguidLogicalView, out string? pbstrPhysicalView)
        {
            // The designer view is "Design"; the primary view (a double-click) has none. Code and text views are not ours.
            pbstrPhysicalView = rguidLogicalView == VSConstants.LOGVIEWID_Designer ? "Design" : null;
            return rguidLogicalView == VSConstants.LOGVIEWID_Primary || rguidLogicalView == VSConstants.LOGVIEWID_Designer ? VSConstants.S_OK : VSConstants.E_NOTIMPL;
        }

        /// <summary>
        ///  The editor that opens the file, asked before the editor is created: a winforms-nt form keeps the
        ///  designer (S_FALSE); another file goes to its language's editor with the same view, which is the built-in
        ///  designer for the designer view of a UseWindowsForms form and the code otherwise, as without this extension (a
        ///  winforms-nt project's other files as code, see <see cref="EditorChoice.For"/>).
        ///  Visual Studio also asks for a window it bound to this editor without trying it, where a file declined in
        ///  CreateEditorInstance showed an error page (0x80041FEB) instead of opening in the next editor.
        /// </summary>
        public int ChooseEditorFactory(string pszMkDocument, IVsHierarchy pHier, uint itemid, IntPtr punkDocDataExisting, ref Guid rguidLogicalView,
            out Guid pguidEditorTypeActual, out Guid pguidLogicalViewActual)
        {
            pguidEditorTypeActual = Guid.Empty;
            pguidLogicalViewActual = Guid.Empty;
            try
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                string path = pszMkDocument ?? "";
                bool form = IsWinFormsNTForm(pHier, path);
                bool project = form || IsWinFormsNTProject(pHier, path);
                if (EditorChoice.For(path, rguidLogicalView, form, Messages.IsDesignerPart(path), project) is not { } other
                    || !IsRegisteredEditor(other.Editor))
                {
                    return VSConstants.S_FALSE;
                }

                pguidEditorTypeActual = other.Editor;
                pguidLogicalViewActual = other.LogicalView;
                return VSConstants.S_OK;
            }
            catch (Exception e)
            {
                // Without a choice the designer is tried, as before; it declines a file that is not a winforms-nt form.
                _package.Log("Choosing the editor: " + e.Message);
                return VSConstants.S_FALSE;
            }
        }

        public int CreateEditorInstance(uint grfCreateDoc, string pszMkDocument, string pszPhysicalView, IVsHierarchy pvHier, uint itemid, IntPtr punkDocDataExisting,
            out IntPtr ppunkDocView, out IntPtr ppunkDocData, out string pbstrEditorCaption, out Guid pguidCmdUI, out int pgrfCDW)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ppunkDocView = IntPtr.Zero;
            ppunkDocData = IntPtr.Zero;
            pbstrEditorCaption = "";
            // The Windows Forms designer UI context while the designer is active: the Layout toolbar
            // shows and the Format menu appears, as with another designer; their commands come to the pane.
            pguidCmdUI = new Guid(Guids.WindowsFormsDesignerContext);
            pgrfCDW = 0;
            if ((grfCreateDoc & (VSConstants.CEF_OPENFILE | VSConstants.CEF_SILENT)) == 0)
            {
                return VSConstants.E_INVALIDARG;
            }

            // Other files, and a double-click on the .Designer.cs or .Designer.vb (its code, as in Visual Studio), go to the next editor.
            bool designerPart = Messages.IsDesignerPart(pszMkDocument);
            if (!IsWinFormsNTForm(pvHier, pszMkDocument) || (designerPart && string.IsNullOrEmpty(pszPhysicalView)))
            {
                return VSConstants.VS_E_UNSUPPORTEDFORMAT;
            }

            IVsTextLines? lines;
            if (punkDocDataExisting != IntPtr.Zero)
            {
                lines = Marshal.GetObjectForIUnknown(punkDocDataExisting) as IVsTextLines;
                if (lines == null)
                {
                    return VSConstants.VS_E_INCOMPATIBLEDOCDATA;
                }
            }
            else
            {
                lines = CreateTextBuffer();
            }

            DesignerPane pane = new DesignerPane(_package, pszMkDocument);
            ppunkDocView = Marshal.GetIUnknownForObject(pane);
            ppunkDocData = Marshal.GetIUnknownForObject(lines);
            pbstrEditorCaption = " [Design]";
            return VSConstants.S_OK;
        }

        /// <summary>
        ///  A winforms-nt form: the project system's answer when it has one (the capability WinFormsNT that the
        ///  winforms-nt package adds, and not WindowsForms, which UseWindowsForms adds); else the file checks of
        ///  <see cref="Messages.IsWinFormsNTForm"/> (a package from before the capability, a project not restored yet).
        /// </summary>
        internal static bool IsWinFormsNTForm(IVsHierarchy? hierarchy, string path)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return Messages.IsDesignable(path) && System.IO.File.Exists(Messages.CodeFile(path)) && IsWinFormsNTProject(hierarchy, path);
        }

        /// <summary>The file's project is a winforms-nt project (the capability, else the file checks).</summary>
        internal static bool IsWinFormsNTProject(IVsHierarchy? hierarchy, string path)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (hierarchy != null)
            {
                if (hierarchy.IsCapabilityMatch("WindowsForms"))
                {
                    return false;
                }

                if (hierarchy.IsCapabilityMatch("WinFormsNT"))
                {
                    return true;
                }
            }

            return Messages.FindProject(path) is string project && Messages.IsWinFormsNTProject(project);
        }

        /// <summary>The editor is registered in this Visual Studio (Visual Studio fails a choice of an editor it does not have).</summary>
        private bool IsRegisteredEditor(Guid editor)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            using RegistryKey? root = VSRegistry.RegistryRoot(_package, __VsLocalRegistryType.RegType_Configuration, writable: false);
            using RegistryKey? key = root?.OpenSubKey(@"Editors\" + editor.ToString("B"));
            return key != null;
        }

        /// <summary>A new text buffer for the file (the running document table loads it), with its language from the extension.</summary>
        private IVsTextLines CreateTextBuffer()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ILocalRegistry registry = (ILocalRegistry)_package.GetServiceOnMain(typeof(SLocalRegistry));
            Guid clsid = typeof(VsTextBufferClass).GUID;
            Guid iid = VSConstants.IID_IUnknown;
            ErrorHandler.ThrowOnFailure(registry.CreateInstance(clsid, null, ref iid, (uint)CLSCTX.CLSCTX_INPROC_SERVER, out IntPtr unknown));
            try
            {
                IVsTextLines lines = (IVsTextLines)Marshal.GetObjectForIUnknown(unknown);
                if (lines is IObjectWithSite withSite && _site != null)
                {
                    withSite.SetSite(_site);
                }

                if (lines is IVsUserData data)
                {
                    Guid detect = VSConstants.VsTextBufferUserDataGuid.VsBufferDetectLangSID_guid;
                    data.SetData(ref detect, true);
                }

                return lines;
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }
    }
}
