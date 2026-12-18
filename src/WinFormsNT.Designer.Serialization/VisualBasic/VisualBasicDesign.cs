// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Cs = Microsoft.CodeAnalysis.CSharp.Syntax;
using VbSyntax = Microsoft.CodeAnalysis.VisualBasic.Syntax;
using VbKind = Microsoft.CodeAnalysis.VisualBasic.SyntaxKind;

namespace WinFormsNT.Designer.Serialization.VisualBasic;

/// <summary>A designer change written in Visual Basic: the designer file's new text and the other files of the class it changed (their Handles clauses).</summary>
public sealed record VisualBasicEdit(string Text, IReadOnlyDictionary<string, string> Parts);

/// <summary>
///  A <c>.Designer.vb</c> projected to C#: <see cref="Shadow"/> is a C# designer file the serializer loads and
///  edits as any other, one line for each statement, field and comment of the VB file; <see cref="Apply"/> turns the
///  shadow after an edit back into the VB file, keeping every line the edit did not change as it was written. The
///  <c>Handles</c> clauses of the class's methods are attach statements of the shadow, and changes to them are
///  written to the clauses, in whichever file of the class the handler is.
/// </summary>
public sealed class VisualBasicDesign
{
    private enum Kind
    {
        /// <summary>Usings, namespace, class, the method's first and last lines: never changed by the designer.</summary>
        Frame,

        /// <summary>Members of the class other than fields and InitializeComponent, and the lines between them.</summary>
        Gap,

        Field,
        Statement,

        /// <summary>A statement the translator does not know: kept as VB text, its references to fields listed in the shadow.</summary>
        Opaque,

        /// <summary>A comment or an empty line of InitializeComponent.</summary>
        Trivia,

        /// <summary>A <c>Handles</c> item, as an attach statement: no text in the designer file.</summary>
        Synthetic,
    }

    private sealed record Line(string Shadow, string Vb, Kind Kind, int VbLine)
    {
        public HandlesBinding? Binding { get; init; }

        public IReadOnlyList<string> FieldNames { get; init; } = [];

        public bool WithEvents { get; init; }

        /// <summary>The shadow does not say all the VB says (a field's initializer): a change of the line is refused.</summary>
        public bool Locked { get; init; }

        public IReadOnlyList<string> References { get; init; } = [];
    }

    private readonly List<Line> _lines;
    private readonly HashSet<string> _withEvents;

    private VisualBasicDesign(string text, List<Line> lines, string className, string? ns, string scope, HashSet<string> withEvents, string newLine)
    {
        Text = text;
        _lines = lines;
        ClassName = className;
        Namespace = ns;
        Scope = scope;
        _withEvents = withEvents;
        NewLine = newLine;
        Shadow = string.Concat(lines.Select(l => l.Shadow + newLine));
    }

    /// <summary>The VB text of the designer file.</summary>
    public string Text { get; }

    /// <summary>The C# the designer edits.</summary>
    public string Shadow { get; }

    public string ClassName { get; }

    /// <summary>The class's namespace with the project's root namespace in front, or null.</summary>
    public string? Namespace { get; }

    /// <summary>Where the class is declared, as the file writes it (<see cref="VisualBasicCode.Scope"/>).</summary>
    public string Scope { get; }

    public string NewLine { get; }

    /// <summary>The fields declared WithEvents: their events can be handled by <c>Handles</c>.</summary>
    public IReadOnlySet<string> WithEventsFields => _withEvents;

    /// <summary>
    ///  The base class's members the class's Handles clauses name (WithEvents members of a base class: D-601). An event
    ///  of one of them is a Handles item; of any other inherited component, an AddHandler statement.
    /// </summary>
    private HashSet<string> _handledInherited = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The 1-based line of the VB file a 1-based line of the shadow comes from.</summary>
    public int VbLineOf(int shadowLine) => shadowLine >= 1 && shadowLine <= _lines.Count ? _lines[shadowLine - 1].VbLine : 1;

