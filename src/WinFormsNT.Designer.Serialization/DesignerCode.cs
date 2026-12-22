// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace WinFormsNT.Designer.Serialization;

/// <summary>What a statement of InitializeComponent does, as far as the designer is concerned.</summary>
public enum StatementKind
{
    /// <summary><c>this.x = new T(...);</c> or <c>this.x = new(...);</c> (a field of the designed class).</summary>
    Create,

    /// <summary><c>this.x.P = value;</c> or <c>this.P = value;</c> (root).</summary>
    Assign,

    /// <summary><c>this.x.E += handler;</c></summary>
    AttachEvent,

    /// <summary><c>this.x.E -= handler;</c></summary>
    DetachEvent,

    /// <summary>A method call: <c>this.panel1.Controls.Add(this.button1);</c>, <c>this.SuspendLayout();</c>...</summary>
    Call,

    /// <summary>
    ///  A local declaration: <c>ComponentResourceManager resources = ...;</c>, cell styles, and a component that has no
    ///  field (GenerateMember False): <c>System.Windows.Forms.Label label1 = new System.Windows.Forms.Label();</c>.
    /// </summary>
    Local,

    /// <summary>Anything else: kept verbatim and reported.</summary>
    Unknown,
}

/// <summary>
///  A statement of InitializeComponent. <see cref="Component"/> is the field it targets (<c>button1</c>,
///  <c>this</c> for the root, or a local's name); <see cref="Member"/> the member path after it (<c>Text</c>,
///  <c>Panel1.BackColor</c>, <c>Controls.Add</c>, <c>Click</c>); <see cref="Block"/> the component section (the
///  <c>// name</c> header comment) it sits in, or null before the first section.
/// </summary>
public sealed record DesignerStatement(int Index, StatementKind Kind, StatementSyntax Node, TextSpan LineSpan, string? Component, string? Member, ExpressionSyntax? Value, string? Block)
{
    /// <summary>
    ///  For a value set in an object initializer (<c>new Button { Text = "Save" }</c>): the initializer's element.
    ///  The statement is then the element, inside <see cref="Node"/> (the creation's statement): an edit changes the
    ///  element's value, a reset removes the element, and the creation already applied it.
    /// </summary>
    public AssignmentExpressionSyntax? Element { get; init; }

    /// <summary>
    ///  What removing the statement removes: its <see cref="LineSpan"/>, or for an initializer's element the
    ///  element and a separator beside it (the creation's line stays, and is where statements after it go).
    /// </summary>
    public TextSpan RemovalSpan { get => _removalSpan ?? LineSpan; init => _removalSpan = value; }

    private readonly TextSpan? _removalSpan;

    /// <summary>Calls the designer emits around sections rather than for a component's properties.</summary>
    public bool IsLayoutCall => Kind == StatementKind.Call && Member is "SuspendLayout" or "ResumeLayout" or "PerformLayout" or "BeginInit" or "EndInit";
}

/// <summary>A field declared in the designer file (<c>private System.Windows.Forms.Button button1;</c>).</summary>
public sealed record DesignerField(string Name, string TypeName, FieldDeclarationSyntax Node, TextSpan LineSpan)
{
    /// <summary>
    ///  The field's access as C# writes it, in one order: <c>private</c> (also for a declaration without any),
    ///  <c>protected</c>, <c>internal</c>, <c>protected internal</c>, <c>public</c> or <c>private protected</c>.
    /// </summary>
    public string Modifiers { get; } = FieldAccess.Of(Node.Modifiers);
}

/// <summary>The access of a field declaration: the values a component's Modifiers takes.</summary>
public static class FieldAccess
{
    public const string Private = "private";

    /// <summary>The access values, as the grid lists them (<c>private protected</c> last: offered when the file has it).</summary>
    public static IReadOnlyList<string> All { get; } = [Private, "protected", "internal", "protected internal", "public", "private protected"];

    /// <summary>A value as <see cref="All"/> writes it (case and spacing ignored, either order of two keywords), or null.</summary>
    public static string? Normalize(string? text)
    {
        string[] words = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string joined = string.Join(' ', words).ToLowerInvariant();
        return joined switch
        {
            "internal protected" => "protected internal",
            "protected private" => "private protected",
            _ => All.Contains(joined) ? joined : null,
        };
    }

