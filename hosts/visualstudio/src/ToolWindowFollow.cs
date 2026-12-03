// Which tool windows step aside or come back when another document comes in front. No Visual Studio
// types: the host's tests check it on any machine.
using System;
using System.Collections.Generic;

namespace WinFormsNT.Designer.VisualStudio
{
    /// <summary>What is in front: a WinForms NT designer, another product's designer, or anything else.</summary>
    internal enum FrontKind
    {
        Ours,
        OtherDesigner,
        Other,
    }

    internal static class ToolWindowFollow
    {
        /// <summary>
        ///  The editors of the designers whose windows a physical view name does not tell: another XAML designer
        ///  (its window, Design and XAML in one, has none) and the WPF NT designer (none either).
        /// </summary>
        private static readonly HashSet<Guid> DesignerEditors = new HashSet<Guid>
        {
            new Guid("f11acc28-31d1-4c80-a34b-f4e09d3d753c"), // another XAML designer's editor factory
            new Guid("cd07c22a-d51f-4064-afdb-10cd01d91020"), // and its code page's
            new Guid("8d42ae58-4628-4780-ac3c-6b7e6de7a92a"), // its DesignerTabEditorFactory
            new Guid("4f6a1f2e-6b0e-4d8b-9a55-2a3a0f1c7e02"), // the WPF NT designer
        };

        /// <summary>
        ///  The kind of the document in front: ours, or another product's designer, or else. Another designer is a "Design"
        ///  view, a "Form" view (another Windows Forms designer is the C# or Visual Basic editor's "Form" view), or a
        ///  window of another XAML designer or the WPF NT designer, known by its editor.
        /// </summary>
        public static FrontKind Kind(bool isOurDesigner, string? physicalView, Guid editor = default)
            => isOurDesigner ? FrontKind.Ours
                : string.Equals(physicalView, "Design", StringComparison.OrdinalIgnoreCase) || IsWindowsFormsDesigner(physicalView) || DesignerEditors.Contains(editor) ? FrontKind.OtherDesigner
                : FrontKind.Other;

        /// <summary>Another Windows Forms designer is in front: the C# or Visual Basic editor's "Form" view.</summary>
        public static bool IsWindowsFormsDesigner(string? physicalView)
            => string.Equals(physicalView, "Form", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        ///  The Layout toolbar is shown with a Windows Forms designer in front, ours or another: hiding
        ///  it before another designer, after it had been shown for ours, took that designer's own toolbar away.
        /// </summary>
        public static bool ShowsLayoutToolbar(FrontKind kind, string? physicalView)
            => kind == FrontKind.Ours || IsWindowsFormsDesigner(physicalView);

        /// <summary>
        ///  The steps: before another designer, the visible toolbox and properties are hidden (true); before ours, those
        ///  hidden for another come back (false); before anything else, nothing changes.
        /// </summary>
        public static IEnumerable<(string Panel, bool Hide)> Steps(FrontKind kind, bool toolboxVisible, bool propertiesVisible, ICollection<string> steppedAside)
        {
            List<(string, bool)> steps = new List<(string, bool)>();
            if (kind == FrontKind.OtherDesigner)
            {
                if (toolboxVisible)
                {
                    steps.Add(("toolbox", true));
                }

                if (propertiesVisible)
                {
                    steps.Add(("properties", true));
                }
            }
            else if (kind == FrontKind.Ours)
            {
                foreach (string panel in new[] { "toolbox", "properties" })
                {
                    if (steppedAside.Contains(panel))
                    {
                        steps.Add((panel, false));
                    }
                }
            }

            return steps;
        }

        /// <summary>
        ///  The designer whose toolbox and properties the tool windows show (EP-2): the one the user works in (the
        ///  last one activated, whose form is open), unless the designer of ours last in front has no form open (its page
        ///  starts or loads again, or says why the form could not open). Then that one: the tool windows show a hint
        ///  naming it, not the toolbox and properties of another form, which edited that form behind the one in front.
        /// </summary>
        public static T? Shown<T>(T? active, T? front, Func<T, bool> formOpen)
            where T : class
            => front != null && !formOpen(front) ? front : active;

        /// <summary>The hint of a tool window that shows no panel: no designer is open, or the one shown has no form open.</summary>
        public static string EmptyHint(string? designerFile)
            => designerFile == null
                ? "Open a form in the WinForms NT Designer."
                : $"The form in {System.IO.Path.GetFileName(designerFile)} is not open in the designer yet.";
    }
}
