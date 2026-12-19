// EditGate: what becomes of a designer change (asked, applied, or rolled back, each
// with its messages), Visual Studio's answer to the query, a change of several files as one, which debugger modes make
// the designers read-only, and what a page is sent on ready.
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public sealed class EditGateTests
    {
        private const string File = @"C:\s\App\Form1.Designer.cs";
        private const string Code = @"C:\s\App\Form1.cs";
        private const string Resx = @"C:\s\App\Form1.resx";
        private static readonly string[] s_formFiles = { Code, File, Resx };

        /// <summary>Runs the gate with fakes for Visual Studio's answer and the buffer's, and records what was called.</summary>
        private static EditResult Run(List<string> calls, bool debugging = false, EditQuery answer = EditQuery.Allowed, string? applyFails = null, int edits = 1, bool hasBuffer = true)
            => EditGate.Apply(
                File,
                edits,
                hasBuffer,
                debugging,
                () =>
                {
                    calls.Add("query");
                    return answer;
                },
                () =>
                {
                    calls.Add("apply");
                    return applyFails;
                });

        [Fact]
        public void AnAllowedEdit_IsAskedThenApplied()
        {
            List<string> calls = new List<string>();

            EditResult result = Run(calls);

            Assert.Equal(new[] { "query", "apply" }, calls);
            Assert.Equal(EditOutcome.Applied, result.Outcome);
            Assert.True(result.Applied);
            Assert.Equal("Form1.Designer.cs: a designer change (1 edit) applied to its text buffer (save to write the file).", result.Log);
            Assert.Null(result.Notice);
        }

        [Fact]
        public void AnAllowedEdit_OfAFileWithoutABuffer_SaysTheFileWasWritten()
        {
            EditResult result = Run(new List<string>(), edits: 3, hasBuffer: false);

            Assert.True(result.Applied);
            Assert.Equal("Form1.Designer.cs: a designer change (3 edits) applied to the file on disk.", result.Log);
        }

        [Fact]
        public void AnEditRefusedByTheQuery_IsNotApplied()
        {
            // The check-out was refused or cancelled, or the file is read-only and stays so.
            List<string> calls = new List<string>();

            EditResult result = Run(calls, answer: EditQuery.Refused);

            Assert.Equal(new[] { "query" }, calls);
            Assert.Equal(EditOutcome.Refused, result.Outcome);
            Assert.False(result.Applied);
            Assert.Equal(
                "Form1.Designer.cs: a designer change was not applied: Visual Studio did not allow the form's files to be edited (one is read-only, or its check-out was refused or cancelled). The designer goes back to the files as Visual Studio has them.",
                result.Log);
            Assert.Equal(
                "The last change to Form1.Designer.cs was not applied: Visual Studio did not allow the form's files to be edited (one is read-only, or its check-out was refused or cancelled). The designer shows the files as they are.",
                result.Notice);
        }

        [Fact]
        public void AnEditOfAFileThatChangedWithItsCheckOut_IsNotApplied()
        {
            // the check-out got another version of the file; the designer's edit is of the old text.
            List<string> calls = new List<string>();

            EditResult result = Run(calls, answer: EditQuery.Changed);

            Assert.Equal(new[] { "query" }, calls);
            Assert.Equal(EditOutcome.Changed, result.Outcome);
            Assert.False(result.Applied);
            Assert.Equal(
                "Form1.Designer.cs: a designer change was not applied: the file changed with its check-out. The designer goes back to the files as Visual Studio has them.",
                result.Log);
            Assert.Contains("the file changed with its check-out", result.Notice);
        }

        [Fact]
        public void AnEditCancelledByTheBuffer_IsNotApplied_AndSaysWhy()
        {
            // The fault of before step 16: the buffer's edit was cancelled and nobody looked.
            List<string> calls = new List<string>();

            EditResult result = Run(calls, applyFails: "the editor did not take the edit (the document is read-only)");

            Assert.Equal(new[] { "query", "apply" }, calls);
            Assert.Equal(EditOutcome.Cancelled, result.Outcome);
            Assert.False(result.Applied);
            Assert.Equal(
                "Form1.Designer.cs: a designer change was not applied: the editor did not take the edit (the document is read-only). The designer goes back to the files as Visual Studio has them.",
                result.Log);
            Assert.Equal(
                "The last change to Form1.Designer.cs was not applied: the editor did not take the edit (the document is read-only). The designer shows the files as they are.",
                result.Notice);
        }

        [Fact]
        public void WhileDebugging_NothingIsAskedOrApplied()
        {
            // No check-out prompt for a change that will not be made.
            List<string> calls = new List<string>();

            EditResult result = Run(calls, debugging: true);

            Assert.Empty(calls);
            Assert.Equal(EditOutcome.Debugging, result.Outcome);
            Assert.False(result.Applied);
            Assert.Equal(
                "Form1.Designer.cs: a designer change was not applied: designers are read-only while debugging. The designer goes back to the files as Visual Studio has them.",
                result.Log);
            Assert.Contains("read-only while debugging", result.Notice);
        }

        [Theory]
        // The verdict: QER_EditOK is 0; QER_EditNotOK and QER_NoEdit_UserCanceled are 1.
        [InlineData(false, 0u, 0u, "Allowed")]
        [InlineData(false, 1u, 0u, "Refused")]
        [InlineData(false, 1u, 0x20u, "Refused")] // QER_CheckoutCanceledOrFailed
        [InlineData(false, 1u, 0x400u, "Refused")] // refused wins over changed
        // Allowed, and the file is the one the designer changed: checked out (1), edited in memory (4).
        [InlineData(false, 0u, 0x1u, "Allowed")]
        [InlineData(false, 0u, 0x4u, "Allowed")]
        // Allowed, but the text is not the one of before: QER_MaybeChanged, QER_Reloaded, QER_Changed.
        [InlineData(false, 0u, 0x2u, "Changed")]
        [InlineData(false, 0u, 0x200u, "Changed")]
        [InlineData(false, 0u, 0x400u, "Changed")]
        [InlineData(false, 0u, 0x1u | 0x400u, "Changed")]
        // The call failed: the buffer's own edit decides.
        [InlineData(true, 1u, 0x400u, "Allowed")]
        public void TheQuerysVerdictAndFlags(bool callFailed, uint verdict, uint moreInfo, string expected)
            => Assert.Equal(expected, EditGate.Query(callFailed, verdict, moreInfo).ToString());

        /// <summary>A designer's changes, with fakes that record the files asked for and the files applied.</summary>
        private sealed class Session
        {
            private readonly EditTransaction _transaction = new EditTransaction();

            public List<string> Asked { get; } = new List<string>();

            public List<string> Applied { get; } = new List<string>();

            public EditQuery Answer { get; set; } = EditQuery.Allowed;

            /// <summary>The file whose buffer cancels its edit.</summary>
            public string? Cancels { get; set; }

            public EditTransaction Transaction => _transaction;

            public EditResult Change(string file, bool debugging = false)
                => _transaction.Apply(
                    file,
                    1,
                    hasBuffer: true,
                    debugging,
                    s_formFiles,
                    files =>
                    {
                        Asked.Add(string.Join("|", files.Select(System.IO.Path.GetFileName)));
                        return Answer;
                    },
                    () =>
                    {
                        if (file == Cancels)
                        {
                            return "the editor did not take the edit";
                        }

                        Applied.Add(System.IO.Path.GetFileName(file));
                        return null;
                    });
        }

        [Fact]
        public void AChangeOfSeveralFiles_IsAskedForOnce_ForAllTheFormsFiles()
        {
            // one prompt for the whole change, before its first file, not one per file.
            Session session = new Session();
            session.Transaction.BeginBatch();

            Assert.True(session.Change(File).Applied);
            Assert.True(session.Change(Code).Applied);
            Assert.True(session.Change(Resx).Applied);

            Assert.Equal(new[] { "Form1.cs|Form1.Designer.cs|Form1.resx" }, session.Asked);
            Assert.Equal(new[] { "Form1.Designer.cs", "Form1.cs", "Form1.resx" }, session.Applied);
            Assert.False(session.Transaction.RollingBack);

            // The next batch asks again (the files may have been checked in since).
            session.Transaction.BeginBatch();
            Assert.True(session.Change(File).Applied);
            Assert.Equal(2, session.Asked.Count);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARefusedChangeOfSeveralFiles_AppliesNone_AndAsksOnce(bool changedWithTheCheckOut)
        {
            EditQuery answer = changedWithTheCheckOut ? EditQuery.Changed : EditQuery.Refused;
            EditOutcome outcome = changedWithTheCheckOut ? EditOutcome.Changed : EditOutcome.Refused;
            // All or nothing: the first file's refusal is the whole change's; no second prompt for its other files.
            Session session = new Session { Answer = answer };
            session.Transaction.BeginBatch();

            EditResult first = session.Change(File);
            EditResult second = session.Change(Code);
            // A part that arrives a turn later (another batch) is still of the change that is being rolled back.
            session.Transaction.BeginBatch();
            EditResult third = session.Change(Resx);

            Assert.Equal(outcome, first.Outcome);
            Assert.NotNull(first.Notice);
            Assert.Equal(EditOutcome.Dropped, second.Outcome);
            Assert.Equal(EditOutcome.Dropped, third.Outcome);
            Assert.False(second.Applied);
            Assert.Null(second.Notice);
            Assert.Equal(
                "Form1.cs: a designer change was dropped: it follows one that was not applied, and the designer goes back to the files as Visual Studio has them.",
                second.Log);
            Assert.Single(session.Asked);
            Assert.Empty(session.Applied);
            Assert.True(session.Transaction.RollingBack);
            Assert.Equal(2, session.Transaction.Dropped);
        }

        [Fact]
        public void AfterTheReload_ChangesAreTakenAgain_AndAskedForAgain()
        {
            Session session = new Session { Answer = EditQuery.Refused };
            session.Transaction.BeginBatch();
            session.Change(File);
            session.Change(Code);

            // The host sent the files' texts: one change was dropped.
            Assert.Equal(1, session.Transaction.RolledBack());
            Assert.False(session.Transaction.RollingBack);
            Assert.Equal(0, session.Transaction.Dropped);

            // The user tries again and checks the files out this time.
            session.Answer = EditQuery.Allowed;
            session.Transaction.BeginBatch();
            Assert.True(session.Change(File).Applied);
            Assert.Equal(2, session.Asked.Count);
            Assert.Equal(new[] { "Form1.Designer.cs" }, session.Applied);
        }

        [Fact]
        public void AnEditTheBufferCancels_DropsTheRestOfTheChange()
        {
            // Allowed for all, the first file applied, the second cancelled by its buffer: the third is not applied,
            // and the reload takes the designer back for all of them.
            Session session = new Session { Cancels = Code };
            session.Transaction.BeginBatch();

            Assert.True(session.Change(File).Applied);
            Assert.Equal(EditOutcome.Cancelled, session.Change(Code).Outcome);
            Assert.Equal(EditOutcome.Dropped, session.Change(Resx).Outcome);

            Assert.Equal(new[] { "Form1.Designer.cs" }, session.Applied);
            Assert.Single(session.Asked);
            Assert.True(session.Transaction.RollingBack);
        }

        [Fact]
        public void WhileDebugging_AChangeIsRolledBackWithoutAQuery()
        {
            Session session = new Session();
            session.Transaction.BeginBatch();

            Assert.Equal(EditOutcome.Debugging, session.Change(File, debugging: true).Outcome);
            Assert.Equal(EditOutcome.Dropped, session.Change(Code, debugging: true).Outcome);

            Assert.Empty(session.Asked);
            Assert.Empty(session.Applied);
            Assert.True(session.Transaction.RollingBack);
        }

        [Fact]
        public void Reset_ForgetsARollback()
        {
            // The page is gone (a restart): its changes are not rolled back, the next page opens with the buffers.
            Session session = new Session { Answer = EditQuery.Refused };
            session.Transaction.BeginBatch();
            session.Change(File);
            session.Change(Code);

            session.Transaction.Reset();

            Assert.False(session.Transaction.RollingBack);
            Assert.Equal(0, session.Transaction.Dropped);
        }

        [Theory]
        [InlineData(0, false)] // DBGMODE_Design
        [InlineData(1, true)] // DBGMODE_Break
        [InlineData(2, true)] // DBGMODE_Run
        [InlineData(0x10000000 | 1, true)] // a break with Edit and Continue
        [InlineData(0x10000000 | 2, true)]
        [InlineData(0x10000000, false)] // the flag alone is no session
        public void TheDebuggersMode_SaysWhetherTheDesignersAreReadOnly(int mode, bool readOnly)
            => Assert.Equal(readOnly, EditGate.ReadOnlyWhileDebugging(mode));

        [Fact]
        public void ReadOnly_HasTheReasonWhileDebugging_AndNoneAfter()
        {
            Assert.Equal("{\"type\":\"readOnly\",\"readOnly\":true,\"reason\":\"Read-only while debugging.\"}", Messages.ReadOnly(true, EditGate.DebuggingReason));
            Assert.Equal("{\"type\":\"readOnly\",\"readOnly\":false}", Messages.ReadOnly(false));
            Assert.Equal("{\"type\":\"buildState\",\"building\":true}", Messages.BuildState(true));
            Assert.Equal("{\"type\":\"buildState\",\"building\":false}", Messages.BuildState(false));
        }

        [Fact]
        public void OnReady_TheHostSendsItsStateAgain()
        {
            // the settings always; read-only and the build only when they hold (a new page is editable and
            // knows of no build).
            Assert.Equal(new[] { Messages.Settings(8, false, true) }, Messages.HostState(8, false, debugging: false, building: false));
            Assert.Equal(
                new[] { Messages.Settings(16, true, false), Messages.ReadOnly(true, "Read-only while debugging."), Messages.BuildState(true) },
                Messages.HostState(16, true, debugging: true, building: true, modernCode: false));
            Assert.Equal(new[] { Messages.Settings(8, false, true), Messages.BuildState(true) }, Messages.HostState(8, false, debugging: false, building: true));
        }
    }
}