    internal static bool IsAccess(SyntaxToken token)
        => token.Kind() is SyntaxKind.PrivateKeyword or SyntaxKind.ProtectedKeyword or SyntaxKind.InternalKeyword or SyntaxKind.PublicKeyword;

    internal static string Of(SyntaxTokenList modifiers)
        => Normalize(string.Join(' ', modifiers.Where(IsAccess).Select(m => m.Text))) ?? Private;
}

/// <summary>
///  A local of InitializeComponent (<c>System.Windows.Forms.Label label1 = new System.Windows.Forms.Label();</c>):
///  its name, its type as written (<c>var</c> when so declared) and its declaration.
/// </summary>
public sealed record DesignerLocal(string Name, string TypeName, DesignerStatement Statement);

/// <summary>A <c>// \n// name\n// </c> section header before a component's statements.</summary>
public sealed record SectionHeader(string Name, TextSpan LineSpan);

/// <summary>
///  A parsed .Designer.cs file: the designed class, its InitializeComponent statements, its designer fields and its
///  section headers, with their exact spans in the original text (which is never reformatted).
/// </summary>
public sealed class DesignerCode
{
    private DesignerCode(string text, SyntaxTree tree, ClassDeclarationSyntax @class, BaseMethodDeclarationSyntax method)
    {
        Text = text;
        Tree = tree;
        Class = @class;
        InitializeComponent = method;
        NewLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
    }

    public string Text { get; }

    public string NewLine { get; }

    public SyntaxTree Tree { get; }

    public ClassDeclarationSyntax Class { get; }

    public string ClassName => Class.Identifier.Text;

    public string? Namespace => Class.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString();

    public IReadOnlyList<string> Usings => [.. Tree.GetCompilationUnitRoot().Usings.Where(u => u.Alias is null && u.StaticKeyword.IsKind(SyntaxKind.None)).Select(u => u.Name!.ToString())];

    /// <summary>
    ///  The method the design is in: InitializeComponent, or for a class that has none, its parameterless constructor
    ///  (a class built by its constructor, edited where its code stands).
    /// </summary>
    public BaseMethodDeclarationSyntax InitializeComponent { get; }

    /// <summary>Whether the design is the class's constructor, not an InitializeComponent.</summary>
    public bool InConstructor => InitializeComponent is ConstructorDeclarationSyntax;

    /// <summary>The design method's name: InitializeComponent, or the class's for its constructor.</summary>
    public string MethodName => InitializeComponent is MethodDeclarationSyntax method ? method.Identifier.Text : ClassName;

    public IReadOnlyList<DesignerStatement> Statements { get; private set; } = [];

    public IReadOnlyList<DesignerField> Fields { get; private set; } = [];

    /// <summary>
    ///  The locals InitializeComponent declares, one variable each: values (the resource manager, cell styles) and
    ///  the components that have no field. A statement names a local without <c>this.</c>.
    /// </summary>
    public IReadOnlyList<DesignerLocal> Locals { get; private set; } = [];

    public IReadOnlyList<SectionHeader> Sections { get; private set; } = [];

    /// <summary>
    ///  The names of the components the designed class inherits, as whoever loaded the design found them: a base
    ///  class's field has no declaration in this file, and a statement on it may stand outside a section headed by its
    ///  name. With them, <c>this.okButton.Text = ...;</c> is okButton's statement wherever it is; without, it
    ///  reads as the root's (member <c>okButton.Text</c>) unless a section header names okButton.
    /// </summary>
    public IReadOnlySet<string> InheritedNames { get; private init; } = new HashSet<string>();

    /// <summary>This file read again with the names of the inherited components (the same text and tree).</summary>
    public DesignerCode WithInheritedNames(IReadOnlySet<string> names)
    {
        if (names.SetEquals(InheritedNames))
        {
            return this;
        }

        DesignerCode code = new(Text, Tree, Class, InitializeComponent) { InheritedNames = new HashSet<string>(names, StringComparer.Ordinal) };
        code.Analyze();
        return code;
    }

