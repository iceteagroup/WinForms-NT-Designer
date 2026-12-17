// What becomes of a designer change in Visual Studio, without Visual Studio (the
// tests compile this file with no Visual Studio reference). The designer has already changed its model when the host
// is asked to apply the change: a change Visual Studio does not take is rolled back by sending the files' text back.
using System;
using System.Collections.Generic;
using System.IO;

namespace WinFormsNT.Designer.VisualStudio
{
    internal enum EditOutcome
    {
        /// <summary>The change is in Visual Studio's buffer of the file, or in the file.</summary>
        Applied,

        /// <summary>A debug session runs: designers are read-only, nothing was asked or applied.</summary>
        Debugging,

        /// <summary>Visual Studio did not allow the files to be edited (a read-only file, a check-out refused or cancelled).</summary>
        Refused,

        /// <summary>The edit was allowed, but a file changed with its check-out: the designer made its change on another text.</summary>
        Changed,

        /// <summary>The edit was allowed but did not apply: the buffer cancelled it, or the file could not be written.</summary>
        Cancelled,

        /// <summary>A part of a change another part of which was not applied: dropped, nothing was asked or applied.</summary>
        Dropped,

        /// <summary>
        ///  Another file of the form's class whose text in Visual Studio is not the one the designer changed (typed
        ///  and not saved before the designer knew the file): nothing was asked or applied.
        /// </summary>
        UnknownText,
    }

    /// <summary>Visual Studio's answer to "may these files be edited" (QueryEditFiles).</summary>
    internal enum EditQuery
    {
        Allowed,
        Refused,

        /// <summary>Allowed, but a file's text is no longer the one the designer changed (the check-out got another version).</summary>
        Changed,
    }

    internal sealed class EditResult
    {
        public EditResult(EditOutcome outcome, string log, string? notice)
        {
            Outcome = outcome;
            Log = log;
            Notice = notice;
        }

        public EditOutcome Outcome { get; }

        public bool Applied => Outcome == EditOutcome.Applied;

        /// <summary>The line for the output pane (what became of each designer change).</summary>
        public string Log { get; }

        /// <summary>What the designer's window says when the change was not applied; null when it was, or was dropped.</summary>
        public string? Notice { get; }
    }

    internal static class EditGate
    {
        /// <summary>The reason a designer is read-only for while a debug session runs (the page's banner shows it).</summary>
        public const string DebuggingReason = "Read-only while debugging.";

        // Visual Studio's DBGMODE: Design 0, Break 1, Run 2; Edit and Continue is a flag beside them.
        private const int EncMask = unchecked((int)0xF0000000);

        // QueryEditFiles' more-info flags: QER_MaybeChanged, QER_Reloaded, QER_Changed.
        private const uint MaybeChanged = 0x2;
        private const uint Reloaded = 0x200;
        private const uint ChangedFlag = 0x400;

        /// <summary>
        ///  Whether designers are read-only in a debugger mode (a DBGMODE value): in every mode but design, so while the
        ///  program runs and while it is stopped in the debugger, with or without Edit and Continue.
        /// </summary>
        public static bool ReadOnlyWhileDebugging(int debuggerMode) => (debuggerMode & ~EncMask) != 0;

        /// <summary>
        ///  What QueryEditFiles answered: its verdict (QER_EditOK is 0) and its more-info flags. A file that changed, may
        ///  have changed or was reloaded with its check-out is not edited: the designer's edit was made on the text of
        ///  before. A call that failed decides nothing: the buffer's own edit does.
        /// </summary>
        public static EditQuery Query(bool callFailed, uint verdict, uint moreInfo)
            => callFailed ? EditQuery.Allowed
                : verdict != 0 ? EditQuery.Refused
                : (moreInfo & (MaybeChanged | Reloaded | ChangedFlag)) != 0 ? EditQuery.Changed
                : EditQuery.Allowed;

