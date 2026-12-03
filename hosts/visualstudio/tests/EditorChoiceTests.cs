// EditorChoice: which editor opens a file Visual Studio handed to the designer's editor factory.
using System;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public sealed class EditorChoiceTests
    {
        private static readonly Guid Primary = EditorChoice.PrimaryView;
        private static readonly Guid Designer = EditorChoice.DesignerView;
        private static readonly Guid Code = EditorChoice.CodeView;

        [Theory]
        [InlineData(@"C:\app\MainForm.cs")]
        [InlineData(@"C:\app\MainForm.vb")]
        public void AWinFormsNTForm_KeepsTheDesigner_OnADoubleClickAndInTheDesignerView(string path)
        {
            Assert.Null(EditorChoice.For(path, Primary, isWinFormsNTForm: true, isDesignerPart: false, isWinFormsNTProject: true));
            Assert.Null(EditorChoice.For(path, Designer, isWinFormsNTForm: true, isDesignerPart: false, isWinFormsNTProject: true));
        }

        [Fact]
        public void ItsDesignerPart_OpensTheCodeOnADoubleClick_AndTheDesignerInTheDesignerView()
        {
            Assert.Equal((EditorChoice.CSharpEditor, Primary), EditorChoice.For(@"C:\app\MainForm.Designer.cs", Primary, true, true, true));
            Assert.Equal((EditorChoice.BasicEditor, Primary), EditorChoice.For(@"C:\app\MainForm.Designer.vb", Primary, true, true, true));
            Assert.Null(EditorChoice.For(@"C:\app\MainForm.Designer.cs", Designer, true, true, true));
        }

        [Fact]
        public void AUseWindowsFormsForm_GoesToTheLanguagesEditor_WithTheSameView()
        {
            // The designer view of the C# or Visual Basic editor is another Windows Forms designer; the primary view the code.
            Assert.Equal((EditorChoice.CSharpEditor, Designer), EditorChoice.For(@"C:\ms\Form1.cs", Designer, false, false, false));
            Assert.Equal((EditorChoice.CSharpEditor, Primary), EditorChoice.For(@"C:\ms\Form1.cs", Primary, false, false, false));
            Assert.Equal((EditorChoice.BasicEditor, Designer), EditorChoice.For(@"C:\ms\Form1.VB", Designer, false, false, false));
            Assert.Equal((EditorChoice.CSharpEditor, Designer), EditorChoice.For(@"C:\ms\Form1.Designer.cs", Designer, false, true, false));
        }

        [Fact]
        public void AWinFormsNTProjectsOtherFiles_OpenAsCode_NeverInTheBuiltInDesigner()
        {
            Assert.Equal((EditorChoice.CSharpEditor, Code), EditorChoice.For(@"C:\app\Helpers.cs", Designer, false, false, true));
            Assert.Equal((EditorChoice.CSharpEditor, Primary), EditorChoice.For(@"C:\app\Program.cs", Primary, false, false, true));
            Assert.Equal((EditorChoice.BasicEditor, Code), EditorChoice.For(@"C:\app\Module1.vb", Designer, false, false, true));
        }

        [Fact]
        public void OtherViews_GoToTheLanguagesEditor_AndOtherFilesAreDeclinedAsBefore()
        {
            Assert.Equal((EditorChoice.CSharpEditor, Code), EditorChoice.For(@"C:\app\MainForm.cs", Code, true, false, true));
            Assert.Null(EditorChoice.For(@"C:\app\notes.txt", Primary, false, false, true));
            Assert.Null(EditorChoice.LanguageEditor(@"C:\app\MainForm.resx"));
        }
    }
}
