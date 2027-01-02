// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Serialization.VisualBasic;
using WinFormsNT.Designer.Serialization.Xaml;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  A form of the user's project opened from its .Designer.cs file (Phase 4): the file's text as the designer edits it,
///  the text last saved, and the live design loaded from it. Saving writes the edited text with the file's original
///  encoding (UTF-8, with or without its byte order mark) and line endings; untouched text stays byte for byte.
/// </summary>
public sealed class DesignerFile
{
    private static readonly UTF8Encoding s_utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);
    private static readonly UTF8Encoding s_utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Stack<Transaction> _undo = new();
    private readonly Stack<Transaction> _redo = new();

    private readonly SideFile? _code;
    private readonly SideFile _resx;

    /// <summary>The project's files a transaction changed (its resource file and their class), by path.</summary>
    private readonly Dictionary<string, SideFile> _project = new(StringComparer.Ordinal);

    /// <summary>Whether an IDE host owns the text: set by the server for its host, false standalone.</summary>
    private bool _hostOwnsText;

    /// <summary>Says that an IDE host owns the files' text (it saves them, and sends what it changes).</summary>
    public void HostOwnsText() => _hostOwnsText = true;

    private DesignerFile(string designerPath, string text, bool hasBom, DesignerSource source, SideFile? code, SideFile resx, string? rootNamespace = null)
    {
        DesignerPath = designerPath;
        SavedText = text;
        HasBom = hasBom;
        Source = source;
        _code = code;
        _resx = resx;
        _rootNamespace = rootNamespace;
        if (VisualBasicDesign.IsVisualBasic(designerPath))
        {
            // A VB form: the editor edits the file's C# projection; the file's text is the projection's.
            _vb = Project(text, code?.Text);
            Editor = new DesignerCodeEditor(_vb.Shadow);
        }
        else
        {
            Editor = new DesignerCodeEditor(text);
        }

        Editor.Types = ResolveType;
        if (source.SelfType is null && XamlDesign.IsXaml(Editor.Text))
        {
            // The design is in XAML: projected when the project's types are known (Load).
            _xamlFile = SideFile.Open(XamlDesign.PathOf(designerPath));
        }
    }

    /// <summary>The XAML file of a form whose InitializeComponent loads it (Form1.Designer.xaml); kept when the design is converted to code, which deletes it.</summary>
    private SideFile? _xamlFile;

    /// <summary>A XAML form's design as the C# <see cref="Editor"/> edits, null for a form in code (and before the first <see cref="Load"/>).</summary>
    private XamlDesign? _xaml;

    /// <summary>
    ///  The design shown while the XAML is not well formed: the one of <see cref="_lastXaml"/>; else null. It is only
    ///  shown: an edit is written into <see cref="_xaml"/>, which refuses it until the XAML can be read.
    /// </summary>
    private XamlDesign? _shown;

    /// <summary>The last XAML of the form that could be read.</summary>
    private string? _lastXaml;

    /// <summary>Whether the design is an earlier one than the XAML's text, which is not well formed now.</summary>
    public bool ShowsEarlierXaml => _shown is not null;

    /// <summary>Whether the form's design is in XAML: its designer file loads Form1.Designer.xaml.</summary>
    public bool IsXaml => _xamlFile is not null && (_xaml is not null || XamlDesign.IsXaml(_vb?.Shadow ?? Editor.Text));

    /// <summary>The form's XAML file, whether or not its design is in it.</summary>
    public string XamlPath => _xamlFile?.Path ?? XamlDesign.PathOf(DesignerPath);

    /// <summary>The XAML's text as the designer edits it, or null when the form has none.</summary>
    public string? XamlText => _xamlFile?.Text;

    /// <summary>The C# the design is edited in, from the designer file's (or its projection, for VB): with the XAML's design when it loads one.</summary>
    private void SetCode(string code)
    {
        if (Source.SelfType is null && XamlDesign.IsXaml(code))
        {
            _xamlFile ??= SideFile.Open(XamlDesign.PathOf(DesignerPath));
            _xaml = XamlDesign.Project(LoadSource(code), _xamlFile.Text, _assemblies);
            _shown = null;
            if (!_xaml.IsBroken)
            {
                _lastXaml = _xamlFile.Text;
            }
            else if (_lastXaml is not null)
            {
                // Halfway through a tag: the form stays as the last XAML that could be read has it, until this one can be.
                _shown = XamlDesign.Project(LoadSource(code), _lastXaml, _assemblies);
            }

            Editor = NewEditor((_shown ?? _xaml).Shadow);
        }
        else
        {
            _xaml = _shown = null;
            _lastXaml = null;
            Editor = NewEditor(code);
        }
    }

    /// <summary>The line of a file a line of <see cref="Editor"/>'s text is written on: the designer file's, or the XAML's.</summary>
    public (string Path, int Line) LineOf(int editorLine)
    {
        if (_xaml is not null)
        {
            (bool inXaml, editorLine) = (_shown ?? _xaml).LineOf(editorLine);
            if (inXaml)
            {
                return (XamlPath, editorLine);
            }
        }

        return (DesignerPath, _vb?.VbLineOf(editorLine) ?? editorLine);
    }

    /// <summary>
    ///  How the code the designer writes is written: the "Write modern C#" option (<see cref="DesignerCodeStyle.Modern"/>
    ///  for the project's LangVersion) or <see cref="DesignerCodeStyle.Classic"/>. A VB form's projection is always
    ///  classic: what the designer writes there becomes VB.
    /// </summary>
    public DesignerCodeStyle CodeStyle
    {
        get => _codeStyle;
        set
        {
            _codeStyle = value;
            Editor.Style = EditorStyle;
        }
    }

    private DesignerCodeStyle _codeStyle = DesignerCodeStyle.Classic;

    private DesignerCodeStyle EditorStyle => _vb is null && _xaml is null ? _codeStyle : DesignerCodeStyle.Classic;

    /// <summary>
    ///  A type name the designer file writes, as the last load resolves it (null: the designed class's root type): what
    ///  tells the editor the type of a property it writes a value of.
    /// </summary>
    private Type? ResolveType(string? typeName)
    {
        try
        {
            return Design is not { } design ? null : typeName is null ? design.RootType : design.Types?.Resolve(typeName);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A type that cannot be loaded: its value keeps its type written.
            return null;
        }
    }

    /// <summary>A VB form's projection, null for a C# form: <see cref="Editor"/> edits its <see cref="VisualBasicDesign.Shadow"/>.</summary>
    private VisualBasicDesign? _vb;

    /// <summary>The project's root namespace, which VB files do not write.</summary>
    private readonly string? _rootNamespace;

    /// <summary>Whether the form is a VB one (<c>.Designer.vb</c>).</summary>
    public bool IsVisualBasic => _vb is not null;

    /// <summary>A VB form's projection, or null.</summary>
    public VisualBasicDesign? VisualBasic => _vb;

    /// <summary>
    ///  The designer file's text as the designer has it: <see cref="Editor"/>'s, or a VB form's, of which the
    ///  editor's is the C# projection. What is saved, sent to hosts and compared with the disk.
    /// </summary>
    public string Text => _vb?.Text ?? _xaml?.BaseText ?? Editor.Text;

    /// <exception cref="FormatException">The file has no InitializeComponent (as a C# designer file without one).</exception>
    private VisualBasicDesign Project(string text, string? codeText) => VisualBasicDesign.Parse(text, _rootNamespace, codeText is null ? null : [codeText]);

    /// <summary>Takes the designer file's text (as on disk): a VB form's is projected again, with the code file's Handles.</summary>
    private void SetText(string text)
    {
        if (_vb is not null)
        {
            _vb = Project(text, _code?.Text);
        }

        SetCode(_vb?.Shadow ?? text);
    }

    /// <summary>The code-behind file (Form1.cs: the user's half of the class), or null when the form has none.</summary>
    public string? CodePath => _code?.Path;

    /// <summary>The code-behind's text as the designer edits it (event handler stubs, Phase 7.2), or null.</summary>
    public string? CodeText => _code?.Text ?? (OneFile ? Text : null);

    /// <summary>The form's .resx (Form1.resx), whether or not it exists yet.</summary>
    public string ResxPath => _resx.Path;

    /// <summary>The .resx's text as the designer edits it (design-time metadata such as Locked, Phase 7.3), or null when there is none.</summary>
    public string? ResxText => _resx.Text;

    /// <summary>What the last transaction, undo or redo did to the files beside the designer file (path and edit).</summary>
    public IReadOnlyList<(string Path, TextEdit Edit)> LastSideEdits { get; private set; } = [];

    /// <summary>What the last transaction, undo or redo did to the code-behind, or null when it did not touch it.</summary>
    public TextEdit? LastCodeEdit => LastSideEdits.Where(e => e.Path == CodePath).Select(e => e.Edit).FirstOrDefault();

    private IEnumerable<SideFile> Sides => (_code is null ? [_resx] : (IEnumerable<SideFile>)[_code, _resx]).Concat(_xamlFile is null ? [] : [_xamlFile]).Concat(_cultures.Values).Concat(_project.Values);

    /// <summary>The culture files the designer has read or written (Form1.it.resx), by culture name.</summary>
    private readonly Dictionary<string, SideFile> _cultures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///  The language the design is shown in: a culture name, or null for the default
    ///  language. A view state of the document: it is in no file and is no undo step. <see cref="Load"/> reads the
    ///  culture's file and its parents' over the neutral .resx.
    /// </summary>
    public string? Language { get; private set; }

    /// <summary>Shows the form in <paramref name="language"/> from the next <see cref="Load"/> on (null or empty: the default language).</summary>
    /// <exception cref="RpcException">Not a culture name.</exception>
    /// <returns>Whether a file of the language was read again (it changed on disk): the design is then to be loaded again.</returns>
    public bool SetLanguage(string? language)
    {
        if (string.IsNullOrEmpty(language))
        {
            Language = null;
            return false;
        }

        if (!CultureResx.IsName(language))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"'{language}' is not a culture name (it, it-IT, pt-BR).");
        }

        bool readAgain = RefreshCultures(language);
        Language = language;
        return readAgain;
    }

    /// <summary>
    ///  The culture whose file of this form <paramref name="fullPath"/> is (Form1.it.resx beside Form1.resx), or null.
    /// </summary>
    private string? CultureOfPath(string fullPath)
    {
        string prefix = ResxPath[..^".resx".Length] + ".";
        return fullPath.StartsWith(prefix, s_paths) && fullPath.EndsWith(".resx", StringComparison.OrdinalIgnoreCase) && fullPath.Length > prefix.Length + ".resx".Length
            && fullPath[prefix.Length..^".resx".Length] is var culture && CultureResx.IsCulture(culture) ? culture : null;
    }

    /// <summary>Whether <paramref name="fullPath"/> is named as a culture's file of this form would be (Form1.xx.resx), whatever xx is.</summary>
    private bool LooksLikeCulture(string fullPath)
    {
        string prefix = ResxPath[..^".resx".Length] + ".";
        return fullPath.StartsWith(prefix, s_paths) && fullPath.EndsWith(".resx", StringComparison.OrdinalIgnoreCase) && fullPath.Length > prefix.Length + ".resx".Length
            && CultureResx.IsName(fullPath[prefix.Length..^".resx".Length]);
    }

    /// <summary>
    ///  Before a language is shown: the files of its chain the designer holds without a change of its own are read
    ///  again, so a culture file edited outside since the form was opened is shown as it is now. A text that differs
    ///  ends the undo history, as a file's text sent by a host does (<see cref="Replace"/>): its steps hold the older
    ///  text. Not under an IDE host, which sends what it has.
    /// </summary>
    private bool RefreshCultures(string? language)
    {
        if (_hostOwnsText)
        {
            return false;
        }

        bool readAgain = false;
        foreach (string culture in CultureResx.Chain(language))
        {
            if (!_cultures.TryGetValue(culture, out SideFile? side) || side.IsDirty)
            {
                continue;
            }

            // Changed on disk since the designer last read or wrote it (not: a text a host sent, which is no file's yet).
            SideFile onDisk = SideFile.Open(side.Path);
            if (!string.Equals(onDisk.Text, side.DiskText, StringComparison.Ordinal) && !string.Equals(onDisk.Text, side.Text, StringComparison.Ordinal))
            {
                side.Text = side.SavedText = side.DiskText = onDisk.Text;
                side.HasBom = onDisk.HasBom;
                _undo.Clear();
                _redo.Clear();
                readAgain = true;
            }
        }

        return readAgain;
    }

    /// <summary>The side file of a culture, read from the disk the first time it is asked for (it may not exist).</summary>
    private SideFile Culture(string culture)
    {
        if (!_cultures.TryGetValue(culture, out SideFile? side))
        {
            _cultures[culture] = side = SideFile.Open(CultureResx.PathOf(ResxPath, culture));
        }

        return side;
    }

    /// <summary>
    ///  The cultures the form has a resource file for: the files beside the neutral .resx, and the ones the
    ///  designer created and has not saved yet; not one whose file a transaction or an undo took away.
    /// </summary>
    public IReadOnlyList<string> Languages =>
    [
        .. CultureResx.Existing(ResxPath)
            .Concat(_cultures.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(c => _cultures.TryGetValue(c, out SideFile? side) ? side.Text is not null : true)
            .Order(StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>
    ///  The form's culture files as a transaction that changes every language would edit them (a rename), in
    ///  the order of <see cref="Languages"/>: each with the text to edit and why the designer cannot edit it, if it
    ///  cannot. A file the designer holds is compared with the disk by the rule of <see cref="ClassParts"/>: a text
    ///  on disk that is neither the designer's nor the one it last read is the newer one when the designer has no
    ///  unsaved change of its own in the file, or when an IDE host owns the text (the IDE's save); else the file
    ///  cannot be edited until the form is saved or opened again. Nothing is changed by asking
    ///  (<see cref="Follow(IEnumerable{CultureFile})"/> applies it).
    /// </summary>
    public IReadOnlyList<CultureFile> CultureFiles()
    {
        List<CultureFile> files = [];
        foreach (string culture in Languages)
        {
            SideFile side = Culture(culture);
            if (side.Text is not { } text)
            {
                continue;
            }

            bool exists = File.Exists(side.Path);
            string? onDisk = exists ? Read(side.Path).Text : null;
            bool changed = onDisk is not null && !string.Equals(onDisk, side.DiskText, StringComparison.Ordinal) && !string.Equals(onDisk, side.Text, StringComparison.Ordinal);
            bool take = changed && (_hostOwnsText || !side.IsDirty);
            string? problem = changed && !take ? "changed on disk since the designer changed it (save the form or open it again)"
                : exists && File.GetAttributes(side.Path).HasFlag(FileAttributes.ReadOnly) ? "is read-only"
                : null;
            files.Add(new CultureFile(culture, side.Path, take ? onDisk! : text, problem) { OnDisk = onDisk, Take = take });
        }

        return files;
    }

    /// <summary>Before a transaction edits <paramref name="files"/> (of <see cref="CultureFiles"/>): they follow the disk, as parts do.</summary>
    public void Follow(IEnumerable<CultureFile> files)
    {
        foreach (CultureFile file in files)
        {
            SideFile side = Culture(file.Culture);
            if (file.OnDisk is null)
            {
                continue;
            }

            side.DiskText = file.OnDisk;
            if (file.Take)
            {
                side.Text = file.OnDisk;
                side.SavedText = file.OnDisk;
                _undo.Clear();
                _redo.Clear();
            }
            else if (!_hostOwnsText && string.Equals(file.OnDisk, side.Text, StringComparison.Ordinal))
            {
                side.SavedText = file.OnDisk;
            }
        }
    }

    /// <summary>Whether the neutral .resx exists on disk and is read-only: a change of every language's keys is refused then.</summary>
    public bool ResxIsReadOnly => File.Exists(ResxPath) && File.GetAttributes(ResxPath).HasFlag(FileAttributes.ReadOnly);

    /// <summary>What a transaction is told when it changes the form's structure while a language is shown.</summary>
    public const string StructureRefusal = "Switch Language to (Default) to add, delete, rename or re-parent components.";

    /// <summary>What a transaction is told when it changes a table's rows or columns while a language is shown.</summary>
    public const string TableRefusal = "Switch Language to (Default) to change the rows and columns of a table.";

    /// <summary>The refusal of a change of a VB project's own resources or settings: not written yet.</summary>
    public const string VisualBasicProjectFilesRefusal = "The designer does not write a Visual Basic project's resources or settings yet: add the image or setting in My Project, build, then choose it here.";

    /// <summary>
    ///  Whether a transaction refused what its handler had already done to the live design (the structure or a table's
    ///  tracks in a language, a .resx value the designer does not edit): the design is then loaded again.
    /// </summary>
    public static bool IsLanguageRefusal(Exception exception)
        => exception is RpcException { Message: StructureRefusal or TableRefusal } || exception is RpcException && exception.Data.Contains(UneditableResx);

    private const string UneditableResx = "uneditable-resx";

    /// <summary>The statements that give a table a row or column style (<c>this.table1.RowStyles.Add(...)</c>).</summary>
    private static bool IsTrackStyle(DesignerStatement statement, string? collection = null)
        => statement.Kind == StatementKind.Call && statement.Member is { } member
            && (collection is null
                ? member is "RowStyles.Add" or "RowStyles.AddRange" or "ColumnStyles.Add" or "ColumnStyles.AddRange"
                : member == collection + ".Add" || member == collection + ".AddRange");

    /// <summary>
    ///  What is the default language's alone: the fields, the creations, the locals that are components, and
    ///  the statements that put a control in its parent (<c>Controls.Add</c>, <c>AddRange</c>, <c>SetChildIndex</c>),
    ///  in the file's order. A transaction made while another language is shown must leave it as it is.
    /// </summary>
    /// <summary>The statements of <see cref="Structure"/> that are a table's row and column styles.</summary>
    private static string[] Tracks(DesignerCodeEditor editor) => [.. editor.Code.Statements.Where(s => IsTrackStyle(s)).Select(s => s.Node.ToString())];

    private static string[] Structure(DesignerCodeEditor editor)
    {
        DesignerCode code = editor.Code;
        return
        [
            .. code.Fields.Select(f => "field " + f.Node.ToString()),
            .. code.Statements.Where(s => s.Kind == StatementKind.Create
                    || s.Kind == StatementKind.Call && s.Member is { } member && (member is "Controls.Add" or "Controls.AddRange" or "Controls.SetChildIndex"
                        || member.EndsWith(".Controls.Add", StringComparison.Ordinal) || member.EndsWith(".Controls.AddRange", StringComparison.Ordinal) || member.EndsWith(".Controls.SetChildIndex", StringComparison.Ordinal)))
                .Select(s => s.Node.ToString()),
            // A table's tracks: their styles are statements, so their number is not a language's to change.
            .. code.Statements.Where(s => IsTrackStyle(s)).Select(s => s.Node.ToString()),
            .. code.Locals.Where(l => editor.IsLocal(l.Name)).Select(l => $"local {l.TypeName} {l.Name}"),
        ];
    }

    /// <summary>
    ///  A culture's file with <paramref name="values"/> written: a value the rest of the chain already gives
    ///  (<paramref name="inherited"/>: the parents' files, then the neutral one) has no element, so the file holds
    ///  only its differences; a reset removes the element. Null when there is no file and nothing to write.
    /// </summary>
    private static string? WriteCulture(string? culture, IReadOnlyList<LocalizedValue> values, IReadOnlyList<string?> inherited, string newLine)
    {
        string? text = culture;
        foreach (LocalizedValue value in values)
        {
            string? given = inherited.Select(t => ResxData.GetValue(t, value.Name)).FirstOrDefault(t => t is not null);
            bool remove = value.Reset || value.Text is null || (given is null ? value.IsDefault : string.Equals(given, value.Text, StringComparison.Ordinal));
            if (remove && text is null)
            {
                continue;
            }

            text = ResxData.SetValue(text ?? ResxMetadata.NewResx(newLine), value.Name, value.Type, remove ? null : value.Text);
        }

        return text;
    }

    /// <summary>The path of a culture's file (Form1.it.resx), whether or not it exists.</summary>
    public string CulturePath(string culture) => CultureResx.PathOf(ResxPath, culture);

    /// <summary>The text of a culture's file as the designer edits it, or null when there is none.</summary>
    public string? CultureText(string culture) => Culture(culture).Text;

    /// <summary>The files of the shown language that exist: the culture's own, then its parents'.</summary>
    private IReadOnlyList<CultureResx> LanguageChain()
        => [.. CultureResx.Chain(Language).Select(c => (Culture: c, Side: Culture(c))).Where(c => c.Side.Text is not null).Select(c => new CultureResx(c.Culture, c.Side.Path, c.Side.Text))];

    /// <summary>The project's resource file (Properties/Resources.resx), or null when the project has none.</summary>
    public string? ProjectResourcesPath => ProjectResources.ProjectDirectory(DesignerPath) is { } project ? ProjectResources.DefaultPath(project) : null;

    /// <summary>
    ///  The project's resource files: the ones in its folders (<see cref="ProjectResources.Files"/>) and the
    ///  ones a transaction of this form created and that are not saved yet, each with its text as the designer has
    ///  it and the full name of its class (null when it has none yet). Empty outside a project.
    /// </summary>
    public IReadOnlyList<(string Path, string Text, string? ClassName)> ProjectResourceFiles()
    {
        if (ProjectResources.ProjectDirectory(DesignerPath) is not { } project)
        {
            return [];
        }

        List<(string, string, string?)> files = [];
        IEnumerable<string> created = _project.Where(f => f.Value.Text is not null && f.Key.EndsWith(".resx", StringComparison.OrdinalIgnoreCase)).Select(f => f.Key);
        foreach (string path in ProjectResources.Files(project).Concat(created).Distinct(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase))
        {
            if (ProjectText(path) is { } text)
            {
                files.Add((path, text, ProjectResources.ClassName(ProjectText(ProjectResources.ClassPath(path)))));
            }
        }

        return files;
    }

    /// <summary>The text of a project file as the designer edits it (read from the disk until a transaction changes it), or null when it does not exist.</summary>
    public string? ProjectText(string path) => (_project.TryGetValue(path, out SideFile? side) ? side : SideFile.Open(path)).Text;

    /// <summary>
    ///  The other files of the designed class: the C# files of the project, but the
    ///  designer file and the code-behind, that declare a part of it (<see cref="CodeBehind.DeclaresPart"/>), in the
    ///  order of their paths. Each has the text a transaction would edit (the designer's own when an earlier
    ///  transaction or a host's reload gave it one, else the file's) and why the designer cannot edit it, if it
    ///  cannot. A file that cannot be read is left out. Nothing is changed by asking: what the file on disk says of a
    ///  part the designer holds is applied by <see cref="Follow"/>, for the parts a transaction is about to edit.
    /// </summary>
    /// <remarks>
    ///  Under an IDE host a file that changed on disk since the server last read it is the IDE's newer save
    ///  and is taken. Standalone, it is a conflict while the designer's own change of it is not saved, and the file
    ///  cannot be edited until the form is saved or opened again.
    /// </remarks>
    public IReadOnlyList<ClassPart> ClassParts()
    {
        string className = Editor.Code.ClassName;
        string scope = _vb?.Scope ?? CodeBehind.Scope(Editor.Code.Class);
        List<ClassPart> parts = [];
        foreach (string path in ProjectSources(ProjectFolder, _vb is not null ? "*.vb" : "*.cs"))
        {
            if (string.Equals(path, DesignerPath, s_paths) || string.Equals(path, CodePath, s_paths))
            {
                continue;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                string? problem = null;
                string onDisk;
                if (bytes is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..])
                {
                    // UTF-16 with its byte order mark: read to know whether it is a part, never written.
                    onDisk = (bytes[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(bytes, 2, bytes.Length - 2);
                    problem = "is UTF-16 (the designer edits UTF-8 files only)";
                }
                else
                {
                    int start = bytes is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0;
                    try
                    {
                        onDisk = s_utf8.GetString(bytes, start, bytes.Length - start);
                    }
                    catch (DecoderFallbackException)
                    {
                        // Read as far as it can be, to know whether the file is a part of the class at all.
                        onDisk = Encoding.UTF8.GetString(bytes, start, bytes.Length - start);
                        problem = "is not UTF-8";
                    }
                }

                string text = onDisk;
                SideFile? side = problem is null ? _project.FirstOrDefault(f => string.Equals(f.Key, path, s_paths)).Value : null;
                bool take = false;
                if (side is not null && !string.Equals(onDisk, side.DiskText, StringComparison.Ordinal) && !string.Equals(onDisk, side.Text, StringComparison.Ordinal))
                {
                    // Changed on disk since the server last read or wrote it, to another text than the designer's.
                    take = _hostOwnsText || !side.IsDirty;
                    problem = take ? null : "changed on disk since the designer changed it (save the form or open it again)";
                }

                text = side is null || take ? onDisk : side.Text ?? onDisk;
                if (_vb is not null ? VisualBasicCode.DeclaresPart(text, className, scope) : CodeBehind.DeclaresPart(text, className, scope))
                {
                    problem ??= File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly) ? "is read-only" : null;
                    parts.Add(new ClassPart(path, text, problem) { Name = System.IO.Path.GetRelativePath(ProjectFolder, path).Replace('\\', '/'), OnDisk = onDisk, Take = take });
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file that cannot be read is not searched: the compiler reports what is left in it.
            }
        }

        return parts;
    }

    /// <summary>
    ///  Before a transaction edits <paramref name="parts"/> (of <see cref="ClassParts"/>): a part the designer holds
    ///  follows the file on disk, which changed without the designer being told. Its text there is what the server
    ///  knows of the disk from now on; a text that is neither the designer's nor the one last read is taken (the
    ///  IDE's newer save, or an outside edit of a file the designer has no unsaved change in), and the designer's undo
    ///  history ends there, as when a host sends a file's text (<see cref="Replace"/>): its steps hold the older text.
    /// </summary>
    public void Follow(IEnumerable<ClassPart> parts)
    {
        foreach (ClassPart part in parts)
        {
            if (_project.FirstOrDefault(f => string.Equals(f.Key, part.Path, s_paths)).Value is not { } side)
            {
                continue;
            }

            side.DiskText = part.OnDisk;
            if (part.Take)
            {
                side.Text = part.OnDisk;
                side.SavedText = part.OnDisk;
                _undo.Clear();
                _redo.Clear();
            }
            else if (!_hostOwnsText && string.Equals(part.OnDisk, side.Text, StringComparison.Ordinal))
            {
                // Standalone, written outside as the designer has it: it counts as saved.
                side.SavedText = part.OnDisk;
            }
        }
    }

    /// <summary>The project's folder (the nearest .csproj's, else the form's own).</summary>
    private string ProjectFolder => ProjectResources.ProjectDirectory(DesignerPath) ?? System.IO.Path.GetDirectoryName(DesignerPath)!;

    private static readonly StringComparison s_paths = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>The files a rename or a host's reload made sides of the form that are C# sources of the class (not the project's resources).</summary>
    private readonly HashSet<string> _parts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="path"/> is another file of the class the designer holds (a rename changed it, or a host sent its text).</summary>
    public bool IsPart(string path) => _parts.Contains(System.IO.Path.GetFullPath(path));

    /// <summary>
    ///  The project's C# files, in the order of their paths, found by walking the project's folder: the
    ///  project is not evaluated for its Compile items (the evaluation the server runs reads properties only).
    ///  Outputs (<c>bin</c>, <c>obj</c>), tool folders and the folders of other projects are left out, and links
    ///  (symbolic links, junctions) are not followed: they may lead out of the project or back into it.
    /// </summary>
    private static List<string> ProjectSources(string projectDirectory, string pattern)
    {
        List<string> files = [];
        string[] skipped = ["bin", "obj", ".git", ".vs", ".idea", ".vscode", "node_modules"];
        Stack<string> folders = new([projectDirectory]);
        while (folders.Count > 0)
        {
            string current = folders.Pop();
            try
            {
                // A folder below with a project of its own is that project's.
                if (current != projectDirectory && ProjectFiles.Any(current))
                {
                    continue;
                }

                files.AddRange(Directory.EnumerateFiles(current, pattern));
                foreach (string child in Directory.EnumerateDirectories(current))
                {
                    if (!skipped.Contains(System.IO.Path.GetFileName(child), StringComparer.OrdinalIgnoreCase) && !File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint))
                    {
                        folders.Push(child);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }

    public string DesignerPath { get; }

    public bool HasBom { get; }

    /// <summary>The main file, the .resx and the designer file as opened (the designer text is <see cref="Editor"/>'s).</summary>
    public DesignerSource Source { get; }

    public DesignerCodeEditor Editor { get; private set; }

    /// <summary>The design last loaded from <see cref="Editor"/>'s text (by <see cref="Load"/>). UI thread.</summary>
    public LoadedDesign? Design { get; private set; }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>The number of steps that can be undone (the MCP tools' batches mark where theirs begin).</summary>
    public int UndoDepth => _undo.Count;

    /// <summary>The description of the step <see cref="Undo"/> would revert, or null.</summary>
    public string? UndoDescription => _undo.TryPeek(out Transaction? top) ? top.Description : null;

    /// <summary>
    ///  Folds the steps made since the history was <paramref name="depth"/> deep into one step, so that one undo
    ///  reverts them all (an MCP batch: several properties, one undo step). Returns whether there was a step to fold.
    /// </summary>
    public bool MergeUndo(int depth, string description)
    {
        if (_undo.Count <= depth)
        {
            return false;
        }

        List<Transaction> steps = [];
        while (_undo.Count > depth)
        {
            steps.Add(_undo.Pop());
        }

        steps.Reverse();
        List<(SideFile File, string? Before, string? After)> sides = [];
        foreach (Transaction step in steps)
        {
            foreach ((SideFile file, string? before, string? after) in step.Sides)
            {
                int at = sides.FindIndex(s => ReferenceEquals(s.File, file));
                if (at < 0)
                {
                    sides.Add((file, before, after));
                }
                else
                {
                    sides[at] = (file, sides[at].Before, after);
                }
            }
        }

        _undo.Push(new Transaction(description, steps[0].Before, steps[^1].After, sides));
        return true;
    }

    /// <summary>Forgets the steps that could be redone (a batch that was rolled back is not offered again).</summary>
    public void ClearRedo() => _redo.Clear();

    /// <summary>The text the file has on disk, as far as the designer knows (as opened, or as last saved).</summary>
    public string SavedText { get; private set; }

    public bool IsDirty => !string.Equals(Text, SavedText, StringComparison.Ordinal) || Sides.Any(f => f.IsDirty);

    /// <summary>
    ///  Resolves <paramref name="path"/> (a form's .cs or .Designer.cs file) inside <paramref name="projectDirectory"/>
    ///  and reads it. Paths outside the project's folder are refused: the server only opens the project's files.
    /// </summary>
    /// <exception cref="RpcException">Not a C# file of the project, no designer file, or not UTF-8.</exception>
    /// <param name="path">The form's file (its code or design part), relative to the project's folder or full.</param>
    /// <param name="projectDirectory">The project's folder.</param>
    /// <param name="rootNamespace">
    ///  The project's evaluated RootNamespace for a VB form (conditional, imported or empty values as the build has
    ///  them), or null to read it from the project file.
    /// </param>
    public static DesignerFile Open(string path, string projectDirectory, string? rootNamespace = null)
    {
        string full = System.IO.Path.GetFullPath(path, projectDirectory);
        string root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(projectDirectory)) + System.IO.Path.DirectorySeparatorChar;
        StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(root, comparison) || !(full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || full.EndsWith(".vb", StringComparison.OrdinalIgnoreCase)))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "Only the C# and VB files of the open project can be opened.");
        }

        // Where the class's design is: its .Designer.cs in any spelling, another part that declares
        // InitializeComponent, the file itself, or none (a class its constructor builds).
        DesignParts parts = DesignParts.Locate(full, System.IO.Path.GetFullPath(projectDirectory));
        SideFile? code = parts.CodePath is { } codePath && File.Exists(codePath) ? SideFile.Open(codePath) : null;
        string text;
        bool hasBom;
        if (parts.CodeFirst is { } codeFirst)
        {
            // A design part made up for the class: never written, the document being read-only.
            text = codeFirst.DesignerText(code?.Text?.Contains("\r\n", StringComparison.Ordinal) == true ? "\r\n" : "\n");
            hasBom = code?.HasBom ?? true;
        }
        else
        {
            (text, hasBom) = Read(parts.DesignerPath);
        }

        SideFile resx = SideFile.Open(parts.ResxPath);
        string? project = ProjectResources.ProjectDirectory(full);
        string? resources = project is null ? null : ProjectResources.DefaultPath(project);
        DesignerSource source = new(text, code?.Text, parts.DesignerPath, File.Exists(parts.ResxPath) ? parts.ResxPath : null)
        {
            ProjectResources = resources is not null && File.Exists(resources) ? new ProjectResources(resources, File.ReadAllText(resources)) : null,
            SelfType = parts.CodeFirst?.FullName,
        };
        string? vbNamespace = !VisualBasicDesign.IsVisualBasic(parts.DesignerPath) ? null : rootNamespace ?? (project is not null ? ProjectResources.RootNamespace(project) : null);
        return new DesignerFile(parts.DesignerPath, text, hasBom, source, code, resx, vbNamespace) { OneFile = parts.OneFile, CodeFirst = parts.CodeFirst is not null };
    }

    /// <summary>
    ///  Whether the class is kept in one file: InitializeComponent and the user's code in the same file, which
    ///  is then the code-behind too (event handler stubs go in it).
    /// </summary>
    public bool OneFile { get; private init; }

    /// <summary>
    ///  Whether the class has no InitializeComponent: its constructor builds it, or it is a control drawn by its
    ///  own code. It is shown as its constructor builds it, from the project's build, and cannot be edited.
    /// </summary>
    public bool CodeFirst { get; private init; }

    /// <summary>Why a class without InitializeComponent cannot be edited.</summary>
    public const string CodeFirstReason = "This class has no InitializeComponent, and its constructor is more than statements the designer edits (a loop, a condition, a call of its own methods), or it is a control drawn by its own code: it is shown as its constructor builds it, from the project's build, and is edited in its code.";

    /// <summary>Loads the design from the current text against the project's assemblies. UI thread.</summary>
    /// <param name="globalUsings">The namespaces the project imports in every file.</param>
    public LoadedDesign Load(IEnumerable<Assembly> projectAssemblies, IReadOnlyList<string>? globalUsings = null)
    {
        ProjectImports = globalUsings ?? [];
        _assemblies = [.. projectAssemblies];
        if (_xamlFile is not null)
        {
            // With the types the project has now.
            SetCode(_vb?.Shadow ?? Text);
        }

        Design = DesignerLoader.Load(LoadSource(Editor.Text), _assemblies);

        if (_vb is not null || _xaml is not null)
        {
            // What the loader reports at a line of the projection is at the line of the file it is written in; the VB
            // file's syntax errors are its own.
            for (int i = 0; i < Design.Diagnostics.Count; i++)
            {
                if (Design.Diagnostics[i] is { Line: { } line } diagnostic && string.Equals(diagnostic.Path, DesignerPath, s_paths))
                {
                    (string path, int at) = LineOf(line);
                    Design.Diagnostics[i] = diagnostic with { Path = path, Line = _shown is not null && path == XamlPath ? null : at, Column = null };
                }
            }
        }

        if (_xaml is not null)
        {
            Design.Diagnostics.InsertRange(0, _xaml.Problems.Select(p => new Diagnostic(_xaml.IsBroken ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning, "WFD4008", p.Message)
            {
                Path = XamlPath,
                Line = p.Line > 0 ? p.Line : null,
                Column = p.Column > 0 ? p.Column : null,
            }));
        }

        if (_vb is not null)
        {
            Design.Diagnostics.InsertRange(0, VisualBasicCode.SyntaxErrors(_vb.Text, DesignerPath));
        }

        // The writer learns the base class's components: a local of such a name does not stand for one.
        _inheritedNames = new HashSet<string>(Design.Inheritance.Keys.Select(c => c.Site?.Name).OfType<string>(), StringComparer.Ordinal);
        Editor.InheritedNames = _inheritedNames;
        return Design;
    }

    private IReadOnlySet<string> _inheritedNames = new HashSet<string>();

    /// <summary>The assemblies of the last load: what a trial load of other code (<see cref="RewriteDifferences"/>) is loaded against.</summary>
    private IReadOnlyList<Assembly> _assemblies = [];

    /// <summary>What the loader reads for the designer text <paramref name="designerText"/>, with the class's other files as they are now.</summary>
    private DesignerSource LoadSource(string designerText) => Source with
    {
        GlobalUsings = ProjectImports,
        DesignerText = designerText,
        // A VB form's code file, as the C# the loader reads for its imports and base type.
        MainText = _vb is not null ? VisualBasicDesign.Skeleton(CodeText ?? "", _vb.ClassName, _rootNamespace) : CodeText ?? Source.MainText,
        ResxText = ResxText,
        ResxPath = Source.ResxPath ?? (ResxText is null ? null : ResxPath),
        ProjectResources = ProjectResourcesPath is { } resources && ProjectText(resources) is { } text ? new ProjectResources(resources, text) : null,
        ClassResources = ProjectResourceFiles().Where(f => f.ClassName is not null).GroupBy(f => f.ClassName!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => new ProjectResources(g.First().Path, g.First().Text), StringComparer.Ordinal),
        Cultures = LanguageChain(),
    };

    /// <summary>
    ///  Rewrites InitializeComponent's statements in the modern style <paramref name="style"/> allows (the "Rewrite in
    ///  Modern C#" commands, <see cref="DesignerCodeEditor.RewriteModern"/>), and with <paramref name="shortNames"/>
    ///  also without <c>this.</c> and with the short names of the types the file's usings and the project's global
    ///  usings import (<see cref="DesignerCodeEditor.RewriteShort"/>). Run through <see cref="Apply"/>, one undo step.
    /// </summary>
    public static void Rewrite(DesignerCodeEditor editor, DesignerCodeStyle style, bool shortNames, IReadOnlyList<string> imports)
    {
        DesignerCodeStyle own = editor.Style;
        editor.Style = style;
        try
        {
            editor.RewriteModern();
            if (shortNames)
            {
                editor.RewriteShort(imports);
            }
        }
        finally
        {
            editor.Style = own;
        }
    }

    /// <summary>
    ///  The designer text as <see cref="Rewrite"/> would write it, and how the form it loads as differs from the form
    ///  the current text loads as (<see cref="DesignComparison.Differences"/>; empty when it is the same form). Both are
    ///  loaded anew, against the assemblies of the last load, and let go. Changes nothing. UI thread.
    /// </summary>
    public (string Text, IReadOnlyList<string> Differences) RewriteDifferences(DesignerCodeStyle style, bool shortNames)
    {
        DesignerCodeEditor editor = NewEditor(Editor.Text);
        Rewrite(editor, style, shortNames, ProjectImports);
        if (editor.Text == Editor.Text)
        {
            return (editor.Text, []);
        }

        LoadedDesign before = DesignerLoader.Load(LoadSource(Editor.Text), _assemblies);
        try
        {
            LoadedDesign after = DesignerLoader.Load(LoadSource(editor.Text), _assemblies);
            try
            {
                return (editor.Text, DesignComparison.Differences(before, after));
            }
            finally
            {
                after.Container.Dispose();
            }
        }
        finally
        {
            before.Container.Dispose();
        }
    }

    /// <summary>
    ///  The files' texts with the design in XAML (<paramref name="toXaml"/>) or in code, what stays code after the XAML's
    ///  Load call (each statement with the reason), and how the form they load as differs from the form of the current
    ///  texts (<see cref="DesignComparison.FormDifferences"/>; empty when it is the same form). Changes nothing. UI thread.
    /// </summary>
    /// <exception cref="RpcException">The design cannot be converted.</exception>
    public XamlConversion ConvertDesign(bool toXaml)
    {
        try
        {
            string code = _vb?.Shadow ?? Text, designer;
            string? xaml = null;
            IReadOnlyList<(string Statement, string Reason)> leftOver = [];
            string loaded;
            if (toXaml)
            {
                (designer, xaml, leftOver) = XamlDesign.FromCode(LoadSource(code), _assemblies);
                loaded = XamlDesign.Project(LoadSource(designer), xaml, _assemblies).ToCode();
            }
            else
            {
                loaded = designer = (_xaml ?? throw new NotSupportedException("The design of the form is not in XAML.")).ToCode();
            }

            LoadedDesign before = DesignerLoader.Load(LoadSource(Editor.Text), _assemblies);
            LoadedDesign? after = null;
            try
            {
                after = DesignerLoader.Load(LoadSource(loaded), _assemblies);
                VisualBasicEdit? vb = _vb?.Apply(designer, CodePath is { } path && CodeText is { } codeText ? new Dictionary<string, string> { [path] = codeText } : []);
                return new XamlConversion(vb?.Text ?? designer, xaml, CodePath is { } changed ? vb?.Parts.GetValueOrDefault(changed) : null, leftOver, DesignComparison.FormDifferences(before, after));
            }
            finally
            {
                before.Container.Dispose();
                after?.Container.Dispose();
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or FormatException)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, ex.Message);
        }
    }

    /// <summary>What the last conversion to XAML left in code, each statement with the reason.</summary>
    public IReadOnlyList<(string Statement, string Reason)> ConvertedLeftOver { get; private set; } = [];

    /// <summary>Takes the texts of <see cref="ConvertDesign"/>, as one undo step: the XAML file is created, or deleted.</summary>
    public TextEdit? ApplyConversion(string description, XamlConversion conversion)
    {
        string before = Text;
        SideFile xaml = _xamlFile ??= SideFile.Open(XamlDesign.PathOf(DesignerPath));
        if (conversion.Xaml is not null && xaml.Text is not null)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{System.IO.Path.GetFileName(xaml.Path)} exists already.");
        }

        if (xaml.Text is null)
        {
            // Written as the designer file is.
            xaml.HasBom = HasBom;
        }

        List<(SideFile File, string? Before, string? After)> sides = [(xaml, xaml.Text, conversion.Xaml)];
        if (_code is not null && conversion.CodeText is { } code && code != _code.Text)
        {
            sides.Add((_code, _code.Text, code));
        }

        ConvertedLeftOver = conversion.LeftOver;
        Transaction transaction = new(description, before, conversion.DesignerText, sides);
        Set(transaction, forward: true);
        SetText(conversion.DesignerText);
        _undo.Push(transaction);
        _redo.Clear();
        return Difference(before, conversion.DesignerText);
    }

    /// <summary>
    ///  Changes the XAML of a form whose design is in it, as text and as one undo step (the MCP tools' write_source).
    ///  The designer file's fields follow: a component the XAML names gets one, one the XAML has no more loses it with
    ///  the statements that use it, and a component of another type changes its field's. XAML that is not well formed
    ///  is kept too, as when it is typed: the form stays as it was, the next load reports the error, and the fields follow
    ///  once it can be read. What else the designer cannot read stays as written and is reported the same way.
    /// </summary>
    /// <param name="description">The undo step's name.</param>
    /// <param name="change">The XAML's new text from the one it has now (empty when the file is missing).</param>
    /// <param name="fields">What became of the fields.</param>
    /// <returns>The change of the designer file (empty when only the XAML changed), or null when the text is the same.</returns>
    /// <exception cref="RpcException">The design is in code.</exception>
    public TextEdit? WriteXaml(string description, Func<string, string> change, out XamlFields fields)
    {
        fields = new XamlFields([], []);
        if (!IsXaml || _xaml is null)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "The design of this form is in code, not in XAML.");
        }

        string before = Text, xaml = change(XamlText ?? "");
        if (string.Equals(xaml, XamlText, StringComparison.Ordinal))
        {
            LastSideEdits = [];
            return null;
        }

        string code = _vb?.Shadow ?? before;
        XamlDesign written = XamlDesign.Project(LoadSource(code), xaml, _assemblies);
        XamlDesign earlier = _shown ?? _xaml;
        DesignerCodeEditor editor = NewEditor(code);
        List<string> added = [], removed = [];
        foreach (string name in earlier.Components.Keys.Where(n => !written.IsBroken && !written.Names.Contains(n) && editor.Code.Fields.Any(f => f.Name == n)))
        {
            editor.RemoveComponent(name);
            removed.Add(name);
        }

        foreach ((string name, (string typeName, Type? type)) in written.Components)
        {
            if (editor.Code.Fields.FirstOrDefault(f => f.Name == name) is { } field)
            {
                if (type is not null && Design?.Types?.Resolve(field.TypeName) is { } declared && !declared.IsAssignableFrom(type))
                {
                    editor.SetFieldType(name, typeName);
                }
            }
            else if (!earlier.Names.Contains(name))
            {
                // A component that had no field before (GenerateMember is False) keeps none.
                editor.DeclareField(name, typeName);
                added.Add(name);
            }
        }

        string designer = editor.Text;
        SideFile xamlFile = _xamlFile!;
        if (xamlFile.Text is null)
        {
            xamlFile.HasBom = HasBom;
        }

        List<(SideFile File, string? Before, string? After)> sides = [(xamlFile, xamlFile.Text, xaml)];
        if (_vb is not null)
        {
            VisualBasicEdit edit;
            try
            {
                edit = _vb.Apply(designer, CodePath is { } path && CodeText is { } codeText ? new Dictionary<string, string> { [path] = codeText } : []);
            }
            catch (NotSupportedException ex)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, ex.Message);
            }

            designer = edit.Text;
            if (_code is not null && edit.Parts.TryGetValue(_code.Path, out string? changed) && changed != _code.Text)
            {
                // The Handles clauses of a component that is gone.
                sides.Add((_code, _code.Text, changed));
            }
        }

        fields = new XamlFields(added, removed);
        Transaction transaction = new(description, before, designer, sides);
        Set(transaction, forward: true);
        SetText(designer);
        _undo.Push(transaction);
        _redo.Clear();
        return Difference(before, designer);
    }

    /// <summary>The fields <see cref="WriteXaml"/> declared and removed in the designer file.</summary>
    public sealed record XamlFields(IReadOnlyList<string> Added, IReadOnlyList<string> Removed);

    /// <summary>A design converted to XAML or to code: the files' new texts (null: no XAML file; the code-behind's as it is), what stays code, and what the form would lose.</summary>
    public sealed record XamlConversion(string DesignerText, string? Xaml, string? CodeText, IReadOnlyList<(string Statement, string Reason)> LeftOver, IReadOnlyList<string> Differences);

    /// <summary>The namespaces the project imports in every file, as the last load had them (a VB handler's parameter types are short when they are imported).</summary>
    public IReadOnlyList<string> ProjectImports { get; private set; } = [];

    /// <summary>An editor of <paramref name="text"/> that knows what the last load found (the base class's components).</summary>
    private DesignerCodeEditor NewEditor(string text) => new(text) { InheritedNames = _inheritedNames, Style = EditorStyle, Types = ResolveType };

    /// <summary>
    ///  Runs one designer transaction: <paramref name="change"/> edits the text through <see cref="Editor"/>, and the
    ///  change becomes one undo step. <paramref name="codeChange"/> changes the code-behind's text in the same step
    ///  (an event handler stub), <paramref name="resxChange"/> the .resx's (null when the form has none yet: the change
    ///  creates it). If any throws, every text is left as it was.
    ///  <paramref name="localizedChange"/> are the localizable values the change writes: they go to the
    ///  neutral .resx in the default language (a value at its default has no element), and to the shown language's
    ///  file otherwise, which is created when it is missing and keeps only what differs from its parents' files and
    ///  the neutral one. While a language is shown, a change of the form's structure is refused.
    /// </summary>
    /// <exception cref="RpcException"><see cref="StructureRefusal"/>.</exception>
    /// <returns>
    ///  The change as one edit of the designer text before it (empty when only another file changed), or null when
    ///  nothing changed; <see cref="LastSideEdits"/> has the other files'.
    /// </returns>
    public TextEdit? Apply(string description, Action<DesignerCodeEditor> change, Func<string, string>? codeChange = null, Func<string?, string?>? resxChange = null, IReadOnlyList<(string Path, Func<string?, string?> Change)>? projectChanges = null, bool parts = false, IReadOnlyList<LocalizedValue>? localizedChange = null,
        IReadOnlyList<(string Culture, Func<string?, string?> Change)>? cultureChanges = null)
    {
        string before = Text;
        string beforeShadow = Editor.Text;
        string? vbAfter = null;
        string? codeOfDesigner = null;
        string? xamlAfter = XamlText;
        string? codeAfter = CodeText;
        string? resxAfter = ResxText;
        SideFile? culture = null;
        string? cultureAfter = null;
        List<(SideFile File, string? After)> projectAfter = [];
        List<(SideFile File, string? After)> culturesAfter = [];
        try
        {
            string[]? structure = Language is null ? null : Structure(Editor);
            string[]? tracks = Language is null ? null : Tracks(Editor);
            change(Editor);
            if (structure is not null && !structure.SequenceEqual(Structure(Editor), StringComparer.Ordinal))
            {
                // A change of a table's tracks alone says so (Add Row); anything else is the components'.
                throw new RpcException(RpcErrorCodes.InvalidParams, structure.Except(tracks!).SequenceEqual(Structure(Editor).Except(Tracks(Editor)), StringComparer.Ordinal) ? TableRefusal : StructureRefusal);
            }

            if (codeChange is not null && _code is null && OneFile)
            {
                // A class kept in one file: its handler stubs and renames are changes of the same text. A VB form's are
                // made when its projection's change is written back (below), before its Handles clauses are set.
                if (_vb is null && _xaml is null)
                {
                    SetText(codeChange(Text));
                }
            }
            else if (codeChange is not null)
            {
                codeAfter = codeChange(CodeText ?? throw new InvalidOperationException("The form has no code file."));
            }

            if (resxChange is not null)
            {
                try
                {
                    resxAfter = resxChange(ResxText);
                }
                catch (InvalidOperationException ex)
                {
                    // An element of the .resx the designer does not edit (an image's, a pasted value's): refused.
                    throw new RpcException(RpcErrorCodes.InvalidParams, ex.Message) { Data = { [UneditableResx] = true } };
                }
            }

            // The localizable values, known now (a change may list them as it runs).
            culture = Language is { } language && localizedChange is { Count: > 0 } ? Culture(language) : null;
            cultureAfter = culture?.Text;
            string newLine = (resxAfter ?? Editor.Text).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            try
            {
                if (culture is not null)
                {
                    // A table's number of rows or columns goes with its styles: when those are statements, the count
                    // of one language would not match them.
                    foreach (LocalizedValue value in localizedChange!)
                    {
                        (string? owner, string? collection) = value.Name.EndsWith(".RowCount", StringComparison.Ordinal) ? (value.Name[..^".RowCount".Length], "RowStyles")
                            : value.Name.EndsWith(".ColumnCount", StringComparison.Ordinal) ? (value.Name[..^".ColumnCount".Length], "ColumnStyles")
                            : (null, null);
                        if (owner is not null && Editor.Code.Statements.Any(s => IsTrackStyle(s, collection) && Editor.ResourcesKey(s.Component ?? "") == owner))
                        {
                            throw new RpcException(RpcErrorCodes.InvalidParams, TableRefusal);
                        }
                    }

                    // The shown language's file: what it says over its parents' files and the neutral one.
                    string?[] inherited = [.. CultureResx.Chain(Language).Skip(1).Select(CultureText), resxAfter];
                    cultureAfter = WriteCulture(culture.Text, localizedChange!, inherited, newLine);
                }
                else if (localizedChange is { Count: > 0 })
                {
                    // A form whose code applies resources and that has no .resx yet gets one, as Lock creates it.
                    resxAfter = localizedChange.Aggregate(resxAfter ?? ResxMetadata.NewResx(newLine),
                        (text, value) => ResxData.SetValue(text, value.Name, value.Type, value.IsDefault ? null : value.Text));
                }
            }
            catch (InvalidOperationException ex)
            {
                // An element of the .resx the designer does not edit (ResxData.SetValue): the request's refusal.
                throw new RpcException(RpcErrorCodes.InvalidParams, ex.Message) { Data = { [UneditableResx] = true } };
            }

            // What a change does to the culture files themselves (a rename's keys in every language; an image
            // of the shown language): each gets its file's text as the designer has it, null when there is no
            // file, and answers the text it has from now on.
            foreach ((string name, Func<string?, string?> cultureChange) in cultureChanges ?? [])
            {
                SideFile side = Culture(name);
                try
                {
                    if (ReferenceEquals(side, culture))
                    {
                        cultureAfter = cultureChange(cultureAfter);
                    }
                    else
                    {
                        culturesAfter.Add((side, cultureChange(side.Text)));
                    }
                }
                catch (InvalidOperationException ex)
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, ex.Message) { Data = { [UneditableResx] = true } };
                }
            }

            if (_vb is not null && projectChanges is { Count: > 0 })
            {
                // TODO(phase-vb): a VB project's own resources and settings (My Project\Resources.resx and
                // Settings.settings, with their VB classes) are read but not written yet.
                throw new RpcException(RpcErrorCodes.InvalidParams, VisualBasicProjectFilesRefusal);
            }

            // The project's files (its resource file and class): read now, kept as side files from here on.
            foreach ((string path, Func<string?, string?> projectChange) in projectChanges ?? [])
            {
                SideFile side = _project.TryGetValue(path, out SideFile? open) ? open : SideFile.Open(path);
                projectAfter.Add((side, projectChange(side.Text)));
            }

            codeOfDesigner = Editor.Text;
            if (_xaml is not null)
            {
                // A XAML form: what XAML can say goes into its file, the rest into the designer file.
                try
                {
                    (codeOfDesigner, xamlAfter) = _xaml.Apply(Editor.Text);
                }
                catch (NotSupportedException ex)
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, ex.Message);
                }

                if (_vb is null && codeChange is not null && _code is null && OneFile)
                {
                    codeOfDesigner = codeChange(codeOfDesigner);
                }
            }

            if (_vb is not null)
            {
                // A VB form: the projection's change written back into the VB file, its attach statements as
                // Handles items of the code file's handlers.
                Dictionary<string, string> vbParts = CodePath is { } codePath && codeAfter is not null ? new() { [codePath] = codeAfter } : [];
                VisualBasicEdit edit;
                try
                {
                    edit = _vb.Apply(codeOfDesigner, vbParts, OneFile && _code is null ? codeChange : null);
                }
                catch (NotSupportedException ex)
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, ex.Message);
                }

                vbAfter = edit.Text;
                if (CodePath is { } changedPath && edit.Parts.TryGetValue(changedPath, out string? changedCode))
                {
                    codeAfter = changedCode;
                }
            }
        }
        catch
        {
            Editor = NewEditor(beforeShadow);
            throw;
        }

        List<(SideFile File, string? Before, string? After)> sides = [];
        if (_vb is not null || _xaml is not null)
        {
            // The files as written, projected again: the editor's text is the projection of what they have now.
            if (_vb is not null)
            {
                _vb = Project(vbAfter!, _code is null ? null : codeAfter);
            }

            if (_xaml is not null && !string.Equals(_xamlFile!.Text, xamlAfter, StringComparison.Ordinal))
            {
                sides.Add((_xamlFile, _xamlFile.Text, xamlAfter));
                _xamlFile.Text = xamlAfter;
            }

            SetCode(_vb?.Shadow ?? codeOfDesigner);
        }

        string after = Text;
        if (_code is not null && !string.Equals(_code.Text, codeAfter, StringComparison.Ordinal))
        {
            sides.Add((_code, _code.Text, codeAfter));
        }

        if (!string.Equals(_resx.Text, resxAfter, StringComparison.Ordinal))
        {
            NewResxGetsAMark(_resx);
            sides.Add((_resx, _resx.Text, resxAfter));
        }

        if (culture is not null && !string.Equals(culture.Text, cultureAfter, StringComparison.Ordinal))
        {
            if (culture.Text is null && culture.SavedText is null)
            {
                // A new culture file is written as the neutral one is (its byte order mark).
                culture.HasBom = _resx.HasBom;
            }

            sides.Add((culture, culture.Text, cultureAfter));
        }

        foreach ((SideFile side, string? changed) in culturesAfter.Where(c => !string.Equals(c.File.Text, c.After, StringComparison.Ordinal)))
        {
            if (side.Text is null && side.SavedText is null)
            {
                side.HasBom = _resx.HasBom;
            }

            sides.Add((side, side.Text, changed));
        }

        foreach ((SideFile side, string? changed) in projectAfter.Where(p => !string.Equals(p.File.Text, p.After, StringComparison.Ordinal)))
        {
            _project.TryAdd(side.Path, side);
            NewResxGetsAMark(side);
            if (parts)
            {
                _parts.Add(side.Path);
            }

            sides.Add((side, side.Text, changed));
        }

        if (string.Equals(before, after, StringComparison.Ordinal) && sides.Count == 0)
        {
            LastSideEdits = [];
            return null;
        }

        Transaction transaction = new(description, before, after, sides);
        Set(transaction, forward: true);
        _undo.Push(transaction);
        _redo.Clear();
        return Difference(before, after);
    }

    /// <summary>A .resx the designer creates is written with a byte order mark, as Visual Studio writes one.</summary>
    private static void NewResxGetsAMark(SideFile side)
    {
        if (side.Text is null && side.SavedText is null && side.DiskText is null && side.Path.EndsWith(".resx", StringComparison.OrdinalIgnoreCase))
        {
            side.HasBom = true;
        }
    }

    /// <summary>Puts the side files' texts of <paramref name="transaction"/> (after it, or before it) and records their edits.</summary>
    private void Set(Transaction transaction, bool forward)
    {
        List<(string, TextEdit)> edits = [];
        foreach ((SideFile file, string? before, string? after) in transaction.Sides)
        {
            (string? from, string? to) = forward ? (before, after) : (after, before);
            file.Text = to;
            edits.Add((file.Path, Difference(from ?? "", to ?? "")));
        }

        LastSideEdits = edits;
    }

    /// <summary>
    ///  Takes a file's text from the host (Phase 10: VS Code's undo, typing in the code editor): the designer file
    ///  or a side file, by path. The host owns the text, so it counts as saved, and the designer's own undo history ends
    ///  here. Returns the edit (for the designer file; an empty one for a side file), or null when nothing changed.
    /// </summary>
    public TextEdit? Replace(string path, string text)
    {
        StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        TextEdit? edit;
        SideFile? side = null;
        if (CultureOfPath(System.IO.Path.GetFullPath(path)) is { } cultureOfPath)
        {
            // A culture's file of this form the designer has not read yet (a host sends its unsaved text): it is one
            // of the form's side files from now on.
            Culture(cultureOfPath);
        }

        if (string.Equals(System.IO.Path.GetFullPath(path), DesignerPath, comparison))
        {
            string before = Text;
            if (string.Equals(before, text, StringComparison.Ordinal))
            {
                return null;
            }

            SetText(text);
            SavedText = text;
            edit = Difference(before, text);
        }
        else if ((side = Sides.FirstOrDefault(f => string.Equals(f.Path, System.IO.Path.GetFullPath(path), comparison))) is not null)
        {
            if (string.Equals(side.Text, text, StringComparison.Ordinal))
            {
                return null;
            }

            side.Text = text;
            side.SavedText = text;
            edit = new TextEdit(0, 0, "");
            if (_vb is not null && ReferenceEquals(side, _code) || ReferenceEquals(side, _xamlFile))
            {
                // A VB form's code file holds its Handles clauses, events of the design; the XAML the design itself.
                SetText(Text);
            }
        }
        else if (_hostOwnsText && Adopt(System.IO.Path.GetFullPath(path)) is { } part)
        {
            // Another C# file of the project the host has open (a part of the class, edited and not saved): the
            // designer holds its text from now on, so a rename is computed from what the IDE has.
            part.Text = text;
            part.SavedText = text;
            return null;
        }
        else if (LooksLikeCulture(System.IO.Path.GetFullPath(path)))
        {
            // A host follows the files named as a culture's of the form (Form1.it.resx), which it tells by the
            // name's shape alone: one that is no culture's (Form1.old.resx, the Order.de.resx of a form Order.de) is
            // not this form's, and its text changes nothing here.
            return null;
        }
        else
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{System.IO.Path.GetFileName(path)} is not a file of this form.");
        }

        if (side is not null && _parts.Contains(side.Path))
        {
            // A part's text changes nothing of the design: nothing is reloaded. The undo history ends all the same.
            LastSideEdits = [];
            _undo.Clear();
            _redo.Clear();
            return null;
        }

        LastSideEdits = [];
        _undo.Clear();
        _redo.Clear();
        return edit;
    }

    /// <summary>
    ///  A C# file under the project's folder that exists, as a new side of the form (a host sent its text); null for
    ///  any other path.
    /// </summary>
    private SideFile? Adopt(string full)
    {
        string root = System.IO.Path.TrimEndingDirectorySeparator(ProjectFolder) + System.IO.Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, s_paths) || !(full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || full.EndsWith(".vb", StringComparison.OrdinalIgnoreCase)) || !File.Exists(full))
        {
            return null;
        }

        SideFile side = SideFile.Open(full);
        _project[full] = side;
        _parts.Add(full);
        return side;
    }

    /// <summary>The host saved the files (it owns the text): they count as saved; nothing is written.</summary>
    public void MarkSaved()
    {
        SavedText = Text;
        foreach (SideFile side in Sides)
        {
            side.SavedText = side.Text;
        }
    }

    /// <summary>Reverts the last transaction; returns the edit that did it, or null when there is nothing to undo.</summary>
    public TextEdit? Undo()
    {
        if (!_undo.TryPop(out Transaction? transaction))
        {
            return null;
        }

        _redo.Push(transaction);
        Set(transaction, forward: false);
        SetText(transaction.Before);
        return Difference(transaction.After, transaction.Before);
    }

    /// <summary>Repeats the last undone transaction; returns the edit, or null when there is nothing to redo.</summary>
    public TextEdit? Redo()
    {
        if (!_redo.TryPop(out Transaction? transaction))
        {
            return null;
        }

        _undo.Push(transaction);
        Set(transaction, forward: true);
        SetText(transaction.After);
        return Difference(transaction.Before, transaction.After);
    }

    /// <summary>The one edit that turns <paramref name="from"/> into <paramref name="to"/>: the span between their common prefix and suffix.</summary>
    internal static TextEdit Difference(string from, string to)
    {
        int prefix = 0;
        int max = Math.Min(from.Length, to.Length);
        while (prefix < max && from[prefix] == to[prefix])
        {
            prefix++;
        }

        int suffix = 0;
        while (suffix < max - prefix && from[from.Length - 1 - suffix] == to[to.Length - 1 - suffix])
        {
            suffix++;
        }

        return new TextEdit(prefix, from.Length - suffix, to[prefix..(to.Length - suffix)]);
    }

    /// <summary>The form that shows the design's root: the root itself when it is a form, otherwise a frame around it. UI thread.</summary>
    /// <exception cref="RpcException">The root is not a control.</exception>
    public static Form Host(LoadedDesign design)
    {
        switch (design.Root)
        {
            case Form form:
                // Window placement is not applied while designing: the root shows at the surface's origin.
                form.StartPosition = FormStartPosition.Manual;
                form.Location = Point.Empty;
                return form;

            case Control control:
                // A UserControl (or any control) is designed in a borderless frame of its size.
                RootFrame frame = new() { ClientSize = control.Size };
                control.Location = Point.Empty;
                frame.Controls.Add(control);
                return frame;

            default:
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{design.RootType.Name} is not a control; designing components is not supported yet.");
        }
    }

    /// <summary>
    ///  Whether the text differs from the files on disk: what an IDE that owns the text has not saved yet. The saved
    ///  text says nothing there (the IDE's unsaved text reaches the designer as a reload).
    /// </summary>
    public bool DiffersFromDisk()
    {
        try
        {
            if (!File.Exists(DesignerPath) || !string.Equals(Read(DesignerPath).Text, Text, StringComparison.Ordinal))
            {
                return true;
            }

            foreach (SideFile side in Sides)
            {
                string? onDisk = File.Exists(side.Path) ? Read(side.Path).Text : null;
                if (!string.Equals(onDisk, side.Text, StringComparison.Ordinal) && !(onDisk is null && string.IsNullOrEmpty(side.Text)))
                {
                    return true;
                }
            }

            return false;
        }
        catch (IOException)
        {
            return IsDirty;
        }
        catch (UnauthorizedAccessException)
        {
            return IsDirty;
        }
    }

    /// <summary>
    ///  Writes the edited text when it differs from the saved one. Refuses when the file changed on disk since it was
    ///  opened or saved (an edit made outside the designer would be lost).
    /// </summary>
    /// <returns>Whether the file was written.</returns>
    public bool Save()
    {
        if (!IsDirty)
        {
            return false;
        }

        // Both files are checked before either is written.
        (string onDisk, _) = Read(DesignerPath);
        if (!string.Equals(onDisk, SavedText, StringComparison.Ordinal))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{System.IO.Path.GetFileName(DesignerPath)} changed on disk since it was opened; reopen it before saving.");
        }

        foreach (SideFile side in Sides.Where(f => f.IsDirty))
        {
            string? onDiskSide = File.Exists(side.Path) ? Read(side.Path).Text : null;
            if (!string.Equals(onDiskSide, side.SavedText, StringComparison.Ordinal))
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{System.IO.Path.GetFileName(side.Path)} changed on disk since it was opened; reopen the form before saving.");
            }
        }

        string text = Text;
        if (!string.Equals(text, SavedText, StringComparison.Ordinal))
        {
            File.WriteAllText(DesignerPath, text, HasBom ? s_utf8WithBom : s_utf8);
            SavedText = text;
        }

        foreach (SideFile side in Sides.Where(f => f.IsDirty))
        {
            if (side.Text is null)
            {
                File.Delete(side.Path);
            }
            else
            {
                File.WriteAllText(side.Path, side.Text, side.HasBom ? s_utf8WithBom : s_utf8);
            }

            side.SavedText = side.Text;
            side.DiskText = side.Text;
        }

        return true;
    }

    private static (string Text, bool HasBom) Read(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        bool hasBom = bytes is [0xEF, 0xBB, 0xBF, ..];
        try
        {
            return (s_utf8.GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0)), hasBom);
        }
        catch (DecoderFallbackException)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{System.IO.Path.GetFileName(path)} is not UTF-8; only UTF-8 files can be designed.");
        }
    }

    /// <summary>
    ///  Another file of the designed class (<see cref="ClassParts"/>): its path, its text, and why the designer cannot
    ///  edit it (the rest of a sentence that begins with the file's name), or null when it can.
    /// </summary>
    public sealed record ClassPart(string Path, string Text, string? Problem)
    {
        /// <summary>The file's path from the project's folder, with forward slashes: what a message calls it.</summary>
        public string Name { get; init; } = System.IO.Path.GetFileName(Path);

        /// <summary>The file's text on disk when the parts were listed.</summary>
        internal string OnDisk { get; init; } = Text;

        /// <summary>Whether the text on disk replaces the designer's (<see cref="Follow"/>).</summary>
        internal bool Take { get; init; }
    }

    /// <summary>
    ///  A culture's file of the form (<see cref="CultureFiles"/>): its culture, its path, the text a transaction
    ///  would edit, and why the designer cannot edit it (the rest of a sentence that begins with the file's name).
    /// </summary>
    public sealed record CultureFile(string Culture, string Path, string Text, string? Problem)
    {
        /// <summary>The file's name: what a message calls it.</summary>
        public string Name => System.IO.Path.GetFileName(Path);

        /// <summary>The file's text on disk when the files were listed (null: it is not on disk yet).</summary>
        internal string? OnDisk { get; init; }

        /// <summary>Whether the text on disk replaces the designer's.</summary>
        internal bool Take { get; init; }
    }

    /// <summary>
    ///  A localizable value a transaction writes: its name in the .resx (<c>button1.Text</c>), its type as the
    ///  .resx names it (null for a string), and its invariant text (null: a value that has none). <see cref="IsDefault"/>
    ///  says the value is the property's own default, which the neutral file writes as no element; a culture's file
    ///  writes it all the same when its parents say otherwise. <see cref="Reset"/> removes the element wherever it goes.
    /// </summary>
    public sealed record LocalizedValue(string Name, string? Type, string? Text, bool IsDefault = false, bool Reset = false);

    /// <summary>One undo step: the whole text before and after (designer files are small).</summary>
    private sealed record Transaction(string Description, string Before, string After, IReadOnlyList<(SideFile File, string? Before, string? After)> Sides);

    /// <summary>A file beside the designer file that transactions may change: its text (null: no file), as saved, its BOM.</summary>
    private sealed class SideFile(string path, string? text, bool hasBom)
    {
        public string Path { get; } = path;

        public string? Text { get; set; } = text;

        public string? SavedText { get; set; } = text;

        /// <summary>
        ///  The text the server last read from the disk or wrote to it (null: no file). Not what a host says is
        ///  saved: a host's save of the form says nothing of a file the host did not save.
        /// </summary>
        public string? DiskText { get; set; } = text;

        public bool HasBom { get; set; } = hasBom;

        public bool IsDirty => !string.Equals(Text, SavedText, StringComparison.Ordinal);

        public static SideFile Open(string path)
        {
            if (!File.Exists(path))
            {
                return new SideFile(path, null, hasBom: false);
            }

            (string text, bool hasBom) = Read(path);
            return new SideFile(path, text, hasBom);
        }
    }

    private sealed class RootFrame : Form
    {
        public RootFrame()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Location = Point.Empty;
        }

        protected override bool ShowWithoutActivation => true;
    }
}
