// The adapter's helpers that do not need Visual Studio: which files the designer opens, their project, the
// client's messages (JSON), the server's first line, the tool windows' URLs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace WinFormsNT.Designer.VisualStudio
{
    internal sealed class TextEdit
    {
        public TextEdit(int start, int end, string newText)
        {
            Start = start;
            End = end;
            NewText = newText;
        }

        public int Start { get; }
        public int End { get; }
        public string NewText { get; }
    }

    /// <summary>What a designable class is, for its icon: a form, a user control, or another component.</summary>
    internal enum DesignKind
    {
        Form,
        UserControl,
        Component,
    }

    internal static class Messages
    {
        private static readonly System.Text.RegularExpressions.Regex s_classBase =
            new System.Text.RegularExpressions.Regex(@"\bclass\s+\w+(?:\s*<[^>]*>)?\s*:\s*(?:global::)?([\w.]+)");

        // A VB class's base type: its Inherits statement, in the .Designer.vb as Visual Studio writes it.
        private static readonly System.Text.RegularExpressions.Regex s_vbInherits =
            new System.Text.RegularExpressions.Regex(@"^[ \t]*Inherits[ \t]+(?:Global\.)?([\w.]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);

        /// <summary>
        ///  The kind of a form's class from its base class as the source names it (the .cs, else the .Designer.cs):
        ///  ...Form is a form, ...UserControl a user control, anything else a component.
        /// </summary>
        public static DesignKind Kind(string path)
        {
            foreach (string file in new[] { CodeFile(path), DesignerFile(path) })
            {
                try
                {
                    if (File.Exists(file) && (IsVisualBasic(file) ? s_vbInherits : s_classBase).Match(File.ReadAllText(file)) is { Success: true } match)
                    {
                        string name = match.Groups[1].Value.Split('.').Last();
                        return name.EndsWith("Form", StringComparison.Ordinal) ? DesignKind.Form
                            : name.EndsWith("UserControl", StringComparison.Ordinal) ? DesignKind.UserControl
                            : DesignKind.Component;
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                }
            }

            return DesignKind.Component;
        }
        private static readonly System.Text.RegularExpressions.Regex s_initializeComponent =
            new System.Text.RegularExpressions.Regex(@"\bvoid\s+InitializeComponent\s*\(\s*\)");

        private static readonly System.Text.RegularExpressions.Regex s_vbInitializeComponent =
            new System.Text.RegularExpressions.Regex(@"\bSub\s+InitializeComponent\s*\(\s*\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>Whether a file is VB source: a .vb file.</summary>
        public static bool IsVisualBasic(string path) => path.EndsWith(".vb", StringComparison.OrdinalIgnoreCase);

        /// <summary>The source extension of a file: ".vb" for a VB file, else ".cs".</summary>
        public static string SourceExtension(string path) => IsVisualBasic(path) ? ".vb" : ".cs";

        /// <summary>Whether a file is a C# or VB source file, a form's code or design part.</summary>
        public static bool IsSourceFile(string path)
            => !string.IsNullOrEmpty(path) && (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || IsVisualBasic(path));

        /// <summary>Whether a file is a form's design part: Form1.Designer.cs or Form1.Designer.vb, in any spelling.</summary>
        public static bool IsDesignerPart(string path)
            => path.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".Designer.vb", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        ///  A class the designer opens: a .cs or .Designer.cs whose .Designer.cs exists; else a file that declares
        ///  InitializeComponent (a part named otherwise, a form kept in one file), or a class whose base type is a form,
        ///  a user control or a control as the source names it (a class its constructor builds). The server decides; this
        ///  only says which files are offered.
        /// </summary>
        public static bool IsDesignable(string path)
        {
            if (!IsSourceFile(path))
            {
                return false;
            }

            if (File.Exists(DesignerFile(path)))
            {
                return true;
            }

            try
            {
                string text = File.ReadAllText(path);
                if (IsVisualBasic(path))
                {
                    // A VB form is designed from its InitializeComponent, in its .Designer.vb or another part.
                    return s_vbInitializeComponent.IsMatch(text);
                }

                return s_initializeComponent.IsMatch(text)
                    || (s_classBase.Match(text) is { Success: true } match && match.Groups[1].Value.Split('.').Last() is string name
                        && (name.EndsWith("Form", StringComparison.Ordinal) || name.EndsWith("UserControl", StringComparison.Ordinal) || name.EndsWith("Control", StringComparison.Ordinal)));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime, bool)> s_projects =
            new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime, bool)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        ///  A winforms-nt project: it references the WinFormsNT package (in the .csproj or, through
        ///  Directory.Build.props or central versions, in its restored assets) and is not a stock WinForms project
        ///  (UseWindowsForms), whose forms stay with another designer.
        /// </summary>
        public static bool IsWinFormsNTProject(string project)
        {
            DateTime stamp = File.Exists(project) ? File.GetLastWriteTimeUtc(project) : DateTime.MinValue;
            string assets = Path.Combine(Path.GetDirectoryName(project)!, "obj", "project.assets.json");
            if (File.Exists(assets) && File.GetLastWriteTimeUtc(assets) > stamp)
            {
                stamp = File.GetLastWriteTimeUtc(assets);
            }

            if (s_projects.TryGetValue(project, out (DateTime Stamp, bool Result) cached) && cached.Stamp == stamp)
            {
                return cached.Result;
            }

            bool result = false;
            try
            {
                string text = File.ReadAllText(project);
                if (!System.Text.RegularExpressions.Regex.IsMatch(text, @"<UseWindowsForms>\s*true\s*</UseWindowsForms>", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                {
                    result = System.Text.RegularExpressions.Regex.IsMatch(text, @"Include=""[^""]*WinFormsNT(\.csproj)?""", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                        || (File.Exists(assets) && File.ReadAllText(assets).IndexOf("\"WinFormsNT/", StringComparison.OrdinalIgnoreCase) >= 0);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
            }

            s_projects[project] = (stamp, result);
            return result;
        }

        /// <summary>A form this designer opens: designable, in a winforms-nt project.</summary>
        public static bool IsWinFormsNTForm(string path)
            => IsDesignable(path) && File.Exists(CodeFile(path)) && FindProject(path) is string project && IsWinFormsNTProject(project);

        /// <summary>The .Designer.cs of a form's .cs, the .Designer.vb of a .vb (or the path itself).</summary>
        public static string DesignerFile(string path)
            => IsDesignerPart(path) ? path : path.Substring(0, path.Length - 3) + ".Designer" + SourceExtension(path);

        /// <summary>The form's .cs or .vb (the code-behind) of a source file or its design part.</summary>
        public static string CodeFile(string path)
            => IsDesignerPart(path) ? path.Substring(0, path.Length - ".Designer.cs".Length) + SourceExtension(path) : path;

        /// <summary>
        ///  The Document Outline window's title with a form in this designer: Visual Studio takes the outline's
        ///  caption as the window's whole title, and another designer gives "Document Outline - " and the form's name.
        ///  The form is named after its file, as the designer names a new one.
        /// </summary>
        public static string OutlineCaption(string path) => "Document Outline - " + Path.GetFileNameWithoutExtension(CodeFile(path));

        /// <summary>
        ///  The form's files: its code (.cs), its design part and its .resx (the ones the designer may change), found as
        ///  the server finds them beside each other: the .Designer.cs in any spelling; a part named
        ///  otherwise that declares InitializeComponent (Form1.Layout.cs, whose main part Form1.cs is the code); a form
        ///  kept in one file (code and design the same file). A class built by its constructor has a design part that is
        ///  never written.
        /// </summary>
        public static IReadOnlyList<string> FormFiles(string path)
        {
            (string code, string designer) = FormParts(path);
            string stem = code.Substring(0, code.Length - SourceExtension(code).Length);
            return new[] { code, designer, OnDisk(Path.GetDirectoryName(code), Path.GetFileName(stem) + ".resx") ?? stem + ".resx" };
        }

        /// <summary>The files a form's designer changes and hears: its three files (see <see cref="FormFiles"/>) and its XAML file (Form1.Designer.xaml, whether or not it exists).</summary>
        public static IReadOnlyList<string> DesignFiles(string path)
        {
            string designer = FormParts(path).Designer;
            string stem = designer.Substring(0, designer.Length - SourceExtension(designer).Length);
            if (stem.EndsWith(".Designer", StringComparison.OrdinalIgnoreCase))
            {
                stem = stem.Substring(0, stem.Length - ".Designer".Length);
            }

            return FormFiles(path).Concat(new[] { OnDisk(Path.GetDirectoryName(designer), Path.GetFileName(stem) + ".Designer.xaml") ?? stem + ".Designer.xaml" }).ToList();
        }

        /// <summary>A form's code and design part, from either file (see <see cref="FormFiles"/>).</summary>
        public static (string Code, string Designer) FormParts(string path)
        {
            string? folder = Path.GetDirectoryName(path);
            // A C# form's .cs and .Designer.cs; a VB form's .vb and .Designer.vb.
            string ext = SourceExtension(path);
            if (IsDesignerPart(path))
            {
                string designStem = path.Substring(0, path.Length - ".Designer".Length - ext.Length);
                return (OnDisk(folder, Path.GetFileName(designStem) + ext) ?? designStem + ext, OnDisk(folder, Path.GetFileName(path)) ?? designStem + ".Designer" + ext);
            }

            string stem = path.Substring(0, path.Length - ext.Length);
            string name = Path.GetFileName(stem);
            if (OnDisk(folder, name + ".Designer" + ext) is string beside)
            {
                return (path, beside);
            }

            if (DeclaresInitializeComponent(path))
            {
                // Form1.Layout.cs beside Form1.cs: the main part is the code. Else the form is kept in one file.
                int dot = name.IndexOf('.');
                return ((dot > 0 ? OnDisk(folder, name.Substring(0, dot) + ext) : null) ?? path, path);
            }

            string? part = List(folder)
                .Where(f => Path.GetFileName(f).StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)
                    && f.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && !IsDesignerPart(f))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(DeclaresInitializeComponent);
            return (path, part ?? stem + ".Designer" + ext);
        }

        private static IEnumerable<string> List(string? folder)
        {
            try
            {
                return string.IsNullOrEmpty(folder) || !Directory.Exists(folder) ? Array.Empty<string>() : Directory.GetFiles(folder);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return Array.Empty<string>();
            }
        }

        /// <summary>A file of the folder by its name, as the folder spells it (any case), or null.</summary>
        private static string? OnDisk(string? folder, string name)
            => List(folder).FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));

        private static bool DeclaresInitializeComponent(string file)
        {
            try
            {
                return File.Exists(file) && (IsVisualBasic(file) ? s_vbInitializeComponent : s_initializeComponent).IsMatch(File.ReadAllText(file));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        ///  Whether <paramref name="candidate"/> is named as a culture's resource file of the form is (F.it.resx,
        ///  F.pt-BR.resx beside F.resx): the form's name, a culture name's shape (a language of two or three letters,
        ///  then its subtags) and .resx, in the form's folder. The shape is all that is asked: the server knows which
        ///  names are cultures, and takes nothing from a file that only looks like one (F.old.resx).
        /// </summary>
        public static bool IsCultureFile(string path, string candidate)
        {
            string neutral = FormFiles(path)[2];
            string prefix = neutral.Substring(0, neutral.Length - ".resx".Length) + ".";
            return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && candidate.EndsWith(".resx", StringComparison.OrdinalIgnoreCase)
                && candidate.Length > prefix.Length + ".resx".Length
                && System.Text.RegularExpressions.Regex.IsMatch(candidate.Substring(prefix.Length, candidate.Length - prefix.Length - ".resx".Length), @"^[A-Za-z]{2,3}(-[A-Za-z0-9]{1,8})*\z");
        }

        /// <summary>The form's culture files on disk (<see cref="IsCultureFile"/>), in the order of their names.</summary>
        public static IReadOnlyList<string> CultureFiles(string path)
        {
            string neutral = FormFiles(path)[2];
            string? folder = Path.GetDirectoryName(neutral);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                return Array.Empty<string>();
            }

            try
            {
                return Directory.GetFiles(folder, Path.GetFileNameWithoutExtension(neutral) + ".*.resx")
                    .Where(f => IsCultureFile(path, f))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return Array.Empty<string>();
            }
        }

        /// <summary>
        ///  Whether a designer change that leaves <paramref name="text"/> takes the file away: a resource file, or a
        ///  form's XAML file, left with no text. The server says so when the change that created the file (a form's
        ///  first .resx, a language's first value, Convert to XAML) is undone, and when a form in XAML is converted to
        ///  code; an empty file on disk would break the build.
        /// </summary>
        public static bool RemovesFile(string path, string text)
            => text.Length == 0 && (path.EndsWith(".resx", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".Designer.xaml", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        ///  Whether the designer follows a file as one of the form's own: its three files and its culture
        ///  files. What is typed in one goes to the designer, its save tells the designer, and a designer change of
        ///  it is applied as a change of the form's files is (no check of a text the designer did not know of).
        /// </summary>
        public static bool IsFollowed(string path, string candidate)
            => DesignFiles(path).Contains(candidate, StringComparer.OrdinalIgnoreCase) || IsCultureFile(path, candidate);

        /// <summary>
        ///  The configuration of a project configuration's canonical name ("Release|AnyCPU" is Release), or null when
        ///  it is not one the server accepts (a name with spaces, for one).
        /// </summary>
        public static string? ConfigurationName(string? canonicalName)
        {
            string name = (canonicalName ?? "").Split('|')[0].Trim();
            return System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9._-]*\z") ? name : null;
        }

        /// <summary>The nearest .csproj or .vbproj in the file's folder or above it, or null; a .csproj first in one folder.</summary>
        public static string? FindProject(string path)
        {
            DirectoryInfo? folder = new FileInfo(path).Directory;
            while (folder != null)
            {
                FileInfo? project = folder.EnumerateFiles("*.csproj").FirstOrDefault() ?? folder.EnumerateFiles("*.vbproj").FirstOrDefault();
                if (project != null)
                {
                    return project.FullName;
                }

                folder = folder.Parent;
            }

            return null;
        }

        /// <summary>The port in the server's first stdout line ({"port": n, ...}); 0 for anything else (not JSON, no port).</summary>
        public static int Port(string line)
        {
            try
            {
                return JToken.Parse(line) is JObject o && o["port"]?.Type == JTokenType.Integer ? (int)o["port"]! : 0;
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return 0;
            }
        }

        /// <summary>The designer page of a form.</summary>
        public static string EditorUrl(int port, string path, string theme, bool panelsHidden, string token)
            => $"http://127.0.0.1:{port}/?open={Uri.EscapeDataString(path)}&host=vs&status=host&theme={theme}{(panelsHidden ? "&panels=hidden" : "")}&lang={Language}#token={token}";

        /// <summary>A tool window's page: a panel attached to the designer's document.</summary>
        public static string ToolWindowUrl(int port, string kind, int documentId, string theme, string token)
            => $"http://127.0.0.1:{port}/?view={kind}&attach={documentId}&host=vs&status=host&theme={theme}&lang={Language}#token={token}";

        /// <summary>Visual Studio's user-interface language, for the designer's pages.</summary>
        public static string Language => Uri.EscapeDataString(System.Globalization.CultureInfo.CurrentUICulture.Name);

        /// <summary>The edits of a sourceChanged message.</summary>
        public static IReadOnlyList<TextEdit> Edits(JObject message)
            => (message["edits"] as JArray ?? new JArray()).OfType<JObject>()
                .Select(e => new TextEdit((int?)e["start"] ?? 0, (int?)e["end"] ?? 0, (string?)e["newText"] ?? ""))
                .ToList();

        /// <summary>A message the client sent (JSON), or null when it is not an object with a type.</summary>
        public static JObject? Parse(string json)
        {
            try
            {
                // A text is kept as it was sent: one that reads as a date (a property's value in an edit) must not
                // come back in another format.
                using var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(json)) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
                return JToken.ReadFrom(reader) is JObject o && o["type"] is JValue && !reader.Read() ? o : null;
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return null;
            }
        }

        private static readonly string[] s_panels = { "toolbox", "properties", "outline" };

        /// <summary>
        ///  A message of the client's bridge (what the client calls ToHost) that this host handles, with every member
        ///  it reads of the kind it must be; null for anything else: a type the host does not know (the bridge is not
        ///  versioned, a newer client may send more) and a known type that is malformed are both ignored. The messages
        ///  are those of shared/web-client/test/hostbridge.fixtures.json, which the tests read.
        /// </summary>
        public static JObject? ToHost(string json)
        {
            JObject? m = Parse(json);
            if (m == null || m["type"]!.Type != JTokenType.String)
            {
                return null;
            }

            bool valid = (string)m["type"]! switch
            {
                "ready" => IsInt(m, "documentId"),
                "sourceChanged" => Is(m, "path", JTokenType.String) && m["edits"] is JArray edits
                    && edits.All(e => e is JObject edit && IsInt(edit, "start") && IsInt(edit, "end") && Is(edit, "newText", JTokenType.String)),
                "openFile" => Is(m, "path", JTokenType.String) && (m["line"] == null || IsInt(m, "line")) && (m["column"] == null || IsInt(m, "column")),
                "openDesigner" => Is(m, "path", JTokenType.String) && ((string)m["path"]!).Length > 0,
                "toolWindow" => Is(m, "panel", JTokenType.String) && s_panels.Contains((string)m["panel"]!) && (m["toggle"] is null || (m["toggle"]!.Type == JTokenType.Boolean && (bool)m["toggle"]!)),
                "tool" => Is(m, "itemId", JTokenType.String) || Is(m, "itemId", JTokenType.Null),
                "addTool" => Is(m, "itemId", JTokenType.String),
                "viewReady" => true,
                // With the page's connection when it says it (the protocol's version and the server's).
                "timings" => IsInt(m, "documentId") && IsInt(m, "openMs") && IsInt(m, "firstFrameMs")
                    && (m["protocolVersion"] == null || IsInt(m, "protocolVersion"))
                    && (m["serverVersion"] == null || Is(m, "serverVersion", JTokenType.String)),
                // Where the server's build is, for Visual Studio's background tasks: no text, no build. One
                // line of at most 120 characters.
                "buildProgress" => (Is(m, "text", JTokenType.Null) || (Is(m, "text", JTokenType.String) && IsLine((string)m["text"]!, 120)))
                    && Is(m, "cancellable", JTokenType.Boolean),
                // What the page has to say that nothing else shows: an info bar of the designer's window. At
                // most 500 characters.
                "notice" => Is(m, "severity", JTokenType.String) && s_noticeSeverities.Contains((string)m["severity"]!)
                    && Is(m, "message", JTokenType.String) && ((string)m["message"]!).Length > 0 && ((string)m["message"]!).Length <= 500,
                // What the page's last notice said is over; and the page lost its connection and asks to start again.
                "noticeCleared" => true,
                "restart" => true,
                // Ctrl+S in the designer: the form's files are saved, as Visual Studio's Save does.
                "saveRequested" => true,
                // An editor's dialog opened as a window of the system: Visual Studio owns it and is blocked
                // while it is open. Its handle is a whole number.
                "nativeDialog" => IsInt(m, "handle"),
                // The primary selection for the status bar (step 21): a name, or null when nothing is selected.
                "selectionBounds" => IsInt(m, "documentId") && (Is(m, "name", JTokenType.String) || Is(m, "name", JTokenType.Null))
                    && IsInt(m, "x") && IsInt(m, "y") && IsInt(m, "width") && IsInt(m, "height"),
                // The ids of the document's enabled commands: Visual Studio's own commands follow them.
                "commandStates" => IsInt(m, "documentId") && m["enabled"] is JArray enabled && enabled.All(id => id.Type == JTokenType.String),
                // The document's problems, or those of a form that did not open (its path in place of the document).
                "diagnostics" => (m["documentId"] == null ? Is(m, "path", JTokenType.String) : IsInt(m, "documentId"))
                    && (m["path"] == null || Is(m, "path", JTokenType.String))
                    && m["diagnostics"] is JArray diagnostics && diagnostics.All(d => d is JObject diagnostic && IsDiagnostic(diagnostic)),
                _ => false,
            };
            return valid ? m : null;
        }

        private static bool Is(JObject message, string member, JTokenType type) => message[member]?.Type == type;

        private static readonly string[] s_severities = { "error", "warning", "info" };

        private static readonly string[] s_noticeSeverities = { "error", "info" };

        /// <summary>A text of one line, of at most <paramref name="max"/> characters.</summary>
        private static bool IsLine(string text, int max) => text.Length <= max && text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0;

        /// <summary>One problem of a <c>diagnostics</c> message: severity, code and message; path, line and column when given.</summary>
        private static bool IsDiagnostic(JObject diagnostic)
            => Is(diagnostic, "severity", JTokenType.String) && s_severities.Contains((string)diagnostic["severity"]!)
                && Is(diagnostic, "code", JTokenType.String) && Is(diagnostic, "message", JTokenType.String)
                && (diagnostic["path"] == null || Is(diagnostic, "path", JTokenType.String))
                && (diagnostic["line"] == null || IsInt(diagnostic, "line"))
                && (diagnostic["column"] == null || IsInt(diagnostic, "column"));

        /// <summary>A member that is a whole number an int holds (the host reads it as one).</summary>
        private static bool IsInt(JObject message, string member)
            => message[member] is JValue { Type: JTokenType.Integer, Value: long value } && value >= int.MinValue && value <= int.MaxValue;

        public static string Command(string commandId) => new JObject { ["type"] = "command", ["commandId"] = commandId }.ToString(Newtonsoft.Json.Formatting.None);

        public static string Reload(string path, string text) => new JObject { ["type"] = "reload", ["path"] = path, ["text"] = text }.ToString(Newtonsoft.Json.Formatting.None);

        /// <summary>The user cancelled, in Visual Studio, the build the page said can be cancelled.</summary>
        public static string CancelBuild() => new JObject { ["type"] = "cancelBuild" }.ToString(Newtonsoft.Json.Formatting.None);

        public static string Save() => new JObject { ["type"] = "save" }.ToString(Newtonsoft.Json.Formatting.None);

        public static string Active() => new JObject { ["type"] = "active" }.ToString(Newtonsoft.Json.Formatting.None);

        /// <summary>
        ///  Visual Studio's theme, when a page asks and each time it changes: the page's Auto theme follows it.
        ///  With it Visual Studio's look: its theme colors by their own names (ThemeColors) and the environment
        ///  font (the size in whole CSS pixels), which the page's panels take.
        /// </summary>
        public static string Theme(string theme, IReadOnlyDictionary<string, string>? colors = null, string? fontFamily = null, int? fontSize = null)
        {
            var message = new JObject { ["type"] = "theme", ["theme"] = theme };
            if (colors != null)
            {
                var names = new JObject();
                foreach (KeyValuePair<string, string> color in colors)
                {
                    names[color.Key] = color.Value;
                }

                message["colors"] = names;
            }

            if (!string.IsNullOrWhiteSpace(fontFamily) && fontSize is int size)
            {
                message["font"] = new JObject { ["family"] = fontFamily, ["size"] = size };
            }

            return message.ToString(Newtonsoft.Json.Formatting.None);
        }

        public static string Tool(string? itemId) => new JObject { ["type"] = "tool", ["itemId"] = itemId }.ToString(Newtonsoft.Json.Formatting.None);

        public static string AddTool(string itemId) => new JObject { ["type"] = "addTool", ["itemId"] = itemId }.ToString(Newtonsoft.Json.Formatting.None);

        /// <summary>
        ///  The designer options: sent on every <c>ready</c> and when one changes; a member
        ///  that is null is left out (unchanged). The grid size is in design units, above zero.
        /// </summary>
        public static string Settings(int? gridSize, bool? snapToGrid, bool? modernCode = null)
        {
            JObject message = new JObject { ["type"] = "settings" };
            if (gridSize is int size)
            {
                message["gridSize"] = size;
            }

            if (snapToGrid is bool snap)
            {
                message["snapToGrid"] = snap;
            }

            if (modernCode is bool modern)
            {
                message["modernCode"] = modern;
            }

            return message.ToString(Newtonsoft.Json.Formatting.None);
        }

        /// <summary>Visual Studio's build began or ended: the server holds its reload until the end.</summary>
        public static string BuildState(bool building) => new JObject { ["type"] = "buildState", ["building"] = building }.ToString(Newtonsoft.Json.Formatting.None);

        /// <summary>The document is read-only for the host, with the reason the page shows, or editable again (step 16).</summary>
        public static string ReadOnly(bool readOnly, string? reason = null)
        {
            JObject message = new JObject { ["type"] = "readOnly", ["readOnly"] = readOnly };
            if (reason != null)
            {
                message["reason"] = reason;
            }

            return message.ToString(Newtonsoft.Json.Formatting.None);
        }

        /// <summary>
        ///  What the host sends a page on every <c>ready</c>: the page, and maybe its server, are new and know
        ///  nothing of the host's state. The designer options always; <c>readOnly</c> when the document is read-only for
        ///  the host (a debug session runs); <c>buildState</c> when Visual Studio's build runs.
        /// </summary>
        public static IReadOnlyList<string> HostState(int gridSize, bool snapToGrid, bool debugging, bool building, bool modernCode = true)
        {
            List<string> messages = new List<string> { Settings(gridSize, snapToGrid, modernCode) };
            if (debugging)
            {
                messages.Add(ReadOnly(true, EditGate.DebuggingReason));
            }

            if (building)
            {
                messages.Add(BuildState(true));
            }

            return messages;
        }

        /// <summary>
        ///  The <c>settings</c> message for a change of the designer options, with the members that changed only (between
        ///  two <c>ready</c> a host sends changes); null when none did.
        /// </summary>
        public static string? SettingsChange(int gridSize, bool snapToGrid, int newGridSize, bool newSnapToGrid)
            => SettingsChange(gridSize, snapToGrid, true, newGridSize, newSnapToGrid, true);

        /// <summary>The <c>settings</c> message for a change of the designer options, "Write modern C#" among them; null when none changed.</summary>
        public static string? SettingsChange(int gridSize, bool snapToGrid, bool modernCode, int newGridSize, bool newSnapToGrid, bool newModernCode)
            => gridSize == newGridSize && snapToGrid == newSnapToGrid && modernCode == newModernCode
                ? null
                : Settings(gridSize == newGridSize ? (int?)null : newGridSize, snapToGrid == newSnapToGrid ? (bool?)null : newSnapToGrid, modernCode == newModernCode ? (bool?)null : newModernCode);

        private static readonly string[] s_logLevels ={ "trace", "debug", "information", "warning", "error", "none" };

        /// <summary>A log level as the server's <c>--log-level</c> takes it (lower case), or null when it is not one.</summary>
        public static string? LogLevel(string? level)
        {
            string name = (level ?? "").Trim().ToLowerInvariant();
            return s_logLevels.Contains(name) ? name : null;
        }

        /// <summary>
        ///  The log file of a project's server for the option's path (step 13), or null: without a path, and when the
        ///  path is refused (<paramref name="refused"/> then says why). Environment variables are expanded. Each project
        ///  has its own server process, so the project's name and a short hash of its path go before the extension
        ///  (<c>designer.log</c> is <c>designer.App-1a2b3c4d.log</c>): two processes never write one file, also not those
        ///  of two projects of one name. Refused: a quote or a control character (a line break), which would end the
        ///  argument on the server's command line; a path that is not a full one (the server's folder is the
        ///  project's); a path without a file name; a folder that does not exist (the server does not create it, and
        ///  would end before it listens).
        /// </summary>
        public static string? LogFile(string? option, string project, out string? refused)
        {
            refused = null;
            if (string.IsNullOrWhiteSpace(option))
            {
                return null;
            }

            string path = Environment.ExpandEnvironmentVariables(option!.Trim());
            string? why = null;
            if (path.Any(c => c == '"' || char.IsControl(c)))
            {
                why = "it has a quote or a line break";
            }
            else
            {
                try
                {
                    bool full = path.StartsWith(@"\\", StringComparison.Ordinal)
                        || (path.Length > 3 && path[1] == ':' && (path[2] == '\\' || path[2] == '/'));
                    path = full ? Path.GetFullPath(path) : path;
                    string name = Path.GetFileName(path);
                    if (!full)
                    {
                        why = "it is not a full path (as C:\\logs\\designer.log)";
                    }
                    else if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Directory.Exists(path))
                    {
                        why = "it names no file";
                    }
                    else if (!Directory.Exists(Path.GetDirectoryName(path)))
                    {
                        why = "its folder does not exist";
                    }
                    else
                    {
                        return Path.Combine(
                            Path.GetDirectoryName(path)!,
                            Path.GetFileNameWithoutExtension(name) + "." + Path.GetFileNameWithoutExtension(project) + "-" + ProjectHash(project) + Path.GetExtension(name));
                    }
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
                {
                    why = "it is not a path";
                }
            }

            refused = $"The log file option ({new string(option.Where(c => !char.IsControl(c)).ToArray())}) is not used: {why}.";
            return null;
        }

        /// <summary>Eight hexadecimal digits that tell a project's path from another's of the same file name (not a secret).</summary>
        public static string ProjectHash(string project)
        {
            string path;
            try
            {
                path = Path.GetFullPath(project);
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                path = project;
            }

            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(path.ToUpperInvariant()));
                return BitConverter.ToString(hash, 0, 4).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>The output pane's line for a server's start (step 13): the time from its process's start to its port line.</summary>
        public static string StartTiming(string project, long milliseconds)
            => $"Designer server for {Path.GetFileName(project)}: started in {milliseconds} ms.";

        /// <summary>The output pane's line for the exit of a server that had started, with its code (step 13).</summary>
        public static string ExitLine(string project, int? exitCode, bool expected)
            => $"The designer server for {Path.GetFileName(project)} {(expected ? "ended after it was stopped" : "exited unexpectedly")}{(exitCode is int code ? $" (exit code {code})" : "")}.";

        /// <summary>
        ///  The status bar's text for a page's <c>selectionBounds</c>:
        ///  "okButton  164, 108  75 \u00d7 26" (the name, the Location in its parent, the Size). A component without
        ///  bounds (one of the tray: the bridge gives it no width and no height) is its name alone; null when nothing
        ///  is selected.
        /// </summary>
        public static string? SelectionText(JObject selectionBounds)
        {
            if (!(selectionBounds["name"] is JValue { Type: JTokenType.String } name))
            {
                return null;
            }

            int width = (int)selectionBounds["width"]!;
            int height = (int)selectionBounds["height"]!;
            return width == 0 && height == 0
                ? (string)name!
                : $"{(string)name!}  {(int)selectionBounds["x"]!}, {(int)selectionBounds["y"]!}  {width} \u00d7 {height}";
        }

        /// <summary>
        ///  What becomes of the status bar's text when the selection to show changes (step 21). The status bar's
        ///  text is everybody's: the selection replaces what is there, and when there is none to show any more (no
        ///  designer in front, nothing selected) the text is cleared only while it is still the one this host set.
        /// </summary>
        /// <param name="selection">The text of the designer in front, or null (no designer in front, or nothing selected).</param>
        /// <param name="ours">The text this host set last and has not cleared, or null.</param>
        /// <param name="shown">The status bar's text now.</param>
        /// <param name="clear">Whether this host's text leaves the status bar (the text to set is then <see cref="StatusReady"/>).</param>
        /// <returns>The text to set, or null when none is to be set.</returns>
        public static string? StatusChange(string? selection, string? ours, string? shown, out bool clear)
        {
            clear = selection == null && ours != null && shown == ours;
            return clear ? StatusReady : selection != null && selection != shown ? selection : null;
        }

        /// <summary>
        ///  What the status bar says when the selection leaves it: Visual Studio's idle text, which an empty status
        ///  bar would not go back to by itself. English, as the rest of this extension's own texts.
        /// </summary>
        public const string StatusReady = "Ready";

        /// <summary>
        ///  The output pane's line for a page's <c>timings</c> (step 13): whole milliseconds from the page's start to the
        ///  answer of its open, and to its first painted frame.
        /// </summary>
        public static string PageTiming(string file, int openMs, int firstFrameMs, int? protocolVersion = null, string? serverVersion = null)
            => $"{Path.GetFileName(file)}: opened in {openMs} ms, first frame after {firstFrameMs} ms."
                // With the page's connection, when the page says it (its status line did): a version's
                // characters only, whatever was sent.
                + (protocolVersion is int protocol && serverVersion != null
                    ? $" Connected: protocol v{protocol}, server {new string(serverVersion.Take(40).Select(c => char.IsLetterOrDigit(c) || c == '.' || c == '+' || c == '-' || c == '_' ? c : '?').ToArray())}."
                    : "");

        /// <summary>The prefix of the MCP servers this extension writes in mcp.json (the others are the user's).</summary>
        public const string McpPrefix = "winforms-nt-designer";

        /// <summary>The name of a project's MCP server in mcp.json.</summary>
        public static string McpName(string project) => McpPrefix + "-" + Path.GetFileNameWithoutExtension(project).ToLowerInvariant();

        /// <summary>
        ///  mcp.json with the running designer servers: the user's own servers are kept, ours (named
        ///  winforms-nt-designer-...) are replaced by the running ones; null when nothing changes.
        /// </summary>
        public static string? McpConfig(string? existing, IEnumerable<RunningServer> servers)
        {
            JObject config;
            try
            {
                config = string.IsNullOrWhiteSpace(existing) ? new JObject() : JObject.Parse(existing!);
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return null; // not JSON: the user's file is left alone
            }

            JObject list = config["servers"] as JObject ?? new JObject();
            JObject before = (JObject)list.DeepClone();
            foreach (JProperty ours in list.Properties().Where(p => p.Name.StartsWith(McpPrefix, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                ours.Remove();
            }

            foreach (RunningServer server in servers.Where(s => s.Mcp))
            {
                list[McpName(server.Project)] = new JObject
                {
                    ["type"] = "http",
                    ["url"] = $"http://127.0.0.1:{server.Port}/mcp",
                    ["headers"] = new JObject { ["Authorization"] = "Bearer " + server.Token },
                };
            }

            if (JToken.DeepEquals(before, list) && config["servers"] != null)
            {
                return null;
            }

            config["servers"] = list;
            return config.ToString(Newtonsoft.Json.Formatting.Indented);
        }

        private static readonly HashSet<string> s_skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bin", "obj", ".git", ".vs", ".idea", "node_modules", "packages" };

        /// <summary>The projects of the forms under a folder (a form: a .Designer.cs with its .cs, or a .Designer.vb with its .vb), at most <paramref name="limit"/>.</summary>
        public static IReadOnlyList<string> ProjectsWithForms(string folder, int limit, int depth = 6)
        {
            List<string> found = new List<string>();
            void Walk(DirectoryInfo dir, int level)
            {
                if (found.Count >= limit || level > depth)
                {
                    return;
                }

                try
                {
                    foreach (FileInfo file in dir.EnumerateFiles("*.Designer.cs").Concat(dir.EnumerateFiles("*.Designer.vb")))
                    {
                        if (found.Count < limit && IsDesignable(CodeFile(file.FullName)) && File.Exists(CodeFile(file.FullName))
                            && FindProject(file.FullName) is string project && !found.Contains(project, StringComparer.OrdinalIgnoreCase)
                            // Only winforms-nt projects: a stock WinForms project's forms get no server, build or MCP entry.
                            && IsWinFormsNTProject(project))
                        {
                            found.Add(project);
                        }
                    }

                    foreach (DirectoryInfo child in dir.EnumerateDirectories())
                    {
                        if (!s_skipped.Contains(child.Name))
                        {
                            Walk(child, level + 1);
                        }
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                }
            }

            if (Directory.Exists(folder))
            {
                Walk(new DirectoryInfo(folder), 0);
            }

            return found;
        }

        /// <summary>Applies edits in order, each on the text the previous one left (as the server sends them).</summary>
        public static string Apply(string text, IEnumerable<TextEdit> edits)
        {
            foreach (TextEdit edit in edits)
            {
                text = text.Substring(0, edit.Start) + edit.NewText + text.Substring(edit.End);
            }

            return text;
        }
    }
}