    /// <summary>
    ///  Whether <paramref name="name"/> is a local of InitializeComponent that code names bare: declared alone by a
    ///  statement of the method's body, and not also a field of the class (a local that hides a field is left to the
    ///  user: the designer's statements keep naming the field, <c>this.name</c>).
    /// </summary>
    public bool IsLocal(string name) => _localNames.Contains(name) && !_fieldNames.Contains(name);

    /// <summary>
    ///  The type a creation statement makes, as written: <c>T</c> of <c>new T(...)</c>, or for a target-typed
    ///  <c>new(...)</c> the type of the field (<c>this.x = new();</c>) or of the local (<c>Label x = new();</c>) it is
    ///  assigned to. Null when it is not written in this file (a base class's field) or the local is <c>var</c>.
    /// </summary>
    public string? CreatedTypeName(DesignerStatement statement) => statement.Value switch
    {
        ObjectCreationExpressionSyntax creation => creation.Type.ToString(),
        ImplicitObjectCreationExpressionSyntax when statement.Kind == StatementKind.Create
            => Fields.FirstOrDefault(f => f.Name == statement.Component)?.TypeName,
        ImplicitObjectCreationExpressionSyntax when statement.Kind == StatementKind.Local
            => Locals.FirstOrDefault(l => ReferenceEquals(l.Statement.Node, statement.Node))?.TypeName is { } declared && declared != "var" ? declared : null,
        _ => null,
    };

    /// <summary>
    ///  A creation statement's value as <c>new T(...)</c>: a target-typed <c>new(...)</c> with the type
    ///  <see cref="CreatedTypeName"/> gives it (a node of no tree, for evaluation), or null.
    /// </summary>
    public ObjectCreationExpressionSyntax? ExplicitCreation(DesignerStatement statement) => statement.Value switch
    {
        ObjectCreationExpressionSyntax creation => creation,
        ImplicitObjectCreationExpressionSyntax targetTyped when CreatedTypeName(statement) is { } type
            => SyntaxFactory.ObjectCreationExpression(SyntaxFactory.Token(SyntaxKind.NewKeyword).WithTrailingTrivia(SyntaxFactory.Space), SyntaxFactory.ParseTypeName(type), targetTyped.ArgumentList, targetTyped.Initializer),
        _ => null,
    };

    /// <summary>
    ///  Whether a new field or local cannot take <paramref name="name"/>: a field of the class has it, or InitializeComponent
    ///  declares it anywhere (a local, also one of several in a declaration or one inside a block; a lambda's parameter; a
    ///  loop's or a pattern's variable).
    /// </summary>
    public bool Declares(string name) => _fieldNames.Contains(name) || _methodNames.Contains(name);

    /// <summary>Whether InitializeComponent itself declares <paramref name="name"/> (a local, a lambda's parameter, a loop's variable), which <c>this.name</c> may be written to get past.</summary>
    public bool DeclaresInMethod(string name) => _methodNames.Contains(name);

    /// <summary>The names <see cref="Declares"/> answers for: the fields, and everything InitializeComponent declares.</summary>
    public IEnumerable<string> DeclaredNames => _fieldNames.Concat(_methodNames.Where(n => !_fieldNames.Contains(n)));

    private HashSet<string> _localNames = new(StringComparer.Ordinal);
    private HashSet<string> _fieldNames = new(StringComparer.Ordinal);
    private HashSet<string> _methodNames = new(StringComparer.Ordinal);

