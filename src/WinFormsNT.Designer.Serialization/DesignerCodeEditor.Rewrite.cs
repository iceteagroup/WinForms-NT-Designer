// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Serialization;

/// <summary>Rewriting the statements InitializeComponent already has in today's C# (the "Rewrite in Modern C#" commands).</summary>
public sealed partial class DesignerCodeEditor
{
    /// <summary>
    ///  Rewrites the statements of InitializeComponent the designer understands in the modern style <see cref="Style"/>
    ///  allows, in place: <c>this.button1 = new System.Windows.Forms.Button();</c> as <c>this.button1 = new();</c> (a value
    ///  of exactly the type of the field, local or property it is assigned to), <c>+= new System.EventHandler(this.h)</c>
    ///  as <c>+= this.h</c>, and <c>AddRange(new T[] { ... })</c> as <c>AddRange([ ... ])</c> where no other overload could
    ///  take it. Only those parts of a line change: its comments, its order and every line the designer does not
    ///  understand (or that does not parse) stay as they are. Types need <see cref="Types"/>; without it only the
    ///  event handlers change.
    /// </summary>
    /// <returns>The edits made, against the text as it was, from the last to the first.</returns>
    public IReadOnlyList<TextEdit> RewriteModern()
    {
        List<TextEdit> edits = [];
        foreach (StatementSyntax statement in RewritableStatements())
        {
            DesignerStatement first = Code.Statements.First(s => s.Node == statement);
            foreach (SyntaxNode node in statement.DescendantNodesAndSelf())
            {
                switch (node)
                {
                    case AssignmentExpressionSyntax { Parent: ExpressionStatementSyntax, Right: ObjectCreationExpressionSyntax creation } assignment
                        when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) && Style.TargetTypedNew:
                        if (ImplicitEdit(creation, TypeOfTarget(assignment.Left)) is { } implicitNew)
                        {
                            edits.Add(implicitNew);
                        }

                        break;

                    case LocalDeclarationStatementSyntax { Declaration: { Type: { IsVar: false } type } declaration } when Style.TargetTypedNew && Types is not null:
                        foreach (VariableDeclaratorSyntax variable in declaration.Variables)
                        {
                            if (variable.Initializer?.Value is ObjectCreationExpressionSyntax created && ImplicitEdit(created, Types(type.ToString())) is { } implicitLocal)
                            {
                                edits.Add(implicitLocal);
                            }
                        }

                        break;

                    case AssignmentExpressionSyntax { Right: ObjectCreationExpressionSyntax { Initializer: null, ArgumentList.Arguments: [{ NameColon: null, RefKindKeyword.RawKind: 0 } handler] } creation }
                        when first.Kind is StatementKind.AttachEvent or StatementKind.DetachEvent && Style.MethodGroupEvents
                            && handler.Expression is IdentifierNameSyntax or MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or IdentifierNameSyntax, Name: IdentifierNameSyntax }:
                        edits.Add(new TextEdit(creation.SpanStart, creation.Span.End, handler.Expression.ToString()));
                        break;

                    case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "AddRange" } access, ArgumentList.Arguments: [{ NameColon: null, Expression: ArrayCreationExpressionSyntax { Initializer: { } items } array }] }
                        when Style.CollectionExpressions && TypeOfTarget(access.Expression) is { } collection && DesignerCodeStyle.AddRangeTakesCollectionExpression(collection):
                        if (items.ToString().Contains('\n', StringComparison.Ordinal))
                        {
                            // Items a line each: the lines stay, only the brackets change.
                            edits.Add(new TextEdit(items.CloseBraceToken.SpanStart, items.CloseBraceToken.Span.End, "]"));
                            edits.Add(new TextEdit(array.SpanStart, items.OpenBraceToken.Span.End, "["));
                        }
                        else
                        {
                            edits.Add(new TextEdit(array.SpanStart, array.Span.End, $"[{string.Join(", ", items.Expressions.Select(e => e.ToString()))}]"));
                        }

