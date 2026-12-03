// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WinFormsNT.Designer.Serialization;

/// <summary>A method of the form's class in the code-behind file: its name, parameter types (as written) and 1-based line.</summary>
public sealed record CodeMethod(string Name, IReadOnlyList<string> ParameterTypes, int Line)
{
    /// <summary>The first line inside the method's body (1-based; the empty line of a new stub), where the caret goes; its own line without a block body.</summary>
    public int BodyLine { get; init; }
}

/// <summary>
///  The user's half of a form (Form1.cs, Phase 7.2): the designer reads its methods and adds event handler stubs. The
///  text is otherwise never touched: a stub is inserted after the class's last member, in the file's indentation and
///  line endings.
/// </summary>
public static class CodeBehind
{
    /// <summary>The methods of <paramref name="className"/> in <paramref name="text"/> (every partial declaration in the file).</summary>
    public static IReadOnlyList<CodeMethod> Methods(string text, string className)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(text);
        return [.. Classes(tree, className).SelectMany(c => c.Members.OfType<MethodDeclarationSyntax>()).Select(m => new CodeMethod(
            m.Identifier.Text,
            [.. m.ParameterList.Parameters.Select(p => p.Type?.ToString() ?? "")],
            m.GetLocation().GetLineSpan().StartLinePosition.Line + 1)
        {
            BodyLine = m.Body is { } body ? body.OpenBraceToken.GetLocation().GetLineSpan().StartLinePosition.Line + 2 : m.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
        })];
    }

    /// <summary>
    ///  Renames the uses of a designed component's field in the form's class (Phase 7): <c>this.oldName</c> and
    ///  the bare <c>oldName</c>, except where a local, a parameter or a member of another object of that name is meant
    ///  (<c>other.oldName</c>, a method whose parameter or local is named <c>oldName</c>). Event handler method names
    ///  (<c>oldName_Click</c>) stay, as Visual Studio leaves them. Only the identifiers change; the rest is kept.
    /// </summary>
    public static string RenameField(string text, string className, string oldName, string newName)
        => Rename(text, FieldTokens(CSharpSyntaxTree.ParseText(text), className, oldName, null, null), newName);

    private static string Rename(string text, List<SyntaxToken> tokens, string newName)
    {
        string result = text;
        foreach (SyntaxToken token in tokens.OrderByDescending(t => t.SpanStart))
        {
            result = result[..token.SpanStart] + newName + result[token.Span.End..];
        }

        return result;
    }

    /// <summary>
    ///  Where a class is declared, to tell its parts in other files from another class of its name: its
    ///  namespaces from the outermost, joined by dots, then <c>+Name</c> for each type it is nested in. Empty for a class
    ///  of the global namespace.
    /// </summary>
    public static string Scope(ClassDeclarationSyntax type)
    {
        string namespaces = string.Join(".", type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString().Replace(" ", "", StringComparison.Ordinal)));
        return namespaces + string.Concat(type.Ancestors().OfType<TypeDeclarationSyntax>().Reverse().Select(t => "+" + t.Identifier.Text));
    }

    /// <summary>
    ///  Whether <paramref name="text"/> declares a part of the designed class: a <c>partial class</c> of that
    ///  name in the same place (<see cref="Scope"/>). A class of that name elsewhere, or one that is not partial, is
    ///  another class.
    /// </summary>
    public static bool DeclaresPart(string text, string className, string scope)
        => text.Contains(className, StringComparison.Ordinal) && Classes(CSharpSyntaxTree.ParseText(text), className).Any(c => IsPart(c, scope));

    /// <summary>
    ///  As <see cref="RenameField"/>, in another file of the class: only in the parts of the designed class
    ///  (<see cref="DeclaresPart"/>); a class of the same name declared elsewhere in the file is left alone.
    /// </summary>
    public static string RenamePartField(string text, string className, string scope, string oldName, string newName)
        => Rename(text, FieldTokens(CSharpSyntaxTree.ParseText(text), className, oldName, null, scope), newName);

    /// <summary>As <see cref="FieldUses"/>, in another file of the class: only in the parts of the designed class.</summary>
    public static IReadOnlyList<int> PartFieldUses(string text, string className, string scope, string name)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(text);
        return [.. FieldTokens(tree, className, name, null, scope).Select(t => tree.GetLineSpan(t.Span).StartLinePosition.Line + 1).Distinct().Order()];
    }

    private static bool IsPart(ClassDeclarationSyntax type, string scope)
        => type.Modifiers.Any(SyntaxKind.PartialKeyword) && Scope(type) == scope;

    /// <summary>
    ///  The 1-based lines of <paramref name="text"/> where the form's class uses a designed component's field
    ///  (GenerateMember: a field the code uses cannot become a local of InitializeComponent), each line once, in
    ///  order; found as <see cref="RenameField"/> finds them. <paramref name="exceptMethod"/> leaves a method of the class
    ///  out (InitializeComponent itself, for the designer file).
    /// </summary>
    public static IReadOnlyList<int> FieldUses(string text, string className, string name, string? exceptMethod = null)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(text);
        return [.. FieldTokens(tree, className, name, exceptMethod, null).Select(t => tree.GetLineSpan(t.Span).StartLinePosition.Line + 1).Distinct().Order()];
    }

    /// <summary>
    ///  The identifiers of the class that name the field <paramref name="name"/>: <c>this.name</c>, <c>base.name</c> and
    ///  the bare name where it is a value (<see cref="DesignerCode.IsReference"/>: not a type, a named argument, an
    ///  initializer's member or another object's member) that no local, parameter or nested type's member hides.
    /// </summary>
    private static List<SyntaxToken> FieldTokens(SyntaxTree tree, string className, string name, string? exceptMethod, string? scope)
    {
        List<SyntaxToken> tokens = [];
        foreach (ClassDeclarationSyntax type in Classes(tree, className).Where(c => scope is null || IsPart(c, scope)))
        {
            foreach (IdentifierNameSyntax identifier in type.DescendantNodes().OfType<IdentifierNameSyntax>().Where(n => n.Identifier.Text == name))
            {
                // A nested type's code names its own members.
                if (!DesignerCode.IsReference(identifier) || identifier.Ancestors().OfType<TypeDeclarationSyntax>().First() != type)
                {
                    continue;
                }

                bool qualified = identifier.Parent is MemberAccessExpressionSyntax access && access.Name == identifier;
                if ((qualified || !Shadowed(identifier, name, type))
                    && (exceptMethod is null || !identifier.Ancestors().OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == exceptMethod && m.Parent == type)))
                {
                    tokens.Add(identifier.Identifier);
                }
            }
        }

        return tokens;
    }

    /// <summary>
    ///  Whether a bare name is a local, a parameter or another variable in scope where it stands (then it is not the
    ///  field): every declaration of the name in the class's member the identifier is in, each with the span it is in
    ///  scope for (a parameter: its method, lambda or local function; a local: its block; a loop's, a catch's, a
    ///  pattern's or a query's variable: that statement, clause, block or query).
    /// </summary>
    private static bool Shadowed(IdentifierNameSyntax identifier, string name, TypeDeclarationSyntax type)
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
                ParameterSyntax p when p.Identifier.Text == name => p.Parent is BaseParameterListSyntax list ? list.Parent : p.Parent,
                VariableDeclaratorSyntax v when v.Identifier.Text == name => v.Parent?.Parent switch
                {
                    BaseFieldDeclarationSyntax => null,
                    LocalDeclarationStatementSyntax local => local.Parent,
                    { } owner => owner,
                    null => null,
                },
                SingleVariableDesignationSyntax d when d.Identifier.Text == name => d.Ancestors().FirstOrDefault(a => a is BlockSyntax or SwitchSectionSyntax
                    or AnonymousFunctionExpressionSyntax or ArrowExpressionClauseSyntax or MemberDeclarationSyntax),
                ForEachStatementSyntax f when f.Identifier.Text == name => f,
                CatchDeclarationSyntax c when c.Identifier.Text == name => c.Parent,
                LocalFunctionStatementSyntax function when function.Identifier.Text == name => function.Parent,
                FromClauseSyntax from when from.Identifier.Text == name => from.Ancestors().OfType<QueryExpressionSyntax>().LastOrDefault(),
                LetClauseSyntax let when let.Identifier.Text == name => let.Ancestors().OfType<QueryExpressionSyntax>().LastOrDefault(),
                JoinClauseSyntax join when join.Identifier.Text == name => join.Ancestors().OfType<QueryExpressionSyntax>().LastOrDefault(),
                QueryContinuationSyntax into when into.Identifier.Text == name => into,
                _ => null,
            };
            if (scope is not null && scope.Span.Contains(identifier.Span))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///  Whether the file can use <paramref name="typeNamespace"/>'s types by their short names: a <c>using</c> of it, or
    ///  the class is inside it. (Global usings of other files are not seen: a full name is always correct.)
    /// </summary>
    public static bool Imports(string text, string className, string typeNamespace)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(text);
        CompilationUnitSyntax root = (CompilationUnitSyntax)tree.GetRoot();
        IEnumerable<string> usings = root.DescendantNodes().OfType<UsingDirectiveSyntax>().Where(u => u.Alias is null && u.StaticKeyword.IsKind(SyntaxKind.None)).Select(u => u.Name?.ToString() ?? "");
        if (usings.Contains(typeNamespace, StringComparer.Ordinal))
        {
            return true;
        }

        // The class's own namespace and its parents.
        return Classes(tree, className).Any(c => c.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Select(n => n.Name.ToString())
            .Any(ns => ns == typeNamespace || ns.StartsWith(typeNamespace + ".", StringComparison.Ordinal)));
    }

    /// <summary>
    ///  Adds <c>private void name(parameters) { }</c> to the class, after its last member (a blank line between). Returns
    ///  the new text and the method's 1-based line.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file has no declaration of the class.</exception>
    public static (string Text, int Line) AddMethod(string text, string className, string name, IReadOnlyList<(string Type, string Name)> parameters)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(text);
        ClassDeclarationSyntax type = Classes(tree, className).FirstOrDefault()
            ?? throw new InvalidOperationException($"The code file has no class {className}.");
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string classIndent = Indent(text, type.SpanStart);
        string memberIndent = type.Members.Count > 0 ? Indent(text, type.Members[0].SpanStart) : classIndent + "    ";

        // After the last member's line (or the opening brace), with a blank line before the method when it follows one.
        int position = type.Members.Count > 0 ? LineEnd(text, type.Members[^1].Span.End) : LineEnd(text, type.OpenBraceToken.Span.End);
        string signature = string.Join(", ", parameters.Select(p => $"{p.Type} {p.Name}"));
        string method = $"{memberIndent}private void {name}({signature}){newLine}{memberIndent}{{{newLine}{newLine}{memberIndent}}}{newLine}";
        string inserted = (type.Members.Count > 0 ? newLine : "") + method;
        string result = text.Insert(position, inserted);
        int line = CountLines(result, position + (type.Members.Count > 0 ? newLine.Length : 0)) + 1;
        return (result, line);
    }

    private static IEnumerable<ClassDeclarationSyntax> Classes(SyntaxTree tree, string className)
        => tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className);

    /// <summary>The whitespace before the first character of <paramref name="position"/>'s line.</summary>
    private static string Indent(string text, int position)
    {
        int start = text.LastIndexOf('\n', Math.Max(0, position - 1)) + 1;
        int end = start;
        while (end < text.Length && (text[end] == ' ' || text[end] == '\t'))
        {
            end++;
        }

        return text[start..end];
    }

    /// <summary>The position just after the line break that ends <paramref name="position"/>'s line.</summary>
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
}
