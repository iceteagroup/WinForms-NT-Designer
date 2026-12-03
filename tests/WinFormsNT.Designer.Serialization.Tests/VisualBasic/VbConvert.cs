// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WinFormsNT.Designer.Serialization.VisualBasic;

namespace WinFormsNT.Designer.Serialization.Tests.VisualBasic;

/// <summary>
///  A C# designer file of the corpus written as Visual Studio writes the same form in VB: the attribute,
///  <c>Partial Class</c> and <c>Inherits</c>, Dispose, <c>components</c>, InitializeComponent statement by statement
///  (attach statements left out: VB wires them with Handles in the code file, <see cref="CodeFile"/>), and the fields
///  <c>Friend WithEvents</c>. For the tests: every corpus form is also a VB form.
/// </summary>
internal static class VbConvert
{
    public static string DesignerFile(string csharp, string? baseType, string newLine = "\r\n")
    {
        DesignerCode code = DesignerCode.Parse(csharp);
        StringBuilder vb = new();
        void Line(string text) => vb.Append(text).Append(newLine);
        Line("<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>");
        Line($"Partial Class {code.ClassName}");
        string? inherits = code.Class.BaseList?.Types[0].Type is { } written ? CSharpToVisualBasic.Type(written) : baseType;
        if (inherits is not null)
        {
            Line($"    Inherits {inherits}");
        }

        Line("");
        Line("    'Form overrides dispose to clean up the component list.");
        Line("    <System.Diagnostics.DebuggerNonUserCode()>");
        Line("    Protected Overrides Sub Dispose(ByVal disposing As Boolean)");
        Line("        Try");
        Line("            If disposing AndAlso components IsNot Nothing Then");
        Line("                components.Dispose()");
        Line("            End If");
        Line("        Finally");
        Line("            MyBase.Dispose(disposing)");
        Line("        End Try");
        Line("    End Sub");
        Line("");
        Line("    'Required by the Windows Form Designer");
        Line("    Private components As System.ComponentModel.IContainer");
        Line("");
        Line("    'NOTE: The following procedure is required by the Windows Form Designer");
        Line("    'It can be modified using the Windows Form Designer.");
        Line("    'Do not modify it using the code editor.");
        Line("    <System.Diagnostics.DebuggerStepThrough()>");
        Line("    Private Sub InitializeComponent()");
        BlockSyntax body = code.InitializeComponent.Body!;
        foreach (StatementSyntax statement in body.Statements)
        {
            foreach (SyntaxTrivia comment in statement.GetLeadingTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)))
            {
                Line("        " + CSharpToVisualBasic.Comment(comment.ToString()).TrimEnd());
            }

            if (statement is ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax assignment } && assignment.IsKind(SyntaxKind.AddAssignmentExpression)
                && WithEvents(code, assignment.Left))
            {
                continue;
            }

            Line("        " + CSharpToVisualBasic.Statement(statement));
        }

        Line("");
        Line("    End Sub");
        Line("");
        foreach (FieldDeclarationSyntax field in code.Class.Members.OfType<FieldDeclarationSyntax>())
        {
            if (field.Declaration.Variables.Any(v => v.Identifier.ValueText == "components"))
            {
                continue;
            }

            foreach (string declaration in CSharpToVisualBasic.Field(field, n => true, newField: true))
            {
                Line("    " + declaration);
            }
        }

        Line("End Class");
        return vb.ToString();
    }

    /// <summary>The code file: the class with a handler for each attach statement of the C# designer file, wired by Handles.</summary>
    public static string CodeFile(string csharp, string newLine = "\r\n")
    {
        DesignerCode code = DesignerCode.Parse(csharp);
        StringBuilder vb = new();
        vb.Append($"Public Class {code.ClassName}").Append(newLine);
        foreach (IGrouping<string, DesignerStatement> handler in code.Statements.Where(s => s.Kind == StatementKind.AttachEvent).GroupBy(s => Handler(s.Value!)))
        {
            // Handles for the root and this file's fields; a base class's component is wired by AddHandler in the designer file.
            string items = string.Join(", ", handler.Where(s => s.Component == "this" || code.Fields.Any(f => f.Name == s.Component))
                .Select(s => $"{(s.Component == "this" ? "MyBase" : s.Component)}.{s.Member}"));
            string handles = items.Length == 0 ? "" : " Handles " + items;
            vb.Append(newLine).Append($"    Private Sub {handler.Key}(sender As Object, e As EventArgs){handles}").Append(newLine).Append(newLine).Append("    End Sub").Append(newLine);
        }

        vb.Append("End Class").Append(newLine);
        return vb.ToString();
    }

    private static string Handler(ExpressionSyntax value) => value switch
    {
        ObjectCreationExpressionSyntax { ArgumentList.Arguments: [var argument] } => Handler(argument.Expression),
        MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        _ => value.ToString(),
    };

    /// <summary>Whether the event's component is the root or a field of this file: one VB wires with Handles (a base class's is not WithEvents).</summary>
    private static bool WithEvents(DesignerCode code, ExpressionSyntax target)
        => target is MemberAccessExpressionSyntax { Expression: var owner } && (owner is ThisExpressionSyntax
            || owner is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name.Identifier.ValueText: var name } && code.Fields.Any(f => f.Name == name));
}