                        break;
                }
            }
        }

        return ApplyRaw(edits);
    }

    /// <summary>
    ///  Writes the statements of InitializeComponent the designer understands, and the designer fields' declarations,
    ///  without <c>this.</c> before a member (unless a local of the method has its name) and with a type's short name
    ///  where the file's usings (and the project's global usings, <paramref name="importedNamespaces"/>) make it the
    ///  same type and nothing else of that name is in reach: <c>System.Drawing.Point</c> as <c>Point</c>. A name
    ///  another imported namespace (or the class's own) also has keeps its namespace. Needs <see cref="Types"/> for the
    ///  names; without it only <c>this.</c> goes.
    /// </summary>
    /// <returns>The edits made, against the text as it was, from the last to the first.</returns>
    public IReadOnlyList<TextEdit> RewriteShort(IEnumerable<string> importedNamespaces)
    {
        HashSet<string> imported = new(Code.Usings.Concat(importedNamespaces), StringComparer.Ordinal);
        List<string> own = [];
        for (string? ns = Code.Namespace; !string.IsNullOrEmpty(ns); ns = ns.Contains('.', StringComparison.Ordinal) ? ns[..ns.LastIndexOf('.')] : null)
        {
            own.Add(ns);
        }

        List<TextEdit> edits = [];
        IEnumerable<SyntaxNode> nodes = RewritableStatements().Cast<SyntaxNode>().Concat(Code.Fields.Select(f => f.Node.Declaration.Type).Distinct());
        foreach (SyntaxNode root in nodes)
        {
            foreach (SyntaxNode node in root.DescendantNodesAndSelf())
            {
                if (node is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax self, Name: IdentifierNameSyntax member } access
                    && access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && !Code.DeclaresInMethod(member.Identifier.Text))
                {
                    edits.Add(new TextEdit(self.SpanStart, access.OperatorToken.Span.End, ""));
                }
                else if (Types is not null && node is QualifiedNameSyntax or MemberAccessExpressionSyntax && IsOutermostName(node) && Segments(node) is { Count: > 1 } segments
                    && ShortStart(segments, imported, own) is int start && start > 0)
                {
                    edits.Add(new TextEdit(node.SpanStart, segments[start].SpanStart, ""));
                }
            }
        }

        return ApplyRaw(edits);
    }

    /// <summary>
    ///  The statements of InitializeComponent the rewrite may change: those the designer understands (not <see cref="StatementKind.Unknown"/>)
    ///  and that parse, each once (the elements of an initializer are statements of one line).
    /// </summary>
    private IEnumerable<StatementSyntax> RewritableStatements()
        => Code.Statements.Where(s => s.Kind != StatementKind.Unknown && !s.Node.ContainsDiagnostics).Select(s => s.Node).Distinct();

    /// <summary><c>new T(...)</c> as <c>new(...)</c> when <c>T</c> is the type it is assigned to; else null.</summary>
    private TextEdit? ImplicitEdit(ObjectCreationExpressionSyntax creation, Type? target)
    {
        if (target is null || Types is null || creation.ContainsDiagnostics || Types(creation.Type.ToString()) != target)
        {
            return null;
        }

        return new TextEdit(creation.NewKeyword.SpanStart, creation.Type.Span.End, creation.ArgumentList is null ? "new()" : "new");
    }

    /// <summary>
    ///  The type of what an assignment's left side (or a call's receiver) names: the root (<c>this</c>), a field or a
    ///  local, or a property path of one (<c>this.button1.FlatAppearance</c>). Null when it is not known.
    /// </summary>
    private Type? TypeOfTarget(ExpressionSyntax expression)
    {
        if (Types is null)
        {
            return null;
        }

        switch (expression)
        {
            case ThisExpressionSyntax:
                return Types(null);

            case IdentifierNameSyntax { Identifier.Text: var name }:
                if (Code.IsLocal(name))
                {
                    return Code.Locals.FirstOrDefault(l => l.Name == name)?.TypeName is { } local && local != "var" ? Types(local) : null;
                }

                return Code.Declares(name) ? FieldType(name) : Types(null) is { } rootType ? DesignerCodeStyle.MemberType(rootType, name) : null;

            case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: IdentifierNameSyntax { Identifier.Text: var name } } access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression):
                return Code.Fields.Any(f => f.Name == name) ? FieldType(name) : Types(null) is { } root ? DesignerCodeStyle.MemberType(root, name) : null;

            case MemberAccessExpressionSyntax { Name: IdentifierNameSyntax { Identifier.Text: var name } } access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression):
                return TypeOfTarget(access.Expression) is { } owner ? DesignerCodeStyle.MemberType(owner, name) : null;

            default:
                return null;
        }
    }

    private Type? FieldType(string name) => Code.Fields.FirstOrDefault(f => f.Name == name) is { } field ? Types!(field.TypeName) : null;

    /// <summary>Whether a dotted name is the whole of one (<c>System.Drawing.Color.Red</c>, not its <c>System.Drawing</c>).</summary>
    private static bool IsOutermostName(SyntaxNode node) => node.Parent switch
    {
        QualifiedNameSyntax qualified => qualified.Left != node,
        MemberAccessExpressionSyntax access => access.Expression != node,
        _ => true,
    };

    /// <summary>The identifiers of a name written <c>A.B.C</c> (as a type or as a value), or null when it is anything else.</summary>
    private static List<SimpleNameSyntax>? Segments(SyntaxNode node)
    {
        switch (node)
        {
            case IdentifierNameSyntax identifier:
                return [identifier];

            case QualifiedNameSyntax qualified when Segments(qualified.Left) is { } left:
                left.Add(qualified.Right);
                return left;

            case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && Segments(access.Expression) is { } left:
                left.Add(access.Name);
                return left;

            default:
                return null;
        }
    }

    /// <summary>
    ///  Where a dotted name can start: the index of its type's identifier when what comes before is a namespace the
    ///  file imports, and the type's bare name means that type and only it (no other imported namespace, nor the
    ///  class's own, has a type of the name; no field, local or member of the root is named so, unless it is a
    ///  property of that type, as <c>Font</c> is). Null when it cannot be shorter.
    /// </summary>
    private int? ShortStart(List<SimpleNameSyntax> segments, HashSet<string> imported, List<string> own)
    {
        for (int i = segments.Count - 1; i > 0; i--)
        {
            if (segments[..i].Any(s => s is not IdentifierNameSyntax))
            {
                continue;
            }

            string ns = string.Join('.', segments[..i].Select(s => s.Identifier.Text));
            if (!imported.Contains(ns) || segments[i] is not IdentifierNameSyntax { Identifier.Text: var name })
            {
                continue;
            }

            Type? type = Types!($"{ns}.{name}");
            if (type is null || type.Namespace != ns || type.IsNested)
            {
                return null;
            }

            bool unique = imported.Concat(own).Where(n => n != ns).All(other => Types($"{other}.{name}") is not { } found || found.Namespace != other);
            bool unshadowed = !Code.Declares(name)
                && (Types(null) is not { } root || root.GetMember(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy) is not { Length: > 0 } members
                    || members.All(m => m is PropertyInfo p && p.PropertyType == type));
            return unique && unshadowed && Types(name) == type ? i : null;
        }

        return null;
    }

    /// <summary>Applies edits given against the current text as they are (no style of the file's added to them), from the last to the first.</summary>
    private IReadOnlyList<TextEdit> ApplyRaw(List<TextEdit> edits)
    {
        List<TextEdit> ordered = [.. edits.Distinct().OrderByDescending(e => e.Start).ThenByDescending(e => e.End)];
        if (ordered.Count == 0)
        {
            return ordered;
        }

        System.Text.StringBuilder text = new(Text);
        foreach (TextEdit edit in ordered)
        {
            text.Remove(edit.Start, edit.End - edit.Start).Insert(edit.Start, edit.NewText);
        }

        Code = DesignerCode.Parse(text.ToString(), _inheritedNames);
        return ordered;
    }
}