    /// <summary>
    ///  Whether an identifier in code names a field or a local (a component), written bare or after <c>this.</c> (or
    ///  <c>base.</c>): not a member of another object (<c>other.name</c>, <c>other?.name</c>), a type or a part of its
    ///  name (<c>new name()</c>, <c>typeof(name)</c>, a cast, a type argument, a declaration's type), a named argument
    ///  or an initializer's member.
    /// </summary>
    public static bool IsReference(IdentifierNameSyntax identifier) => identifier.Parent switch
    {
        MemberAccessExpressionSyntax m when m.Name == identifier => m.Expression is ThisExpressionSyntax or BaseExpressionSyntax,
        MemberBindingExpressionSyntax => false,
        NameColonSyntax or NameEqualsSyntax => false,
        AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax initializer } a when a.Left == identifier && initializer.IsKind(SyntaxKind.ObjectInitializerExpression) => false,
        _ => !IsTypePosition(identifier),
    };

    /// <summary>Whether an identifier stands where a type (or a namespace) is named, not a value.</summary>
    private static bool IsTypePosition(IdentifierNameSyntax identifier) => identifier.Parent switch
    {
        QualifiedNameSyntax or AliasQualifiedNameSyntax => true,
        ObjectCreationExpressionSyntax creation => creation.Type == identifier,
        CastExpressionSyntax cast => cast.Type == identifier,
        TypeOfExpressionSyntax or DefaultExpressionSyntax or SizeOfExpressionSyntax => true,
        TypeArgumentListSyntax or ArrayTypeSyntax or NullableTypeSyntax or PointerTypeSyntax or RefTypeSyntax or TupleElementSyntax => true,
        ParameterSyntax or SimpleBaseTypeSyntax or TypeConstraintSyntax or AttributeSyntax or UsingDirectiveSyntax => true,
        VariableDeclarationSyntax declaration => declaration.Type == identifier,
        DeclarationExpressionSyntax declaration => declaration.Type == identifier,
        DeclarationPatternSyntax or TypePatternSyntax or RecursivePatternSyntax => true,
        ForEachStatementSyntax forEach => forEach.Type == identifier,
        CatchDeclarationSyntax => true,
        MethodDeclarationSyntax method => method.ReturnType == identifier,
        LocalFunctionStatementSyntax function => function.ReturnType == identifier,
        BasePropertyDeclarationSyntax property => property.Type == identifier,
        BinaryExpressionSyntax binary => binary.IsKind(SyntaxKind.AsExpression) && binary.Right == identifier,
        _ => false,
    };

    /// <summary>
    ///  A node's text with the given locals named as fields are (<c>label1.Text</c> as <c>this.label1.Text</c>): the form
    ///  code has outside the file (the clipboard), which the writer turns back for the file it writes into.
    /// </summary>
    public static string Qualify(SyntaxNode node, IReadOnlySet<string> locals)
    {
        string text = node.ToString();
        if (locals.Count == 0)
        {
            return text;
        }

        foreach (IdentifierNameSyntax identifier in node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Where(i => locals.Contains(i.Identifier.Text)).OrderByDescending(i => i.SpanStart))
        {
            if (IsReference(identifier) && identifier.Parent is not MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax })
            {
                text = text.Insert(identifier.SpanStart - node.SpanStart, "this.");
            }
        }

        return text;
    }

    /// <summary>Parses a .Designer.cs file.</summary>
    /// <exception cref="FormatException">No class with an InitializeComponent method.</exception>
    public static DesignerCode Parse(string text) => Parse(text, null);

    /// <summary>Parses a .Designer.cs file of a class that inherits the components named (<see cref="InheritedNames"/>).</summary>
    /// <exception cref="FormatException">No class with an InitializeComponent method.</exception>
    public static DesignerCode Parse(string text, IReadOnlySet<string>? inheritedNames)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Latest));
        BaseMethodDeclarationSyntax method = tree.GetCompilationUnitRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .FirstOrDefault(m => m.Identifier.Text == "InitializeComponent" && m.ParameterList.Parameters.Count == 0 && m.Body is not null)
            ?? (BaseMethodDeclarationSyntax?)DesignConstructor(tree)
            ?? throw new FormatException("The file has no InitializeComponent method.");
        ClassDeclarationSyntax @class = method.Ancestors().OfType<ClassDeclarationSyntax>().First();
        DesignerCode code = new(text, tree, @class, method) { InheritedNames = inheritedNames is null ? new HashSet<string>() : new HashSet<string>(inheritedNames, StringComparer.Ordinal) };
        code.Analyze();
        return code;
    }

    /// <summary>
    ///  For a file without InitializeComponent: the parameterless instance constructor, with a body, of its first
    ///  class with a base type; null when there is none.
    /// </summary>
    private static ConstructorDeclarationSyntax? DesignConstructor(SyntaxTree tree)
        => tree.GetCompilationUnitRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Parent is not ClassDeclarationSyntax && c.BaseList is not null)
            .Select(c => c.Members.OfType<ConstructorDeclarationSyntax>().FirstOrDefault(m => m.ParameterList.Parameters.Count == 0 && m.Body is not null && !m.Modifiers.Any(SyntaxKind.StaticKeyword)))
            .FirstOrDefault(c => c is not null);

    /// <summary>A constructor's statement's section: its component's, the root's for <c>this</c>.</summary>
    private string? SectionFor(string? component)
        => component is null ? null : component == "this" ? ClassName : component.Split('.')[0];

    /// <summary>
    ///  What removing an initializer's element removes: the element and the separator after it, or for the last
    ///  one the separator before it, so that the rest of the initializer stays as it is written.
    /// </summary>
    private static TextSpan ElementSpan(InitializerExpressionSyntax initializer, ExpressionSyntax element)
    {
        SeparatedSyntaxList<ExpressionSyntax> items = initializer.Expressions;
        int index = items.IndexOf(element);
        return index < items.Count - 1 ? TextSpan.FromBounds(element.SpanStart, items[index + 1].SpanStart)
            : index > 0 ? TextSpan.FromBounds(items.GetSeparator(index - 1).SpanStart, element.Span.End)
            : element.Span;
    }

    /// <summary>The span of the whole lines a node covers, newline included (what a deletion removes).</summary>
    public TextSpan LineSpanOf(SyntaxNode node)
    {
        SourceText source = Tree.GetText();
        TextLine first = source.Lines.GetLineFromPosition(node.SpanStart);
        TextLine last = source.Lines.GetLineFromPosition(node.Span.End);
        return TextSpan.FromBounds(first.Start, last.EndIncludingLineBreak);
    }

    /// <summary>The indentation of the line a node starts on.</summary>
    public string IndentOf(SyntaxNode node)
    {
        TextLine line = Tree.GetText().Lines.GetLineFromPosition(node.SpanStart);
        string text = line.ToString();
        return text[..(text.Length - text.TrimStart().Length)];
    }

    private void Analyze()
    {
        HashSet<string> fieldNames = new(StringComparer.Ordinal);
        List<DesignerField> fields = [];
        foreach (FieldDeclarationSyntax field in Class.Members.OfType<FieldDeclarationSyntax>())
        {
            foreach (VariableDeclaratorSyntax variable in field.Declaration.Variables)
            {
                fieldNames.Add(variable.Identifier.Text);
                fields.Add(new DesignerField(variable.Identifier.Text, field.Declaration.Type.ToString(), field, LineSpanOf(field)));
            }
        }

        Fields = fields;
        List<SectionHeader> sections = [];
        List<DesignerStatement> statements = [];
        string? block = null;
        int index = 0;

        // The components a statement can name: the fields, and the sections' names, which also name the components a
        // base class created (an inherited form's file has a section for each one it changes, and no field);
        // and the base class's components the loader found, for a statement outside such a section.
        HashSet<string> components = new(fieldNames, StringComparer.Ordinal);
        components.UnionWith(InheritedNames.Where(n => n != ClassName));
        // What a second header before one statement may name (see SectionHeaders): a field, a base class's component, a
        // local of the method, the class.
        HashSet<string> known = new(components, StringComparer.Ordinal) { ClassName };
        known.UnionWith(InitializeComponent.Body!.Statements.OfType<LocalDeclarationStatementSyntax>().SelectMany(l => l.Declaration.Variables).Select(v => v.Identifier.Text));
        foreach (StatementSyntax statement in InitializeComponent.Body!.Statements)
        {
            components.UnionWith(SectionHeaders(statement, known).Select(h => h.Name).Where(n => n != ClassName));
        }

        // A name that is neither a component nor a local is the class's own member: Text = "...", Controls.Add(x),
        // SuspendLayout(). A constructor writes them so, and so does InitializeComponent in the style of Visual
        // Studio 2022 and later and of dotnet new winforms, without this..
        HashSet<string> own = new(components.Concat(InitializeComponent.Body!.Statements.OfType<LocalDeclarationStatementSyntax>().SelectMany(l => l.Declaration.Variables).Select(v => v.Identifier.Text)), StringComparer.Ordinal);
        foreach (StatementSyntax statement in InitializeComponent.Body!.Statements)
        {
            // Several headers before one statement: the last one heads it, the others are sections left empty.
            foreach (SectionHeader header in SectionHeaders(statement, known))
            {
                block = header.Name;
                sections.Add(header);
            }

            DesignerStatement classified = Classify(index++, statement, components, block, own);
            if (InConstructor)
            {
                // A constructor has no section headers: a statement is in its component's section, where the
                // editor looks for it and puts the next one.
                classified = classified with { Block = SectionFor(classified.Component) };
            }

            statements.Add(classified);

            // The values an object initializer of a constructor sets (new Button { Text = "Save" }): statements of the component
            // too, each its element.
            if (InConstructor && classified is { Kind: StatementKind.Local or StatementKind.Create, Component: { } created, Value: BaseObjectCreationExpressionSyntax { Initializer: { } initializer } }
                && initializer.IsKind(SyntaxKind.ObjectInitializerExpression))
            {
                foreach (AssignmentExpressionSyntax element in initializer.Expressions.OfType<AssignmentExpressionSyntax>())
                {
                    if (element.IsKind(SyntaxKind.SimpleAssignmentExpression) && element.Left is IdentifierNameSyntax property && element.Right is not InitializerExpressionSyntax)
                    {
                        statements.Add(new DesignerStatement(index++, StatementKind.Assign, statement, classified.LineSpan, created, property.Identifier.Text, element.Right, classified.Block) { Element = element, RemovalSpan = ElementSpan(initializer, element) });
                    }
                }
            }
        }

        Sections = sections;
        Statements = statements;
        Locals = [.. statements.Where(s => s.Kind == StatementKind.Local).Select(s => new DesignerLocal(s.Component!, ((LocalDeclarationStatementSyntax)s.Node).Declaration.Type.ToString(), s))];
        _localNames = new(Locals.Select(l => l.Name), StringComparer.Ordinal);
        _fieldNames = fieldNames;

        // Every name the method declares, wherever: none of them is free for a new component.
        _methodNames = new(StringComparer.Ordinal);
        foreach (SyntaxNode node in InitializeComponent.Body!.DescendantNodes())
        {
            SyntaxToken? declared = node switch
            {
                VariableDeclaratorSyntax variable => variable.Identifier,
                SingleVariableDesignationSyntax designation => designation.Identifier,
                ForEachStatementSyntax forEach => forEach.Identifier,
                ParameterSyntax parameter => parameter.Identifier,
                CatchDeclarationSyntax @catch => @catch.Identifier,
                LocalFunctionStatementSyntax function => function.Identifier,
                _ => null,
            };
            if (declared is { } token && !token.IsKind(SyntaxKind.None))
            {
                _methodNames.Add(token.Text);
            }
        }
    }

    /// <summary>
    ///  The section headers in a statement's leading comments, in order: three <c>//</c> lines on consecutive lines, the
    ///  middle one a name. The first one is a header whatever it names (a section of a base class's component names
    ///  nothing this file declares). A later one before the same statement is a header only when it names
    ///  something of <paramref name="known"/>: the section before it was left empty. Any other comment of that shape
    ///  after a header is the user's (a one-word remark between two empty comment lines) and heads nothing, as before
    ///  D-340. So without the base class's names (<see cref="InheritedNames"/>) an emptied section directly before the
    ///  section of another base class's component still takes that one's statements.
    /// </summary>
    private List<SectionHeader> SectionHeaders(StatementSyntax statement, HashSet<string> known)
    {
        List<SectionHeader> headers = [];
        List<SyntaxTrivia> comments = [.. statement.GetLeadingTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia))];
        SourceText source = Tree.GetText();
        int Line(SyntaxTrivia comment) => source.Lines.GetLineFromPosition(comment.SpanStart).LineNumber;
        for (int i = 0; i + 2 < comments.Count; i++)
        {
            string top = comments[i].ToString()[2..].Trim();
            string name = comments[i + 1].ToString()[2..].Trim();
            string bottom = comments[i + 2].ToString()[2..].Trim();
            if (top.Length == 0 && bottom.Length == 0 && name.Length > 0 && SyntaxFacts.IsValidIdentifier(name)
                && Line(comments[i + 1]) == Line(comments[i]) + 1 && Line(comments[i + 2]) == Line(comments[i]) + 2
                && (headers.Count == 0 || known.Contains(name)))
            {
                int start = source.Lines.GetLineFromPosition(comments[i].SpanStart).Start;
                int end = source.Lines.GetLineFromPosition(comments[i + 2].Span.End).EndIncludingLineBreak;
                headers.Add(new SectionHeader(name, TextSpan.FromBounds(start, end)));

                // The header's last line is not the next one's first.
                i += 2;
            }
        }

        return headers;
    }

    private DesignerStatement Classify(int index, StatementSyntax statement, HashSet<string> fields, string? block, HashSet<string> own)
    {
        TextSpan line = LineSpanOf(statement);
        DesignerStatement Make(StatementKind kind, string? component = null, string? member = null, ExpressionSyntax? value = null)
            => new(index, kind, statement, line, component, member, value, block);

        // A bare name that is not a component or a local is the class's member.
        (string Component, string? Member)? Of(ExpressionSyntax expression)
            => Target(expression, fields) is { } target && target.Component != "this" && !own.Contains(target.Component)
                ? ("this", target.Member is null ? target.Component : $"{target.Component}.{target.Member}")
                : Target(expression, fields);

        if (statement is LocalDeclarationStatementSyntax local && local.Declaration.Variables.Count == 1)
        {
            VariableDeclaratorSyntax variable = local.Declaration.Variables[0];
            return Make(StatementKind.Local, variable.Identifier.Text, null, variable.Initializer?.Value);
        }

        if (statement is not ExpressionStatementSyntax { Expression: var expression })
        {
            return Make(StatementKind.Unknown);
        }

        switch (expression)
        {
            case AssignmentExpressionSyntax assignment when Of(assignment.Left) is { } target:
                return assignment.Kind() switch
                {
                    SyntaxKind.SimpleAssignmentExpression when target.Member is null && assignment.Right is BaseObjectCreationExpressionSyntax
                        => Make(StatementKind.Create, target.Component, null, assignment.Right),
                    SyntaxKind.SimpleAssignmentExpression when target.Member is not null => Make(StatementKind.Assign, target.Component, target.Member, assignment.Right),
                    // A lambda handler (a constructor's) is code, kept as written and never run here.
                    SyntaxKind.AddAssignmentExpression when target.Member is not null && assignment.Right is AnonymousFunctionExpressionSyntax => Make(StatementKind.Unknown),
                    SyntaxKind.AddAssignmentExpression when target.Member is not null => Make(StatementKind.AttachEvent, target.Component, target.Member, assignment.Right),
                    SyntaxKind.SubtractAssignmentExpression when target.Member is not null => Make(StatementKind.DetachEvent, target.Component, target.Member, assignment.Right),
                    _ => Make(StatementKind.Unknown),
                };
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax call } when Of(call) is { Member: not null } target:
                return Make(StatementKind.Call, target.Component, target.Member);
            case InvocationExpressionSyntax { Expression: IdentifierNameSyntax method }:
                return Make(StatementKind.Call, "this", method.Identifier.Text);
            default:
                return Make(StatementKind.Unknown);
        }
    }

    /// <summary>Splits <c>this.f.A.B</c> into the field and the member path (casts and parentheses unwrapped).</summary>
    internal static (string Component, string? Member)? Target(ExpressionSyntax expression, IReadOnlySet<string> fields)
    {
        List<string> parts;
        try
        {
            parts = ExpressionEvaluator.SplitName(Unwrap(expression));
        }
        catch (EvaluationException)
        {
            return null;
        }

        string? Join(int from) => parts.Count > from ? string.Join('.', parts.Skip(from)) : null;
        if (parts[0] == "this")
        {
            return parts.Count > 1 && fields.Contains(parts[1]) ? (parts[1], Join(2)) : ("this", Join(1));
        }

        return (parts[0], Join(1));
    }

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        // ((System.ComponentModel.ISupportInitialize)(this.x)).BeginInit()
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax p:
                    expression = p.Expression;
                    break;
                case CastExpressionSyntax c:
                    expression = c.Expression;
                    break;
                case MemberAccessExpressionSyntax m when m.Expression is ParenthesizedExpressionSyntax or CastExpressionSyntax:
                    return SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, Unwrap(m.Expression), m.Name);
                default:
                    return expression;
            }
        }
    }
}
