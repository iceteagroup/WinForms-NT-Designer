// The selection in Visual Studio's status bar: the text of the bridge's
// selectionBounds, and what becomes of the status bar's text, which is not this host's alone.
using Newtonsoft.Json.Linq;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public class SelectionStatusTests
    {
        private static string? Text(string json) => Messages.SelectionText(Messages.ToHost(json)!);

        [Fact]
        public void TheText_IsTheNameTheLocationAndTheSize()
        {
            Assert.Equal("okButton  164, 108  75 × 26", Text("{\"type\":\"selectionBounds\",\"documentId\":4,\"name\":\"okButton\",\"x\":164,\"y\":108,\"width\":75,\"height\":26}"));
            // A control scrolled out of its parent has a negative Location; one with a width only is a control.
            Assert.Equal("line  -8, 0  120 × 0", Text("{\"type\":\"selectionBounds\",\"documentId\":4,\"name\":\"line\",\"x\":-8,\"y\":0,\"width\":120,\"height\":0}"));
        }

        [Fact]
        public void AComponentWithoutBounds_IsItsNameAlone_AndNoSelectionIsNothing()
        {
            Assert.Equal("timer1", Text("{\"type\":\"selectionBounds\",\"documentId\":4,\"name\":\"timer1\",\"x\":0,\"y\":0,\"width\":0,\"height\":0}"));
            Assert.Null(Text("{\"type\":\"selectionBounds\",\"documentId\":4,\"name\":null,\"x\":0,\"y\":0,\"width\":0,\"height\":0}"));
        }

        [Fact]
        public void AMalformedMessage_IsNotTaken()
        {
            Assert.Null(Messages.ToHost("{\"type\":\"selectionBounds\",\"documentId\":4,\"x\":164,\"y\":108,\"width\":75,\"height\":26}"));
            Assert.Null(Messages.ToHost("{\"type\":\"selectionBounds\",\"documentId\":4,\"name\":\"okButton\",\"x\":164.5,\"y\":108,\"width\":75,\"height\":26}"));
            Assert.Null(Messages.ToHost("{\"type\":\"selectionBounds\",\"documentId\":4,\"name\":7,\"x\":164,\"y\":108,\"width\":75,\"height\":26}"));
        }

        [Fact]
        public void TheStatusBar_GetsTheSelection_AndIsClearedOnlyOfThisHostsText()
        {
            // A selection replaces what is shown; the same text is not set again.
            Assert.Equal("okButton", Messages.StatusChange("okButton", null, "Ready", out bool clear));
            Assert.False(clear);
            Assert.Equal("cancelButton", Messages.StatusChange("cancelButton", "okButton", "okButton", out clear));
            Assert.False(clear);
            Assert.Null(Messages.StatusChange("okButton", "okButton", "okButton", out clear));
            Assert.False(clear);
            // Something else took the status bar meanwhile: the selection is shown again when it changes.
            Assert.Equal("okButton", Messages.StatusChange("okButton", "okButton", "Build succeeded", out clear));
            Assert.False(clear);

            // No selection to show any more: cleared when the text is still this host's.
            // It goes back to Visual Studio's idle text.
            Assert.Equal("Ready", Messages.StatusChange(null, "okButton", "okButton", out clear));
            Assert.True(clear);
            // Not when another text is there, and not when this host set none.
            Assert.Null(Messages.StatusChange(null, "okButton", "Build succeeded", out clear));
            Assert.False(clear);
            Assert.Null(Messages.StatusChange(null, null, "Ready", out clear));
            Assert.False(clear);
            Assert.Null(Messages.StatusChange(null, null, "", out clear));
            Assert.False(clear);
        }
    }
}
