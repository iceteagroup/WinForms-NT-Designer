// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Serialization.Xaml;

/// <summary>
///  A form whose design is in XAML (<c>Form1.Designer.xaml</c>), as the C# designer file the loader and the editor
///  work on: the file's InitializeComponent with the statements the XAML stands for in place of its
///  <c>components = XamlLoader.Load(this, typeof(Form1));</c>. A change of that code is written back where it belongs:
///  what XAML can say into the XAML, the rest as statements after the Load call.
/// </summary>
public sealed class XamlDesign
{
    private readonly DesignerCode _base;
    private readonly DesignerStatement _load;
    private readonly DesignerCode? _shadow;
    private readonly XamlTypes? _types;
    private readonly XamlModel? _model;
    private readonly IReadOnlyList<string> _leftOver = [];
    private readonly List<(bool InXaml, int Line)> _lines = [];
    private readonly bool _eventsInCode;

    private XamlDesign(DesignerCode code, string? xaml, DesignerSource source, IReadOnlyList<Assembly> assemblies)
    {
        _base = code;
        _load = LoadStatement(code)!;
        _eventsInCode = VisualBasic.VisualBasicDesign.IsVisualBasic(source.DesignerPath);
        Xaml = xaml ?? "";
        List<XamlToCode.CodeLine> lines = [];
        List<XamlProblem> problems = [];
        if (xaml is null)
        {
            problems.Add(new XamlProblem(0, 0, "The file does not exist: the form has no design."));
            IsBroken = true;
        }
        else
        {
            try
            {
                _types = TypesOf(source, code, assemblies);
                XamlReader reader = XamlReader.Read(XamlTextDocument.Parse(xaml), _types, Declared(code));
                problems.AddRange(reader.Problems);
                (IReadOnlyList<XamlToCode.CodeLine> written, IReadOnlyList<XamlProblem> unwritten) = XamlToCode.Write(reader.Model, _types, Declared(code));
                lines.AddRange(written);
                problems.AddRange(unwritten);
                Names = reader.Names;
                Components = reader.Model.Nodes.Values.Where(n => n is { IsComponent: true, Inherited: false, Name: { } name } && reader.Names.Contains(name))
                    .ToDictionary(n => n.Name!, n => (n.TypeName.FullName, n.Type), StringComparer.Ordinal);
            }
            catch (XmlException e)
            {
                problems.Add(new XamlProblem(e.LineNumber, e.LinePosition, e.Message));
                IsBroken = true;
            }
        }

        Problems = problems;
        Shadow = Compose(lines);
        if (!IsBroken)
        {
            _shadow = Read(Shadow);
            (_model, IReadOnlyList<XamlLeftOver> leftOver) = CodeToXamlReader.Read(_shadow, _types!, OwnOf(_shadow).Contains);
            _leftOver = [.. leftOver.Select(l => l.Statement.Node.ToString())];
        }
    }

    /// <summary>The XAML's text; empty when the file does not exist.</summary>
    public string Xaml { get; }

    /// <summary>The designer file's text, with the Load call.</summary>
    public string BaseText => _base.Text;

    /// <summary>The design as C#: what the loader loads and the editor edits.</summary>
    public string Shadow { get; }

    /// <summary>What of the XAML the designer does not show; it stays as it is written.</summary>
    public IReadOnlyList<XamlProblem> Problems { get; }

    /// <summary>Whether the XAML is missing or is no XML: nothing of it is shown and nothing can be changed.</summary>
    public bool IsBroken { get; }

    /// <summary>Every <c>x:Name</c> the XAML has, also of an element the designer cannot read; empty when <see cref="IsBroken"/>.</summary>
    public IReadOnlySet<string> Names { get; } = new HashSet<string>();

    /// <summary>The components the XAML creates and names: their type's name, and the type when the project's build has it.</summary>
    public IReadOnlyDictionary<string, (string TypeName, Type? Type)> Components { get; } = new Dictionary<string, (string, Type?)>();

