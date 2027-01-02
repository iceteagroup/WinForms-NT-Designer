// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Serialization;

/// <summary>A component to add: its properties as C# expressions (see <see cref="CodeValueWriter"/>), sorted on write.</summary>
public sealed record NewComponent(string Name, string TypeName, string? Parent, IReadOnlyList<(string Property, string Code)> Properties, string? ConstructorArguments = null, bool IsControl = true)
{
    /// <summary>Other statements of the component's section, written after its properties, without indentation (pasted collections: <c>this.x.Items.AddRange(...);</c>).</summary>
    public IReadOnlyList<string> Statements { get; init; } = [];

    /// <summary>Whether the control goes behind its new siblings (pasting keeps the copied z-order) instead of in front.</summary>
    public bool AtBack { get; init; }

    /// <summary>Whether the type implements ISupportInitialize: its BeginInit and EndInit calls are written, as Visual Studio does.</summary>
    public bool SupportsInitialize { get; init; }

    /// <summary>Whether the component has no field (GenerateMember False): it is declared as a local of InitializeComponent.</summary>
    public bool IsLocal { get; init; }

    /// <summary>
    ///  For a component of a Localizable form: the first, by name, of its properties that the .resx holds. Its
    ///  <c>resources.ApplyResources</c> call (one of <see cref="Statements"/>) is written where that property's
    ///  statement would be, as is usual; null puts it first.
    /// </summary>
    public string? ApplyResourcesAt { get; init; }

    /// <summary>
    ///  The locals of InitializeComponent that are values the component's statements name (a list view's groups, the
    ///  items of a list of plain objects, a cell style): declared with it, each one's statements written in the
    ///  component's section before the first statement that names it.
    /// </summary>
    public IReadOnlyList<NewLocal> Locals { get; init; } = [];
}

/// <summary>
///  A value that is a local of InitializeComponent, added with the component whose statements name it
///  (<see cref="NewComponent.Locals"/>): its declaration (<c>TypeName Name = CreationCode;</c>) and its own
///  statements, without indentation (<c>name.Header = "...";</c>).
/// </summary>
public sealed record NewLocal(string Name, string TypeName, string CreationCode, IReadOnlyList<string> Statements);

/// <summary>
///  An item of a collection that is written as a local of InitializeComponent: a plain object, as Visual
///  Studio writes one. <paramref name="Name"/> is the local it has in the file now (kept), or null for a new item;
///  <paramref name="CreationCode"/> the expression that creates it; <paramref name="Properties"/> the properties set
///  on it after that, as C# expressions.
/// </summary>
public sealed record LocalItem(string? Name, string TypeName, string CreationCode, IReadOnlyList<(string Property, string Code)> Properties)
{
    /// <summary>
    ///  Whether an item that keeps its local keeps the expression that creates it as the file has it, whatever
    ///  <see cref="LocalItem.CreationCode"/> says: for an item whose creation says nothing the properties do not say
    ///  (a parameterless constructor), so that a constructor call or an initializer written by hand stays.
    /// </summary>
    public bool KeepCreation { get; init; }
}

/// <summary>
///  An item of a tree of plain objects written as locals, as Visual Studio writes a tree view's nodes: each one a local
///  created by <see cref="CreationCode"/>, where <see cref="ChildrenToken"/> stands for the array of its children's
///  locals (declared before it), with its other properties set before the collection's statement.
/// </summary>
public sealed record TreeLocal(string TypeName, string CreationCode, IReadOnlyList<(string Property, string Code)> Properties, IReadOnlyList<TreeLocal> Children)
{
    /// <summary>Where the children's array goes in <see cref="CreationCode"/>.</summary>
    public const string ChildrenToken = "\u0001children\u0001";
}

/// <summary>
///  Changes a .Designer.cs file the way the designer saves: every operation is the smallest text edit that expresses
///  it, everything else keeps its exact text. Statements are placed
///  as Visual Studio places them: a component's statements in its <c>// name</c> section, sorted by member, event
///  hookups last; new sections before the root's. Each operation returns the edits it made, in order (each edit's
///  offsets refer to the text after the previous ones), and leaves <see cref="Text"/> and <see cref="Code"/> updated.
///  A component that is a local of InitializeComponent (GenerateMember False) is named without <c>this.</c>:
///  every statement is written through <see cref="Access"/> and <see cref="Ref"/>, and the code the callers give
///  (values, items, bindings, which name every component as <c>this.name</c>) goes through <see cref="Localize"/>.
/// </summary>
public sealed partial class DesignerCodeEditor
{
    public DesignerCodeEditor(string text)
    {
        Code = DesignerCode.Parse(text);
        _shortNamespaces = [.. s_shortenable.Where(ns => WritesShort(text, ns))];
        // An InitializeComponent whose statements name the members without this. (today's templates): new code is
        // written so too. A form built in its constructor keeps the designer's own style.
        _unqualified = !Code.InConstructor && Code.Statements.Count > 0 && !Code.Statements.Any(s => s.Node.ToString().Contains("this.", StringComparison.Ordinal));
    }

    /// <summary>Whether the file writes its statements without <c>this.</c> (<c>ClientSize = ...</c>), as new code is then.</summary>
    private readonly bool _unqualified;

    /// <summary>New code without <c>this.</c> before a member (outside string literals), for a file that writes none.</summary>
    private static string Unqualify(string code)
    {
        if (!code.Contains("this.", StringComparison.Ordinal))
        {
            return code;
        }

        System.Text.StringBuilder result = new(code.Length);
        int i = 0;
        while (i < code.Length)
        {
            char c = code[i];
            if (c == '"' || (c == '@' && i + 1 < code.Length && code[i + 1] == '"') || c == '\'')
            {
                // A literal is copied as it is.
                bool verbatim = c == '@';
                char quote = verbatim ? '"' : c;
                int start = i;
                i += verbatim ? 2 : 1;
                while (i < code.Length)
                {
                    if (!verbatim && code[i] == '\\')
                    {
                        i += 2;
                        continue;
                    }

                    if (code[i] == quote)
                    {
                        if (verbatim && i + 1 < code.Length && code[i + 1] == '"')
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        break;
                    }

                    i++;
                }

                result.Append(code, start, Math.Min(i, code.Length) - start);
                continue;
            }

            bool boundary = i == 0 || !(char.IsLetterOrDigit(code[i - 1]) || code[i - 1] is '_' or '.' or '@');
            if (boundary && string.CompareOrdinal(code, i, "this.", 0, 5) == 0 && i + 5 < code.Length && (char.IsLetter(code[i + 5]) || code[i + 5] is '_' or '@'))
            {
                i += 5;
                continue;
            }

            result.Append(c);
            i++;
        }

        return result.ToString();
    }

    /// <summary>The namespaces whose types new code names bare, as the file does.</summary>
    private readonly string[] _shortNamespaces;

    private static readonly string[] s_shortenable = ["System.Windows.Forms", "System.Drawing"];

    /// <summary>Names another implicit using also has (System.Threading.Timer): kept in full, as Visual Studio writes them.</summary>
    private static readonly string[] s_ambiguous = ["Timer"];

    /// <summary>The namespaces inside those two: a name in one keeps its full name.</summary>
    private static readonly string[] s_subNamespaces = ["Layout", "VisualStyles", "Design", "Drawing2D", "Imaging", "Text", "Printing", "PropertyGridInternal", "ComponentModel"];

    /// <summary>
    ///  Whether the file names the types of <paramref name="ns"/> without it (the style of today's templates, with
    ///  implicit usings): it has a <c>using</c> of it, or it creates components by bare type names.
    /// </summary>
    private static bool WritesShort(string text, string ns)
        => text.Contains($"using {ns};", StringComparison.Ordinal)
            || System.Text.RegularExpressions.Regex.IsMatch(text, @"=\s*new\s+[A-Z][A-Za-z0-9_]*\s*\(");

    /// <summary>New code with the file's naming style: <c>System.Drawing.Point</c> as <c>Point</c> in a file that writes short names (outside string literals).</summary>
    private string Shorten(string code)
    {
        if (_shortNamespaces.Length == 0 || !_shortNamespaces.Any(ns => code.Contains(ns, StringComparison.Ordinal)))
        {
            return code;
        }

        System.Text.StringBuilder result = new(code.Length);
        int i = 0;
        while (i < code.Length)
        {
            char c = code[i];
            if (c == '"' || (c == '@' && i + 1 < code.Length && code[i + 1] == '"') || c == '\'')
            {
                // A literal is copied as it is.
                bool verbatim = c == '@';
                char quote = verbatim ? '"' : c;
                int start = i;
                i += verbatim ? 2 : 1;
                while (i < code.Length)
                {
                    if (!verbatim && code[i] == '\\')
                    {
                        i += 2;
                        continue;
                    }

                    if (code[i] == quote)
                    {
                        if (verbatim && i + 1 < code.Length && code[i + 1] == '"')
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        break;
                    }

                    i++;
                }

                result.Append(code, start, Math.Min(i, code.Length) - start);
                continue;
            }

            string? matched = null;
            bool boundary = i == 0 || !(char.IsLetterOrDigit(code[i - 1]) || code[i - 1] is '_' or '.' or ':');
            if (boundary)
            {
                foreach (string ns in _shortNamespaces)
                {
                    foreach (string prefix in new[] { "global::" + ns + ".", ns + "." })
                    {
                        if (string.CompareOrdinal(code, i, prefix, 0, prefix.Length) == 0 && i + prefix.Length < code.Length && char.IsUpper(code[i + prefix.Length])
                            && !s_ambiguous.Any(name => string.CompareOrdinal(code, i + prefix.Length, name, 0, name.Length) == 0
                                && (i + prefix.Length + name.Length == code.Length || !char.IsLetterOrDigit(code[i + prefix.Length + name.Length])))
                            && !s_subNamespaces.Any(sub => string.CompareOrdinal(code, i + prefix.Length, sub + ".", 0, sub.Length + 1) == 0))
                        {
                            matched = prefix;
                            break;
                        }
                    }

                    if (matched is not null)
                    {
                        break;
                    }
                }
            }

            if (matched is not null)
            {
                i += matched.Length;
                continue;
            }

            result.Append(c);
            i++;
        }

        return result.ToString();
    }

    public DesignerCode Code { get; private set; }

    /// <summary>How the code this editor adds or rewrites is written (<see cref="DesignerCodeStyle.Classic"/> by default).</summary>
    public DesignerCodeStyle Style { get; set; } = DesignerCodeStyle.Classic;

    /// <summary>
    ///  Resolves a type name as the file writes it (<c>System.Windows.Forms.Button</c>), null giving the type of the
    ///  designed class's root (its base class): what tells <see cref="DesignerCodeStyle.TargetTypedNew"/> whether a
    ///  property's value can be <c>new(...)</c>, and <see cref="DesignerCodeStyle.CollectionExpressions"/> whether an
    ///  <c>AddRange</c> can take <c>[...]</c>. Without it, values and lists keep their types written.
    /// </summary>
    public Func<string?, Type?>? Types { get; set; }

    /// <summary>The type of a member path of a component (<c>this</c>, a field, a local), or null when it is not known.</summary>
    private Type? MemberTypeOf(string target, string member)
    {
        if (Types is null)
        {
            return null;
        }

        string? typeName = target == "this" ? null
            : Code.Fields.FirstOrDefault(f => f.Name == target)?.TypeName ?? Code.Locals.FirstOrDefault(l => l.Name == target)?.TypeName;
        if (target != "this" && typeName is null or "var")
        {
            return null;
        }

        return Types(typeName) is { } owner ? DesignerCodeStyle.MemberType(owner, member) : null;
    }

    /// <summary>
    ///  A value as the style writes it for a member of type <paramref name="memberType"/>: <c>new T(...)</c> of exactly
    ///  that type becomes <c>new(...)</c> (with its initializer, if any); any other value stays as it is.
    /// </summary>
    private string TargetTyped(Type? memberType, string valueCode)
    {
        if (!Style.TargetTypedNew || memberType is null || Types is null
            || SyntaxFactory.ParseExpression(valueCode) is not ObjectCreationExpressionSyntax creation || creation.ContainsDiagnostics
            || Types(creation.Type.ToString()) != memberType)
        {
            return valueCode;
        }

        return ImplicitNew(creation);
    }

    /// <summary>A creation of the type <paramref name="typeName"/> as written (<c>new T(...)</c>) as the style writes it for a declaration of that type.</summary>
    private string TargetTyped(string typeName, string creationCode)
    {
        if (!Style.TargetTypedNew || SyntaxFactory.ParseExpression(creationCode) is not ObjectCreationExpressionSyntax creation || creation.ContainsDiagnostics
            || !SyntaxFactory.AreEquivalent(creation.Type, SyntaxFactory.ParseTypeName(typeName)))
        {
            return creationCode;
        }

        return ImplicitNew(creation);
    }

    /// <summary>The type of a member of a value of the type <paramref name="typeName"/> (a cell style's <c>BackColor</c>), or null.</summary>
    private Type? LocalMemberType(string typeName, string member)
        => Types?.Invoke(typeName) is { } type ? DesignerCodeStyle.MemberType(type, member) : null;