    /// <summary>Whether <paramref name="path"/> names a Visual Basic file.</summary>
    public static bool IsVisualBasic(string? path) => path is not null && path.EndsWith(".vb", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    ///  Projects a VB designer file.
    /// </summary>
    /// <param name="text">The <c>.Designer.vb</c>'s text.</param>
    /// <param name="rootNamespace">The project's root namespace (VB does not write it in the file), or null.</param>
    /// <param name="parts">The other files of the class (its code file): their <c>Handles</c> clauses are part of the design.</param>
    /// <exception cref="FormatException">No class with an InitializeComponent method.</exception>
    public static VisualBasicDesign Parse(string text, string? rootNamespace = null, IEnumerable<string>? parts = null)
    {
        SyntaxTree tree = VisualBasicCode.Parse(text);
        VbSyntax.CompilationUnitSyntax root = (VbSyntax.CompilationUnitSyntax)tree.GetRoot();
        VbSyntax.MethodBlockSyntax method = root.DescendantNodes().OfType<VbSyntax.MethodBlockSyntax>()
            .FirstOrDefault(m => m.IsKind(VbKind.SubBlock) && m.Parent is VbSyntax.ClassBlockSyntax
                && string.Equals(m.SubOrFunctionStatement.Identifier.ValueText, "InitializeComponent", StringComparison.OrdinalIgnoreCase)
                && (m.SubOrFunctionStatement.ParameterList?.Parameters.Count ?? 0) == 0
                && !m.SubOrFunctionStatement.Modifiers.Any(VbKind.SharedKeyword))
            ?? throw new FormatException("The file has no InitializeComponent method.");
        VbSyntax.ClassBlockSyntax type = (VbSyntax.ClassBlockSyntax)method.Parent!;
        string className = type.ClassStatement.Identifier.ValueText;
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        SourceText source = tree.GetText();
        int LineStart(int position) => source.Lines.GetLineFromPosition(position).Start;
        int NextLine(int position) => source.Lines.GetLineFromPosition(position).EndIncludingLineBreak;
        int LineNumber(int position) => source.Lines.GetLineFromPosition(position).LineNumber + 1;

        VisualBasicToCSharp translator = new() { ClassName = className };
        HashSet<string> fields = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> withEvents = new(StringComparer.OrdinalIgnoreCase);
        foreach (VbSyntax.FieldDeclarationSyntax field in type.Members.OfType<VbSyntax.FieldDeclarationSyntax>())
        {
            bool events = field.Modifiers.Any(VbKind.WithEventsKeyword);
            foreach (VbSyntax.ModifiedIdentifierSyntax name in field.Declarators.SelectMany(d => d.Names))
            {
                string declared = name.Identifier.ValueText;
                translator.Names.TryAdd(declared, declared);
                fields.Add(declared);
                if (events)
                {
                    withEvents.Add(declared);
                }
            }
        }

        foreach (VbSyntax.ModifiedIdentifierSyntax name in method.Statements.OfType<VbSyntax.LocalDeclarationStatementSyntax>().SelectMany(l => l.Declarators).SelectMany(d => d.Names))
        {
            translator.Names.TryAdd(name.Identifier.ValueText, name.Identifier.ValueText);
        }

        string written = string.Join(".", type.Ancestors().OfType<VbSyntax.NamespaceBlockSyntax>().Reverse().Select(n => n.NamespaceStatement.Name.ToString().Replace(" ", "", StringComparison.Ordinal)));
        string? ns = VisualBasicCode.FullNamespace(rootNamespace, written);
        List<Line> lines = [];

        // The frame: usings, namespace and class. The VB text before the class's first member goes with its first line.
        SyntaxNode lastHeader = (SyntaxNode?)type.Implements.LastOrDefault() ?? (SyntaxNode?)type.Inherits.LastOrDefault() ?? type.ClassStatement;
        int bodyStart = NextLine(lastHeader.Span.End);
        int classLine = LineNumber(type.ClassStatement.Identifier.SpanStart);
        List<string> header = [];
        foreach (VbSyntax.SimpleImportsClauseSyntax clause in root.Imports.SelectMany(i => i.ImportsClauses).OfType<VbSyntax.SimpleImportsClauseSyntax>())
        {
            try
            {
                string name = translator.Type(clause.Name).Replace("global::", "", StringComparison.Ordinal);
                header.Add(clause.Alias is { } alias ? $"using {alias.Identifier.ValueText} = {name};" : $"using {name};");
            }
            catch (UntranslatableException)
            {
            }
        }

        if (ns is not null)
        {
            header.Add($"namespace {ns}");
            header.Add("{");
        }

        string baseList = "";
        if (type.Inherits.SelectMany(i => i.Types).FirstOrDefault() is { } inherited)
        {
            try
            {
                baseList = " : " + translator.Type(inherited);
            }
            catch (UntranslatableException)
            {
            }
        }

        header.Add($"partial class {className}{baseList}");
        header.Add("{");
        for (int i = 0; i < header.Count; i++)
        {
            lines.Add(new Line(header[i], i == 0 ? text[..bodyStart] : "", Kind.Frame, classLine));
        }

        string memberIndent = type.Members.Count > 0 ? VisualBasicCode.Indent(text, type.Members[0].SpanStart) : "    ";
        int classEnd = LineStart(type.EndClassStatement.SpanStart);
        int gaps = 0;
        StringBuilder gap = new();
        int gapLine = 0;
        void Gap(int from, int to)
        {
            if (to > from)
            {
                if (gap.Length == 0)
                {
                    gapLine = LineNumber(from);
                }

                gap.Append(text, from, to - from);
            }
        }

        void FlushGap()
        {
            if (gap.Length > 0)
            {
                lines.Add(new Line($"{memberIndent}void __vbGap{++gaps}() {{ }}", gap.ToString(), Kind.Gap, gapLine));
                gap.Clear();
            }
        }

        int position = bodyStart;
        foreach (VbSyntax.StatementSyntax member in type.Members)
        {
            int start = LineStart(member.SpanStart);
            int end = NextLine(member.Span.End);
            if (start < position)
            {
                // Two members on one line: kept as they are.
                Gap(position, Math.Max(position, end));
                position = Math.Max(position, end);
                continue;
            }

            Gap(position, start);
            position = end;
            string indent = VisualBasicCode.Indent(text, member.SpanStart);
            if (member == method)
            {
                FlushGap();
                AddMethod(text, method, translator, fields, lines, LineStart, NextLine, LineNumber);
            }
            else if (member is VbSyntax.FieldDeclarationSyntax field && Field(field, translator) is { } shadow)
            {
                FlushGap();
                lines.Add(new Line(indent + shadow.Text, text[start..end], Kind.Field, LineNumber(member.SpanStart))
                {
                    FieldNames = [.. field.Declarators.SelectMany(d => d.Names).Select(n => n.Identifier.ValueText)],
                    WithEvents = field.Modifiers.Any(VbKind.WithEventsKeyword),
                    Locked = shadow.Locked,
                });
            }
            else
            {
                Gap(start, end);
            }
        }

        Gap(position, classEnd);
        FlushGap();
        int footerLine = LineNumber(type.EndClassStatement.SpanStart);
        lines.Add(new Line("}", text[classEnd..], Kind.Frame, footerLine));
        if (ns is not null)
        {
            lines.Add(new Line("}", "", Kind.Frame, footerLine));
        }

        // The Handles items of the class's methods, here and in its other files.
        HashSet<string> handledInherited = AddHandles(lines, [text, .. parts ?? []], className, translator, withEvents);
        return new VisualBasicDesign(text, lines, className, ns, VisualBasicCode.Scope(type), withEvents, newLine) { _handledInherited = handledInherited };
    }

    private static (string Text, bool Locked)? Field(VbSyntax.FieldDeclarationSyntax field, VisualBasicToCSharp translator)
    {
        if (field.AttributeLists.Count > 0 || field.Modifiers.Any(m => m.IsKind(VbKind.ConstKeyword)))
        {
            return null;
        }

        bool Has(VbKind kind) => field.Modifiers.Any(kind);
        string access = (Has(VbKind.PrivateKeyword), Has(VbKind.ProtectedKeyword), Has(VbKind.FriendKeyword), Has(VbKind.PublicKeyword)) switch
        {
            (true, true, _, _) => "private protected",
            (_, true, true, _) => "protected internal",
            (_, true, _, _) => "protected",
            (_, _, true, _) => "internal",
            (_, _, _, true) => "public",
            _ => "private",
        };
        string modifiers = access + (Has(VbKind.SharedKeyword) ? " static" : "") + (Has(VbKind.ReadOnlyKeyword) ? " readonly" : "");
        bool locked = false;
        List<string> declarations = [];
        foreach (VbSyntax.VariableDeclaratorSyntax declarator in field.Declarators)
        {
            List<string> variables = [];
            foreach (VbSyntax.ModifiedIdentifierSyntax name in declarator.Names)
            {
                try
                {
                    variables.Add(translator.Declarator(declarator, name, field: true));
                }
                catch (UntranslatableException) when (declarator.Initializer is not null || declarator.AsClause is VbSyntax.AsNewClauseSyntax)
                {
                    // The field without its value: enough for the designer, which then refuses to change the line.
                    if (declarator.AsClause is not VbSyntax.SimpleAsClauseSyntax and not VbSyntax.AsNewClauseSyntax { NewExpression: VbSyntax.ObjectCreationExpressionSyntax })
                    {
                        return null;
                    }

                    VbSyntax.TypeSyntax typeSyntax = declarator.AsClause is VbSyntax.SimpleAsClauseSyntax simple ? simple.Type : ((VbSyntax.ObjectCreationExpressionSyntax)((VbSyntax.AsNewClauseSyntax)declarator.AsClause).NewExpression).Type;
                    try
                    {
                        variables.Add($"{translator.Type(typeSyntax)} {translator.Identifier(name.Identifier)}");
                    }
                    catch (UntranslatableException)
                    {
                        return null;
                    }

                    locked = true;
                }
                catch (UntranslatableException)
                {
                    return null;
                }
            }

            // C#'s "T a, b" for VB's "a, b As T".
            if (variables.Count > 1 && variables.All(v => !v.Contains(" = ", StringComparison.Ordinal)))
            {
                string first = variables[0];
                string typeName = first[..first.LastIndexOf(' ')];
                declarations.Add($"{modifiers} {typeName} {string.Join(", ", variables.Select(v => v[(v.LastIndexOf(' ') + 1)..]))};");
            }
            else
            {
                declarations.AddRange(variables.Select(v => $"{modifiers} {v};"));
            }
        }

        // Several declarations on one line cannot be told apart by the line: such a line is not changed.
        return (string.Join(" ", declarations), locked || declarations.Count > 1);
    }

    private static void AddMethod(string text, VbSyntax.MethodBlockSyntax method, VisualBasicToCSharp translator, HashSet<string> fields, List<Line> lines,
        Func<int, int> lineStart, Func<int, int> nextLine, Func<int, int> lineNumber)
    {
        string indent = VisualBasicCode.Indent(text, method.SpanStart);
        int methodStart = lineStart(method.SpanStart);
        int bodyFrom = nextLine(method.SubOrFunctionStatement.Span.End);
        int bodyTo = Math.Max(bodyFrom, lineStart(method.EndSubOrFunctionStatement.SpanStart));
        lines.Add(new Line($"{indent}private void InitializeComponent() {{", text[methodStart..bodyFrom], Kind.Frame, lineNumber(method.SubOrFunctionStatement.Identifier.SpanStart)));

        int position = bodyFrom;
        SyntaxList<VbSyntax.StatementSyntax> statements = method.Statements;
        for (int i = 0; i < statements.Count;)
        {
            // Statements that share a line (a: b) are one line of the shadow.
            int start = lineStart(statements[i].SpanStart);
            int end = nextLine(statements[i].Span.End);
            int j = i + 1;
            while (j < statements.Count && statements[j].SpanStart < end)
            {
                end = nextLine(statements[j].Span.End);
                j++;
            }

            Trivia(text, position, start, lines, lineNumber);
            List<VbSyntax.StatementSyntax> group = [.. statements.Skip(i).Take(j - i)];
            string lineIndent = VisualBasicCode.Indent(text, statements[i].SpanStart);
            string unit = text[start..end];
            try
            {
                string shadow = string.Join(" ", group.Select(translator.Statement));
                if (TrailingComment(group[^1]) is { } comment)
                {
                    shadow += " //" + comment;
                }

                lines.Add(new Line(lineIndent + shadow, unit, Kind.Statement, lineNumber(statements[i].SpanStart)));
            }
            catch (UntranslatableException)
            {
                // Kept as written; the shadow names what it uses, so that deleting or renaming a component reaches it.
                List<string> references = [.. group.SelectMany(s => s.DescendantNodesAndSelf().OfType<VbSyntax.IdentifierNameSyntax>())
                    .Where(n => VisualBasicCode.IsReference(n) && translator.Names.ContainsKey(n.Identifier.ValueText))
                    .Select(n => translator.Names[n.Identifier.ValueText]).Distinct(StringComparer.Ordinal)];
                string uses = string.Concat(references.Select(r => fields.Contains(r) ? $"_ = this.{r}; " : $"_ = {r}; "));
                lines.Add(new Line($"{lineIndent}{{ /*vb*/ {uses}}}", unit, Kind.Opaque, lineNumber(statements[i].SpanStart)) { References = references });
            }

            position = end;
            i = j;
        }

        Trivia(text, position, bodyTo, lines, lineNumber);
        int methodEnd = nextLine(method.Span.End);
        lines.Add(new Line($"{indent}}}", text[bodyTo..methodEnd], Kind.Frame, lineNumber(method.EndSubOrFunctionStatement.SpanStart)));
    }

    // A comment at the end of a statement's last line.
    private static string? TrailingComment(VbSyntax.StatementSyntax statement)
        => statement.GetLastToken().TrailingTrivia.FirstOrDefault(t => t.IsKind(VbKind.CommentTrivia)) is { } comment && comment.RawKind != 0
            ? comment.ToString().TrimStart('\'') : null;

    // The comments and empty lines between statements, one shadow line each.
    private static void Trivia(string text, int from, int to, List<Line> lines, Func<int, int> lineNumber)
    {
        int position = from;
        while (position < to)
        {
            int newLine = text.IndexOf('\n', position);
            int end = newLine < 0 || newLine + 1 > to ? to : newLine + 1;
            string line = text[position..end].TrimEnd('\r', '\n');
            string content = line.TrimStart();
            string indent = line[..(line.Length - content.Length)];
            string shadow;
            bool locked = false;
            if (content.Length == 0)
            {
                shadow = line;
            }
            else if (content.StartsWith('\'') || content.StartsWith('‘') || content.StartsWith('’'))
            {
                shadow = indent + "//" + content[1..];
            }
            else if (content.StartsWith("REM", StringComparison.OrdinalIgnoreCase) && (content.Length == 3 || char.IsWhiteSpace(content[3])))
            {
                shadow = indent + "//" + content[3..];
            }
            else
            {
                // A directive (#Region) or a part of something else: a comment the designer leaves alone.
                shadow = indent + "//vb " + content;
                locked = true;
            }

            lines.Add(new Line(shadow, text[position..end], Kind.Trivia, lineNumber(position)) { Locked = locked });
            position = end;
        }
    }

    // Each Handles item, as an attach statement after the component's statements: of the root, of a WithEvents field of
    // this file, or of a base class's WithEvents member (a Handles item on any other name does not compile). Returns the
    // base class's members it found handled.
    private static HashSet<string> AddHandles(List<Line> lines, IEnumerable<string> texts, string className, VisualBasicToCSharp translator, HashSet<string> withEvents)
    {
        HashSet<string> inherited = new(StringComparer.OrdinalIgnoreCase);
        List<HandlesBinding> bindings = [];
        foreach (string text in texts)
        {
            foreach (HandlesBinding binding in VisualBasicCode.Handles(text, className))
            {
                if (binding.Component == "this")
                {
                    bindings.Add(binding);
                }
                else if (withEvents.TryGetValue(binding.Component, out string? declared))
                {
                    bindings.Add(binding with { Component = declared });
                }
                else if (!translator.Names.ContainsKey(binding.Component))
                {
                    bindings.Add(binding);
                    inherited.Add(binding.Component);
                }
            }
        }

        int methodEnd = lines.FindIndex(l => l.Kind == Kind.Frame && l.Shadow.Contains("InitializeComponent()", StringComparison.Ordinal));
        methodEnd = lines.FindIndex(methodEnd + 1, l => l.Kind == Kind.Frame);
        string indent = lines.Skip(0).FirstOrDefault(l => l.Kind == Kind.Statement)?.Shadow is { } statement ? statement[..(statement.Length - statement.TrimStart().Length)] : "        ";
        foreach (HandlesBinding binding in bindings)
        {
            string target = binding.Component == "this" ? "this" : $"this.{binding.Component}";
            string shadow = $"{indent}{target}.{binding.Event} += this.{Escape(binding.Handler)};";

            // After the component's last statement (the root's: its last assignment of a member), else at the method's end.
            int after = lines.FindLastIndex(methodEnd, methodEnd + 1, l => l.Kind is Kind.Statement or Kind.Synthetic && IsOf(l.Shadow.TrimStart(), binding.Component, translator));
            int at = after >= 0 ? after + 1 : methodEnd;
            lines.Insert(at, new Line(shadow, "", Kind.Synthetic, lines[Math.Max(0, at - 1)].VbLine) { Binding = binding });
            methodEnd++;
        }

        return inherited;
    }

    private static bool IsOf(string statement, string component, VisualBasicToCSharp translator)
    {
        if (component != "this")
        {
            return statement.StartsWith($"this.{component}.", StringComparison.Ordinal);
        }

        // this.Member = value, where Member is not a field.
        if (!statement.StartsWith("this.", StringComparison.Ordinal))
        {
            return false;
        }

        string rest = statement[5..];
        int end = 0;
        while (end < rest.Length && (char.IsLetterOrDigit(rest[end]) || rest[end] == '_'))
        {
            end++;
        }

        return end < rest.Length && !translator.Names.ContainsKey(rest[..end]) && rest[end..].TrimStart().StartsWith('=') && !rest[end..].TrimStart().StartsWith("==", StringComparison.Ordinal);
    }

    private static string Escape(string name) => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    /// <summary>
    ///  The VB file after the shadow became <paramref name="shadow"/>: lines the change kept are written as they were,
    ///  new or changed ones are translated (<see cref="CSharpToVisualBasic"/>), and attach statements become
    ///  <c>Handles</c> items on their handler, in whichever of <paramref name="parts"/> declares it (by path; changed
    ///  ones are returned), or <c>AddHandler</c> statements when the component is not WithEvents.
    ///  <paramref name="ownCode"/> changes the designer file's own code (a form kept in one file: a handler's stub, a rename's
    ///  uses in the user's code): it is applied to the written file before the Handles clauses are set.
    /// </summary>
    /// <exception cref="NotSupportedException">The change touches what the projection keeps as written, or cannot be written in VB.</exception>
    public VisualBasicEdit Apply(string shadow, IReadOnlyDictionary<string, string>? parts = null, Func<string, string>? ownCode = null)
    {
        parts ??= new Dictionary<string, string>();
        if (string.Equals(shadow, Shadow, StringComparison.Ordinal))
        {
            return new VisualBasicEdit(ownCode?.Invoke(Text) ?? Text, new Dictionary<string, string>());
        }

        string[] before = [.. _lines.Select(l => l.Shadow)];
        string[] after = SplitLines(shadow);
        int[] match = Match(before, after);
        bool[] kept = new bool[before.Length];
        foreach (int i in match.Where(m => m >= 0))
        {
            kept[i] = true;
        }

        // The new shadow as C#: its statements and fields, by the lines they cover.
        DesignerCode code = DesignerCode.Parse(shadow);
        SourceText source = code.Tree.GetText();
        int LineOf(int position) => source.Lines.GetLineFromPosition(position).LineNumber;
        Cs.BlockSyntax body = code.InitializeComponent.Body!;
        int bodyFirst = LineOf(body.OpenBraceToken.SpanStart) + 1;
        int bodyLast = LineOf(body.CloseBraceToken.SpanStart) - 1;
        int classFirst = LineOf(code.Class.OpenBraceToken.SpanStart) + 1;
        int classLast = LineOf(code.Class.CloseBraceToken.SpanStart) - 1;
        // A line can hold several statements: the VB line joined them with ':' (all of them are written back, review of PR 61).
        Dictionary<int, List<DesignerStatement>> statementAt = [];
        Dictionary<int, List<Cs.FieldDeclarationSyntax>> fieldsAt = [];
        List<(int First, int Last)> nodes = [];
        foreach (DesignerStatement statement in code.Statements.Where(s => s.Element is null))
        {
            int first = LineOf(statement.Node.SpanStart);
            (statementAt.TryGetValue(first, out List<DesignerStatement>? onLine) ? onLine : statementAt[first] = []).Add(statement);
            nodes.Add((first, LineOf(statement.Node.Span.End)));
        }

        foreach (Cs.MemberDeclarationSyntax member in code.Class.Members)
        {
            if (member is Cs.FieldDeclarationSyntax field)
            {
                int first = LineOf(field.SpanStart);
                (fieldsAt.TryGetValue(first, out List<Cs.FieldDeclarationSyntax>? list) ? list : fieldsAt[first] = []).Add(field);
                nodes.Add((first, LineOf(field.Span.End)));
            }
            else if (member != code.InitializeComponent)
            {
                nodes.Add((LineOf(member.SpanStart), LineOf(member.Span.End)));
            }
        }

        // A node partly changed is changed as a whole.
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach ((int first, int last) in nodes)
            {
                if (Enumerable.Range(first, last - first + 1).Any(l => match[l] < 0) && Enumerable.Range(first, last - first + 1).Any(l => match[l] >= 0))
                {
                    for (int l = first; l <= last; l++)
                    {
                        if (match[l] >= 0)
                        {
                            kept[match[l]] = false;
                            match[l] = -1;
                        }
                    }

                    changed = true;
                }
            }
        }

        for (int i = 0; i < before.Length; i++)
        {
            if (!kept[i] && (_lines[i].Kind is Kind.Frame or Kind.Gap || _lines[i].Locked))
            {
                throw new NotSupportedException($"The designer cannot change line {_lines[i].VbLine} of the Visual Basic designer file, which it keeps as written: {_lines[i].Vb.Trim()}");
            }
        }

        // Which fields end up WithEvents: kept ones as they were, changed ones as the line they replace, new ones are.
        Dictionary<int, Line?> pairedFields = [];
        HashSet<string> withEvents = new(StringComparer.OrdinalIgnoreCase);
        foreach ((int first, int last, List<int> pool) in Runs(match, before.Length))
        {
            List<int> free = [.. pool.Where(i => _lines[i].Kind == Kind.Field)];
            for (int l = first; l <= last; l++)
            {
                foreach (Cs.FieldDeclarationSyntax field in fieldsAt.GetValueOrDefault(l) ?? [])
                {
                    HashSet<string> names = new(field.Declaration.Variables.Select(v => v.Identifier.ValueText), StringComparer.OrdinalIgnoreCase);
                    int partner = free.FirstOrDefault(i => _lines[i].FieldNames.Any(names.Contains), -1);
                    if (partner < 0 && free.Count > 0)
                    {
                        partner = free[0];
                    }

                    if (partner >= 0)
                    {
                        free.Remove(partner);
                    }

                    pairedFields[field.SpanStart] = partner >= 0 ? _lines[partner] : null;
                }
            }
        }

        foreach (Cs.FieldDeclarationSyntax field in code.Class.Members.OfType<Cs.FieldDeclarationSyntax>())
        {
            int line = LineOf(field.SpanStart);
            foreach (string name in field.Declaration.Variables.Select(v => v.Identifier.ValueText))
            {
                bool events = match[line] >= 0 ? _lines[match[line]].WithEvents && _lines[match[line]].FieldNames.Contains(name, StringComparer.OrdinalIgnoreCase)
                    : pairedFields.GetValueOrDefault(field.SpanStart) is { } paired ? paired.WithEvents : IsComponentField(field, name);
                if (events)
                {
                    withEvents.Add(name);
                }
            }
        }

        // What a Handles item can name: those fields, and the base class's members the class already handles.
        HashSet<string> handled = new(withEvents.Concat(_handledInherited), StringComparer.OrdinalIgnoreCase);

        // The handlers the class declares, in any of its files: an attach statement on one of them can be a Handles item.
        HashSet<string> methods = new(StringComparer.OrdinalIgnoreCase);
        foreach (string text in parts.Values.Prepend(Text).Concat(ownCode is null ? [] : [ownCode(Text)]))
        {
            methods.UnionWith(VisualBasicCode.Methods(text, ClassName).Select(m => m.Name));
        }

        List<HandlesBinding> desired = [.. match.Where(m => m >= 0 && _lines[m].Kind == Kind.Synthetic).Select(m => _lines[m].Binding!)];
        StringBuilder result = new();
        HashSet<int> consumed = [];
        int line1 = 0;
        List<(int First, int Last, List<int> Pool)> runs = [.. Runs(match, before.Length)];
        int runIndex = 0;
        while (line1 < after.Length)
        {
            if (match[line1] >= 0)
            {
                result.Append(_lines[match[line1]].Vb);
                line1++;
                continue;
            }

            (int first, int last, List<int> pool) = runs[runIndex++];
            List<int> opaque = [.. pool.Where(i => _lines[i].Kind == Kind.Opaque)];
            for (int l = first; l <= last; l++)
            {
                if (consumed.Contains(l))
                {
                    continue;
                }

                string text = after[l];
                string content = text.TrimStart();
                string indent = text[..(text.Length - content.Length)];
                if (l >= bodyFirst && l <= bodyLast)
                {
                    if (statementAt.TryGetValue(l, out List<DesignerStatement>? statements))
                    {
                        int end = statements.Max(s => LineOf(s.Node.Span.End));
                        for (int k = l; k <= end; k++)
                        {
                            consumed.Add(k);
                        }

                        if (content.StartsWith("{ /*vb*/", StringComparison.Ordinal))
                        {
                            result.Append(Renamed(statements[0], opaque));
                            continue;
                        }

                        // Each statement of the line, joined by ':' as the VB line had them; an attach statement that
                        // becomes a Handles item leaves the line.
                        List<string> written = [];
                        string comment = "";
                        foreach (DesignerStatement statement in statements)
                        {
                            if (statement.Kind == StatementKind.AttachEvent && Handles(statement, handled, methods) is { } binding)
                            {
                                desired.Add(binding);
                                continue;
                            }

                            written.Add(CSharpToVisualBasic.Statement((Cs.StatementSyntax)statement.Node));
                            comment = statement.Node.GetLastToken().TrailingTrivia.FirstOrDefault(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)) is { RawKind: not 0 } trivia
                                ? " '" + trivia.ToString()[2..] : comment;
                        }

                        if (written.Count > 0)
                        {
                            result.Append(indent).Append(string.Join(" : ", written)).Append(comment).Append(NewLine);
                        }

                        continue;
                    }

                    if (content.Length == 0)
                    {
                        result.Append(text).Append(NewLine);
                        continue;
                    }

                    if (content.StartsWith("//", StringComparison.Ordinal))
                    {
                        result.Append(indent).Append(CSharpToVisualBasic.Comment(content)).Append(NewLine);
                        continue;
                    }
                }
                else if (l >= classFirst && l <= classLast)
                {
                    if (fieldsAt.TryGetValue(l, out List<Cs.FieldDeclarationSyntax>? declared))
                    {
                        int end = LineOf(declared[^1].Span.End);
                        for (int k = l; k <= end; k++)
                        {
                            consumed.Add(k);
                        }

                        foreach (Cs.FieldDeclarationSyntax field in declared)
                        {
                            Line? paired = pairedFields.GetValueOrDefault(field.SpanStart);
                            foreach (string vb in CSharpToVisualBasic.Field(field, withEvents.Contains, newField: paired is null))
                            {
                                result.Append(indent).Append(vb).Append(NewLine);
                            }
                        }

                        continue;
                    }

                    if (content.Length == 0)
                    {
                        result.Append(text).Append(NewLine);
                        continue;
                    }
                }

                throw new NotSupportedException($"The designer cannot write this in the Visual Basic designer file: {content}");
            }

            line1 = last + 1;
        }

