// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.VisualBasic;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace WinFormsNT.Designer.Serialization.VisualBasic;

/// <summary>
///  A handler wired by a <c>Handles</c> clause: the method, and the component (<c>this</c> for
///  <c>Me</c>/<c>MyBase</c>/<c>MyClass</c>, else the WithEvents field as written) and event of one item of its clause.
/// </summary>
public sealed record HandlesBinding(string Component, string Event, string Handler)
{
    /// <summary>The same binding, ignoring case as VB does.</summary>
    public bool Matches(HandlesBinding other)
        => string.Equals(Component, other.Component, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Event, other.Event, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Handler, other.Handler, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
///  The Visual Basic half of a form (Form1.vb): what <see cref="CodeBehind"/> does for C#, in VB as Visual Studio
///  writes it. Names ignore case. Handler stubs are <c>Private Sub Button1_Click(sender As Object, e As EventArgs)</c>,
///  an empty line and <c>End Sub</c>, wired by a <c>Handles</c> clause (<see cref="SetHandles"/>). The text is otherwise
///  never touched.
/// </summary>
public static class VisualBasicCode
{
    private static readonly VisualBasicParseOptions s_options = new(LanguageVersion.Latest);

    public static SyntaxTree Parse(string text) => VisualBasicSyntaxTree.ParseText(text, s_options);

    /// <summary>The project's root namespace in front of a namespace the file writes (none: the root itself; <c>Global.X</c>: X).</summary>
    public static string? FullNamespace(string? rootNamespace, string? written)
    {
        if (written is { Length: > 0 } && written.StartsWith("Global", StringComparison.OrdinalIgnoreCase)
            && (written.Length == 6 || written[6] == '.'))
        {
            return written.Length == 6 ? null : written[7..];
        }

        return (rootNamespace is { Length: > 0 }, written is { Length: > 0 }) switch
        {
            (true, true) => $"{rootNamespace}.{written}",
            (true, false) => rootNamespace,
            (false, true) => written,
            _ => null,
        };
    }

    /// <summary>The namespaces a class is declared in, as the file writes them (joined by dots), or empty.</summary>
    public static string Scope(SyntaxNode type)
    {
        string namespaces = string.Join(".", type.Ancestors().OfType<NamespaceBlockSyntax>().Reverse().Select(n => n.NamespaceStatement.Name.ToString().Replace(" ", "", StringComparison.Ordinal)));
        return namespaces + string.Concat(type.Ancestors().OfType<TypeBlockSyntax>().Reverse().Select(t => "+" + t.BlockStatement.Identifier.ValueText));
    }

    /// <summary>The class blocks named <paramref name="className"/> (ignoring case), in any namespace of the file.</summary>
    public static IEnumerable<ClassBlockSyntax> Classes(SyntaxTree tree, string className)
        => tree.GetRoot().DescendantNodes().OfType<ClassBlockSyntax>().Where(c => string.Equals(c.ClassStatement.Identifier.ValueText, className, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<ClassBlockSyntax> Parts(SyntaxTree tree, string className, string? scope)
        => Classes(tree, className).Where(c => scope is null || string.Equals(Scope(c), scope, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    ///  Whether <paramref name="text"/> declares a part of the class: a class of that name in the same place.
    ///  VB needs <c>Partial</c> on one part only, so any declaration of the name counts.
    /// </summary>
    public static bool DeclaresPart(string text, string className, string scope)
        => text.Contains(className, StringComparison.OrdinalIgnoreCase) && Parts(Parse(text), className, scope).Any();

    /// <summary>The methods of the class (every part in the file): parameter types as C# names them (<c>object</c>, <c>EventArgs</c>).</summary>
    public static IReadOnlyList<CodeMethod> Methods(string text, string className)
    {
        SyntaxTree tree = Parse(text);
        return [.. Classes(tree, className).SelectMany(c => c.Members.OfType<MethodBlockSyntax>()).Select(m =>
        {
            MethodStatementSyntax statement = m.SubOrFunctionStatement;
            int line = statement.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            return new CodeMethod(statement.Identifier.ValueText, [.. (statement.ParameterList?.Parameters ?? default).Select(p => p.AsClause is { } asClause ? CSharpType(asClause.Type) : "object")], line)
            {
                BodyLine = statement.GetLocation().GetLineSpan().EndLinePosition.Line + 2,
            };
        })];
    }

    /// <summary>A VB type as C# names it, for comparing a handler's parameters with a delegate's.</summary>
    public static string CSharpType(TypeSyntax type)
    {
        try
        {
            return new VisualBasicToCSharp().Type(type).Replace("global::", "", StringComparison.Ordinal);
        }
        catch (UntranslatableException)
        {
            return type.ToString();
        }
    }

    /// <summary>A C# type name (<c>object</c>, <c>System.EventHandler&lt;T&gt;</c>) as VB writes it (<c>Object</c>, <c>(Of T)</c>).</summary>
    public static string TypeName(string csharpName)
    {
        Microsoft.CodeAnalysis.CSharp.Syntax.TypeSyntax parsed = Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseTypeName(csharpName);
        try
        {
            return CSharpToVisualBasic.Type(parsed);
        }
        catch (NotSupportedException)
        {
            return csharpName;
        }
    }

    /// <summary>
    ///  Whether the file can use <paramref name="typeNamespace"/>'s types by their short names: an <c>Imports</c> of it,
    ///  one of the project's (<paramref name="projectImports"/>), or the class is inside it.
    /// </summary>
    public static bool Imports(string text, string className, string typeNamespace, IEnumerable<string>? projectImports = null)
    {
        SyntaxTree tree = Parse(text);
        CompilationUnitSyntax root = (CompilationUnitSyntax)tree.GetRoot();
        IEnumerable<string> imports = root.Imports.SelectMany(i => i.ImportsClauses).OfType<SimpleImportsClauseSyntax>().Where(c => c.Alias is null)
            .Select(c => StripGlobal(c.Name.ToString())).Concat(projectImports ?? []);
        if (imports.Contains(typeNamespace, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        return Classes(tree, className).Any(c => c.Ancestors().OfType<NamespaceBlockSyntax>().Select(n => StripGlobal(n.NamespaceStatement.Name.ToString()))
            .Any(ns => string.Equals(ns, typeNamespace, StringComparison.OrdinalIgnoreCase) || ns.StartsWith(typeNamespace + ".", StringComparison.OrdinalIgnoreCase)));
    }

    private static string StripGlobal(string name) => name.StartsWith("Global.", StringComparison.OrdinalIgnoreCase) ? name[7..] : name;

    /// <summary>
    ///  Adds <c>Private Sub name(parameters)</c>, an empty line and <c>End Sub</c> after the class's last member (a blank
    ///  line between), as Visual Studio writes a handler. Returns the new text and the method's 1-based line.
    /// </summary>
    /// <param name="parameters">The parameters, their types as C# names them (written as VB names them).</param>
    /// <exception cref="InvalidOperationException">The file has no declaration of the class.</exception>
    public static (string Text, int Line) AddMethod(string text, string className, string name, IReadOnlyList<(string Type, string Name)> parameters)
    {
        SyntaxTree tree = Parse(text);
        ClassBlockSyntax type = Classes(tree, className).FirstOrDefault()
            ?? throw new InvalidOperationException($"The code file has no class {className}.");
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string classIndent = Indent(text, type.ClassStatement.SpanStart);
        string memberIndent = type.Members.Count > 0 ? Indent(text, type.Members[0].SpanStart) : classIndent + "    ";
        int position = type.Members.Count > 0 ? LineEnd(text, type.Members[^1].Span.End)
            : LineEnd(text, (type.Implements.LastOrDefault() as SyntaxNode ?? type.Inherits.LastOrDefault() as SyntaxNode ?? type.ClassStatement).Span.End);
        string signature = string.Join(", ", parameters.Select(p => $"{CSharpToVisualBasic.Identifier(p.Name)} As {TypeName(p.Type)}"));
        string method = $"{memberIndent}Private Sub {CSharpToVisualBasic.Identifier(name)}({signature}){newLine}{newLine}{memberIndent}End Sub{newLine}";
        string inserted = (type.Members.Count > 0 ? newLine : "") + method;
        string result = text.Insert(position, inserted);
        int line = CountLines(result, position + (type.Members.Count > 0 ? newLine.Length : 0)) + 1;
        return (result, line);
    }

    /// <summary>The <c>Handles</c> items of the class's methods in the file, in order.</summary>
    public static IReadOnlyList<HandlesBinding> Handles(string text, string className)
        => [.. HandlesItems(Parse(text), className).Select(h => h.Binding)];

    private sealed record HandlesItem(MethodStatementSyntax Method, HandlesClauseItemSyntax Item, HandlesBinding Binding);

    private static IEnumerable<HandlesItem> HandlesItems(SyntaxTree tree, string className)
    {
        foreach (MethodStatementSyntax method in Classes(tree, className).SelectMany(c => c.Members.OfType<MethodBlockSyntax>()).Select(m => m.SubOrFunctionStatement))
        {
            foreach (HandlesClauseItemSyntax item in method.HandlesClause?.Events ?? default)
            {
                string? component = item.EventContainer switch
                {
                    KeywordEventContainerSyntax => "this",
                    WithEventsEventContainerSyntax withEvents => withEvents.Identifier.ValueText,
                    _ => null,
                };
                if (component is not null)
                {
                    yield return new HandlesItem(method, item, new HandlesBinding(component, item.EventMember.Identifier.ValueText, method.Identifier.ValueText));
                }
            }
        }
    }

    /// <summary>
    ///  Sets the <c>Handles</c> clauses of the class's methods in the file: removes the items <paramref name="remove"/>
    ///  matches, and adds each binding of <paramref name="add"/> to its handler (ignoring case) when the file declares it
    ///  (<c>MyBase.Load</c> for the root's events, as Visual Studio writes them). A clause left empty goes. Returns the
    ///  new text and the bindings it added.
    /// </summary>
    public static (string Text, IReadOnlyList<HandlesBinding> Added) SetHandles(string text, string className, Func<HandlesBinding, bool> remove, IReadOnlyList<HandlesBinding> add)
    {
        SyntaxTree tree = Parse(text);
        List<(TextSpan Span, string Text)> edits = [];
        List<HandlesBinding> added = [];
        foreach (MethodBlockSyntax block in Classes(tree, className).SelectMany(c => c.Members.OfType<MethodBlockSyntax>()))
        {
            MethodStatementSyntax method = block.SubOrFunctionStatement;
            string name = method.Identifier.ValueText;
            List<HandlesItem> items = [.. HandlesItems(tree, className).Where(h => h.Method == method)];
            List<string> kept = [.. (method.HandlesClause?.Events ?? default).Where(e => !items.Any(i => i.Item == e && remove(i.Binding))).Select(e => e.ToString().Trim())];
            List<HandlesBinding> adding = [.. add.Where(b => string.Equals(b.Handler, name, StringComparison.OrdinalIgnoreCase)
                && !items.Any(i => i.Binding.Matches(b) && !remove(i.Binding)) && !added.Any(a => a.Matches(b)))];
            int removed = (method.HandlesClause?.Events.Count ?? 0) - kept.Count;
            if (removed == 0 && adding.Count == 0)
            {
                continue;
            }

            kept.AddRange(adding.Select(b => $"{(b.Component == "this" ? "MyBase" : b.Component)}.{b.Event}"));
            added.AddRange(adding);
            if (method.HandlesClause is { } clause)
            {
                // From the end of what comes before the clause (the parameters or the As clause), so that no space is left.
                SyntaxToken before = clause.HandlesKeyword.GetPreviousToken();
                edits.Add(kept.Count == 0
                    ? (TextSpan.FromBounds(before.Span.End, clause.Span.End), "")
                    : (clause.Span, "Handles " + string.Join(", ", kept)));
            }
            else
            {
                int end = ((SyntaxNode?)method.AsClause ?? (SyntaxNode?)method.ParameterList)?.Span.End ?? method.Identifier.Span.End;
                edits.Add((new TextSpan(end, 0), " Handles " + string.Join(", ", kept)));
            }
        }

        string result = text;
        foreach ((TextSpan span, string replacement) in edits.OrderByDescending(e => e.Span.Start))
        {
            result = result[..span.Start] + replacement + result[span.End..];
        }

        return (result, added);
    }

    /// <summary>
    ///  Renames the uses of a designed component's field in the class (Phase 7; VB: D-602): <c>Me.oldName</c>,
    ///  the bare name where it is the field (no local or parameter of that name hides it), and <c>Handles oldName.Event</c>.
    ///  Names ignore case. Handler method names stay, as Visual Studio leaves them.
    /// </summary>
    public static string RenameField(string text, string className, string oldName, string newName)
        => Rename(text, FieldTokens(Parse(text), className, oldName, null, null), newName);

    /// <summary>As <see cref="RenameField"/>, only in the parts of the designed class (<see cref="DeclaresPart"/>).</summary>
    public static string RenamePartField(string text, string className, string scope, string oldName, string newName)
        => Rename(text, FieldTokens(Parse(text), className, oldName, null, scope), newName);

    /// <summary>The 1-based lines where the class uses the field <paramref name="name"/>, as <see cref="RenameField"/> finds them.</summary>
    public static IReadOnlyList<int> FieldUses(string text, string className, string name, string? exceptMethod = null)
    {
        SyntaxTree tree = Parse(text);
        return [.. FieldTokens(tree, className, name, exceptMethod, null).Select(t => tree.GetLineSpan(t.Span).StartLinePosition.Line + 1).Distinct().Order()];
    }

    /// <summary>As <see cref="FieldUses"/>, in another file of the class: only in the parts of the designed class.</summary>
    public static IReadOnlyList<int> PartFieldUses(string text, string className, string scope, string name)
    {
        SyntaxTree tree = Parse(text);
        return [.. FieldTokens(tree, className, name, null, scope).Select(t => tree.GetLineSpan(t.Span).StartLinePosition.Line + 1).Distinct().Order()];
    }

    /// <summary>Renames the references to fields in a piece of VB (one statement of InitializeComponent the designer keeps as written).</summary>
    public static string RenameReferences(string statementText, IReadOnlyDictionary<string, string> renames)
    {
        if (renames.Count == 0)
        {
            return statementText;
        }

        // Parsed as the body of a method, so that statements of every kind are statements.
        const string Prefix = "Class C\nSub M()\n";
        SyntaxTree tree = Parse(Prefix + statementText + "\nEnd Sub\nEnd Class\n");
        List<(SyntaxToken Token, string Name)> tokens = [];
        foreach (IdentifierNameSyntax identifier in tree.GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (renames.TryGetValue(identifier.Identifier.ValueText, out string? renamed) && IsReference(identifier))
            {
                tokens.Add((identifier.Identifier, renamed));
            }
        }

        string result = Prefix + statementText;
        foreach ((SyntaxToken token, string name) in tokens.Where(t => t.Token.Span.End <= result.Length).OrderByDescending(t => t.Token.SpanStart))
        {
            result = result[..token.SpanStart] + CSharpToVisualBasic.Identifier(name) + result[token.Span.End..];
        }

        return result[Prefix.Length..];
    }

    private static string Rename(string text, List<SyntaxToken> tokens, string newName)
    {
        string result = text;
        foreach (SyntaxToken token in tokens.OrderByDescending(t => t.SpanStart))
        {
            result = result[..token.SpanStart] + CSharpToVisualBasic.Identifier(newName) + result[token.Span.End..];
        }

        return result;
    }

    private static List<SyntaxToken> FieldTokens(SyntaxTree tree, string className, string name, string? exceptMethod, string? scope)
    {
        List<SyntaxToken> tokens = [];
        foreach (ClassBlockSyntax type in Parts(tree, className, scope))
        {
            foreach (SyntaxNode node in type.DescendantNodes())
            {
                if (node.Ancestors().OfType<TypeBlockSyntax>().First() != type)
                {
                    continue;
                }

                if (exceptMethod is not null && node.Ancestors().OfType<MethodBlockSyntax>().Any(m => m.Parent == type && string.Equals(m.SubOrFunctionStatement.Identifier.ValueText, exceptMethod, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                switch (node)
                {
                    case IdentifierNameSyntax identifier when string.Equals(identifier.Identifier.ValueText, name, StringComparison.OrdinalIgnoreCase) && IsReference(identifier):
                        bool qualified = identifier.Parent is MemberAccessExpressionSyntax access && access.Name == identifier;
                        if (qualified || !Shadowed(identifier, name, type))
                        {
                            tokens.Add(identifier.Identifier);
                        }

                        break;
                    case WithEventsEventContainerSyntax container when string.Equals(container.Identifier.ValueText, name, StringComparison.OrdinalIgnoreCase):
                        tokens.Add(container.Identifier);
                        break;
                }
            }
        }

        return tokens;
    }

    /// <summary>
    ///  Whether an identifier names a field or a local: bare, or after <c>Me.</c>/<c>MyBase.</c>/<c>MyClass.</c>; not a
    ///  type or a namespace, another object's member, a named argument or an initializer's member.
    /// </summary>
    public static bool IsReference(IdentifierNameSyntax identifier) => identifier.Parent switch
    {
        MemberAccessExpressionSyntax m when m.Name == identifier => m.Expression is MeExpressionSyntax or MyBaseExpressionSyntax or MyClassExpressionSyntax,
        QualifiedNameSyntax or SimpleAsClauseSyntax or ObjectCreationExpressionSyntax or ArrayCreationExpressionSyntax => false,
        GetTypeExpressionSyntax or TypeOfExpressionSyntax or CastExpressionSyntax when IsTypeOf(identifier.Parent!, identifier) => false,
        TypeArgumentListSyntax or ArrayTypeSyntax or NullableTypeSyntax or InheritsStatementSyntax or ImplementsStatementSyntax => false,
        NameColonEqualsSyntax or NamedFieldInitializerSyntax or AttributeSyntax or SimpleImportsClauseSyntax or TypeConstraintSyntax => false,
        ImplementsClauseSyntax or NamespaceStatementSyntax or GenericNameSyntax => false,
        _ => true,
    };

    private static bool IsTypeOf(SyntaxNode parent, IdentifierNameSyntax identifier) => parent switch
    {
        GetTypeExpressionSyntax g => g.Type == identifier,
        TypeOfExpressionSyntax t => t.Type == identifier,
        CastExpressionSyntax c => c.Type == identifier,
        _ => false,
    };

    /// <summary>Whether a bare name is a parameter or a local of the member it is in (then it is not the field).</summary>
    private static bool Shadowed(IdentifierNameSyntax identifier, string name, TypeBlockSyntax type)
    {
        SyntaxNode? member = identifier.Ancestors().FirstOrDefault(a => a.Parent == type);
        if (member is null)
        {
            return false;
        }

        foreach (SyntaxNode node in member.DescendantNodes())
        {
            SyntaxNode? scope = node switch
            {
                ParameterSyntax p when string.Equals(p.Identifier.Identifier.ValueText, name, StringComparison.OrdinalIgnoreCase)
                    => p.Parent?.Parent is MethodBaseSyntax method ? method.Parent : p.Parent?.Parent,
                ModifiedIdentifierSyntax m when string.Equals(m.Identifier.ValueText, name, StringComparison.OrdinalIgnoreCase) && m.Parent?.Parent is LocalDeclarationStatementSyntax local
                    => local.Parent,
                // For x As Integer = ... declares x for the loop; For x = ... uses an existing variable, maybe the field (review of PR 61).
                ForStatementSyntax f when Declares(f.ControlVariable, name) => f.Parent,
                ForEachStatementSyntax f when Declares(f.ControlVariable, name) => f.Parent,
                CatchStatementSyntax c when c.IdentifierName is { } v && string.Equals(v.Identifier.ValueText, name, StringComparison.OrdinalIgnoreCase) => c.Parent,
                _ => null,
            };
            if (scope is not null && scope.Span.Contains(identifier.Span) && node.SpanStart <= identifier.SpanStart)
            {
                return true;
            }
        }

        return false;
    }

    private static bool Declares(VisualBasicSyntaxNode controlVariable, string name)
        => controlVariable is VariableDeclaratorSyntax declarator
            && declarator.Names.Any(n => string.Equals(n.Identifier.ValueText, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The whitespace before the first character of <paramref name="position"/>'s line.</summary>
    internal static string Indent(string text, int position)
    {
        int start = text.LastIndexOf('\n', Math.Max(0, position - 1)) + 1;
        int end = start;
        while (end < text.Length && (text[end] == ' ' || text[end] == '\t'))
        {
            end++;
        }

        return text[start..end];
    }

    private static int LineEnd(string text, int position)
    {
        int newLine = text.IndexOf('\n', position);
        return newLine < 0 ? text.Length : newLine + 1;
    }

    private static int CountLines(string text, int position)
    {
        int count = 0;
        for (int i = 0; i < position && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>The VB syntax errors of a file (WFD4004), at their lines.</summary>
    public static IEnumerable<Protocol.Messages.Diagnostic> SyntaxErrors(string text, string? path) => Parse(text).GetDiagnostics()
        .Where(d => d.Severity == DiagnosticSeverity.Error)
        .Take(20)
        .Select(d =>
        {
            FileLinePositionSpan position = d.Location.GetLineSpan();
            return new Protocol.Messages.Diagnostic(Protocol.Messages.DiagnosticSeverity.Error, "WFD4004", $"{d.Id}: {d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}")
            {
                Path = path,
                Line = position.StartLinePosition.Line + 1,
                Column = position.StartLinePosition.Character + 1,
            };
        });

    internal static StringBuilder AppendLine(this StringBuilder builder, string text, string newLine) => builder.Append(text).Append(newLine);
}