    /// <summary><c>new T(a, b) { ... }</c> as <c>new(a, b) { ... }</c>.</summary>
    private static string ImplicitNew(ObjectCreationExpressionSyntax creation)
        => $"new({creation.ArgumentList?.Arguments.ToFullString()}){(creation.Initializer is { } initializer ? " " + initializer.ToFullString().Trim() : "")}";

    /// <summary>
    ///  Whether a new <c>AddRange</c> of a collection takes its items as <c>[ ... ]</c> (<see cref="DesignerCodeStyle.CollectionExpressions"/>):
    ///  when the collection's type is known and no other overload could take it; else <c>new T[] { ... }</c>.
    /// </summary>
    private bool TakesCollectionExpression(string target, string member)
        => Style.CollectionExpressions && MemberTypeOf(target, member) is { } collection && DesignerCodeStyle.AddRangeTakesCollectionExpression(collection);

    /// <summary>
    ///  The names of the components the designed class inherits, given by whoever loaded the design: a base
    ///  class's field has no declaration in this file, so a local of that name does not stand for the component
    ///  (the statements keep naming the field, <c>this.name</c>), and a statement on one is that component's wherever
    ///  it stands (<see cref="DesignerCode.InheritedNames"/>). Kept across the editor's re-parses.
    /// </summary>
    public IReadOnlySet<string> InheritedNames
    {
        get => _inheritedNames;
        set
        {
            _inheritedNames = value;
            Code = Code.WithInheritedNames(value);
        }
    }

    private IReadOnlySet<string> _inheritedNames = new HashSet<string>();

    /// <summary>The locals of a batch being added (<see cref="AddComponents"/>): named bare before their declaration is written.</summary>
    private HashSet<string> _pendingLocals = [];

    /// <summary>
    ///  Whether code names the component <paramref name="name"/> bare: a local of InitializeComponent that is
    ///  neither a field of this file nor a component of the base class.
    /// </summary>
    public bool IsLocal(string name) => (Code.IsLocal(name) || _pendingLocals.Contains(name)) && !InheritedNames.Contains(name);

    public string Text => Code.Text;

    private string NewLine => Code.NewLine;

    /// <summary>
    ///  Sets <c>component.property = valueCode;</c>: replaces the value of an existing statement, or inserts one.
    ///  In a Localizable form the server writes a component's localizable values to the .resx instead (ResxData).
    /// </summary>
    public IReadOnlyList<TextEdit> SetProperty(string component, string property, string valueCode)
    {
        (component, property) = OfPart(component, property);
        string target = Normalize(component);
        string classic = Localize(valueCode);
        valueCode = TargetTyped(MemberTypeOf(target, property), classic);
        if (Find(StatementKind.Assign, target, property) is { } existing)
        {
            // Same tokens (whitespace and line breaks aside, e.g. Visual Studio's multi-line decimal arrays), in either
            // style (new Point(1, 2) or new(1, 2)): nothing to do.
            if (SyntaxFactory.ParseExpression(valueCode).IsEquivalentTo(existing.Value!, topLevel: false)
                || SyntaxFactory.ParseExpression(classic).IsEquivalentTo(existing.Value!, topLevel: false))
            {
                return [];
            }

            string? before = LocalNamed(existing.Value);
            return [Apply(new TextEdit(existing.Value!.SpanStart, existing.Value.Span.End, valueCode)), .. DropUnusedLocal(before)];
        }

        // A constructor's component created with an object initializer: the value is a new element of it.
        if (Code.InConstructor && !property.Contains('.', StringComparison.Ordinal) && InitializerOf(target) is { } initializer)
        {
            return [Apply(AddElement(initializer, $"{property} = {valueCode}"))];
        }

        return [InsertSorted(target, property, $"{Access(target, property)} = {valueCode};")];
    }

    /// <summary>The object initializer of a component's creation (<c>new Button { ... }</c>), or null.</summary>
    private InitializerExpressionSyntax? InitializerOf(string component)
        => Code.Statements.FirstOrDefault(s => s.Element is null && s.Kind is StatementKind.Create or StatementKind.Local && s.Component == component)?.Value
            is BaseObjectCreationExpressionSyntax { Initializer: { } initializer } && initializer.IsKind(SyntaxKind.ObjectInitializerExpression) ? initializer : null;

    /// <summary>
    ///  An element added at the end of an object initializer, written as its others are: on a line of its own when the
    ///  last one is, else after it on the same line (<c>{ Text = "Save", Size = ... }</c>).
    /// </summary>
    private TextEdit AddElement(InitializerExpressionSyntax initializer, string element)
    {
        SeparatedSyntaxList<ExpressionSyntax> items = initializer.Expressions;
        if (items.Count == 0)
        {
            return new TextEdit(initializer.OpenBraceToken.Span.End, initializer.CloseBraceToken.SpanStart, $" {element} ");
        }

        ExpressionSyntax last = items[^1];
        bool trailing = items.SeparatorCount == items.Count;
        int end = trailing ? items.GetSeparator(items.Count - 1).Span.End : last.Span.End;
        string text = Code.Text;
        int lineStart = text.LastIndexOf('\n', Math.Max(0, last.SpanStart - 1)) + 1;
        string before = text[lineStart..last.SpanStart];
        string separator = string.IsNullOrWhiteSpace(before) ? NewLine + before : " ";
        return new TextEdit(end, end, trailing ? $"{separator}{element}," : $",{separator}{element}");
    }

    /// <summary>Removes <c>component.property = ...;</c> (the property returns to its default).</summary>
    public IReadOnlyList<TextEdit> ResetProperty(string component, string property)
    {
        (component, property) = OfPart(component, property);
        if (Find(StatementKind.Assign, Normalize(component), property) is not { } existing)
        {
            return [];
        }

        string? before = LocalNamed(existing.Value);
        return [.. Pruned([Delete(existing.RemovalSpan)]), .. DropUnusedLocal(before)];
    }

    /// <summary>
    ///  Sets <c>component.property</c> to a value written as a local of InitializeComponent, as Visual Studio writes a
    ///  value whose creation does not give its content (a cell style): the local's declaration
    ///  (<c>TypeName name = creation;</c>, with the other locals), its properties set right before the assignment, and
    ///  <c>this.dataGridView1.DefaultCellStyle = dataGridViewCellStyle1;</c>. The local the property names already keeps
    ///  its name (its properties are written again); a new one is <paramref name="baseName"/> and the first free number.
    /// </summary>
    /// <returns>The local's name.</returns>
    public string SetPropertyLocal(string component, string property, LocalItem value, string baseName)
    {
        (string owner, string member) = OfPart(component, property);
        string target = Normalize(owner);
        string? name = Find(StatementKind.Assign, target, member) is { } assigned && LocalNamed(assigned.Value) is { } named
            && Code.Statements.Count(s => s.Kind == StatementKind.Assign && LocalNamed(s.Value) == named) == 1 ? named : null;
        if (name is not null)
        {
            // What was set on it is written again below.
            ApplyAll(Code.Statements.Where(s => s.Kind == StatementKind.Assign && s.Component == name).Select(s => new TextEdit(s.RemovalSpan.Start, s.RemovalSpan.End, "")));
        }
        else
        {
            name = Enumerable.Range(1, int.MaxValue).Select(n => baseName + n)
                .First(n => !Code.Declares(n) && !InheritedNames.Contains(n) && n != "components" && !Code.Locals.Any(l => l.Name == n));

            // First in InitializeComponent, after the locals of its kind already there, as Visual Studio declares them.
            int first = FirstStatementPosition();
            int position = Code.Locals.Where(l => l.TypeName == value.TypeName && l.Statement.LineSpan.Start <= first + 1
                    || l.TypeName == value.TypeName && !Code.Statements.Any(c => c.Kind == StatementKind.Create && c.LineSpan.Start < l.Statement.LineSpan.Start))
                .Select(l => (int?)l.Statement.LineSpan.End).Max() ?? first;
            Apply(new TextEdit(position, position, $"{StatementIndent()}{value.TypeName} {name} = {TargetTyped(value.TypeName, Localize(value.CreationCode))};{NewLine}"));
        }

        SetProperty(component, property, name);
        System.Text.StringBuilder properties = new();
        foreach ((string set, string code) in value.Properties.OrderBy(p => p.Property, StringComparer.OrdinalIgnoreCase))
        {
            properties.Append(StatementIndent()).Append(name).Append('.').Append(set).Append(" = ").Append(TargetTyped(LocalMemberType(value.TypeName, set), Localize(code))).Append(';').Append(NewLine);
        }

        if (properties.Length > 0 && Find(StatementKind.Assign, target, member) is { } assignment)
        {
            Apply(new TextEdit(assignment.LineSpan.Start, assignment.LineSpan.Start, properties.ToString()));
        }

        return name;
    }

    /// <summary>The local of InitializeComponent an expression is (<c>dataGridViewCellStyle1</c>), or null.</summary>
    private string? LocalNamed(ExpressionSyntax? value)
        => value is IdentifierNameSyntax identifier && Code.Locals.Any(l => l.Name == identifier.Identifier.Text) ? identifier.Identifier.Text : null;

    /// <summary>A local that nothing names any more but its own statements (a cell style no property is set to): removed with them.</summary>
    private IReadOnlyList<TextEdit> DropUnusedLocal(string? local)
        => local is not null && Code.Locals.Any(l => l.Name == local) && !Code.Statements.Any(s => s.Component != local && References(s.Node, local))
            ? RemoveComponent(local)
            : [];

    /// <summary>
    ///  After statements were removed: an inherited component's section that has none left loses its header too.
    ///  Such a section exists only for what this file changes of the base class's component; left empty, its header
    ///  would stand before the next section's and read as a part of it. The form's own components keep their sections.
    ///  Every such header goes, not only the one this operation emptied: a file that came with an empty section of a
    ///  base class's component (left by an earlier version, or by hand) loses it at the first removal of a statement.
    /// </summary>
    private IReadOnlyList<TextEdit> Pruned(IReadOnlyList<TextEdit> edits)
    {
        if (_inheritedNames.Count == 0 || edits.Count == 0)
        {
            return edits;
        }

        List<TextEdit>? all = null;
        while (Code.Sections.FirstOrDefault(h => _inheritedNames.Contains(h.Name) && !Code.Statements.Any(s => s.Block == h.Name)) is { } empty)
        {
            (all ??= [.. edits]).Add(Delete(empty.LineSpan));
        }

        return all ?? edits;
    }

    /// <summary>
    ///  A part's member as its component's (<c>splitContainer1.Panel1</c>, <c>BackColor</c> is <c>splitContainer1</c>,
    ///  <c>Panel1.BackColor</c>): the statement is written <c>this.splitContainer1.Panel1.BackColor = ...;</c>, in the
    ///  component's section.
    /// </summary>
    private static (string Component, string Member) OfPart(string component, string member)
        => component.IndexOf('.', StringComparison.Ordinal) is var dot and > 0 ? (component[..dot], $"{component[(dot + 1)..]}.{member}") : (component, member);

