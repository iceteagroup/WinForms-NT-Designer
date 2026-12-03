// The designer's problems for the Error List and the info bars: the filter, the
// default file, the two project notices, and what replacing and removing a designer's problems changes in the list.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public sealed class ProblemsTests
    {
        private const string Form = @"C:\s\App\Forms\Form1.cs";
        private const string Project = @"C:\s\App\App.csproj";

        private static JObject Diagnostic(string severity, string code, string message, string? path = null, int? line = null, int? column = null)
        {
            JObject diagnostic = new JObject { ["severity"] = severity, ["code"] = code, ["message"] = message };
            if (path != null)
            {
                diagnostic["path"] = path;
            }

            if (line != null)
            {
                diagnostic["line"] = line;
            }

            if (column != null)
            {
                diagnostic["column"] = column;
            }

            return diagnostic;
        }

        private static DesignerProblems Read(params JObject[] diagnostics)
        {
            string json = new JObject { ["type"] = "diagnostics", ["documentId"] = 4, ["diagnostics"] = new JArray(diagnostics.Cast<object>().ToArray()) }.ToString();
            JObject? message = Messages.ToHost(json);
            Assert.NotNull(message);
            return Problems.Read(message!, Form, Project);
        }

        [Fact]
        public void OnlyTheDesignersOwnCodesAreShown()
        {
            // The compiler's are in the Error List already, from Visual Studio's build.
            DesignerProblems problems = Read(
                Diagnostic("error", "WFD1001", "The type \"Gauge\" was not found.", @"C:\s\App\Forms\Form1.Designer.cs", 31, 13),
                Diagnostic("error", "CS0246", "The type or namespace name 'Gauge' could not be found.", @"C:\s\App\Forms\Form1.Designer.cs", 31, 13),
                Diagnostic("warning", "CS0168", "The variable is declared but never used.", @"C:\s\App\Forms\Form1.cs", 7),
                Diagnostic("warning", "wfd9999", "Not a code of the designer."),
                Diagnostic("info", "WFD6001", "A note."));

            Assert.Equal(
                new[]
                {
                    new Problem(ProblemSeverity.Error, "WFD1001", "The type \"Gauge\" was not found.", @"C:\s\App\Forms\Form1.Designer.cs", 31, 13),
                    new Problem(ProblemSeverity.Info, "WFD6001", "A note.", @"C:\s\App\Forms\Form1.Designer.cs"),
                },
                problems.ErrorList);
            Assert.Empty(problems.Notices);
            Assert.Equal("WFD1001: The type \"Gauge\" was not found.", problems.ErrorList[0].Text);
        }

        [Fact]
        public void ADiagnosticWithoutAFile_GoesOnTheDesignerFile()
        {
            // Of the form the designer shows, whichever of its two files the designer was opened on.
            Problem problem = Assert.Single(Read(Diagnostic("warning", "WFD4001", "A control could not be created.")).ErrorList);
            Assert.Equal(@"C:\s\App\Forms\Form1.Designer.cs", problem.File);
            Assert.Null(problem.Line);
            Assert.Null(problem.Column);
            Assert.Equal(ProblemSeverity.Warning, problem.Severity);

            JObject message = Messages.ToHost("{\"type\":\"diagnostics\",\"documentId\":4,\"diagnostics\":[{\"severity\":\"error\",\"code\":\"WFD4001\",\"message\":\"x\"}]}")!;
            Assert.Equal(@"C:\s\App\Forms\Form1.Designer.cs", Problems.Read(message, @"C:\s\App\Forms\Form1.Designer.cs", Project).ErrorList.Single().File);
        }

        [Fact]
        public void APath_IsResolvedAgainstTheProjectsFolder()
        {
            DesignerProblems problems = Read(
                Diagnostic("error", "WFD4002", "relative", @"Forms\Base.Designer.cs", 12),
                Diagnostic("error", "WFD4002", "absolute", @"C:\s\Lib\Base.Designer.cs", 3, 9),
                Diagnostic("error", "WFD4002", "forward slashes", "Forms/../Other.cs", 1),
                Diagnostic("error", "WFD4002", "not a path", "a\0b.cs", 5));

            Assert.Equal(
                new[] { @"C:\s\App\Forms\Base.Designer.cs", @"C:\s\Lib\Base.Designer.cs", @"C:\s\App\Other.cs", @"C:\s\App\Forms\Form1.Designer.cs" },
                problems.ErrorList.Select(p => p.File));
            Assert.Equal(new int?[] { 12, 3, 1, 5 }, problems.ErrorList.Select(p => p.Line));
            Assert.Equal(new int?[] { null, 9, null, null }, problems.ErrorList.Select(p => p.Column));
        }

        [Fact]
        public void ALineThatIsNotOne_IsNoLine_AndAColumnNeedsALine()
        {
            Problem zero = new Problem(ProblemSeverity.Error, "WFD1", "m", "f", 0, 4);
            Assert.Null(zero.Line);
            Assert.Null(zero.Column);
            Assert.Null(new Problem(ProblemSeverity.Error, "WFD1", "m", "f", null, 4).Column);
            Assert.Null(new Problem(ProblemSeverity.Error, "WFD1", "m", "f", 3, 0).Column);
        }

        [Fact]
        public void TheTwoProjectProblems_AreNotices_NotErrorListEntries()
        {
            DesignerProblems problems = Read(
                Diagnostic("warning", "WFD3005", "The project did not build.", Project),
                Diagnostic("warning", "WFD3002", "The project references winforms-nt 1.0; the designer runs 1.1.", Project),
                Diagnostic("warning", "WFD3005", "The project did not build.", Project),
                Diagnostic("error", "WFD3003", "The project's output could not be loaded.", Project));

            // Each once; "the project did not build" offers Build.
            Assert.Equal(new[] { "WFD3005", "WFD3002" }, problems.Notices.Select(n => n.Code));
            Assert.Equal(new[] { true, false }, problems.Notices.Select(n => n.OffersBuild));
            Assert.Equal("The project did not build.", problems.Notices[0].Message);
            // Another problem of the project is an entry, at the project file.
            Problem entry = Assert.Single(problems.ErrorList);
            Assert.Equal("WFD3003", entry.Code);
            Assert.Equal(Project, entry.File);
        }

        [Fact]
        public void TheSameProblemTwice_IsOneEntry()
        {
            DesignerProblems problems = Read(
                Diagnostic("error", "WFD1001", "m", "Form1.Designer.cs", 3),
                Diagnostic("error", "WFD1001", "m", "form1.designer.cs", 3),
                Diagnostic("error", "WFD1001", "m", "Form1.Designer.cs", 4));

            Assert.Equal(new int?[] { 3, 4 }, problems.ErrorList.Select(p => p.Line));
        }

        [Fact]
        public void AFormThatDidNotOpen_HasItsProblemsToo()
        {
            // No document, the form's path in its place.
            JObject message = Messages.ToHost("{\"type\":\"diagnostics\",\"path\":\"C:\\\\s\\\\App\\\\Forms\\\\Form1.cs\",\"diagnostics\":[{\"severity\":\"error\",\"code\":\"WFD4003\",\"message\":\"The form could not be loaded.\",\"line\":9}]}")!;

            Problem problem = Assert.Single(Problems.Read(message, Form, Project).ErrorList);
            Assert.Equal(@"C:\s\App\Forms\Form1.Designer.cs", problem.File);
            Assert.Equal(9, problem.Line);
        }

        private static Problem P(string message, int line = 1) => new Problem(ProblemSeverity.Error, "WFD1001", message, @"C:\s\App\Form1.Designer.cs", line);

        [Fact]
        public void Replace_ChangesOnlyWhatDiffers()
        {
            ProblemTable table = new ProblemTable();

            ProblemChange first = table.Replace(Form, new[] { P("a"), P("b") });
            Assert.Empty(first.Removed);
            Assert.Equal(new[] { P("a"), P("b") }, first.Added);

            // The same list again (every diagnostics/update repeats it): nothing changes in the Error List.
            Assert.True(table.Replace(Form, new[] { P("b"), P("a") }).IsEmpty);

            // One fixed, one new: the one that stays is not touched.
            ProblemChange second = table.Replace(Form, new[] { P("b"), P("c"), P("c") });
            Assert.Equal(new[] { P("a") }, second.Removed);
            Assert.Equal(new[] { P("c") }, second.Added);
            Assert.Equal(new[] { P("b"), P("c") }, table.Of(Form));

            // None: the designer has no list any more.
            ProblemChange none = table.Replace(Form, Array.Empty<Problem>());
            Assert.Equal(new[] { P("b"), P("c") }, none.Removed);
            Assert.Empty(none.Added);
            Assert.Empty(table.Designers);
        }

        [Fact]
        public void EachDesignerHasItsOwnList_AndRemoveTakesOnlyItsOwn()
        {
            ProblemTable table = new ProblemTable();
            const string other = @"C:\s\App\Forms\Form2.cs";
            table.Replace(Form, new[] { P("a") });
            // The same problem in two designers (a base form both inherit) is an entry of each.
            Assert.Equal(new[] { P("a"), P("z") }, table.Replace(other, new[] { P("a"), P("z") }).Added);

            // The designer closed, or its server exited: a path compares without case.
            ProblemChange removed = table.Remove(Form.ToUpperInvariant());
            Assert.Equal(new[] { P("a") }, removed.Removed);
            Assert.Empty(removed.Added);
            Assert.Equal(new[] { other }, table.Designers);
            Assert.Equal(new[] { P("a"), P("z") }, table.Of(other));

            // Removing a designer without entries changes nothing.
            Assert.True(table.Remove(Form).IsEmpty);
        }

        private static ProjectNotice NotBuilt(string message = "The project did not build.") => new ProjectNotice("WFD3005", message, offersBuild: true);

        private static ProjectNotice OtherVersion() => new ProjectNotice("WFD3002", "Another winforms-nt.", offersBuild: false);

        [Fact]
        public void ANotice_IsShownOnce_AndRemovedWhenItIsGone()
        {
            NoticeBoard board = new NoticeBoard();

            board.Update(new[] { NotBuilt(), OtherVersion() }, out IReadOnlyList<ProjectNotice> show, out IReadOnlyList<string> remove);
            Assert.Equal(new[] { "WFD3005", "WFD3002" }, show.Select(n => n.Code));
            Assert.Empty(remove);

            // The same again: the bars stay as they are.
            board.Update(new[] { OtherVersion(), NotBuilt() }, out show, out remove);
            Assert.Empty(show);
            Assert.Empty(remove);

            // Another text: shown again, in place of the bar it has.
            board.Update(new[] { NotBuilt("The project did not build (2 errors)."), OtherVersion() }, out show, out remove);
            Assert.Equal("The project did not build (2 errors).", Assert.Single(show).Message);
            Assert.Empty(remove);

            // Built: its bar goes; the other stays.
            board.Update(new[] { OtherVersion() }, out show, out remove);
            Assert.Empty(show);
            Assert.Equal(new[] { "WFD3005" }, remove);
        }

        [Fact]
        public void ANoticeTheUserClosed_StaysClosedWhileItIsTheSame()
        {
            NoticeBoard board = new NoticeBoard();
            board.Update(new[] { NotBuilt() }, out _, out _);
            board.Dismissed("WFD3005");
            // Not a bar of a notice (the bar of a change that was not applied): nothing to remember.
            board.Dismissed("edit");

            // Every later message has it still: no new bar, and nothing to remove (the user removed it).
            board.Update(new[] { NotBuilt() }, out IReadOnlyList<ProjectNotice> show, out IReadOnlyList<string> remove);
            Assert.Empty(show);
            Assert.Empty(remove);

            // Its text changed: it is news.
            board.Update(new[] { NotBuilt("The project did not build (2 errors).") }, out show, out remove);
            Assert.Single(show);

            // Closed again, gone, and back: it is news again.
            board.Dismissed("WFD3005");
            board.Update(Array.Empty<ProjectNotice>(), out show, out remove);
            Assert.Empty(show);
            Assert.Empty(remove);
            board.Update(new[] { NotBuilt("The project did not build (2 errors).") }, out show, out remove);
            Assert.Single(show);
        }

        [Fact]
        public void AfterABuildsReload_ANoticeTheUserClosedStaysClosed()
        {
            // the designer itself opens the form again after a build; the user did nothing that makes
            // a closed notice news.
            NoticeBoard board = new NoticeBoard();
            board.Update(new[] { NotBuilt(), OtherVersion() }, out _, out _);
            board.Dismissed("WFD3002");

            board.Clear(keepDismissed: true);

            // The new page: the project is built, the other notice is the same as when it was closed.
            board.Update(new[] { OtherVersion() }, out IReadOnlyList<ProjectNotice> show, out IReadOnlyList<string> remove);
            Assert.Empty(show);
            Assert.Empty(remove);

            // A notice that was shown, not closed, is shown again on the new page (its bar went with the old one).
            board.Clear(keepDismissed: true);
            board.Update(new[] { NotBuilt(), OtherVersion() }, out show, out remove);
            Assert.Equal("WFD3005", Assert.Single(show).Code);
        }

        [Fact]
        public void AfterClear_EveryNoticeIsNew()
        {
            // The page is gone with its bars (a restart): the next page's notices are shown.
            NoticeBoard board = new NoticeBoard();
            board.Update(new[] { NotBuilt(), OtherVersion() }, out _, out _);
            board.Dismissed("WFD3002");

            board.Clear();

            board.Update(new[] { NotBuilt(), OtherVersion() }, out IReadOnlyList<ProjectNotice> show, out IReadOnlyList<string> remove);
            Assert.Equal(new[] { "WFD3005", "WFD3002" }, show.Select(n => n.Code));
            Assert.Empty(remove);
        }
    }
}