    /// <summary>The XAML file of a designer file: <c>Form1.Designer.xaml</c> beside <c>Form1.Designer.cs</c> (or beside a Form1.cs that has its own InitializeComponent).</summary>
    public static string PathOf(string designerPath)
    {
        string path = System.IO.Path.ChangeExtension(designerPath, null);
        return path.EndsWith(".Designer", StringComparison.OrdinalIgnoreCase) ? path + ".xaml" : path + ".Designer.xaml";
    }

    /// <summary>Whether a C# designer file's InitializeComponent loads its design from XAML.</summary>
    public static bool IsXaml(string designerText)
    {
        try
        {
            return designerText.Contains("XamlLoader", StringComparison.Ordinal) && LoadStatement(DesignerCode.Parse(designerText)) is not null;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>The design of a file <see cref="IsXaml"/> says loads XAML.</summary>
    /// <param name="source">The class's files; its designer text is the C# (or a VB file's projection) with the Load call.</param>
    /// <param name="xaml">The XAML's text, or null when the file does not exist.</param>
    /// <param name="assemblies">The project's assemblies.</param>
    public static XamlDesign Project(DesignerSource source, string? xaml, IReadOnlyList<Assembly> assemblies)
        => new(DesignerCode.Parse(source.DesignerText), xaml, source, assemblies);

    private static XamlTypes TypesOf(DesignerSource source, DesignerCode code, IReadOnlyList<Assembly> assemblies)
    {
        (TypeResolver types, Type rootType, Assembly? project, _) = DesignerLoader.ResolveClass(source, code, assemblies, []);
        return new XamlTypes(types, project, rootType, code.ClassName);
    }

    private static Func<string, bool> Declared(DesignerCode code)
    {
        HashSet<string> fields = [.. code.Fields.Select(f => f.Name)];
        return fields.Contains;
    }

    /// <summary><c>components = XamlLoader.Load(this, typeof(Form1));</c>.</summary>
    private static DesignerStatement? LoadStatement(DesignerCode code)
        => code.Statements.FirstOrDefault(s => s.Element is null && s.Node.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Load", Expression: var type }
            && (type is IdentifierNameSyntax { Identifier.Text: "XamlLoader" } or MemberAccessExpressionSyntax { Name.Identifier.Text: "XamlLoader" })));

    /// <summary>A text of the class read with the names of the base class's components.</summary>
    private DesignerCode Read(string text)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        for (Type? type = _types!.RootType; type is not null && type.Assembly != typeof(System.Windows.Forms.Control).Assembly; type = type.BaseType)
        {
            foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                string name = DesignerLoader.WithEventsProperty(field)?.Name ?? field.Name;
                if (_types.InheritedComponent(name) is { } component && typeof(IComponent).IsAssignableFrom(component))
                {
                    names.Add(name);
                }
            }
        }

