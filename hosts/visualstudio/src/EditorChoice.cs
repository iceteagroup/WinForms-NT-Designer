// Which editor opens a file that Visual Studio handed to the designer's editor factory. No Visual Studio
// types: the host's tests check it on any machine.
using System;

namespace WinFormsNT.Designer.VisualStudio
{
    /// <summary>
    ///  The editor factory's choice (IVsEditorFactoryChooser): the WinForms NT Designer for a winforms-nt form, else the
    ///  editor Visual Studio would have opened without it. Visual Studio asks before it creates the editor, also for a
    ///  window it bound to this editor without trying it (a file opened while the solution loads, by /command
    ///  File.OpenFile or by the project's default editor), where a declined file was not given to the next editor and
    ///  showed an error page (0x80041FEB) instead of another designer or the code.
    /// </summary>
    internal static class EditorChoice
    {
        /// <summary>The primary view (VSConstants.LOGVIEWID_Primary): a double-click, File.OpenFile.</summary>
        public static readonly Guid PrimaryView = Guid.Empty;

        /// <summary>The code view (VSConstants.LOGVIEWID_Code).</summary>
        public static readonly Guid CodeView = new Guid("7651a701-06e5-11d1-8ebd-00a0c90f26ea");

        /// <summary>The designer view (VSConstants.LOGVIEWID_Designer): View Designer, a form's default view.</summary>
        public static readonly Guid DesignerView = new Guid("7651a702-06e5-11d1-8ebd-00a0c90f26ea");

        /// <summary>Visual Studio's C# editor: the code, and another Windows Forms designer for the designer view.</summary>
        public static readonly Guid CSharpEditor = new Guid("a6c744a8-0e4a-4fc6-886a-064283054674");

        /// <summary>Visual Studio's Visual Basic editor: the code, and another Windows Forms designer for the designer view.</summary>
        public static readonly Guid BasicEditor = new Guid("2c015c70-c72c-11d0-88c3-00a0c9110049");

        /// <summary>
        ///  The editor and view that open the file: null keeps the WinForms NT Designer (a winforms-nt form's primary or
        ///  designer view, and the designer view of its .Designer.cs or .Designer.vb); else the language's editor with the
        ///  same view (the code of the designer part on a double-click, as in Visual Studio; the designer view of a form of
        ///  a UseWindowsForms project is another designer), except that another file of a winforms-nt project opens as
        ///  code (another designer cannot load winforms-nt; the takeover did the same after it had opened).
        /// </summary>
        /// <param name="path">The document.</param>
        /// <param name="logicalView">The view asked for.</param>
        /// <param name="isWinFormsNTForm">The file is a winforms-nt form (DesignerEditorFactory.IsWinFormsNTForm).</param>
        /// <param name="isDesignerPart">The file is the form's .Designer.cs or .Designer.vb.</param>
        /// <param name="isWinFormsNTProject">The file's project is a winforms-nt project.</param>
        public static (Guid Editor, Guid LogicalView)? For(string path, Guid logicalView, bool isWinFormsNTForm, bool isDesignerPart, bool isWinFormsNTProject)
        {
            if (isWinFormsNTForm && (logicalView == DesignerView || (logicalView == PrimaryView && !isDesignerPart)))
            {
                return null;
            }

            // Only .cs and .vb are registered for this editor; another file (Open With) is declined as before.
            if (LanguageEditor(path) is not Guid editor)
            {
                return null;
            }

            return (editor, (isWinFormsNTForm || isWinFormsNTProject) && logicalView == DesignerView ? CodeView : logicalView);
        }

        /// <summary>The language's editor for a .cs or .vb file, else null.</summary>
        public static Guid? LanguageEditor(string path)
            => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? CSharpEditor
                : path.EndsWith(".vb", StringComparison.OrdinalIgnoreCase) ? BasicEditor
                : null;
    }
}
