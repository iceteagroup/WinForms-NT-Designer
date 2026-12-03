// The designer's problems for Visual Studio's Error List and the designer's info bars,
// without Visual Studio (the tests compile this file with no Visual Studio reference): which diagnostics of a
// page are shown and where, and what changes in the list when a designer's problems are replaced or removed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace WinFormsNT.Designer.VisualStudio
{
    internal enum ProblemSeverity
    {
        Error,
        Warning,
        Info,
    }

    /// <summary>One entry of the Error List: a problem of the designer, at a file and maybe a line.</summary>
    internal sealed class Problem : IEquatable<Problem>
    {
        public Problem(ProblemSeverity severity, string code, string message, string file, int? line = null, int? column = null)
        {
            Severity = severity;
            Code = code;
            Message = message;
            File = file;
            Line = line is int l && l > 0 ? l : (int?)null;
            Column = Line != null && column is int c && c > 0 ? c : (int?)null;
        }

        public ProblemSeverity Severity { get; }

        public string Code { get; }

        public string Message { get; }

        /// <summary>The file a double click opens (a full path).</summary>
        public string File { get; }

        /// <summary>1-based, or null: the file is opened where it is.</summary>
        public int? Line { get; }

        /// <summary>1-based, or null.</summary>
        public int? Column { get; }

        /// <summary>The entry's text: the code first (the Error List's own code column is the build's).</summary>
        public string Text => Code + ": " + Message;

        public bool Equals(Problem? other)
            => other != null && Severity == other.Severity && Code == other.Code && Message == other.Message
                && string.Equals(File, other.File, StringComparison.OrdinalIgnoreCase) && Line == other.Line && Column == other.Column;

        public override bool Equals(object? obj) => Equals(obj as Problem);

        public override int GetHashCode() => Code.GetHashCode() ^ Message.GetHashCode() ^ (Line ?? 0);

        public override string ToString() => $"{Severity} {Text} ({File}{(Line is int line ? ":" + line : "")})";
    }

    /// <summary>A problem of the project, not of a line: shown as an info bar on the designer.</summary>
    internal sealed class ProjectNotice
    {
        public ProjectNotice(string code, string message, bool offersBuild)
        {
            Code = code;
            Message = message;
            OffersBuild = offersBuild;
        }

        /// <summary>The diagnostic's code: one bar per code.</summary>
        public string Code { get; }

        public string Message { get; }

        /// <summary>The bar has "Build": building the project is what resolves it.</summary>
        public bool OffersBuild { get; }
    }

    /// <summary>What a page's <c>diagnostics</c> message means for Visual Studio.</summary>
    internal sealed class DesignerProblems
    {
        public DesignerProblems(IReadOnlyList<Problem> errorList, IReadOnlyList<ProjectNotice> notices)
        {
            ErrorList = errorList;
            Notices = notices;
        }

        public IReadOnlyList<Problem> ErrorList { get; }

        public IReadOnlyList<ProjectNotice> Notices { get; }
    }

    internal static class Problems
    {
        /// <summary>The project did not build: the form is shown without the project's own types.</summary>
        public const string ProjectNotBuilt = "WFD3005";

        /// <summary>The project references another winforms-nt than the designer runs.</summary>
        public const string OtherWinFormsNT = "WFD3002";

        /// <summary>
        ///  Reads a <c>diagnostics</c> message (one <see cref="Messages.ToHost"/> took). Only the designer's own codes
        ///  (WFD...) are shown: the compiler's are in the Error List already, from Visual Studio's build. The two
        ///  project-level ones are info bars (<see cref="DesignerProblems.Notices"/>); every other is an Error List entry
        ///  at its file, a path relative to the project's folder resolved against it, and at the form's .Designer.cs
        ///  when the diagnostic names no file. The same entry twice is one.
        /// </summary>
        /// <param name="formFile">The form the designer shows (its .cs or .Designer.cs).</param>
        /// <param name="project">The form's project file, or null.</param>
        public static DesignerProblems Read(JObject message, string formFile, string? project)
        {
            List<Problem> errorList = new List<Problem>();
            List<ProjectNotice> notices = new List<ProjectNotice>();
            foreach (JObject diagnostic in (message["diagnostics"] as JArray ?? new JArray()).OfType<JObject>())
            {
                string code = (string?)diagnostic["code"] ?? "";
                string text = (string?)diagnostic["message"] ?? "";
                if (!code.StartsWith("WFD", StringComparison.Ordinal))
                {
                    continue;
                }

                if (code == ProjectNotBuilt || code == OtherWinFormsNT)
                {
                    if (!notices.Any(n => n.Code == code))
                    {
                        notices.Add(new ProjectNotice(code, text, offersBuild: code == ProjectNotBuilt));
                    }

                    continue;
                }

                Problem problem = new Problem(
                    (string?)diagnostic["severity"] switch
                    {
                        "error" => ProblemSeverity.Error,
                        "warning" => ProblemSeverity.Warning,
                        _ => ProblemSeverity.Info,
                    },
                    code,
                    text,
                    FileOf((string?)diagnostic["path"], formFile, project),
                    (int?)diagnostic["line"],
                    (int?)diagnostic["column"]);
                if (!errorList.Contains(problem))
                {
                    errorList.Add(problem);
                }
            }

            return new DesignerProblems(errorList, notices);
        }

        /// <summary>The file of a diagnostic: its path (against the project's folder when relative), else the form's .Designer.cs.</summary>
        private static string FileOf(string? path, string formFile, string? project)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return Messages.DesignerFile(formFile);
            }

            try
            {
                string folder = Path.GetDirectoryName(project ?? formFile) ?? "";
                return Path.GetFullPath(Path.Combine(folder, path!));
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                // Not a path Windows knows: the entry still shows, on the designer file.
                return Messages.DesignerFile(formFile);
            }
        }
    }

    /// <summary>What to take out of the Error List and what to put in.</summary>
    internal sealed class ProblemChange
    {
        public ProblemChange(IReadOnlyList<Problem> removed, IReadOnlyList<Problem> added)
        {
            Removed = removed;
            Added = added;
        }

        public IReadOnlyList<Problem> Removed { get; }

        public IReadOnlyList<Problem> Added { get; }

        public bool IsEmpty => Removed.Count == 0 && Added.Count == 0;
    }

    /// <summary>
    ///  The Error List's entries of the designers: one list per designer (its key: the form's file), replaced by each
    ///  message of its page and removed when the designer closes or its server exits. Each call answers what changes
    ///  in the list, so an entry that stays is not taken out and put back.
    /// </summary>
    internal sealed class ProblemTable
    {
        private readonly Dictionary<string, List<Problem>> _lists = new Dictionary<string, List<Problem>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The designers that have entries.</summary>
        public IReadOnlyCollection<string> Designers => _lists.Keys;

        /// <summary>A designer's entries now.</summary>
        public IReadOnlyList<Problem> Of(string designer)
            => _lists.TryGetValue(designer, out List<Problem>? list) ? list : (IReadOnlyList<Problem>)Array.Empty<Problem>();

        /// <summary>A designer's entries are now these (none: the same as <see cref="Remove"/>).</summary>
        public ProblemChange Replace(string designer, IReadOnlyList<Problem> problems)
        {
            List<Problem> now = problems.Distinct().ToList();
            IReadOnlyList<Problem> before = Of(designer);
            ProblemChange change = new ProblemChange(before.Where(p => !now.Contains(p)).ToList(), now.Where(p => !before.Contains(p)).ToList());
            if (now.Count == 0)
            {
                _lists.Remove(designer);
            }
            else
            {
                _lists[designer] = now;
            }

            return change;
        }

        /// <summary>The designer closed, or its page is gone with its server: its entries go.</summary>
        public ProblemChange Remove(string designer) => Replace(designer, Array.Empty<Problem>());
    }

    /// <summary>
    ///  Which info bars a designer shows for its project's notices: one per code, shown when the notice comes or its
    ///  text changes, removed when it is gone, and not shown again while a notice the user closed stays the same.
    /// </summary>
    internal sealed class NoticeBoard
    {
        private readonly Dictionary<string, string> _shown = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _dismissed = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The notices are now these: which bars to show (or show with a new text), and which codes' bars to remove.</summary>
        public void Update(IReadOnlyList<ProjectNotice> notices, out IReadOnlyList<ProjectNotice> show, out IReadOnlyList<string> remove)
        {
            List<ProjectNotice> toShow = new List<ProjectNotice>();
            foreach (ProjectNotice notice in notices)
            {
                bool dismissed = _dismissed.TryGetValue(notice.Code, out string? closed) && closed == notice.Message;
                bool shown = _shown.TryGetValue(notice.Code, out string? text) && text == notice.Message;
                if (!dismissed && !shown && !toShow.Any(n => n.Code == notice.Code))
                {
                    toShow.Add(notice);
                    _shown[notice.Code] = notice.Message;
                    _dismissed.Remove(notice.Code);
                }
            }

            List<string> gone = _shown.Keys.Where(code => !notices.Any(n => n.Code == code)).ToList();
            foreach (string code in gone)
            {
                _shown.Remove(code);
            }

            // A notice that went away is new when it comes back, also for the user who closed it.
            foreach (string code in _dismissed.Keys.Where(code => !notices.Any(n => n.Code == code)).ToList())
            {
                _dismissed.Remove(code);
            }

            show = toShow;
            remove = gone;
        }

        /// <summary>The user closed the bar of a code.</summary>
        public void Dismissed(string code)
        {
            if (_shown.TryGetValue(code, out string? text))
            {
                _shown.Remove(code);
                _dismissed[code] = text;
            }
        }

        /// <summary>
        ///  The page is gone (its bars with it): the next page's notices are new. With <paramref name="keepDismissed"/>
        ///  (the designer itself opens the form again, after a build) a notice the user closed stays closed while the
        ///  next page says the same.
        /// </summary>
        public void Clear(bool keepDismissed = false)
        {
            _shown.Clear();
            if (!keepDismissed)
            {
                _dismissed.Clear();
            }
        }
    }
}