        string designer = result.ToString();
        if (ownCode is not null)
        {
            designer = ownCode(designer);
        }

        // The Handles clauses: every file of the class gets the items the shadow has, and loses the ones it no longer has.
        HashSet<string> projectable = new(_withEvents.Concat(withEvents).Concat(_handledInherited), StringComparer.OrdinalIgnoreCase);
        bool Projectable(HandlesBinding b) => b.Component == "this" || projectable.Contains(b.Component);
        bool Remove(HandlesBinding b) => Projectable(b) && !desired.Any(d => d.Matches(b));
        Dictionary<string, string> texts = new(parts, StringComparer.Ordinal);
        List<HandlesBinding> current = [.. texts.Values.Append(designer).SelectMany(t => VisualBasicCode.Handles(t, ClassName)).Where(Projectable)];
        List<HandlesBinding> missing = [.. desired.Where(d => !current.Any(c => c.Matches(d) && !Remove(c)))];
        Dictionary<string, string> changedParts = new(StringComparer.Ordinal);
        foreach ((string path, string text) in texts)
        {
            (string updated, IReadOnlyList<HandlesBinding> added) = VisualBasicCode.SetHandles(text, ClassName, Remove, missing);
            missing.RemoveAll(m => added.Any(a => a.Matches(m)));
            if (!string.Equals(updated, text, StringComparison.Ordinal))
            {
                changedParts[path] = updated;
            }
        }

