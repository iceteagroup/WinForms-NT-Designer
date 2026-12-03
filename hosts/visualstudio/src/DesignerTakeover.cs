// another designer does not open winforms-nt forms: Visual Studio marks a form's .cs as SubType Form and
// may open it with another Windows Forms designer, which fails on winforms-nt's assemblies, whatever the priority of
// this extension's editor. When a document window other than a code editor is about to be shown for a winforms-nt
// form, it is closed and the form opens in the WinForms NT Designer instead (also one whose design is in another
// part, kept in one file, or built in its constructor, which opens read-only), or in the code editor when it is not a
// class the designer opens. A window of this designer shown without its editor is given it, so that Visual Studio
// reopens it at its next start.
using System;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;

namespace WinFormsNT.Designer.VisualStudio
{
    internal sealed class DesignerTakeover : IVsRunningDocTableEvents
    {
        private readonly DesignerPackage _package;

        public DesignerTakeover(DesignerPackage package) => _package = package;

        int IVsRunningDocTableEvents.OnBeforeDocumentWindowShow(uint docCookie, int fFirstShow, IVsWindowFrame pFrame)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (fFirstShow != 0 && pFrame != null)
            {
                TakeOver(pFrame);
            }

            return VSConstants.S_OK;
        }

        /// <summary>
        ///  The document windows already open when the package loads: the package loads in the background,
        ///  after Visual Studio restored its windows or ran /command File.OpenFile, so another designer may already
        ///  show a winforms-nt form (and fail to load it). Each such window is replaced as a window about to be shown is.
        /// </summary>
        public void SweepOpenWindows()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_package.GetService<SVsUIShell, IVsUIShell>() is not IVsUIShell shell || ErrorHandler.Failed(shell.GetDocumentWindowEnum(out IEnumWindowFrames frames)) || frames == null)
            {
                return;
            }

            IVsWindowFrame[] one = new IVsWindowFrame[1];
            System.Collections.Generic.List<IVsWindowFrame> all = new System.Collections.Generic.List<IVsWindowFrame>();
            while (frames.Next(1, one, out uint fetched) == VSConstants.S_OK && fetched == 1)
            {
                all.Add(one[0]);
            }

            foreach (IVsWindowFrame frame in all)
            {
                TakeOver(frame);
            }
        }

        /// <summary>Replaces a window of another designer on a winforms-nt form by the WinForms NT Designer (or the code editor).</summary>
        private void TakeOver(IVsWindowFrame pFrame)
        {
            try
            {
                pFrame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out object view);
                pFrame.GetGuidProperty((int)__VSFPROPID.VSFPROPID_guidEditorType, out Guid editor);
                pFrame.GetProperty((int)__VSFPROPID.VSFPROPID_pszMkDocument, out object document);
                pFrame.GetProperty((int)__VSFPROPID.VSFPROPID_Hierarchy, out object hierarchy);
                if (view is DesignerPane && editor != new Guid(Guids.EditorFactory))
                {
                    KeepEditor(pFrame, document as string);
                    return;
                }

                // Code editors and this extension's own windows stay; any other view of a .cs is a designer. A window not
                // realized yet (restored, never shown) has no view: its editor says what it is, and its first show comes here.
                if (view is DesignerPane || view is IVsCodeWindow || view is IVsTextView || editor == new Guid(Guids.EditorFactory)
                    || (view == null && (editor == Guid.Empty || editor == VSConstants.GUID_TextEditorFactory))
                    || document is not string path || !Messages.IsSourceFile(path)
                    || !DesignerEditorFactory.IsWinFormsNTProject(hierarchy as IVsHierarchy, path))
                {
                    return;
                }

                // A class the designer opens opens in the WinForms NT Designer; anything else in the code editor,
                // as another designer cannot load it.
                bool designable = DesignerEditorFactory.IsWinFormsNTForm(hierarchy as IVsHierarchy, path) && !Messages.IsDesignerPart(path);
                _package.Log(designable
                    ? $"{System.IO.Path.GetFileName(path)}: another designer ({editor:B}) was opening it; the WinForms NT Designer opens it instead."
                    : $"{System.IO.Path.GetFileName(path)} is not a class the WinForms NT Designer opens: it opens in the code editor.");
                // After this event: the frame is closed, then the file opens in the designer or the code editor.
                _package.JoinableTaskFactory.RunAsync(async () =>
                {
                    await _package.JoinableTaskFactory.SwitchToMainThreadAsync(alwaysYield: true);
                    pFrame.CloseFrame((uint)__FRAMECLOSE.FRAMECLOSE_PromptSave);
                    IVsWindowFrame frame;
                    if (designable)
                    {
                        VsShellUtilities.OpenDocumentWithSpecificEditor(_package, path, new Guid(Guids.EditorFactory), VSConstants.LOGVIEWID_Primary, out _, out _, out frame);
                    }
                    else
                    {
                        VsShellUtilities.OpenDocument(_package, path, VSConstants.LOGVIEWID_Code, out _, out _, out frame);
                    }

                    frame?.Show();
                }).FileAndForget("WinFormsNT.Designer/Takeover");
            }
            catch (Exception e)
            {
                _package.Log("Takeover: " + e.Message);
            }
        }

        /// <summary>
        ///  A window of this designer is told its editor. Visual Studio keeps each window's editor in the solution's
        ///  layout and reopens the window with it at the next start; a window it opened for this editor through a project
        ///  (the takeover above, Open in WinForms NT Designer) had none (Guid.Empty), and Visual Studio's next start left it
        ///  out: a form open in the designer did not come back.
        /// </summary>
        private void KeepEditor(IVsWindowFrame frame, string? path)
        {
            Guid editor = new Guid(Guids.EditorFactory);
            int hr = frame.SetGuidProperty((int)__VSFPROPID.VSFPROPID_guidEditorType, ref editor);
            if (ErrorHandler.Failed(hr))
            {
                _package.Log($"{System.IO.Path.GetFileName(path)}: its window could not be given the designer's editor (0x{hr:X8}); Visual Studio may not reopen it at its next start.");
            }
        }

        int IVsRunningDocTableEvents.OnAfterFirstDocumentLock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining) => VSConstants.S_OK;

        int IVsRunningDocTableEvents.OnBeforeLastDocumentUnlock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining) => VSConstants.S_OK;

        int IVsRunningDocTableEvents.OnAfterSave(uint docCookie) => VSConstants.S_OK;

        int IVsRunningDocTableEvents.OnAfterAttributeChange(uint docCookie, uint grfAttribs) => VSConstants.S_OK;

        int IVsRunningDocTableEvents.OnAfterDocumentWindowHide(uint docCookie, IVsWindowFrame pFrame) => VSConstants.S_OK;
    }
}