        /// <summary>
        ///  Applies a designer change to a file, or says why not. In order: while debugging nothing is asked;
        ///  <paramref name="query"/> asks Visual Studio (the check-out prompt); <paramref name="apply"/> applies the
        ///  edits and returns null, or why they did not apply. When the result is not <see cref="EditResult.Applied"/>
        ///  the caller sends the files' text back to the designer (a reload), which rolls the designer back to what
        ///  Visual Studio has.
        /// </summary>
        /// <param name="hasBuffer">The file has a text buffer in Visual Studio (else the file itself is written).</param>
        /// <param name="known">
        ///  For a file that is not one of the form's three: whether Visual Studio's text of it is the one the designer
        ///  changed (<see cref="PartAccepts"/>). Asked before Visual Studio is (no check-out for a change that is not made).
        /// </param>
        public static EditResult Apply(string file, int edits, bool hasBuffer, bool debugging, Func<EditQuery> query, Func<string?> apply, Func<bool>? known = null)
        {
            string name = Path.GetFileName(file);
            if (debugging)
            {
                return NotApplied(EditOutcome.Debugging, name, "designers are read-only while debugging");
            }

            if (known != null && !known())
            {
                return new EditResult(
                    EditOutcome.UnknownText,
                    $"{name}: a designer change was not applied: the file has changes the designer did not know of. The designer goes back to the files as Visual Studio has them.",
                    $"{name} has unsaved changes the designer did not know of; the rename was undone. Rename again.");
            }

            switch (query())
            {
                case EditQuery.Refused:
                    return NotApplied(EditOutcome.Refused, name, "Visual Studio did not allow the form's files to be edited (one is read-only, or its check-out was refused or cancelled)");
                case EditQuery.Changed:
                    return NotApplied(EditOutcome.Changed, name, "the file changed with its check-out");
            }

            if (apply() is string why)
            {
                return NotApplied(EditOutcome.Cancelled, name, why);
            }

            return new EditResult(
                EditOutcome.Applied,
                $"{name}: a designer change ({edits} edit{(edits == 1 ? "" : "s")}) applied to {(hasBuffer ? "its text buffer (save to write the file)" : "the file on disk")}.",
                null);
        }

        /// <summary>
        ///  Whether a designer change may be applied to another file of the form's class (not one of the form's three,
        ///  D-360). <paramref name="synced"/> is the text the designer and Visual Studio last agreed on (after a
        ///  designer change was applied to the file, or its text was sent to the designer), null when there was none:
        ///  then the server read the file, and the change is taken only while Visual Studio's text is the file's.
        /// </summary>
        /// <remarks>
        ///  A file that is not there yet and that Visual Studio has no text of (the project resource file and its class
        ///  that an image import creates) is the empty text the server read: the change that creates it is taken.
        /// </remarks>
        public static bool PartAccepts(string? synced, string text, Func<string?> onDisk)
            => synced != null ? string.Equals(synced, text, StringComparison.Ordinal) : string.Equals(onDisk() ?? "", text, StringComparison.Ordinal);

        private static EditResult NotApplied(EditOutcome outcome, string name, string why)
            => new EditResult(
                outcome,
                $"{name}: a designer change was not applied: {why}. The designer goes back to the files as Visual Studio has them.",
                $"The last change to {name} was not applied: {why}. The designer shows the files as they are.");
    }

    /// <summary>
    ///  The designer changes of one designer, in the order they came (review). A change of the designer may be
    ///  several files' edits, one message each, sent back to back; the messages do not say where a change ends, so
    ///  Visual Studio is asked once per batch of messages (<see cref="BeginBatch"/>) for all the form's files at once
    ///  (one prompt, all or nothing), and after an edit that was not applied, when the designer is ahead of Visual
    ///  Studio for the whole change, every following edit is dropped until the caller has sent the reload
    ///  (<see cref="RolledBack"/>).
    /// </summary>
    internal sealed class EditTransaction
    {
        private bool _allowed;

        /// <summary>An edit was not applied and the reload is not sent yet: edits are dropped.</summary>
        public bool RollingBack { get; private set; }

        /// <summary>The edits dropped since.</summary>
        public int Dropped { get; private set; }

        /// <summary>The messages that wait now are handled together: the next edit asks Visual Studio again.</summary>
        public void BeginBatch() => _allowed = false;

        /// <summary>
        ///  One file's edits. <paramref name="files"/> are the files Visual Studio is asked for, when it was not asked
        ///  in this batch yet: all the form's files, not only this one.
        /// </summary>
        public EditResult Apply(string file, int edits, bool hasBuffer, bool debugging, IReadOnlyList<string> files, Func<IReadOnlyList<string>, EditQuery> query, Func<string?> apply, Func<bool>? known = null)
        {
            if (RollingBack)
            {
                Dropped++;
                return new EditResult(
                    EditOutcome.Dropped,
                    $"{Path.GetFileName(file)}: a designer change was dropped: it follows one that was not applied, and the designer goes back to the files as Visual Studio has them.",
                    null);
            }

            EditResult result = EditGate.Apply(
                file,
                edits,
                hasBuffer,
                debugging,
                () =>
                {
                    if (_allowed)
                    {
                        return EditQuery.Allowed;
                    }

                    EditQuery answer = query(files);
                    _allowed = answer == EditQuery.Allowed;
                    return answer;
                },
                apply,
                known);
            RollingBack = !result.Applied;
            return result;
        }

        /// <summary>The caller sent the reload: edits are taken again. Returns how many were dropped.</summary>
        public int RolledBack()
        {
            int dropped = Dropped;
            Reset();
            return dropped;
        }

        /// <summary>The page is gone: nothing of its changes is left to roll back.</summary>
        public void Reset()
        {
            RollingBack = false;
            Dropped = 0;
            _allowed = false;
        }
    }
}
