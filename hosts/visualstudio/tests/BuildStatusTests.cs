// The designer server's build among Visual Studio's background tasks: which designer's line is shown and
// whom Cancel is sent to (BuildStatus), and the bridge's messages of it.
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public class BuildStatusTests
    {
        private static string? Text(BuildLine? line) => line == null ? null : line.Text + (line.Cancellable ? " [Cancel]" : "");

        [Fact]
        public void ShowsADesignersLineWhileABuildRuns_AndNothingAfter()
        {
            var shown = new List<string?>();
            var status = new BuildStatus<string>(line => shown.Add(Text(line)));
            Assert.Null(status.Line);
            status.Set("a", "Building the project… 0 s", false);
            // The same line again changes nothing.
            status.Set("a", "Building the project… 0 s", false);
            status.Set("a", "Building the project… 1 s", false);
            status.Set("a", null, false);
            status.Set("a", null, false);
            Assert.Equal(new[] { "Building the project… 0 s", "Building the project… 1 s", null }, shown);
            Assert.Empty(status.Cancellable);
        }

        [Fact]
        public void OfTwoDesignersThatHearOneBuild_ShowsTheOneThatCanCancelIt()
        {
            var status = new BuildStatus<string>();
            status.Set("a", "Building the project… 3 s", false);
            status.Set("b", "Building the project… 3 s", true);
            Assert.Equal("Building the project… 3 s [Cancel]", Text(status.Line));
            // The other one's next second does not take the place of the one with Cancel.
            status.Set("a", "Building the project… 4 s", false);
            Assert.Equal("Building the project… 3 s [Cancel]", Text(status.Line));
            Assert.Equal(new[] { "b" }, status.Cancellable);
            // Its page is gone: the other one's line is shown.
            status.Set("b", null, false);
            Assert.Equal("Building the project… 4 s", Text(status.Line));
            Assert.Empty(status.Cancellable);
        }

        [Fact]
        public void WithoutOneThatCanCancel_ShowsTheLineToldLast()
        {
            var status = new BuildStatus<string>();
            status.Set("a", "Building the project… 1 s", false);
            status.Set("b", "Loading the build… 2 s", false);
            Assert.Equal("Loading the build… 2 s", Text(status.Line));
            status.Set("a", "Building the project… 2 s", false);
            Assert.Equal("Building the project… 2 s", Text(status.Line));
        }

        [Fact]
        public void TheBridgesMessages_AreReadAndWritten()
        {
            JObject progress = Messages.ToHost("{\"type\":\"buildProgress\",\"text\":\"Building the project… 12 s\",\"cancellable\":true}")!;
            Assert.Equal("Building the project… 12 s", (string?)progress["text"]);
            Assert.True((bool)progress["cancellable"]!);
            Assert.NotNull(Messages.ToHost("{\"type\":\"buildProgress\",\"text\":null,\"cancellable\":false}"));
            Assert.Null(Messages.ToHost("{\"type\":\"buildProgress\",\"text\":12,\"cancellable\":false}"));
            Assert.Null(Messages.ToHost("{\"type\":\"buildProgress\",\"text\":null}"));
            Assert.NotNull(Messages.ToHost("{\"type\":\"notice\",\"severity\":\"error\",\"message\":\"No.\"}"));
            Assert.Null(Messages.ToHost("{\"type\":\"notice\",\"severity\":\"error\",\"message\":\"\"}"));
            Assert.Null(Messages.ToHost("{\"type\":\"notice\",\"severity\":\"fatal\",\"message\":\"No.\"}"));
            Assert.Equal("{\"type\":\"cancelBuild\"}", Messages.CancelBuild());
            // Over-long, or of two lines: not the page's (it cuts what it sends), not taken.
            Assert.Null(Messages.ToHost("{\"type\":\"buildProgress\",\"text\":\"" + new string('x', 121) + "\",\"cancellable\":false}"));
            Assert.NotNull(Messages.ToHost("{\"type\":\"buildProgress\",\"text\":\"" + new string('x', 120) + "\",\"cancellable\":false}"));
            Assert.Null(Messages.ToHost("{\"type\":\"buildProgress\",\"text\":\"one\\ntwo\",\"cancellable\":false}"));
            Assert.Null(Messages.ToHost("{\"type\":\"notice\",\"severity\":\"error\",\"message\":\"" + new string('y', 501) + "\"}"));
            Assert.NotNull(Messages.ToHost("{\"type\":\"noticeCleared\"}"));
            Assert.NotNull(Messages.ToHost("{\"type\":\"restart\"}"));
        }
    }
}