    /// <summary>
    ///  Writes the items of a component's collection (<c>Items</c>) as Visual Studio does: one
    ///  <c>this.x.Items.AddRange(new object[] { ... });</c> statement, an item per line, in place of the collection's
    ///  <c>Add</c> and <c>AddRange</c> statements; no statement for an empty collection. <paramref name="itemCodes"/> are
    ///  the items as code (<c>CodeValueWriter</c>), <paramref name="elementType"/> the array's element type.
    /// </summary>
    public IReadOnlyList<TextEdit> SetCollection(string component, string member, IReadOnlyList<string> itemCodes, string elementType = "object")
    {
        (component, member) = OfPart(component, member);
        string target = Normalize(component);
        itemCodes = [.. itemCodes.Select(Localize)];
        List<DesignerStatement> existing = [.. Code.Statements.Where(s => s.Kind == StatementKind.Call && s.Component == target && (s.Member == member + ".AddRange" || s.Member == member + ".Add"))];
        string itemIndent = StatementIndent() + new string(' ', 12);

        // The array's type as the file writes it, when it has the statement (short names under its usings), and its
        // items' indentation (Visual Studio writes them at the statement's).
        if (existing.FirstOrDefault(s => s.Member == member + ".AddRange")?.Node is ExpressionStatementSyntax
            {
                Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: ArrayCreationExpressionSyntax written }] }
            })
        {
            elementType = written.Type.ElementType.ToString();
            if (written.Initializer?.Expressions.FirstOrDefault() is { } firstItem)
            {
                int at = firstItem.SpanStart;
                int lineStart = Text.LastIndexOf('\n', Math.Max(0, at - 1)) + 1;
                string before = Text[lineStart..at];
                if (before.Length > 0 && before.All(c => c is ' ' or '\t'))
                {
                    itemIndent = before;
                }
            }
        }

        string items = string.Join("," + NewLine, itemCodes.Select(code => itemIndent + code));

        // A list the file writes with [...] keeps it; one it writes as an array keeps that (a minimal diff); a new one is
        // the style's.
        bool collectionExpression = existing.FirstOrDefault(s => s.Member == member + ".AddRange")?.Node is ExpressionStatementSyntax
        {
            Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: var argument }] }
        } ? argument is CollectionExpressionSyntax && Style.CollectionExpressions : TakesCollectionExpression(target, member);
        string line = collectionExpression
            ? $"{Access(target, member + ".AddRange")}([{NewLine}{items}]);"
            : $"{Access(target, member + ".AddRange")}(new {elementType}[] {{{NewLine}{items}}});";

        // The later statements go; the first is replaced where it is (a minimal diff), or the new one is inserted in order.
        List<TextEdit> edits = [];
        foreach (DesignerStatement statement in existing.Skip(1).Reverse())
        {
            edits.Add(Delete(statement.LineSpan));
        }

        if (existing.Count > 0)
        {
            TextSpan first = existing[0].LineSpan;
            edits.Add(Apply(new TextEdit(first.Start, first.End, itemCodes.Count == 0 ? "" : $"{StatementIndent()}{line}{NewLine}")));
        }
        else if (itemCodes.Count > 0)
        {
            edits.Add(InsertSorted(target, member, line));
        }

        return edits;
    }

    /// <summary>
    ///  Writes what the designed class adds to a collection of an inherited component: the base class's code
    ///  fills the collection first, so this file holds only the items after the base's, as one
    ///  <c>this.x.Items.AddRange(new object[] { ... });</c> in the component's section (made when missing), in place of
    ///  the file's <c>Add</c> and <c>AddRange</c> statements on the collection. <paramref name="addedCodes"/> are the
    ///  added items as code, without the base's; none removes the statement, and the section's header with its last one.
    /// </summary>
    public IReadOnlyList<TextEdit> SetCollectionTail(string component, string member, IReadOnlyList<string> addedCodes, string elementType = "object")
        => Pruned(SetCollection(component, member, addedCodes, elementType));

    /// <summary>
    ///  Writes the items of a component's collection as one <c>this.x.Member.Add(item);</c> statement each, as Visual Studio
    ///  writes a table layout panel's <c>RowStyles</c> and <c>ColumnStyles</c>, in place of the collection's
    ///  <c>Add</c> and <c>AddRange</c> statements. A minimal diff: an item that stays the same is not touched, however it is
    ///  written (<c>this.</c>, namespaces, spacing; Visual Studio's .NET designer writes
    ///  <c>tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));</c>); a changed item has only its argument
    ///  replaced; new statements are written as the existing <c>Add</c> statements are.
    /// </summary>
    public IReadOnlyList<TextEdit> SetCollectionItems(string component, string member, IReadOnlyList<string> itemCodes)
    {
        (component, member) = OfPart(component, member);
        string target = Normalize(component);
        itemCodes = [.. itemCodes.Select(Localize)];
        string add = member + ".Add";
        List<DesignerStatement> existing = [.. Code.Statements.Where(s => s.Kind == StatementKind.Call && s.Component == target && (s.Member == member + ".AddRange" || s.Member == add))];
        string receiver = existing.LastOrDefault(s => s.Member == add)?.Node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax last }
            ? last.Expression.ToString()
            : Access(target, add);
        string indent = StatementIndent();

        // Each edit applies to the text the previous one left: new statements are appended after the last existing one
        // first, then the existing ones are changed (where they differ) or deleted from the last up, so the spans found
        // before stay valid.
        List<TextEdit> edits = [];
        if (itemCodes.Count > existing.Count)
        {
            string added = string.Join(NewLine + indent, itemCodes.Skip(existing.Count).Select(code => $"{receiver}({code});"));
            if (existing.Count > 0)
            {
                int end = existing[^1].LineSpan.End;
                edits.Add(Apply(new TextEdit(end, end, $"{indent}{added}{NewLine}")));
            }
            else
            {
                edits.Add(InsertSorted(target, member, added));
            }
        }

        for (int i = existing.Count - 1; i >= 0; i--)
        {
            DesignerStatement statement = existing[i];
            if (i >= itemCodes.Count)
            {
                edits.Add(Delete(statement.LineSpan));
            }
            else if (statement.Member == add && statement.Node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [var argument] } })
            {
                if (CanonicalItem(argument.Expression.ToString()) != CanonicalItem(itemCodes[i]))
                {
                    edits.Add(Apply(new TextEdit(argument.SpanStart, argument.Span.End, itemCodes[i])));
                }
            }
            else
            {
                // An AddRange (or an Add of another shape) becomes one Add.
                edits.Add(Apply(new TextEdit(statement.LineSpan.Start, statement.LineSpan.End, $"{indent}{receiver}({itemCodes[i]});{NewLine}")));
            }
        }

        return edits;
    }

    /// <summary>
    ///  Writes the items of a component's collection as locals of InitializeComponent, as Visual Studio writes
    ///  the items that are plain objects (a list view's groups): each item a declaration among the method's locals
    ///  (<c>T item1 = new T(...);</c>), its properties in the component's section (<c>item1.Text = "...";</c>) just
    ///  before the collection's statement, which names the locals: one <c>AddRange</c> of an array
    ///  (<paramref name="addRange"/>), or an <c>Add</c> each. An item that had a local keeps its name, so what else
    ///  names it stays right (a list view item's group); the locals of the items that left are removed with every
    ///  statement that set or named them; a new item is named <paramref name="baseName"/> and the first free number.
    /// </summary>
    /// <param name="beforeRemoval">
    ///  Called with the locals' names, in the items' order, once they are written and before the locals of the items
    ///  that left are removed: where the caller rewrites what named those (a list view's items name its groups), so
    ///  that the removal finds nothing of it to delete.
    /// </param>
    /// <returns>The locals' names, in the items' order.</returns>
    public IReadOnlyList<string> SetCollectionLocals(string component, string member, IReadOnlyList<LocalItem> items, string elementType, bool addRange, string baseName,
        Action<IReadOnlyList<string>>? beforeRemoval = null)
    {
        (string owner, string path) = OfPart(component, member);
        string target = Normalize(owner);
        IReadOnlyList<string> before = CollectionLocals(component, member).OfType<string>().ToList();
        HashSet<string> kept = [.. items.Select(i => i.Name).OfType<string>().Where(before.Contains)];

        // What was set on the items that stay is written again below, in the items' order.
        foreach (string name in kept)
        {
            ApplyAll(Code.Statements.Where(s => s.Kind == StatementKind.Assign && s.Component == name).Select(s => new TextEdit(s.RemovalSpan.Start, s.RemovalSpan.End, "")));
        }

        List<string> names = [];
        List<string> added = [];
        HashSet<string> taken = [.. kept];
        foreach (LocalItem item in items)
        {
            string creation = Localize(item.CreationCode);
            if (item.Name is { } existing && kept.Contains(existing) && names.IndexOf(existing) < 0)
            {
                names.Add(existing);
                // The creation is replaced only when it says something else: the same call written another way
                // (short type names under the file's usings) stays as it is.
                DesignerLocal local = Code.Locals.First(l => l.Name == existing);
                if (!item.KeepCreation && local.Statement.Value is { } value && CanonicalItem(creation) != CanonicalItem(Code.ExplicitCreation(local.Statement)?.ToString() ?? value.ToString()))
                {
                    Apply(new TextEdit(value.SpanStart, value.Span.End, TargetTyped(item.TypeName, creation)));
                }

                continue;
            }

            string name = Enumerable.Range(1, int.MaxValue).Select(n => baseName + n).First(n => !Code.Declares(n) && !InheritedNames.Contains(n) && n != "components" && taken.Add(n));
            names.Add(name);
            added.Add(name);
            int position = LocalPosition();
            Apply(new TextEdit(position, position, $"{StatementIndent()}{item.TypeName} {name} = {TargetTyped(item.TypeName, creation)};{NewLine}"));
        }

        // The collection's statement names the locals (bare: they are locals), then the properties go before it.
        if (addRange)
        {
            SetCollection(component, member, names, elementType);
        }
        else
        {
            SetCollectionItems(component, member, names);
        }

        System.Text.StringBuilder properties = new();
        for (int i = 0; i < items.Count; i++)
        {
            foreach ((string property, string code) in items[i].Properties.OrderBy(p => p.Property, StringComparer.OrdinalIgnoreCase))
            {
                properties.Append(StatementIndent()).Append(names[i]).Append('.').Append(property).Append(" = ").Append(Localize(code)).Append(';').Append(NewLine);
            }
        }

        if (properties.Length > 0 && Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Call && s.Component == target && (s.Member == path + ".AddRange" || s.Member == path + ".Add")) is { } first)
        {
            Apply(new TextEdit(first.LineSpan.Start, first.LineSpan.Start, properties.ToString()));
        }

        // The locals of the items that left: the declaration, what was set on them, what named them elsewhere.
        beforeRemoval?.Invoke(names);
        foreach (string gone in before.Where(n => !kept.Contains(n)).Distinct())
        {
            RemoveComponent(gone);
        }

        // A new item takes the lowest free name, also one a leaving item just gave up (it could not while that local
        // was still declared): marker1 removed and one added leaves marker1, not marker2.
        foreach (string name in added)
        {
            string lowest = Enumerable.Range(1, int.MaxValue).Select(n => baseName + n).First(n => n == name || (!Code.Declares(n) && !InheritedNames.Contains(n) && n != "components"));
            if (lowest != name)
            {
                RenameComponent(name, lowest);
                names[names.IndexOf(name)] = lowest;
            }
        }

        return names;
    }

    /// <summary>
    ///  Writes a collection of trees (<c>TreeView.Nodes</c>) as Visual Studio writes it: every item a local, children
    ///  before their parents (whose creation names them), each item's properties, then the collection's <c>AddRange</c>
    ///  of the roots. The locals the collection had (and those their creations named) are replaced.
    /// </summary>
    /// <returns>The roots' locals.</returns>
    public IReadOnlyList<string> SetCollectionTree(string component, string member, IReadOnlyList<TreeLocal> roots, string elementType, string baseName)
    {
        // The locals written before: the collection's and, below them, those their creations name.
        List<string> before = [];
        void Collect(string name)
        {
            if (before.Contains(name))
            {
                return;
            }

            before.Add(name);
            if (Code.Locals.FirstOrDefault(l => l.Name == name)?.Statement.Value is { } value)
            {
                foreach (IdentifierNameSyntax identifier in value.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                {
                    if (IsLocal(identifier.Identifier.Text))
                    {
                        Collect(identifier.Identifier.Text);
                    }
                }
            }
        }

        foreach (string root in CollectionLocals(component, member).OfType<string>())
        {
            Collect(root);
        }

        // New locals take names the old ones do not have (they are still declared); the lowest free names once they went.
        List<string> added = [];
        HashSet<string> taken = [];
        List<(string Name, TreeLocal Item)> written = [];
        string Write(TreeLocal item)
        {
            List<string> children = [.. item.Children.Select(Write)];
            string name = Enumerable.Range(1, int.MaxValue).Select(n => baseName + n).First(n => !Code.Declares(n) && !InheritedNames.Contains(n) && n != "components" && taken.Add(n));
            string array = $"new {elementType}[] {{{NewLine}{StatementIndent()}            {string.Join($",{NewLine}{StatementIndent()}            ", children)}}}";
            string creation = Localize(item.CreationCode.Replace(TreeLocal.ChildrenToken, array, StringComparison.Ordinal));
            int position = LocalPosition();
            Apply(new TextEdit(position, position, $"{StatementIndent()}{item.TypeName} {name} = {TargetTyped(item.TypeName, creation)};{NewLine}"));
            added.Add(name);
            written.Add((name, item));
            return name;
        }

        List<string> names = [.. roots.Select(Write)];
        SetCollection(component, member, names, elementType);

        System.Text.StringBuilder properties = new();
        foreach ((string name, TreeLocal item) in written)
        {
            foreach ((string property, string code) in item.Properties.OrderBy(p => p.Property, StringComparer.OrdinalIgnoreCase))
            {
                properties.Append(StatementIndent()).Append(name).Append('.').Append(property).Append(" = ").Append(Localize(code)).Append(';').Append(NewLine);
            }
        }

        (string owner, string path) = OfPart(component, member);
        string target = Normalize(owner);
        if (properties.Length > 0 && Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Call && s.Component == target && (s.Member == path + ".AddRange" || s.Member == path + ".Add")) is { } first)
        {
            Apply(new TextEdit(first.LineSpan.Start, first.LineSpan.Start, properties.ToString()));
        }

        foreach (string gone in before)
        {
            RemoveComponent(gone);
        }

        foreach (string name in added)
        {
            string lowest = Enumerable.Range(1, int.MaxValue).Select(n => baseName + n).First(n => n == name || (!Code.Declares(n) && !InheritedNames.Contains(n) && n != "components"));
            if (lowest != name)
            {
                RenameComponent(name, lowest);
                int at = names.IndexOf(name);
                if (at >= 0)
                {
                    names[at] = lowest;
                }
            }
        }

        return names;
    }

    /// <summary>Where a local's declaration goes: after the creations and the locals declared before the sections (as a local component's).</summary>
    private int LocalPosition()
    {
        int position = Code.Statements.LastOrDefault(s => s.Kind == StatementKind.Create)?.LineSpan.End ?? FirstStatementPosition();
        return Code.Statements.LastOrDefault(s => s.Kind == StatementKind.Local && s.Block is null) is { } lastLocal && lastLocal.LineSpan.End > position
            ? lastLocal.LineSpan.End
            : position;
    }

    /// <summary>Whether a statement that fills a component's collection (<c>AddRange</c>, <c>Add</c>) names one of the given fields or locals.</summary>
    public bool CollectionNames(string component, string member, IReadOnlyCollection<string> names)
    {
        (component, member) = OfPart(component, member);
        string target = Normalize(component);
        return Code.Statements.Any(s => s.Kind == StatementKind.Call && s.Component == target && (s.Member == member + ".AddRange" || s.Member == member + ".Add")
            && names.Any(name => References(s.Node, name)));
    }

    /// <summary>
    ///  The locals a component's collection is filled with, in the items' order: for each argument of the collection's
    ///  <c>AddRange</c> and <c>Add</c> statements the local it names, or null when the item is written another way (an
    ///  expression in place, a field).
    /// </summary>
    public IReadOnlyList<string?> CollectionLocals(string component, string member)
    {
        (component, member) = OfPart(component, member);
        string target = Normalize(component);
        List<string?> names = [];
        foreach (DesignerStatement statement in Code.Statements.Where(s => s.Kind == StatementKind.Call && s.Component == target && (s.Member == member + ".AddRange" || s.Member == member + ".Add")))
        {
            if (statement.Node is not ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [var argument] } })
            {
                continue;
            }

            IEnumerable<ExpressionSyntax> expressions = statement.Member!.EndsWith(".AddRange", StringComparison.Ordinal)
                ? argument.Expression switch
                {
                    ArrayCreationExpressionSyntax { Initializer: { } initializer } => initializer.Expressions,
                    ImplicitArrayCreationExpressionSyntax implicitArray => implicitArray.Initializer.Expressions,
                    CollectionExpressionSyntax collection => collection.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression),
                    _ => [],
                }
                : [argument.Expression];
            names.AddRange(expressions.Select(e => e is IdentifierNameSyntax { Identifier.Text: var name } && IsLocal(name) ? name : null));
        }

        return names;
    }

    /// <summary>An item's code with what does not change its meaning taken out: spacing, <c>this.</c>, <c>global::</c> and the WinForms namespaces.</summary>
    private static string CanonicalItem(string code)
        => System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(code, @"\b(?:global::)?System\.(?:Windows\.Forms\.|Drawing\.)?|\bthis\.", ""), @"\s+", "");

    /// <summary>
    ///  Adds several components that may name each other (a paste): as <see cref="AddComponent"/> for each, in order,
    ///  with the locals among them known from the start, so a statement of an earlier one that names a later local is
    ///  written without <c>this.</c> too.
    /// </summary>
    public IReadOnlyList<TextEdit> AddComponents(IReadOnlyList<NewComponent> components)
    {
        _pendingLocals = [.. components.Where(c => c.IsLocal).Select(c => c.Name)];
        try
        {
            List<TextEdit> edits = [];
            foreach (NewComponent component in components)
            {
                edits.AddRange(AddComponent(component));
            }

            return edits;
        }
        finally
        {
            _pendingLocals = [];
        }
    }

    /// <summary>
    ///  Adds the field, the creation, the component's section and its <c>Controls.Add</c> in the parent. A local
    ///  component (<see cref="NewComponent.IsLocal"/>) gets no field: its creation is a local declaration.
    /// </summary>
    public IReadOnlyList<TextEdit> AddComponent(NewComponent component)
    {
        if (Code.Declares(component.Name) || InheritedNames.Contains(component.Name))
        {
            throw new InvalidOperationException($"A {(Code.Fields.Any(f => f.Name == component.Name) ? "field" : InheritedNames.Contains(component.Name) ? "component of the base class" : "local")} named {component.Name} already exists.");
        }

        List<TextEdit> edits = [];
        string statementIndent = StatementIndent();
        if (!component.IsLocal)
        {
            edits.Add(AddField(component.Name, component.TypeName));
        }

        // Container for components that take one (Timer, ToolTip...): this.components = new Container() first.
        if (component.ConstructorArguments?.Contains("this.components", StringComparison.Ordinal) == true
            && !Code.Statements.Any(s => s.Kind == StatementKind.Create && s.Component == "components"))
        {
            int first = FirstStatementPosition();
            edits.Add(Apply(new TextEdit(first, first, $"{statementIndent}this.components = {(Code.Fields.FirstOrDefault(f => f.Name == "components") is { } container ? TargetTyped(container.TypeName, "new System.ComponentModel.Container()") : "new System.ComponentModel.Container()")};{NewLine}")));
        }

        // Creation: after the last creation, else before everything else (before the first section's header too: the
        // new section goes there, and a creation after it would run after the statements that use the field).
        DesignerStatement? lastCreate = Code.Statements.LastOrDefault(s => s.Kind == StatementKind.Create);
        int createPosition = lastCreate?.LineSpan.End ?? FirstStatementPosition();
        string arguments = component.ConstructorArguments is null ? "" : Localize(component.ConstructorArguments);
        string created = Style.TargetTypedNew ? $"new({arguments})" : $"new {component.TypeName}({arguments})";
        string creation = $"{statementIndent}this.{component.Name} = {created};{NewLine}";
        if (component.IsLocal)
        {
            // A local's declaration: after the creations and the locals declared before the sections.
            if (Code.Statements.LastOrDefault(s => s.Kind == StatementKind.Local && s.Block is null) is { } lastLocal && lastLocal.LineSpan.End > createPosition)
            {
                createPosition = lastLocal.LineSpan.End;
            }

            creation = $"{statementIndent}{component.TypeName} {component.Name} = {created};{NewLine}";
        }

        // The written text, not the one asked for: Apply shortens the names (new DataRepeater() in a file with the using),
        // and a position past the creation counted with the long name would land inside the next statement.
        TextEdit written = Apply(new TextEdit(createPosition, createPosition, creation));
        edits.Add(written);
        int afterCreation = createPosition + written.NewText.Length;

        // The values its statements name: declared among the method's locals, after the creation.
        foreach (NewLocal local in component.Locals)
        {
            int at = Math.Max(LocalPosition(), afterCreation);
            edits.Add(Apply(new TextEdit(at, at, $"{statementIndent}{local.TypeName} {local.Name} = {TargetTyped(local.TypeName, Localize(local.CreationCode))};{NewLine}")));
        }

        // ISupportInitialize (a DataGridView, a BindingSource, a PictureBox...): BeginInit after the other BeginInit calls
        // (else after the creations), EndInit after the other EndInit calls (else among the closing layout calls).
        if (component.SupportsInitialize)
        {
            string call = $"((System.ComponentModel.ISupportInitialize)({Ref(component.Name)}))";
            int begin = Code.Statements.LastOrDefault(s => s is { Kind: StatementKind.Call, Member: "BeginInit" })?.LineSpan.End
                ?? afterCreation;
            edits.Add(Apply(new TextEdit(begin, begin, $"{statementIndent}{call}.BeginInit();{NewLine}")));
            int end = Code.Statements.LastOrDefault(s => s is { Kind: StatementKind.Call, Member: "EndInit" })?.LineSpan.End ?? BodyInsertPosition();
            edits.Add(Apply(new TextEdit(end, end, $"{statementIndent}{call}.EndInit();{NewLine}")));
        }

        // Section: before the root's section (or at the end of the body).
        int sectionPosition = Code.Sections.FirstOrDefault(s => s.Name == Code.ClassName)?.LineSpan.Start ?? BodyInsertPosition();
        // Properties and other statements sorted by member, as Visual Studio writes them (Items.AddRange between
        // ItemHeight and Location); continuation lines of a multi-line statement keep their own indentation.
        // A value local's own statements go just before the first of the component's that names it.
        List<NewLocal> pending = [.. component.Locals];
        IEnumerable<(string Key, string Line)> WithLocals((string Key, string Line) line)
        {
            foreach (NewLocal local in pending.Where(l => NamesLocal(line.Line, l.Name)).ToList())
            {
                pending.Remove(local);
                foreach (string statement in local.Statements)
                {
                    yield return (line.Key, Localize(statement.ReplaceLineEndings(NewLine)));
                }
            }

            yield return line;
        }

        Type? componentType = Types?.Invoke(component.TypeName);
        List<(string Key, string Line)> lines = [.. component.Properties.Select(p => (p.Property, $"{Access(component.Name, p.Property)} = {TargetTyped(componentType is null ? null : DesignerCodeStyle.MemberType(componentType, p.Property), Localize(p.Code))};"))
            .Concat(component.Statements.Select(statement => (statement.StartsWith("resources.ApplyResources(", StringComparison.Ordinal) ? component.ApplyResourcesAt ?? "" : MemberOf(statement), Localize(statement.ReplaceLineEndings(NewLine)))))
            .OrderBy(l => l.Item1, StringComparer.OrdinalIgnoreCase)
            .SelectMany(WithLocals)];
        System.Text.StringBuilder section = new();
        foreach ((_, string line) in lines)
        {
            section.Append(statementIndent).Append(line).Append(NewLine);
        }

        // In a constructor: no header, the statements right after the creation (and the values it names).
        if (section.Length > 0 && Code.InConstructor)
        {
            int after = Code.Statements.Where(s => s.Element is null && (s.Component == component.Name && s.Kind is StatementKind.Create or StatementKind.Local
                || s.Kind == StatementKind.Local && component.Locals.Any(l => l.Name == s.Component))).Max(s => s.LineSpan.End);
            edits.Add(Apply(new TextEdit(after, after, section.ToString())));
        }
        // No section for a component without statements (a new Timer), as Visual Studio does.
        else if (section.Length > 0)
        {
            string header = $"{statementIndent}// {NewLine}{statementIndent}// {component.Name}{NewLine}{statementIndent}// {NewLine}";
            edits.Add(Apply(new TextEdit(sectionPosition, sectionPosition, header + section)));
        }
        if (component.IsControl)
        {
            edits.Add(AddToParent(component.Name, component.Parent, component.AtBack));
        }

        return edits;
    }

    /// <summary>Declares <c>private T name;</c> after the last designer field (they follow the generated region), or before the class's closing brace.</summary>
    private TextEdit AddField(string name, string typeName)
    {
        DesignerField? lastField = Code.Fields.LastOrDefault();
        int fieldPosition = lastField?.LineSpan.End ?? LineStart(Code.Class.CloseBraceToken.SpanStart);
        string fieldIndent = lastField is null ? MemberIndent() : Code.IndentOf(lastField.Node);
        return Apply(new TextEdit(fieldPosition, fieldPosition, $"{fieldIndent}private {typeName} {name};{NewLine}"));
    }

    /// <summary>
    ///  Declares a field without creating its component (<c>private T name;</c>): the component of a form in XAML is
    ///  created by the XAML.
    /// </summary>
    public IReadOnlyList<TextEdit> DeclareField(string name, string typeName) => [AddField(name, typeName)];

    /// <summary>Changes the type a field is declared with; its access and its comments stay.</summary>
    /// <exception cref="InvalidOperationException">The file has no field of that name.</exception>
    public IReadOnlyList<TextEdit> SetFieldType(string name, string typeName)
    {
        List<TextEdit> edits = [.. SplitField(name)];
        TypeSyntax type = Field(name).Node.Declaration.Type;
        edits.Add(Apply(new TextEdit(type.SpanStart, type.Span.End, typeName)));
        return edits;
    }

    /// <summary>Whether code names a local bare (not a member of something, not a part of a longer name).</summary>
    private static bool NamesLocal(string code, string name)
        => System.Text.RegularExpressions.Regex.IsMatch(code, $@"(?<![\w.]){System.Text.RegularExpressions.Regex.Escape(name)}(?!\w)");

    /// <summary>The member a statement of <c>this.name.Member...</c> is about (its sort key in the section).</summary>
    private static string MemberOf(string statement)
        => System.Text.RegularExpressions.Regex.Match(statement, @"^this\.[A-Za-z_][A-Za-z0-9_]*\.([A-Za-z_][A-Za-z0-9_]*)") is { Success: true } m ? m.Groups[1].Value : statement;

    /// <summary>Removes a component: its field, creation, section, statements, and every reference to it.</summary>
    /// <remarks>
    ///  The locals that are values of its collections go with it: a local its <c>Add</c> and
    ///  <c>AddRange</c> statements name (a list view's groups, also where an item's constructor names one; the items
    ///  of a list of plain objects), and those such a local's statements name, when nothing that stays names them:
    ///  their declarations and their statements. <paramref name="components"/> are the names of the design's
    ///  components: a local among them is a component, removed only by its own name.
    /// </remarks>
    public IReadOnlyList<TextEdit> RemoveComponent(string name, IReadOnlyCollection<string>? components = null)
    {
        HashSet<string> owned = CollectionValueLocals(name, components);
        List<TextEdit> removals = [];
        // An initializer's element goes with its creation's statement.
        foreach (DesignerStatement statement in Code.Statements.Where(s => s.Element is null))
        {
            if (statement.Component == name)
            {
                removals.Add(new TextEdit(statement.LineSpan.Start, statement.LineSpan.End, ""));
            }
            else if (References(statement.Node, name))
            {
                removals.Add(RemoveReference(statement, name));
            }
        }

        if (Code.Sections.FirstOrDefault(s => s.Name == name) is { } header)
        {
            removals.Add(new TextEdit(header.LineSpan.Start, header.LineSpan.End, ""));
        }

        if (Code.Fields.FirstOrDefault(f => f.Name == name) is { } field)
        {
            removals.Add(new TextEdit(field.LineSpan.Start, field.LineSpan.End, ""));
        }

        IReadOnlyList<TextEdit> edits = Pruned(ApplyAll(removals));
        if (owned.Count == 0)
        {
            return edits;
        }

        // Of those locals, the ones nothing else names any more (a statement of another of them does not count).
        for (bool dropped = true; dropped;)
        {
            dropped = owned.RemoveWhere(local => Code.Statements.Any(s => (s.Component is null || !owned.Contains(s.Component)) && References(s.Node, local))) > 0;
        }

        return [.. edits, .. ApplyAll(Code.Statements.Where(s => s.Component is not null && owned.Contains(s.Component)).Select(s => new TextEdit(s.LineSpan.Start, s.LineSpan.End, "")))];
    }

    /// <summary>
    ///  The value locals a component's collections are filled with: named bare as an argument of its <c>Add</c> and
    ///  <c>AddRange</c> statements, as an element of an array there or as an argument of an object created there, and
    ///  the locals named the same way by the declarations and assignments of those. Not a component, and not the
    ///  resource manager.
    /// </summary>
    private HashSet<string> CollectionValueLocals(string name, IReadOnlyCollection<string>? components)
    {
        HashSet<string> found = [];
        Queue<ExpressionSyntax> pending = new();
        foreach (DesignerStatement statement in Code.Statements.Where(s => s.Kind == StatementKind.Call && s.Component == name && s.Member is { } member
            && (member.EndsWith(".Add", StringComparison.Ordinal) || member.EndsWith(".AddRange", StringComparison.Ordinal))))
        {
            if (statement.Node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call })
            {
                foreach (ArgumentSyntax argument in call.ArgumentList.Arguments)
                {
                    pending.Enqueue(argument.Expression);
                }
            }
        }

        while (pending.TryDequeue(out ExpressionSyntax? expression))
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    pending.Enqueue(parenthesized.Expression);
                    break;
                case CastExpressionSyntax cast:
                    pending.Enqueue(cast.Expression);
                    break;
                case ArrayCreationExpressionSyntax { Initializer: { } initializer }:
                    initializer.Expressions.ToList().ForEach(pending.Enqueue);
                    break;
                case ImplicitArrayCreationExpressionSyntax implicitArray:
                    implicitArray.Initializer.Expressions.ToList().ForEach(pending.Enqueue);
                    break;
                case CollectionExpressionSyntax collection:
                    collection.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression).ToList().ForEach(pending.Enqueue);
                    break;
                case BaseObjectCreationExpressionSyntax { ArgumentList: { } arguments }:
                    arguments.Arguments.Select(a => a.Expression).ToList().ForEach(pending.Enqueue);
                    break;
                case IdentifierNameSyntax { Identifier.Text: var local } when local != name && IsLocal(local) && components?.Contains(local) != true
                    && Code.Locals.FirstOrDefault(l => l.Name == local) is { } declared && !declared.TypeName.Contains("ResourceManager", StringComparison.Ordinal)
                    && found.Add(local):
                    if (declared.Statement.Value is { } creation)
                    {
                        pending.Enqueue(creation);
                    }

                    foreach (DesignerStatement assignment in Code.Statements.Where(s => s.Kind == StatementKind.Assign && s.Component == local && s.Value is not null))
                    {
                        pending.Enqueue(assignment.Value!);
                    }

                    break;
            }
        }

        return found;
    }

    /// <summary>
    ///  Renames a component in the designer file: field, statements, references, section header and its Name. The
    ///  code-behind's uses are renamed by <see cref="CodeBehind.RenameField"/> in the same transaction.
    /// </summary>
    public IReadOnlyList<TextEdit> RenameComponent(string oldName, string newName)
    {
        if (!SyntaxFacts.IsValidIdentifier(newName) || Code.Declares(newName))
        {
            throw new InvalidOperationException($"{newName} is not a valid, unused name.");
        }

        List<TextEdit> edits = [];
        if (IsLocal(oldName) && Code.Locals.FirstOrDefault(l => l.Name == oldName) is { } local)
        {
            SyntaxToken declared = ((LocalDeclarationStatementSyntax)local.Statement.Node).Declaration.Variables[0].Identifier;
            edits.Add(new TextEdit(declared.SpanStart, declared.Span.End, newName));
        }

        foreach (DesignerField field in Code.Fields.Where(f => f.Name == oldName))
        {
            SyntaxToken identifier = field.Node.Declaration.Variables.First(v => v.Identifier.Text == oldName).Identifier;
            edits.Add(new TextEdit(identifier.SpanStart, identifier.Span.End, newName));
        }

        foreach (IdentifierNameSyntax identifier in Code.InitializeComponent.Body!.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (identifier.Identifier.Text == oldName && IsFieldReference(identifier))
            {
                edits.Add(new TextEdit(identifier.SpanStart, identifier.Span.End, newName));
            }
        }

        if (Find(StatementKind.Assign, oldName, "Name") is { Value: LiteralExpressionSyntax literal } && literal.Token.ValueText == oldName)
        {
            edits.Add(new TextEdit(literal.SpanStart, literal.Span.End, SymbolDisplay.FormatLiteral(newName, quote: true)));
        }

        // The names its values have in the .resx follow: the key of its ApplyResources call, and the names
        // its statements read (resources.GetObject("old.Image")). The .resx entries are renamed with them.
        string[] keys = ResourceKeys(oldName);
        if (AppliedResources(oldName)?.Node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [_, { Expression: LiteralExpressionSyntax applied }] } })
        {
            edits.Add(new TextEdit(applied.SpanStart, applied.Span.End, SymbolDisplay.FormatLiteral(newName, quote: true)));
        }

        foreach (InvocationExpressionSyntax call in Code.InitializeComponent.Body!.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "resources" }, Name.Identifier.Text: "GetObject" or "GetString" }
                && call.ArgumentList.Arguments is [{ Expression: LiteralExpressionSyntax { Token.Value: string read } name }, ..]
                && keys.FirstOrDefault(k => read.StartsWith(k + ".", StringComparison.Ordinal)) is { } key)
            {
                edits.Add(new TextEdit(name.SpanStart, name.Span.End, SymbolDisplay.FormatLiteral(newName + read[key.Length..], quote: true)));
            }

            // Its parts' own calls (resources.ApplyResources(this.splitContainer1.Panel1, "splitContainer1.Panel1")):
            // their entries are renamed with the component's.
            if (call.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "resources" }, Name.Identifier.Text: "ApplyResources" }
                && call.ArgumentList.Arguments is [_, { Expression: LiteralExpressionSyntax { Token.Value: string part } partName }]
                && keys.FirstOrDefault(k => part.StartsWith(k + ".", StringComparison.Ordinal)) is { } partKey)
            {
                edits.Add(new TextEdit(partName.SpanStart, partName.Span.End, SymbolDisplay.FormatLiteral(newName + part[partKey.Length..], quote: true)));
            }
        }

        if (Code.Sections.FirstOrDefault(s => s.Name == oldName) is { } header)
        {
            string text = Text[header.LineSpan.Start..header.LineSpan.End];
            int at = text.IndexOf("// " + oldName, StringComparison.Ordinal);
            if (at >= 0)
            {
                edits.Add(new TextEdit(header.LineSpan.Start + at + 3, header.LineSpan.Start + at + 3 + oldName.Length, newName));
            }
        }

        return ApplyAll(edits);
    }

    /// <summary>
    ///  The names a component's entries are under in the .resx: its own name (<c>button1.Image</c>,
    ///  <c>button1.Locked</c>, <c>&gt;&gt;button1.Name</c>), and the key of its <c>ApplyResources</c> call when that
    ///  is another one (a form renamed before the keys followed).
    /// </summary>
    public string[] ResourceKeys(string component)
        => ResourcesKey(component) is { } key && key != component ? [component, key] : [component];

    /// <summary>
    ///  Changes the access of a component's field (the grid's Modifiers): its access keywords are replaced; the
    ///  other modifiers, the attributes, the comments and the spacing stay. A declaration of several variables
    ///  (<c>private Button a, b;</c>) is first split into one declaration per variable.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file has no field of that name.</exception>
    /// <exception cref="ArgumentException"><paramref name="modifiers"/> is not an access (<see cref="FieldAccess.All"/>).</exception>
    public IReadOnlyList<TextEdit> SetFieldModifiers(string name, string modifiers)
    {
        string access = FieldAccess.Normalize(modifiers)
            ?? throw new ArgumentException($"{modifiers} is not an access; it is one of: {string.Join(", ", FieldAccess.All)}.", nameof(modifiers));
        if (Field(name).Modifiers == access)
        {
            return [];
        }

        List<TextEdit> edits = [.. SplitField(name)];
        FieldDeclarationSyntax node = Field(name).Node;
        List<SyntaxToken> tokens = [.. node.Modifiers.Where(FieldAccess.IsAccess)];
        if (tokens.Count == 0)
        {
            int at = node.Modifiers.Count > 0 ? node.Modifiers[0].SpanStart : node.Declaration.SpanStart;
            edits.Add(Apply(new TextEdit(at, at, access + " ")));
            return edits;
        }

        // The first access keyword becomes the new access; the others go, with the spaces after them.
        List<TextEdit> changes = [new TextEdit(tokens[0].SpanStart, tokens[0].Span.End, access)];
        foreach (SyntaxToken token in tokens.Skip(1))
        {
            int end = token.Span.End;
            while (end < Text.Length && Text[end] is ' ' or '\t')
            {
                end++;
            }

            changes.Add(new TextEdit(token.SpanStart, end, ""));
        }

        edits.AddRange(ApplyAll(changes));
        return edits;
    }

    /// <summary>
    ///  GenerateMember. False: the component's field goes, its creation becomes a local declaration
    ///  (<c>System.Windows.Forms.Label label1 = new System.Windows.Forms.Label();</c>, the type as the field wrote it)
    ///  and InitializeComponent names it without <c>this.</c>. True: the reverse, with a private field after the others.
    ///  Nothing else of the file changes.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    ///  No such field or local; a field that is not private, that has attributes, comments or an initializer, that the
    ///  designer file uses outside InitializeComponent or before its creation, or that no statement creates; a local that
    ///  is not created with <c>new</c>. The message says which.
    /// </exception>
    public IReadOnlyList<TextEdit> SetGenerateMember(string name, bool generateMember)
    {
        if (generateMember)
        {
            if (IsLocal(name))
            {
                return LocalToField(name);
            }

            // Already a field (or neither: refused).
            _ = Field(name);
            return [];
        }

        return IsLocal(name) ? [] : FieldToLocal(name);
    }

    private static bool IsComment(SyntaxTrivia trivia) => trivia.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia
        or SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia;

    private IReadOnlyList<TextEdit> FieldToLocal(string name)
    {
        DesignerField field = Field(name);

        // Another class may name a field that is not private (a derived form's designer file names a protected one):
        // the user lowers the access first, and sees there what it breaks.
        if (field.Modifiers != FieldAccess.Private)
        {
            throw new InvalidOperationException($"The field {name} is {field.Modifiers}: other classes may use it. Set Modifiers to private first.");
        }

        // What a local cannot carry: it stays with the field.
        if (field.Node.AttributeLists.Count > 0 || field.Node.DescendantTrivia(descendIntoTrivia: false).Any(IsComment)
            || field.Node.GetLeadingTrivia().Any(IsComment) || field.Node.GetTrailingTrivia().Any(IsComment))
        {
            throw new InvalidOperationException($"The field {name} has attributes or comments, which a local cannot keep: it stays a field.");
        }

        DesignerStatement create = Creation(name)
            ?? throw new InvalidOperationException($"{name} is not created by a statement of InitializeComponent: it stays a field.");
        if (field.Node.Declaration.Variables.First(v => v.Identifier.Text == name).Initializer is not null)
        {
            throw new InvalidOperationException($"The field {name} has an initializer: it stays a field.");
        }

        // A local is declared where it is created: nothing may name it before, nor outside the method.
        if (Code.Statements.Take(create.Index).FirstOrDefault(s => References(s.Node, name)) is { } early)
        {
            throw new InvalidOperationException($"{name} is used before it is created (line {LineOf(early.Node.SpanStart)} of the designer file): it stays a field.");
        }

        IReadOnlyList<int> outside = CodeBehind.FieldUses(Text, Code.ClassName, name, exceptMethod: Code.MethodName);
        if (outside.Count > 0)
        {
            throw new InvalidOperationException($"{name} is used outside InitializeComponent (line {string.Join(", ", outside)} of the designer file): it stays a field.");
        }

        List<TextEdit> edits = [.. SplitField(name)];
        field = Field(name);
        ExpressionSyntax target = ((AssignmentExpressionSyntax)((ExpressionStatementSyntax)Creation(name)!.Node).Expression).Left;
        List<TextEdit> changes =
        [
            new TextEdit(field.LineSpan.Start, field.LineSpan.End, ""),
            new TextEdit(target.SpanStart, target.Span.End, $"{field.TypeName} {name}"),
        ];
        foreach (MemberAccessExpressionSyntax access in Code.InitializeComponent.Body!.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            if (access.Expression is ThisExpressionSyntax && access.Name.Identifier.Text == name && !target.Span.Contains(access.Span))
            {
                changes.Add(new TextEdit(access.SpanStart, access.Name.SpanStart, ""));
            }
        }

        edits.AddRange(ApplyAll(changes));
        return edits;
    }

    private IReadOnlyList<TextEdit> LocalToField(string name)
    {
        if (Code.Fields.Any(f => f.Name == name))
        {
            throw new InvalidOperationException($"A field named {name} already exists.");
        }

        DesignerLocal local = Code.Locals.First(l => l.Name == name);
        LocalDeclarationStatementSyntax declaration = (LocalDeclarationStatementSyntax)local.Statement.Node;
        VariableDeclaratorSyntax variable = declaration.Declaration.Variables[0];

        // new T(...), or the target-typed new(...) of a local whose type is written (not var).
        if (variable.Initializer?.Value is not BaseObjectCreationExpressionSyntax creation || declaration.Modifiers.Count > 0 || !declaration.UsingKeyword.IsKind(SyntaxKind.None)
            || (creation is not ObjectCreationExpressionSyntax && declaration.Declaration.Type.IsVar))
        {
            throw new InvalidOperationException($"{name} is not a local that a new expression creates (new T(...)): it stays a local.");
        }

        string type = declaration.Declaration.Type.IsVar ? ((ObjectCreationExpressionSyntax)creation).Type.ToString() : local.TypeName;
        List<TextEdit> changes = [new TextEdit(declaration.Declaration.Type.SpanStart, variable.Identifier.Span.End, "this." + name)];
        if (creation is ImplicitObjectCreationExpressionSyntax)
        {
            // this.x = new(); is no creation the designer reads: the type is written.
            changes.Add(new TextEdit(creation.NewKeyword.Span.End, creation.NewKeyword.Span.End, " " + type));
        }

        foreach (IdentifierNameSyntax identifier in Code.InitializeComponent.Body!.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (identifier.Identifier.Text == name && DesignerCode.IsReference(identifier) && identifier.Parent is not MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax })
            {
                changes.Add(new TextEdit(identifier.SpanStart, identifier.SpanStart, "this."));
            }
        }

        List<TextEdit> edits = [.. ApplyAll(changes)];
        edits.Add(AddField(name, type));
        return edits;
    }

    /// <summary>The statement that creates a field's component: <c>this.name = new T(...);</c>.</summary>
    private DesignerStatement? Creation(string name) => Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Create && s.Component == name);

    private int LineOf(int position) => Code.Tree.GetText().Lines.GetLineFromPosition(position).LineNumber + 1;

    private DesignerField Field(string name)
        => Code.Fields.FirstOrDefault(f => f.Name == name) ?? throw new InvalidOperationException($"The designer file has no field named {name}.");

    /// <summary>
    ///  Gives a field a declaration of its own: <c>private Button a, b;</c> becomes one declaration per variable, each
    ///  with the attributes, modifiers and type of the original (its comments stay before the first). A comment beside
    ///  a variable (before it, after it, after its comma) follows that variable's declaration, at the end of its line.
    /// </summary>
    private IReadOnlyList<TextEdit> SplitField(string name)
    {
        FieldDeclarationSyntax node = Field(name).Node;
        SeparatedSyntaxList<VariableDeclaratorSyntax> variables = node.Declaration.Variables;
        if (variables.Count < 2)
        {
            return [];
        }

        string prefix = Text[node.SpanStart..node.Declaration.Type.Span.End];
        string separator = NewLine + Code.IndentOf(node);
        List<string> lines = [];
        for (int i = 0; i < variables.Count; i++)
        {
            IEnumerable<SyntaxTrivia> beside = variables[i].GetLeadingTrivia().Concat(variables[i].GetTrailingTrivia());
            if (i < variables.Count - 1)
            {
                beside = beside.Concat(variables.GetSeparator(i).TrailingTrivia);
            }

            string comments = string.Join(" ", beside.Where(IsComment).Select(t => t.ToString()));
            lines.Add($"{prefix} {variables[i]};{(comments.Length > 0 ? " " + comments : "")}");
        }

        return [Apply(new TextEdit(node.SpanStart, node.SemicolonToken.Span.End, string.Join(separator, lines)))];
    }

    /// <summary>Moves a control to another parent (null: the root): its <c>Controls.Add</c> moves to the new parent's section.</summary>
    public IReadOnlyList<TextEdit> SetParent(string component, string? newParent) => SetParent(component, newParent, atBack: false);

    /// <summary>Moves a control to the front of its parent's z-order (Bring to Front).</summary>
    public IReadOnlyList<TextEdit> BringToFront(string component) => SetParent(component, ParentOf(component), atBack: false);

    /// <summary>Moves a control to the back of its parent's z-order (Send to Back): its Controls.Add goes last.</summary>
    public IReadOnlyList<TextEdit> SendToBack(string component) => SetParent(component, ParentOf(component), atBack: true);

    /// <summary>The control's parent in the file (null for the root), from its <c>Controls.Add</c>.</summary>
    private string? ParentOf(string component)
    {
        DesignerStatement add = Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Call && s.Member?.EndsWith("Controls.Add", StringComparison.Ordinal) == true && Adds(s, component))
            ?? throw new InvalidOperationException($"{component} is not added to a parent by Controls.Add.");
        return AddTarget(add) is "this" ? null : AddTarget(add);
    }

    /// <summary>
    ///  The parent a <c>Controls.Add</c> or <c>Controls.AddRange</c> statement adds to: <c>this</c>, a component, or a
    ///  component's part (<c>splitContainer1.Panel1</c>); null for other statements.
    /// </summary>
    private static string? AddTarget(DesignerStatement statement)
    {
        if (statement.Kind != StatementKind.Call || statement.Member is not { } member || statement.Component is not { } component)
        {
            return null;
        }

        string? prefix = member == "Controls.Add" || member == "Controls.AddRange" ? ""
            : member.EndsWith(".Controls.Add", StringComparison.Ordinal) ? member[..^".Controls.Add".Length]
            : member.EndsWith(".Controls.AddRange", StringComparison.Ordinal) ? member[..^".Controls.AddRange".Length]
            : null;
        return prefix is null ? null : prefix.Length == 0 ? component : $"{component}.{prefix}";
    }

    /// <summary>The section a parent's <c>Controls.Add</c> calls are in: the root's, the component's (also for its parts).</summary>
    private string SectionOf(string target) => target == "this" ? Code.ClassName : target.Split('.')[0];

    /// <summary>
    ///  Moves a control into <paramref name="newParent"/> (null: the root) at <paramref name="index"/> of its
    ///  <c>Controls</c> (0: the front): its <c>Controls.Add</c> goes before the one of the sibling now at that index, or
    ///  after the last. A parent written with <c>Controls.AddRange</c> gets it at the front.
    /// </summary>
    public IReadOnlyList<TextEdit> SetParent(string component, string? newParent, int index)
    {
        List<TextEdit> edits = [.. RemoveFromParent(component)];
        string target = newParent is null || newParent == Code.ClassName ? "this" : newParent;
        string section = SectionOf(target);
        List<DesignerStatement> adds = [.. Code.Statements.Where(s => s.Block == section && AddTarget(s) == target)];
        if (adds.Count == 0 || adds.Any(s => s.Member!.EndsWith("Controls.AddRange", StringComparison.Ordinal)))
        {
            edits.Add(AddToParent(component, newParent, atBack: false));
            return Pruned(edits);
        }

        string line = $"{StatementIndent()}{Access(target, "Controls.Add")}({Ref(component)});{NewLine}";
        int position = index < adds.Count ? adds[Math.Max(0, index)].LineSpan.Start : adds[^1].LineSpan.End;
        edits.Add(Apply(new TextEdit(position, position, line)));
        return Pruned(edits);
    }

    /// <summary>
    ///  Declares the form's resource manager when it has none: <c>System.ComponentModel.ComponentResourceManager
    ///  resources = new System.ComponentModel.ComponentResourceManager(typeof(Form1));</c>, first in InitializeComponent,
    ///  as Visual Studio writes it once a value comes from the .resx.
    /// </summary>
    public IReadOnlyList<TextEdit> EnsureResources()
    {
        if (Code.Statements.Any(s => s.Kind == StatementKind.Local && s.Component == "resources"))
        {
            return [];
        }

        int first = Code.Statements.FirstOrDefault()?.LineSpan.Start ?? BodyInsertPosition();
        return [Apply(new TextEdit(first, first, $"{StatementIndent()}System.ComponentModel.ComponentResourceManager resources = {(Style.TargetTypedNew ? "new" : "new System.ComponentModel.ComponentResourceManager")}(typeof({Code.ClassName}));{NewLine}"))];
    }

    /// <summary>The <c>resources.ApplyResources</c> call of a new component, named as a field (the writer names a local without <c>this.</c>).</summary>
    public static string ApplyResourcesCall(string name) => $"resources.ApplyResources(this.{name}, \"{name}\");";

    /// <summary>
    ///  The statement that applies a component's values from the .resx, as Visual Studio writes it in a Localizable
    ///  form: <c>resources.ApplyResources(this.button1, "button1");</c>, <c>(this, "$this")</c> for the root.
    /// </summary>
    public string ApplyResourcesStatement(string component)
    {
        string target = Normalize(component);
        return target == "this" ? "resources.ApplyResources(this, \"$this\");" : $"resources.ApplyResources({Ref(target)}, \"{target}\");";
    }

    /// <summary>
    ///  The <c>resources.ApplyResources</c> call of a component (the root by its class name), or null: the call whose
    ///  first argument is the component. Its second argument is the .resx key, whatever the component is named now
    ///  (a rename leaves the key, and the values under it, as they are).
    /// </summary>
    private DesignerStatement? AppliedResources(string component)
    {
        string target = Normalize(component);
        string reference = target == "this" ? "this" : Ref(target);
        return Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Call && s.Node is ExpressionStatementSyntax
        {
            Expression: InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "ApplyResources" },
                ArgumentList.Arguments: [var first, { Expression: LiteralExpressionSyntax { Token.Value: string } }],
            }
        } && first.ToString() == reference);
    }

    /// <summary>Whether a component's values are applied from the .resx (it has its <c>resources.ApplyResources</c> call).</summary>
    public bool IsLocalized(string component) => AppliedResources(component) is not null;

    /// <summary>
    ///  The name a component's values have in the .resx (<c>button1</c>, <c>$this</c> for the root): the second
    ///  argument of its <c>resources.ApplyResources</c> call; null when its values are in code.
    /// </summary>
    public string? ResourcesKey(string component)
        => AppliedResources(component)?.Node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [_, { Expression: LiteralExpressionSyntax key }] } }
            ? key.Token.Value as string
            : null;

    /// <summary>
    ///  Whether a statement sets the property after the component's <c>resources.ApplyResources</c> call: that
    ///  statement, not the .resx, gives the property its value.
    /// </summary>
    public bool AssignsAfterResources(string component, string property)
        => AppliedResources(component) is { } call && Find(StatementKind.Assign, Normalize(component), property) is { } assignment && assignment.Index > call.Index;

    /// <summary>
    ///  Whether a statement sets the property from the resources (<c>resources.GetString("x.Text")</c>,
    ///  <c>resources.GetObject("x.Image")</c>): the .resx value it names is the statement's, not the call's.
    /// </summary>
    public bool AssignsFromResources(string component, string property)
        => Find(StatementKind.Assign, Normalize(component), property) is { Value: { } value }
            && value.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.Text == "resources");

    /// <summary>Whether a statement sets the property of the component.</summary>
    public bool Assigns(string component, string property) => Find(StatementKind.Assign, Normalize(component), property) is not null;

    /// <summary>
    ///  Makes a component a localized one (the Localizable switch): the statements of
    ///  <paramref name="movedProperties"/> go (their values are in the .resx now), and its
    ///  <c>resources.ApplyResources</c> call is written where it is usually written (below); a component without a
    ///  section gets one. The resource manager is declared when the method has none.
    /// </summary>
    public IReadOnlyList<TextEdit> SetLocalized(string component, IReadOnlyList<string> movedProperties)
    {
        string target = Normalize(component);
        List<TextEdit> edits = [.. EnsureResources()];
        foreach (string property in movedProperties)
        {
            if (Find(StatementKind.Assign, target, property) is { } assignment)
            {
                edits.Add(Delete(assignment.LineSpan));
            }
        }

        if (AppliedResources(component) is not null)
        {
            return edits;
        }

        // Where the call is usually written: among the component's statements, at the place of the first, by name, of the
        // properties the .resx holds (the form's call stands where ClientSize was, between CancelButton and
        // Controls.Add). With no such property it is the section's first statement.
        string line = ApplyResourcesStatement(component);
        if (movedProperties.Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault() is { } first)
        {
            edits.Add(InsertSorted(target, first, line));
            return edits;
        }

        string section = SectionOf(target);
        string indent = StatementIndent();
        if (Code.Sections.FirstOrDefault(h => h.Name == section) is { } header)
        {
            edits.Add(Apply(new TextEdit(header.LineSpan.End, header.LineSpan.End, $"{indent}{line}{NewLine}")));
        }
        else
        {
            // No section yet: before the root's, as a new component's.
            int at = Code.Sections.FirstOrDefault(s => s.Name == Code.ClassName)?.LineSpan.Start ?? BodyInsertPosition();
            edits.Add(Apply(new TextEdit(at, at, $"{indent}// {NewLine}{indent}// {section}{NewLine}{indent}// {NewLine}{indent}{line}{NewLine}")));
        }

        return edits;
    }

    /// <summary>
    ///  The reverse: the component's <c>resources.ApplyResources</c> call goes; its values come back as
    ///  statements through <see cref="SetProperty"/>. A section left without a statement loses its header: it was
    ///  written for the call alone.
    /// </summary>
    public IReadOnlyList<TextEdit> ClearLocalized(string component)
    {
        if (AppliedResources(component) is not { } call)
        {
            return [];
        }

        List<TextEdit> edits = [Delete(call.LineSpan)];
        string section = SectionOf(Normalize(component));
        if (Code.Sections.FirstOrDefault(h => h.Name == section) is { } header && !Code.Statements.Any(s => s.Block == section))
        {
            edits.Add(Delete(header.LineSpan));
        }

        return edits;
    }

    /// <summary>Removes the resource manager's declaration when no statement names it any more.</summary>
    public IReadOnlyList<TextEdit> RemoveUnusedResources()
    {
        if (Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Local && s.Component == "resources") is not { } declaration
            || Code.Statements.Any(s => s != declaration && s.Node.DescendantNodes().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.Text == "resources")))
        {
            return [];
        }

        return [Delete(declaration.LineSpan)];
    }

    /// <summary>
    ///  The .resx name an extender property's call takes its value from in a Localizable form
    ///  (<c>this.toolTip1.SetToolTip(this.button1, resources.GetString("button1.ToolTip"));</c>: <c>button1.ToolTip</c>),
    ///  or null when the call has a value of its own or there is no call.
    /// </summary>
    public string? ExtenderResourceName(string provider, string property, string component)
    {
        string method = "Set" + property;
        return Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Call
            && (s.Component == provider && s.Member == method || s.Component == "this" && s.Member == $"{provider}.{method}")
            && s.Node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [var target, _] } } && References(target, component))?.Node
            is ExpressionStatementSyntax
            {
                Expression: InvocationExpressionSyntax
                {
                    ArgumentList.Arguments: [_, { Expression: InvocationExpressionSyntax
                    {
                        Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "GetString" },
                        ArgumentList.Arguments: [{ Expression: LiteralExpressionSyntax name }],
                    } }]
                }
            } && name.Token.Value is string text ? text : null;
    }

    /// <summary>
    ///  Writes an extender property (Phase 8.2): <c>this.toolTip1.SetToolTip(this.button1, "text");</c> in the extended
    ///  component's section, after its properties and before its event hookups, as Visual Studio writes it. A null <paramref name="valueCode"/> removes the call (the property is back at its default).
    /// </summary>
    public IReadOnlyList<TextEdit> SetExtender(string provider, string property, string component, string? valueCode)
    {
        // A provider the base class created has no field or section in this file: its call reads as the root's
        // (this, "toolTip1.SetToolTip"), and is the same call.
        string method = "Set" + property;
        valueCode = valueCode is null ? null : Localize(valueCode);
        DesignerStatement? existing = Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Call
            && (s.Component == provider && s.Member == method || s.Component == "this" && s.Member == $"{provider}.{method}")
            && s.Node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [var target, _] } } && References(target, component));
        if (existing is not null)
        {
            if (valueCode is null)
            {
                return Pruned([Delete(existing.LineSpan)]);
            }

            ArgumentSyntax value = ((InvocationExpressionSyntax)((ExpressionStatementSyntax)existing.Node).Expression).ArgumentList.Arguments[1];
            return SyntaxFactory.ParseExpression(valueCode).IsEquivalentTo(value.Expression, topLevel: false)
                ? []
                : [Apply(new TextEdit(value.SpanStart, value.Span.End, valueCode))];
        }

        // "\uffff" sorts after every member: the call goes after the properties, before the events.
        return valueCode is null ? [] : [InsertSorted(Normalize(component), "\uffff", $"{Access(provider, method)}({(Normalize(component) == "this" ? "this" : Ref(component))}, {valueCode});")];
    }

    /// <summary>
    ///  Writes a simple data binding of a component's property (the plan's DB.1):
    ///  <c>this.textBox1.DataBindings.Add(new System.Windows.Forms.Binding("Text", this.source, "Member", true));</c>, one
    ///  statement per bound property, among the component's properties as Visual Studio sorts them. The binding of the
    ///  property is replaced when there is one; a null <paramref name="bindingCode"/> removes it.
    /// </summary>
    public IReadOnlyList<TextEdit> SetBinding(string component, string property, string? bindingCode)
    {
        DesignerStatement? existing = BindingStatement(component, property);
        bindingCode = bindingCode is null ? null : Localize(bindingCode);
        if (existing is not null)
        {
            if (bindingCode is null)
            {
                return Pruned([Delete(existing.LineSpan)]);
            }

            ArgumentSyntax value = ((InvocationExpressionSyntax)((ExpressionStatementSyntax)existing.Node).Expression).ArgumentList.Arguments[0];
            return SyntaxFactory.ParseExpression(bindingCode).IsEquivalentTo(value.Expression, topLevel: false)
                ? []
                : [Apply(new TextEdit(value.SpanStart, value.Span.End, bindingCode))];
        }

        return bindingCode is null ? [] : [InsertSorted(Normalize(component), "DataBindings", $"{Access(Normalize(component), "DataBindings.Add")}({bindingCode});")];
    }

    /// <summary>
    ///  Writes an ImageList's images, one statement each, in order: <c>this.imageList1.Images.Add("key",
    ///  ((System.Drawing.Image)(resources.GetObject("imageList1.Images0"))));</c>. Its <c>ImageStream</c> and its
    ///  <c>Images.SetKeyName</c>, <c>Images.Add</c> and <c>Images.AddRange</c> statements are replaced. Visual Studio
    ///  writes an ImageStream (a strip of bitmaps at ImageSize): an image each keeps vector images (SVG, metafiles) as
    ///  they are. Returns the .resx names the old statements used, for the caller to remove from the .resx.
    /// </summary>
    public IReadOnlyList<string> SetImageListImages(string component, IReadOnlyList<(string Key, string ResxName)> images)
    {
        string list = Normalize(component);
        List<string> oldNames = [];
        foreach (DesignerStatement statement in Code.Statements.Where(s => s.Component == list
            && ((s.Kind == StatementKind.Assign && s.Member == "ImageStream") || (s.Kind == StatementKind.Call && s.Member is "Images.SetKeyName" or "Images.Add" or "Images.AddRange"))).Reverse().ToList())
        {
            oldNames.AddRange(statement.Node.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "GetObject" } && i.ArgumentList.Arguments is [{ Expression: LiteralExpressionSyntax }, ..])
                .Select(i => ((LiteralExpressionSyntax)i.ArgumentList.Arguments[0].Expression).Token.ValueText));
            Delete(statement.LineSpan);
        }

        if (images.Count > 0)
        {
            EnsureResources();
        }

        foreach ((string key, string resxName) in images)
        {
            InsertSorted(list, "Images", $"{Access(list, "Images.Add")}({CodeValueWriter.Write(key)}, ((System.Drawing.Image)(resources.GetObject({CodeValueWriter.Write(resxName)}))));");
        }

        return oldNames;
    }

    /// <summary>The properties of a component bound in the code, in order: each <c>DataBindings.Add(new Binding("Property", ...))</c>.</summary>
    public IReadOnlyList<string> BoundProperties(string component)
        => [.. Code.Statements.Where(s => IsBindingOf(s, Normalize(component))).Select(s => BindingProperty(s)!)];

    private DesignerStatement? BindingStatement(string component, string property)
        => Code.Statements.FirstOrDefault(s => IsBindingOf(s, Normalize(component)) && BindingProperty(s) == property);

    private static bool IsBindingOf(DesignerStatement statement, string component)
        => statement is { Kind: StatementKind.Call, Member: "DataBindings.Add" } && statement.Component == component && BindingProperty(statement) is not null;

    /// <summary>The bound property of a <c>DataBindings.Add(new Binding("Text", ...))</c> statement, or null.</summary>
    private static string? BindingProperty(DesignerStatement statement)
        => statement.Node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: BaseObjectCreationExpressionSyntax { ArgumentList.Arguments: [{ Expression: LiteralExpressionSyntax literal }, ..] } }] } }
            && literal.IsKind(SyntaxKind.StringLiteralExpression) ? literal.Token.ValueText : null;

    /// <summary>
    ///  The code of a <c>Binding</c>, as Visual Studio writes it: <c>new System.Windows.Forms.Binding("Text", source, "Member", true)</c>,
    ///  with the update mode, null value, format string and format provider when any is not the default (OnValidation,
    ///  none, none, none), and an object initializer for what the constructors do not take.
    /// </summary>
    public static string BindingCode(string property, string sourceCode, string member, bool formattingEnabled = true, string? updateMode = null, string? nullValueCode = null, string? formatString = null,
        string? formatInfoCode = null, string? controlUpdateMode = null, string? dataSourceNullValueCode = null)
    {
        string code = $"new System.Windows.Forms.Binding({CodeValueWriter.Write(property)}, {sourceCode}, {CodeValueWriter.Write(member)}, {(formattingEnabled ? "true" : "false")}";
        if ((updateMode is not null && updateMode != "OnValidation") || nullValueCode is not null || !string.IsNullOrEmpty(formatString) || formatInfoCode is not null)
        {
            code += $", System.Windows.Forms.DataSourceUpdateMode.{updateMode ?? "OnValidation"}, {nullValueCode ?? "null"}, {CodeValueWriter.Write(formatString ?? "")}";
            code += formatInfoCode is null ? "" : $", {formatInfoCode}";
        }

        List<string> properties = [];
        if (controlUpdateMode is not null && controlUpdateMode != "OnPropertyChanged")
        {
            properties.Add($"ControlUpdateMode = System.Windows.Forms.ControlUpdateMode.{controlUpdateMode}");
        }

        if (dataSourceNullValueCode is not null)
        {
            properties.Add($"DataSourceNullValue = {dataSourceNullValueCode}");
        }

        return code + (properties.Count == 0 ? ")" : $") {{ {string.Join(", ", properties)} }}");
    }

    /// <summary>The code of a binding's format provider (the last argument of the longest constructor), or null.</summary>
    public string? BindingFormatInfoCode(string component, string property)
        => BindingStatement(component, property)?.Node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: BaseObjectCreationExpressionSyntax { ArgumentList.Arguments: { Count: 8 } arguments } }] } }
            && !arguments[7].Expression.IsKind(SyntaxKind.NullLiteralExpression) ? arguments[7].Expression.ToString() : null;

    /// <summary>
    ///  Puts a control in a cell of a table layout panel, as Visual Studio writes it: <c>Controls.Add(this.x, column, row)</c>.
    ///  A control already in that panel keeps its statement and only its cell changes; one coming from elsewhere is
    ///  added after the panel's other controls.
    /// </summary>
    public IReadOnlyList<TextEdit> SetCell(string component, string parent, int column, int row)
    {
        string cell = string.Create(System.Globalization.CultureInfo.InvariantCulture, $", {column}, {row}");
        DesignerStatement? add = Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Call && s.Member?.EndsWith("Controls.Add", StringComparison.Ordinal) == true && Adds(s, component));
        if (add is not null && AddTarget(add) == parent && add.Node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax invocation })
        {
            string arguments = $"({Ref(component)}{cell})";
            return invocation.ArgumentList.ToString() == arguments ? [] : [Apply(new TextEdit(invocation.ArgumentList.SpanStart, invocation.ArgumentList.Span.End, arguments))];
        }

        List<TextEdit> edits = [.. RemoveFromParent(component)];
        edits.Add(AddToParent(component, parent, atBack: true, cell));
        return Pruned(edits);
    }

    private IReadOnlyList<TextEdit> SetParent(string component, string? newParent, bool atBack)
    {
        List<TextEdit> edits = [.. RemoveFromParent(component)];
        edits.Add(AddToParent(component, newParent, atBack));
        return Pruned(edits);
    }

    /// <summary>Removes the control's <c>Controls.Add</c> (or its item of an <c>AddRange</c>).</summary>
    private List<TextEdit> RemoveFromParent(string component)
    {
        List<TextEdit> edits = [];
        DesignerStatement? add = Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Call && s.Member?.EndsWith("Controls.Add", StringComparison.Ordinal) == true && Adds(s, component));
        if (add is not null)
        {
            edits.Add(Apply(new TextEdit(add.LineSpan.Start, add.LineSpan.End, "")));
        }
        else if (Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.Call && s.Member?.EndsWith("Controls.AddRange", StringComparison.Ordinal) == true && Adds(s, component)) is { } range)
        {
            edits.Add(Apply(RemoveReference(range, component)));
        }

        return edits;
    }

    /// <summary>
    ///  Adds <c>this.component.Event += new DelegateType(this.handler);</c> (<c>+= this.handler;</c> with
    ///  <see cref="DesignerCodeStyle.MethodGroupEvents"/>) after the component's other statements.
    /// </summary>
    public IReadOnlyList<TextEdit> AddEventHandler(string component, string eventName, string delegateTypeName, string handler)
    {
        string target = Normalize(component);
        if (Code.Statements.Any(s => s.Kind == StatementKind.AttachEvent && s.Component == target && s.Member == eventName && DesignerLoader.HandlerName(s.Value!) == handler))
        {
            return [];
        }

        string line = Style.MethodGroupEvents
            ? $"{Access(target, eventName)} += this.{handler};"
            : $"{Access(target, eventName)} += new {delegateTypeName}(this.{handler});";
        string section = target == "this" ? Code.ClassName : target;
        DesignerStatement? last = Code.Statements.LastOrDefault(s => s.Block == section && s.Component == target && !s.IsLayoutCall);
        if (last is null && _inheritedNames.Contains(target))
        {
            // The first statement on a component of the base class: in a section of its own, made when missing.
            return [InsertSorted(target, "\uffff", line)];
        }

        int position = last?.LineSpan.End ?? SectionEnd(section);
        return [Apply(new TextEdit(position, position, $"{StatementIndent()}{line}{NewLine}"))];
    }

    /// <summary>Removes an event hookup.</summary>
    public IReadOnlyList<TextEdit> RemoveEventHandler(string component, string eventName, string handler)
    {
        string target = Normalize(component);
        DesignerStatement? statement = Code.Statements.FirstOrDefault(s => s.Kind == StatementKind.AttachEvent && s.Component == target && s.Member == eventName && DesignerLoader.HandlerName(s.Value!) == handler);
        return statement is null ? [] : Pruned([Delete(statement.LineSpan)]);
    }

    private string Normalize(string component) => component == Code.ClassName ? "this" : component;

    /// <summary>A member of a component as code names it: <c>this.Text</c> (the root), <c>this.button1.Text</c>, <c>label1.Text</c> (a local).</summary>
    private string Access(string target, string member) => target == "this" ? $"this.{member}" : $"{Ref(target)}.{member}";

    /// <summary>A component as code names it: <c>this.button1</c>, or <c>label1</c> for a local of InitializeComponent.</summary>
    private string Ref(string component)
    {
        // A part's owner decides (splitContainer1.Panel1).
        int dot = component.IndexOf('.', StringComparison.Ordinal);
        return IsLocal(dot < 0 ? component : component[..dot]) ? component : $"this.{component}";
    }

    /// <summary>
    ///  Code the callers wrote with every component as a field (<c>this.label1</c>, as <see cref="CodeValueWriter"/> and
    ///  the clipboard name them), for this file: a local of InitializeComponent loses its <c>this.</c>. By the syntax
    ///  tree (as <see cref="DesignerCode.Qualify"/> does the reverse): a string that holds such text is left alone, the
    ///  hole of an interpolated string is not. The code is an expression, a list of arguments, or statements.
    /// </summary>
    private string Localize(string code)
    {
        if ((Code.Locals.Count == 0 && _pendingLocals.Count == 0) || !code.Contains("this.", StringComparison.Ordinal))
        {
            return code;
        }

        bool statements = code.AsSpan().TrimEnd().EndsWith(";");
        string prefix = statements ? "{" : "_(";
        SyntaxNode root = statements ? SyntaxFactory.ParseStatement($"{prefix}{code}}}") : SyntaxFactory.ParseExpression($"{prefix}{code})");
        foreach (MemberAccessExpressionSyntax access in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Where(a => a.Expression is ThisExpressionSyntax && IsLocal(a.Name.Identifier.Text)).OrderByDescending(a => a.SpanStart))
        {
            code = code.Remove(access.SpanStart - prefix.Length, access.Name.SpanStart - access.SpanStart);
        }

        return code;
    }

    private DesignerStatement? Find(StatementKind kind, string component, string member)
        => Code.Statements.FirstOrDefault(s => s.Kind == kind && s.Component == component && s.Member == member);

    /// <summary>Inserts a statement among the component's statements in its section, by member name; events stay last.</summary>
    private TextEdit InsertSorted(string component, string member, string line)
    {
        string section = component == "this" ? Code.ClassName : component;
        List<DesignerStatement> own = [.. Code.Statements.Where(s => s.Element is null && s.Block == section && s.Component == component && !s.IsLayoutCall && s.Kind is StatementKind.Assign or StatementKind.Call or StatementKind.AttachEvent)];
        DesignerStatement? before = own.FirstOrDefault(s => s.Kind == StatementKind.AttachEvent || string.Compare(SortKey(s), member, StringComparison.OrdinalIgnoreCase) > 0);
        int position;
        if (before is not null)
        {
            position = before.LineSpan.Start;
            if (own.IndexOf(before) == 0 && Code.Sections.FirstOrDefault(h => h.Name == section) is { } header && header.LineSpan.End > position)
            {
                position = header.LineSpan.End;
            }
        }
        else if (own.Count > 0)
        {
            position = own[^1].LineSpan.End;
        }
        else if (Code.Sections.FirstOrDefault(h => h.Name == section) is { } header)
        {
            position = header.LineSpan.End;
        }
        else if (Code.InConstructor)
        {
            // A constructor has no sections: after the component's creation; the root's first.
            position = Code.Statements.FirstOrDefault(s => s.Element is null && s.Kind is StatementKind.Create or StatementKind.Local && s.Component == component)?.LineSpan.End
                ?? FirstStatementPosition();
        }
        else
        {
            // No section yet: create one before the root's.
            int at = Code.Sections.FirstOrDefault(s => s.Name == Code.ClassName)?.LineSpan.Start ?? BodyInsertPosition();
            string indent = StatementIndent();
            return Apply(new TextEdit(at, at, $"{indent}// {NewLine}{indent}// {section}{NewLine}{indent}// {NewLine}{indent}{line}{NewLine}"));
        }

        return Apply(new TextEdit(position, position, $"{StatementIndent()}{line}{NewLine}"));
    }

    private static string SortKey(DesignerStatement statement) => statement.Member!.Split('.')[0];

    private TextEdit AddToParent(string component, string? parent, bool atBack = false, string? cell = null)
    {
        string target = parent is null || parent == Code.ClassName ? "this" : parent;
        string section = SectionOf(target);
        string line = $"{Access(target, "Controls.Add")}({Ref(component)}{cell});";
        // Controls.Add order is z-order, front first (the first control added gets index 0, the top). A new or moved
        // control comes to the front, as a dropped control does: its Controls.Add goes before the parent's first one.
        // Sent to the back: after the parent's last one.
        if (atBack && Code.Statements.LastOrDefault(s => s.Block == section && AddTarget(s) == target) is { } lastAdd)
        {
            return Apply(new TextEdit(lastAdd.LineSpan.End, lastAdd.LineSpan.End, $"{StatementIndent()}{line}{NewLine}"));
        }

        DesignerStatement? firstAdd = Code.Statements.FirstOrDefault(s => s.Block == section && AddTarget(s) == target);
        if (firstAdd is not null)
        {
            return Apply(new TextEdit(firstAdd.LineSpan.Start, firstAdd.LineSpan.Start, $"{StatementIndent()}{line}{NewLine}"));
        }

        // A part's first child (Panel2's): after the adds of the parts before it (Panel1's), as Visual Studio orders them.
        if (target.Contains('.', StringComparison.Ordinal)
            && Code.Statements.LastOrDefault(s => s.Block == section && AddTarget(s) is { } other && other.StartsWith(section + ".", StringComparison.Ordinal) && string.CompareOrdinal(other, target) < 0) is { } previous)
        {
            return Apply(new TextEdit(previous.LineSpan.End, previous.LineSpan.End, $"{StatementIndent()}{line}{NewLine}"));
        }

        // A container's first child: Visual Studio writes a container's Controls.Add calls first in its section, and the
        // root's among its properties.
        return target != "this" && Code.Sections.FirstOrDefault(h => h.Name == section) is { } header
            ? Apply(new TextEdit(header.LineSpan.End, header.LineSpan.End, $"{StatementIndent()}{line}{NewLine}"))
            : InsertSorted(target, "Controls", line);
    }

    /// <summary>Whether a statement mentions <c>this.name</c> (or the bare field).</summary>
    private static bool References(SyntaxNode node, string name)
        => node.DescendantNodes().OfType<IdentifierNameSyntax>().Any(i => i.Identifier.Text == name && IsFieldReference(i));

    private static bool IsFieldReference(IdentifierNameSyntax identifier) => DesignerCode.IsReference(identifier);

    /// <summary>Whether a <c>Controls.Add</c> or <c>AddRange</c> puts the component in a parent; not whether it is the parent (<c>this.panel1.Controls.Add(this.button1)</c> for panel1).</summary>
    private static bool Adds(DesignerStatement statement, string name)
        => statement.Node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call } && call.ArgumentList.Arguments.Any(a => a.Expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(i => i.Identifier.Text == name && IsFieldReference(i)));

    /// <summary>Removes the statement, or only the array element when the reference is one item of an AddRange array.</summary>
    private TextEdit RemoveReference(DesignerStatement statement, string name)
    {
        InitializerExpressionSyntax? array = statement.Node.DescendantNodes().OfType<InitializerExpressionSyntax>()
            .FirstOrDefault(i => i.Expressions.Any(e => References(e, name) || (e is MemberAccessExpressionSyntax m && m.Name.Identifier.Text == name)));
        if (array is not null && array.Expressions.Count > 1)
        {
            int index = array.Expressions.IndexOf(e => References(e, name) || (e is MemberAccessExpressionSyntax m && m.Name.Identifier.Text == name));
            SeparatedSyntaxList<ExpressionSyntax> items = array.Expressions;

            // An item and what separates it from the next one; the last item with the separator before it.
            (int start, int end) = index < items.Count - 1
                ? (items[index].SpanStart, items[index + 1].SpanStart)
                : (items.GetSeparator(index - 1).SpanStart, items[index].Span.End);
            return new TextEdit(start, end, "");
        }

        return new TextEdit(statement.LineSpan.Start, statement.LineSpan.End, "");
    }

    private int SectionEnd(string section)
    {
        DesignerStatement? last = Code.Statements.LastOrDefault(s => s.Block == section && !s.IsLayoutCall);
        return last?.LineSpan.End ?? BodyInsertPosition();
    }

    /// <summary>Before the closing layout calls (ResumeLayout/PerformLayout/EndInit) at the end of the body.</summary>
    /// <summary>The start of InitializeComponent's first statement, its section header included; else where the body takes one.</summary>
    private int FirstStatementPosition()
    {
        int? statement = Code.Statements.FirstOrDefault()?.LineSpan.Start;
        int? header = Code.Sections.FirstOrDefault()?.LineSpan.Start;
        return (statement, header) switch
        {
            (int a, int b) => Math.Min(a, b),
            (int a, null) => a,
            (null, int b) => b,
            _ => BodyInsertPosition(),
        };
    }

    private int BodyInsertPosition()
    {
        IReadOnlyList<DesignerStatement> statements = Code.Statements;
        int i = statements.Count;
        while (i > 0 && statements[i - 1].IsLayoutCall && statements[i - 1].Member is "ResumeLayout" or "PerformLayout" or "EndInit")
        {
            i--;
        }

        return i < statements.Count ? statements[i].LineSpan.Start : LineStart(Code.InitializeComponent.Body!.CloseBraceToken.SpanStart);
    }

    private string StatementIndent()
        => Code.Statements.FirstOrDefault() is { } first ? Code.IndentOf(first.Node) : Code.IndentOf(Code.InitializeComponent) + "    ";

    private string MemberIndent() => Code.IndentOf(Code.InitializeComponent);

    private int LineStart(int position) => Code.Tree.GetText().Lines.GetLineFromPosition(position).Start;

    private TextEdit Delete(TextSpan span) => Apply(new TextEdit(span.Start, span.End, ""));

    /// <summary>Applies edits given against the current text, from the last to the first (offsets stay valid).</summary>
    private IReadOnlyList<TextEdit> ApplyAll(IEnumerable<TextEdit> edits)
    {
        List<TextEdit> ordered = [.. edits.Distinct().OrderByDescending(e => e.Start).ThenByDescending(e => e.End)];
        for (int i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].End > ordered[i - 1].Start)
            {
                // Overlapping edits (a line removed that also contained a reference): keep the outer one.
                ordered.RemoveAt(ordered[i].End - ordered[i].Start >= ordered[i - 1].End - ordered[i - 1].Start ? i - 1 : i);
                i--;
            }
        }

        foreach (TextEdit edit in ordered)
        {
            Apply(edit);
        }

        return ordered;
    }

    private TextEdit Apply(TextEdit edit)
    {
        edit = edit with { NewText = _unqualified ? Unqualify(Shorten(edit.NewText)) : Shorten(edit.NewText) };
        string text = string.Concat(Text.AsSpan(0, edit.Start), edit.NewText, Text.AsSpan(edit.End));
        Code = DesignerCode.Parse(text, _inheritedNames);
        return edit;
    }
}