        (designer, IReadOnlyList<HandlesBinding> own) = VisualBasicCode.SetHandles(designer, ClassName, Remove, missing);
        missing.RemoveAll(m => own.Any(a => a.Matches(m)));
        if (missing.Count > 0)
        {
            throw new NotSupportedException($"The handler {missing[0].Handler} is not a method of {ClassName}.");
        }

        return new VisualBasicEdit(designer, changedParts);
    }

    // A component's field gets WithEvents, as Visual Studio declares it; the container of the tray's components does not.
    private static bool IsComponentField(Cs.FieldDeclarationSyntax field, string name)
        => !string.Equals(name, "components", StringComparison.Ordinal) && !field.Declaration.Type.ToString().EndsWith("IContainer", StringComparison.Ordinal);

    /// <summary>An attach statement the VB writes as a Handles item: on the root or a WithEvents field, to a method of the class.</summary>
    private static HandlesBinding? Handles(DesignerStatement statement, HashSet<string> withEvents, HashSet<string> methods)
    {
        string? handler = statement.Value switch
        {
            Cs.MemberAccessExpressionSyntax { Expression: Cs.ThisExpressionSyntax, Name: var name } => name.Identifier.ValueText,
            Cs.IdentifierNameSyntax name => name.Identifier.ValueText,
            Cs.ObjectCreationExpressionSyntax { ArgumentList.Arguments: [{ Expression: Cs.MemberAccessExpressionSyntax { Expression: Cs.ThisExpressionSyntax, Name: var name } }] } => name.Identifier.ValueText,
            Cs.ObjectCreationExpressionSyntax { ArgumentList.Arguments: [{ Expression: Cs.IdentifierNameSyntax name }] } => name.Identifier.ValueText,
            _ => null,
        };
        if (handler is null || !methods.Contains(handler) || statement.Member is null || statement.Member.Contains('.', StringComparison.Ordinal))
        {
            return null;
        }

        // Only this.x.E (a field) or this.E (the root): a local's events cannot be handled by Handles.
        string target = ((Cs.AssignmentExpressionSyntax)((Cs.ExpressionStatementSyntax)statement.Node).Expression).Left.ToString();
        return statement.Component == "this" && target == $"this.{statement.Member}" ? new HandlesBinding("this", statement.Member, handler)
            : statement.Component is { } component && withEvents.Contains(component) && target == $"this.{component}.{statement.Member}" ? new HandlesBinding(component, statement.Member, handler)
            : null;
    }

    // A statement kept as written whose shadow changed: the names it uses renamed (a component's rename reached it).
    private string Renamed(DesignerStatement statement, List<int> pool)
    {
        List<string> references = [.. statement.Node.DescendantNodes().OfType<Cs.AssignmentExpressionSyntax>().Select(a => a.Right switch
        {
            Cs.MemberAccessExpressionSyntax { Name: var name } => name.Identifier.ValueText,
            Cs.IdentifierNameSyntax name => name.Identifier.ValueText,
            _ => "",
        })];
        int partner = pool.FirstOrDefault(i => _lines[i].References.Count == references.Count, -1);
        if (partner < 0)
        {
            throw new NotSupportedException("The designer cannot move or copy a statement it keeps as written in the Visual Basic designer file.");
        }

        pool.Remove(partner);
        Line old = _lines[partner];
        Dictionary<string, string> renames = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < references.Count; i++)
        {
            if (!string.Equals(old.References[i], references[i], StringComparison.Ordinal))
            {
                renames[old.References[i]] = references[i];
            }
        }

        return VisualBasicCode.RenameReferences(old.Vb, renames);
    }

    /// <summary>
    ///  The runs of new lines that matched none of the old ones (first and last index), each with the old lines that
    ///  matched none of the new ones between the same kept lines (what the run may replace).
    /// </summary>
    private static IEnumerable<(int First, int Last, List<int> Pool)> Runs(int[] match, int beforeCount)
    {
        HashSet<int> matched = [.. match.Where(m => m >= 0)];
        int l = 0;
        int previous = -1;
        while (l < match.Length)
        {
            if (match[l] >= 0)
            {
                previous = match[l];
                l++;
                continue;
            }

            int first = l;
            while (l < match.Length && match[l] < 0)
            {
                l++;
            }

            int next = l < match.Length ? match[l] : beforeCount;
            yield return (first, l - 1, [.. Enumerable.Range(previous + 1, Math.Max(0, next - previous - 1)).Where(i => !matched.Contains(i))]);
        }
    }

    private static string[] SplitLines(string text)
    {
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        return text.EndsWith('\n') ? lines[..^1] : lines;
    }

    /// <summary>For each line of <paramref name="b"/>, the line of <paramref name="a"/> it is (the longest common subsequence), or -1.</summary>
    public static int[] Match(string[] a, string[] b)
    {
        int[] result = Enumerable.Repeat(-1, b.Length).ToArray();
        int prefix = 0;
        while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix])
        {
            result[prefix] = prefix;
            prefix++;
        }

        int suffix = 0;
        while (suffix < a.Length - prefix && suffix < b.Length - prefix && a[a.Length - 1 - suffix] == b[b.Length - 1 - suffix])
        {
            result[b.Length - 1 - suffix] = a.Length - 1 - suffix;
            suffix++;
        }

        int n = a.Length - prefix - suffix;
        int m = b.Length - prefix - suffix;
        if (n == 0 || m == 0)
        {
            return result;
        }

        // A large middle part (an edit near the top and at the field list of a long legacy file) is matched in linear
        // space (Hirschberg); a small one keeps the table and its choice among equal matches (review of PR 61).
        if ((long)n * m > LargeDiff)
        {
            Dictionary<string, int> ids = new(StringComparer.Ordinal);
            int Id(string line) => ids.TryGetValue(line, out int id) ? id : ids[line] = ids.Count;
            int[] left = [.. a.Skip(prefix).Take(n).Select(Id)];
            int[] right = [.. b.Skip(prefix).Take(m).Select(Id)];
            Hirschberg(left, 0, n, right, 0, m, result, prefix);
            return result;
        }

        // Lengths of the common subsequences of the suffixes, on the middle part only.
        int width = m + 1;
        int[] lengths = new int[(n + 1) * width];
        for (int i = n - 1; i >= 0; i--)
        {
            for (int j = m - 1; j >= 0; j--)
            {
                lengths[i * width + j] = a[prefix + i] == b[prefix + j]
                    ? lengths[(i + 1) * width + j + 1] + 1
                    : Math.Max(lengths[(i + 1) * width + j], lengths[i * width + j + 1]);
            }
        }

        for (int i = 0, j = 0; i < n && j < m;)
        {
            if (a[prefix + i] == b[prefix + j])
            {
                result[prefix + j] = prefix + i;
                i++;
                j++;
            }
            else if (lengths[(i + 1) * width + j] >= lengths[i * width + j + 1])
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        return result;
    }

    /// <summary>The middle part's size (lines before × lines after) above which <see cref="Match"/> works in linear space: 4M cells, 16 MB.</summary>
    public const long LargeDiff = 4_000_000;

    // Hirschberg's longest common subsequence of a[aLo..aHi) and b[bLo..bHi), in O(m) space: matched lines are written
    // to result (b's index, plus offset, to a's index, plus offset).
    private static void Hirschberg(int[] a, int aLo, int aHi, int[] b, int bLo, int bHi, int[] result, int offset)
    {
        int n = aHi - aLo;
        int m = bHi - bLo;
        if (n == 0 || m == 0)
        {
            return;
        }

        if (n == 1)
        {
            for (int j = bLo; j < bHi; j++)
            {
                if (b[j] == a[aLo])
                {
                    result[offset + j] = offset + aLo;
                    return;
                }
            }

            return;
        }

        int mid = aLo + n / 2;
        int[] forward = new int[m + 1];
        int[] backward = new int[m + 1];
        int[] row = new int[m + 1];
        for (int i = aLo; i < mid; i++)
        {
            for (int j = 1; j <= m; j++)
            {
                row[j] = a[i] == b[bLo + j - 1] ? forward[j - 1] + 1 : Math.Max(forward[j], row[j - 1]);
            }

            (forward, row) = (row, forward);
        }

        Array.Clear(row);
        for (int i = aHi - 1; i >= mid; i--)
        {
            for (int j = 1; j <= m; j++)
            {
                row[j] = a[i] == b[bHi - j] ? backward[j - 1] + 1 : Math.Max(backward[j], row[j - 1]);
            }

            (backward, row) = (row, backward);
        }

        int split = 0;
        int best = -1;
        for (int k = 0; k <= m; k++)
        {
            if (forward[k] + backward[m - k] > best)
            {
                best = forward[k] + backward[m - k];
                split = k;
            }
        }

        Hirschberg(a, aLo, mid, b, bLo, bLo + split, result, offset);
        Hirschberg(a, mid, aHi, b, bLo + split, bHi, result, offset);
    }

    /// <summary>
    ///  The C# a loader reads for the class's other VB file (its usings and its base type): the file's Imports, the
    ///  class in its namespace (with the root namespace), and its Inherits.
    /// </summary>
    public static string Skeleton(string text, string className, string? rootNamespace)
    {
        SyntaxTree tree = VisualBasicCode.Parse(text);
        VbSyntax.CompilationUnitSyntax root = (VbSyntax.CompilationUnitSyntax)tree.GetRoot();
        VisualBasicToCSharp translator = new() { ClassName = className };
        StringBuilder skeleton = new();
        foreach (VbSyntax.SimpleImportsClauseSyntax clause in root.Imports.SelectMany(i => i.ImportsClauses).OfType<VbSyntax.SimpleImportsClauseSyntax>().Where(c => c.Alias is null))
        {
            try
            {
                skeleton.Append("using ").Append(translator.Type(clause.Name).Replace("global::", "", StringComparison.Ordinal)).Append(";\n");
            }
            catch (UntranslatableException)
            {
            }
        }

        foreach (VbSyntax.ClassBlockSyntax type in VisualBasicCode.Classes(tree, className))
        {
            string written = string.Join(".", type.Ancestors().OfType<VbSyntax.NamespaceBlockSyntax>().Reverse().Select(n => n.NamespaceStatement.Name.ToString().Replace(" ", "", StringComparison.Ordinal)));
            string? ns = VisualBasicCode.FullNamespace(rootNamespace, written);
            string baseList = "";
            if (type.Inherits.SelectMany(i => i.Types).FirstOrDefault() is { } inherited)
            {
                try
                {
                    baseList = " : " + translator.Type(inherited);
                }
                catch (UntranslatableException)
                {
                }
            }

            string declaration = $"partial class {className}{baseList} {{ }}\n";
            skeleton.Append(ns is null ? declaration : $"namespace {ns} {{ {declaration}}}\n");
        }

        return skeleton.ToString();
    }
}
