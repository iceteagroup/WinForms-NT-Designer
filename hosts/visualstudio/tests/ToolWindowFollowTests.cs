// ToolWindowFollow: the toolbox and properties step aside for another designer and come back for ours.
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public sealed class ToolWindowFollowTests
    {
        [Fact]
        public void TheKind_IsOurs_AnotherDesignersDesignView_OrAnythingElse()
        {
            Assert.Equal(FrontKind.Ours, ToolWindowFollow.Kind(true, null));
            Assert.Equal(FrontKind.OtherDesigner, ToolWindowFollow.Kind(false, "Design"));
            // another Windows Forms designer: the C# or Visual Basic editor's "Form" view.
            Assert.Equal(FrontKind.OtherDesigner, ToolWindowFollow.Kind(false, "Form"));
            Assert.Equal(FrontKind.Other, ToolWindowFollow.Kind(false, null));
            Assert.Equal(FrontKind.Other, ToolWindowFollow.Kind(false, "Code"));
        }

        [Fact]
        public void AnotherXamlDesigner_AndTheWpfNTDesigner_AreKnownByTheirEditor()
        {
            // Their windows have no physical view name; a .xaml or .cs in a text editor is no designer.
            Assert.Equal(FrontKind.OtherDesigner, ToolWindowFollow.Kind(false, null, new Guid("F11ACC28-31D1-4C80-A34B-F4E09D3D753C")));
            Assert.Equal(FrontKind.OtherDesigner, ToolWindowFollow.Kind(false, "", new Guid("4f6a1f2e-6b0e-4d8b-9a55-2a3a0f1c7e02")));
            Assert.Equal(FrontKind.Other, ToolWindowFollow.Kind(false, null, new Guid("8b382828-6202-11d1-8870-0000f87579d2")));
            Assert.Equal(FrontKind.Other, ToolWindowFollow.Kind(false, null, Guid.Empty));
            Assert.False(ToolWindowFollow.ShowsLayoutToolbar(ToolWindowFollow.Kind(false, null, new Guid("4f6a1f2e-6b0e-4d8b-9a55-2a3a0f1c7e02")), null));
        }

        [Fact]
        public void TheLayoutToolbar_ShowsWithAWindowsFormsDesigner_OursOrTheBuiltInOne()
        {
            Assert.True(ToolWindowFollow.ShowsLayoutToolbar(FrontKind.Ours, "Design"));
            Assert.True(ToolWindowFollow.ShowsLayoutToolbar(ToolWindowFollow.Kind(false, "Form"), "Form"));
            Assert.False(ToolWindowFollow.ShowsLayoutToolbar(ToolWindowFollow.Kind(false, "Design"), "Design"));
            Assert.False(ToolWindowFollow.ShowsLayoutToolbar(FrontKind.Other, null));
        }

        [Fact]
        public void AnotherDesigner_HidesTheVisibleWindows_OursBringsBackOnlyThose()
        {
            HashSet<string> aside = new HashSet<string>();
            Assert.Equal(new[] { ("toolbox", true) }, ToolWindowFollow.Steps(FrontKind.OtherDesigner, true, false, aside).ToArray());
            aside.Add("toolbox");

            // A code document between them changes nothing.
            Assert.Empty(ToolWindowFollow.Steps(FrontKind.Other, false, false, aside));
            Assert.Equal(new[] { ("toolbox", false) }, ToolWindowFollow.Steps(FrontKind.Ours, false, false, aside).ToArray());
            Assert.Empty(ToolWindowFollow.Steps(FrontKind.Ours, true, true, new HashSet<string>()));
        }

        [Fact]
        public void ADesignerInFrontWithoutItsForm_ShowsAHint_NotTheFormOfTheOneBefore()
        {
            // EP-2: NoInitForm.cs in front, its form could not open; the tool windows kept SyntaxErrorForm's
            // properties, which edited that form.
            const string Active = @"C:\p\SyntaxErrorForm.cs", Front = @"C:\p\NoInitForm.cs";
            HashSet<string> open = new HashSet<string> { Active };
            Assert.Equal(Front, ToolWindowFollow.Shown(Active, Front, open.Contains));
            Assert.Equal("The form in NoInitForm.cs is not open in the designer yet.", ToolWindowFollow.EmptyHint(Front));

            // Its form opened (it is the active one then), or the one in front is the active one: its panels.
            open.Add(Front);
            Assert.Equal(Active, ToolWindowFollow.Shown(Active, Front, open.Contains));
            Assert.Equal(Active, ToolWindowFollow.Shown(Active, Active, open.Contains));
            // No designer of ours was in front yet (only code documents): the active one, or the hint to open one.
            Assert.Equal(Active, ToolWindowFollow.Shown<string>(Active, null, open.Contains));
            Assert.Null(ToolWindowFollow.Shown<string>(null, null, open.Contains));
            Assert.Equal("Open a form in the WinForms NT Designer.", ToolWindowFollow.EmptyHint(null));
        }
    }
}