        DesignerCode code = DesignerCode.Parse(text);
        names.ExceptWith(code.Fields.Select(f => f.Name));
        return code.WithInheritedNames(names);
    }

    private IEnumerable<DesignerStatement> OwnBefore => _base.Statements.Where(s => s.Element is null && s.Index < _load.Index);

    private IEnumerable<DesignerStatement> OwnAfter => _base.Statements.Where(s => s.Element is null && s.Index > _load.Index);

    private string Compose(List<XamlToCode.CodeLine> lines)
    {
        string text = _base.Text, newLine = _base.NewLine, indent = _base.IndentOf(_load.Node);
        StringBuilder shadow = new(text, 0, _load.LineSpan.Start, text.Length * 2);
        int first = text.AsSpan(0, _load.LineSpan.Start).Count('\n');
        _lines.AddRange(Enumerable.Range(1, first).Select(l => (false, l)));
        foreach (XamlToCode.CodeLine line in lines)
        {
            string[] written = line.Text.Split('\n');
            foreach (string part in written)
            {
                shadow.Append(indent).Append(part).Append(newLine);
                _lines.Add(line.Line > 0 ? (true, line.Line) : (false, first + 1));
            }
        }

        int rest = text.AsSpan(0, _load.LineSpan.End).Count('\n');
        _lines.AddRange(Enumerable.Range(rest + 1, text.AsSpan(_load.LineSpan.End).Count('\n') + 1).Select(l => (false, l)));
        return shadow.Append(text, _load.LineSpan.End, text.Length - _load.LineSpan.End).ToString();
    }

    /// <summary>The line a line of <see cref="Shadow"/> is written on: in the XAML, or in the designer file.</summary>
    public (bool InXaml, int Line) LineOf(int shadowLine) => shadowLine >= 1 && shadowLine <= _lines.Count ? _lines[shadowLine - 1] : (false, 1);

    /// <summary>The statements of <paramref name="code"/> that are the designer file's own, not the XAML's: found by their text, before and after the design.</summary>
    private HashSet<DesignerStatement> OwnOf(DesignerCode code) => [.. Own(code).Values.OfType<DesignerStatement>()];

    private Dictionary<DesignerStatement, DesignerStatement?> Own(DesignerCode code)
    {
        Dictionary<DesignerStatement, DesignerStatement?> found = new(ReferenceEqualityComparer.Instance);
        List<DesignerStatement> left = [.. code.Statements.Where(s => s.Element is null)];
        DesignerStatement? Take(DesignerStatement? statement)
        {
            if (statement is not null)
            {
                left.Remove(statement);
            }

            return statement;
        }

        foreach (DesignerStatement own in OwnBefore)
        {
            string text = own.Node.ToString();
            found[own] = Take(left.FirstOrDefault(s => s.Node.ToString() == text));
        }

        foreach (DesignerStatement own in OwnAfter.Reverse())
        {
            string text = own.Node.ToString();
            found[own] = Take(left.LastOrDefault(s => s.Node.ToString() == text));
        }

        // One the editor rewrote: another value of the same member, or the component's new name.
        if (_shadow is not null && found.Values.Any(s => s is null))
        {
            HashSet<string> known = [.. _shadow.Statements.Select(s => s.Node.ToString())];
            left.RemoveAll(s => known.Contains(s.Node.ToString()));
            foreach (DesignerStatement own in found.Where(f => f.Value is null).Select(f => f.Key).ToList())
            {
                found[own] = Take(left.LastOrDefault(s => s.Kind == own.Kind && s.Member == own.Member && s.Component == own.Component && s.Kind is StatementKind.Assign)
                    ?? left.LastOrDefault(s => s.Kind == own.Kind && s.Member == own.Member && own.Component is { } old && s.Component is { } name
                        && Regex.Replace(own.Node.ToString(), $@"\b{Regex.Escape(old)}\b", name) == s.Node.ToString()));
            }
        }

        return found;
    }

    /// <summary>
    ///  Writes a change of the design back: <paramref name="shadow"/> is <see cref="Shadow"/> after it.
    /// </summary>
    /// <returns>The designer file's text and the XAML's.</returns>
    /// <exception cref="NotSupportedException">The XAML cannot be read, or cannot say the change.</exception>
    public (string BaseText, string Xaml) Apply(string shadow)
    {
        if (shadow == Shadow)
        {
            return (BaseText, Xaml);
        }

        if (_shadow is null)
        {
            throw new NotSupportedException($"The form's XAML cannot be read: {Problems[0].Message}");
        }

        DesignerCode code = Read(shadow);
        Dictionary<DesignerStatement, DesignerStatement?> own = Own(code);
        HashSet<DesignerStatement> stays = [.. own.Values.OfType<DesignerStatement>()];
        if (_eventsInCode)
        {
            // A VB form's new handlers are Handles clauses.
            HashSet<string> events = [.. _shadow.Statements.Where(s => s.Kind == StatementKind.AttachEvent).Select(s => s.Node.ToString())];
            stays.UnionWith(code.Statements.Where(s => s.Kind == StatementKind.AttachEvent && !events.Contains(s.Node.ToString())));
        }

        (XamlModel model, IReadOnlyList<XamlLeftOver> leftOver) = CodeToXamlReader.Read(code, _types!, stays.Contains);
        List<string> known = [.. _leftOver];
        List<DesignerStatement> added = [.. leftOver.Where(l => !l.IsUnusedLocal && !known.Remove(l.Statement.Node.ToString())).Select(l => l.Statement), .. stays.Except(own.Values.OfType<DesignerStatement>())];
        Func<string, bool> before = Declared(_base), after = Declared(code);
        string xaml = XamlEditor.Write(Xaml, _types!, n => before(n) || after(n), _model!, model);
        return (BaseOf(code, own, added.OrderBy(s => s.Index)), xaml);
    }

    /// <summary>The designer file after a change: what stands around InitializeComponent as changed, in it the Load call with the file's own statements.</summary>
    private string BaseOf(DesignerCode code, Dictionary<DesignerStatement, DesignerStatement?> own, IEnumerable<DesignerStatement> added)
    {
        BlockSyntax body = _base.InitializeComponent.Body!, changed = code.InitializeComponent.Body!;
        StringBuilder text = new(BaseText[body.OpenBraceToken.SpanStart..body.CloseBraceToken.Span.End]);
        int start = body.OpenBraceToken.SpanStart;
        string indent = _base.IndentOf(_load.Node);
        List<string> written = [.. added.Select(s => s.Node.ToString())];
        if (written.Count > 0)
        {
            int at = (OwnAfter.LastOrDefault() ?? _load).LineSpan.End - start;
            text.Insert(at, string.Concat(written.Select(s => indent + s + code.NewLine)));
        }

        foreach ((DesignerStatement statement, DesignerStatement? now) in own.OrderByDescending(o => o.Key.Index).Select(o => (o.Key, o.Value)))
        {
            if (now is null)
            {
                text.Remove(statement.LineSpan.Start - start, statement.LineSpan.Length);
            }
            else if (now.Node.ToString() is var statementText && statementText != statement.Node.ToString())
            {
                text.Remove(statement.Node.SpanStart - start, statement.Node.Span.Length).Insert(statement.Node.SpanStart - start, statementText);
                written.Add(statementText);
            }
        }

        if (written.Any(s => s.Contains("resources.", StringComparison.Ordinal)) && !_base.Statements.Any(s => s.Kind == StatementKind.Local && s.Component == "resources"))
        {
            text.Insert(_load.LineSpan.Start - start, indent + ResourcesOf(_base.ClassName) + code.NewLine);
        }

        return string.Concat(code.Text.AsSpan(0, changed.OpenBraceToken.SpanStart), text.ToString(), code.Text.AsSpan(changed.CloseBraceToken.Span.End));
    }

    private static string ResourcesOf(string className) => $"System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof({className}));";

    /// <summary>The designer file with the design as code, without the XAML.</summary>
    /// <exception cref="NotSupportedException">The XAML has something no code was found for.</exception>
    public string ToCode() => Problems is [var problem, ..] ? throw new NotSupportedException($"Line {problem.Line} of the XAML: {problem.Message}") : Shadow;

    /// <summary>
    ///  A designer file's design as XAML: the file with the Load call, the XAML, and the statements that stay code after
    ///  the call because XAML cannot say them, each with the reason.
    /// </summary>
    /// <param name="source">The class's files; its designer text is C# (or a VB file's projection).</param>
    /// <param name="assemblies">The project's assemblies.</param>
    /// <exception cref="NotSupportedException">The design is in a constructor, or in XAML already.</exception>
    public static (string BaseText, string Xaml, IReadOnlyList<(string Statement, string Reason)> LeftOver) FromCode(DesignerSource source, IReadOnlyList<Assembly> assemblies)
    {
        DesignerCode code = DesignerCode.Parse(source.DesignerText);
        if (code.InConstructor || source.SelfType is not null)
        {
            throw new NotSupportedException($"{code.ClassName} has no InitializeComponent.");
        }

        if (LoadStatement(code) is not null)
        {
            throw new NotSupportedException($"The design of {code.ClassName} is in XAML already.");
        }

        // The file with an empty design, which then takes the whole design as a change.
        BlockSyntax body = code.InitializeComponent.Body!;
        string newLine = code.NewLine, outer = code.IndentOf(code.InitializeComponent), indent = code.Statements.Count > 0 ? code.IndentOf(code.Statements[0].Node) : outer + "    ";
        string empty = string.Concat(code.Text.AsSpan(0, body.OpenBraceToken.Span.End), $"{newLine}{indent}this.components = System.Windows.Forms.XamlLoader.Load(this, typeof({code.ClassName}));{newLine}{outer}", code.Text.AsSpan(body.CloseBraceToken.SpanStart));
        DesignerCode baseCode = DesignerCode.Parse(empty);
        if (!baseCode.Fields.Any(f => f.Name == "components"))
        {
            int at = baseCode.LineSpanOf(baseCode.Class.OpenBraceToken.Parent!).Start;
            at = empty.IndexOf('\n', baseCode.Class.OpenBraceToken.SpanStart) + 1;
            string member = baseCode.IndentOf(baseCode.InitializeComponent);
            empty = empty.Insert(at, $"{member}private System.ComponentModel.IContainer components = null;{newLine}{newLine}");
            code = DesignerCode.Parse(code.Text.Insert(at, $"{member}private System.ComponentModel.IContainer components = null;{newLine}{newLine}"));
        }

        XamlTypes types = TypesOf(source, code, assemblies);
        XamlTypeName root = types.NameOf(types.RootType);
        string prefix = root.Assembly is null ? "local" : "base";
        string tag = XamlTypes.IsDefault(root) ? root.Name : $"{prefix}:{root.Name}";
        string align = newLine + new string(' ', tag.Length + 2);
        string declaration = XamlTypes.IsDefault(root) ? "" : $"{align}xmlns:{prefix}=\"clr-namespace:{root.Namespace}{(root.Assembly is null ? "" : $";assembly={root.Assembly}")}\"";
        string fullName = code.Namespace is { } ns ? $"{ns}.{code.ClassName}" : code.ClassName;
        string xaml = $"<?xml version=\"1.0\" encoding=\"utf-8\"?>{newLine}<{tag} x:Class=\"{fullName}\"{align}xmlns=\"{XamlTypes.DefaultNamespace}\"{align}xmlns:x=\"{XamlTypes.XNamespace}\"{declaration}>{newLine}</{tag}>{newLine}";
        XamlDesign design = Project(source with { DesignerText = empty }, xaml, assemblies);

        // A VB form's handlers are Handles clauses, which stay.
        DesignerCode read = design.Read(code.Text);
        HashSet<DesignerStatement> stays = design._eventsInCode ? [.. read.Statements.Where(s => s.Kind == StatementKind.AttachEvent)] : [];
        (XamlModel model, IReadOnlyList<XamlLeftOver> leftOver) = CodeToXamlReader.Read(read, types, stays.Contains);
        string written = XamlEditor.Write(xaml, types, Declared(code), design._model!, model);
        List<DesignerStatement> kept = [.. leftOver.Select(l => l.Statement).Concat(stays).OrderBy(s => s.Index)];
        return (design.BaseOf(DesignerCode.Parse(design.BaseText), [], kept), written, [.. leftOver.Select(l => (l.Statement.Node.ToString(), l.Reason))]);
    }
}
