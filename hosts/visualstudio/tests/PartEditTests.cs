// Another file of the form's class: a rename's edit of a file that is
// not one of the form's three is applied only when Visual Studio's text of it is the one the designer changed, and a
// refusal is the first of the change, so the rest of it is dropped.
using System.Collections.Generic;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public class PartEditTests
    {
        private const string Part = @"C:\s\App\Form1.Logic.cs";
        private const string Designer = @"C:\s\App\Form1.Designer.cs";

        [Fact]
        public void AFileNeverSeen_TakesAChangeOnlyWhileItsTextIsTheFiles()
        {
            Assert.True(EditGate.PartAccepts(null, "on disk", () => "on disk"));
            Assert.False(EditGate.PartAccepts(null, "typed, not saved", () => "on disk"));
            // No file (it was deleted) while the editor still has its text: not taken.
            Assert.False(EditGate.PartAccepts(null, "text", () => null));
            // No file yet and no text (a project resource file and its class that an import creates): taken.
            Assert.True(EditGate.PartAccepts(null, "", () => null));
        }

        [Fact]
        public void AFileTheDesignerChanged_TakesTheNextChangeOnlyForTheTextTheyAgreedOn()
        {
            // The first change left the buffer unsaved: the file on disk is not asked.
            Assert.True(EditGate.PartAccepts("renamed once", "renamed once", () => "on disk"));
            Assert.False(EditGate.PartAccepts("renamed once", "renamed once and typed", () => "on disk"));
            // Undone in the editor back to the saved text: another text than the designer's.
            Assert.False(EditGate.PartAccepts("renamed once", "on disk", () => "on disk"));
        }

        [Fact]
        public void AnEditOfUnknownText_IsNotAskedOrApplied_AndSaysToRenameAgain()
        {
            int asked = 0, applied = 0;
            EditResult result = EditGate.Apply(Part, 1, hasBuffer: true, debugging: false, () => { asked++; return EditQuery.Allowed; }, () => { applied++; return null; }, known: () => false);
            Assert.Equal(EditOutcome.UnknownText, result.Outcome);
            Assert.False(result.Applied);
            Assert.Equal(0, asked);
            Assert.Equal(0, applied);
            Assert.Equal("Form1.Logic.cs has unsaved changes the designer did not know of; the rename was undone. Rename again.", result.Notice);
            Assert.Contains("Form1.Logic.cs", result.Log);

            // Known text: asked and applied as any edit.
            result = EditGate.Apply(Part, 1, hasBuffer: true, debugging: false, () => { asked++; return EditQuery.Allowed; }, () => { applied++; return null; }, known: () => true);
            Assert.True(result.Applied);
            Assert.Equal((1, 1), (asked, applied));
        }

        [Fact]
        public void ARefusedPart_ComesFirst_AndDropsTheRestOfTheRename()
        {
            // The server sends the parts before the designer file: the part's refusal is the change's first edit.
            EditTransaction transaction = new EditTransaction();
            List<string> applied = new List<string>();
            int asked = 0;
            EditQuery Query(IReadOnlyList<string> files)
            {
                asked++;
                return EditQuery.Allowed;
            }

            transaction.BeginBatch();
            EditResult part = transaction.Apply(Part, 1, true, false, new[] { Part }, Query, () => { applied.Add(Part); return null; }, known: () => false);
            EditResult designer = transaction.Apply(Designer, 1, true, false, new[] { Designer }, Query, () => { applied.Add(Designer); return null; });
            Assert.Equal(EditOutcome.UnknownText, part.Outcome);
            Assert.Equal(EditOutcome.Dropped, designer.Outcome);
            Assert.Empty(applied);
            Assert.Equal(0, asked);
            Assert.True(transaction.RollingBack);
            Assert.Equal(1, transaction.RolledBack());

            // After the reload (the designer has the part's text), the rename made again is applied to both.
            transaction.BeginBatch();
            Assert.True(transaction.Apply(Part, 1, true, false, new[] { Part }, Query, () => { applied.Add(Part); return null; }, known: () => true).Applied);
            Assert.True(transaction.Apply(Designer, 1, true, false, new[] { Designer }, Query, () => { applied.Add(Designer); return null; }).Applied);
            Assert.Equal(new[] { Part, Designer }, applied);
            Assert.Equal(1, asked);
        }
    }
}
