// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>
///  Load then save: unchanged text by construction (edits only), and every value the corpus assigns is written back
///  with the same tokens, so setting a property to the value it already has changes nothing in the file.
/// </summary>
[Collection(CorpusCollection.Name)]
public sealed class FidelityTests(Corpus corpus)
{
    [Theory]
    [MemberData(nameof(Corpus.FormData), MemberType = typeof(Corpus))]
    public Task EveryAssignedValue_IsWrittenWithTheSameTokens(string form)
    {
        DesignerSource source = Corpus.Source(form);
        return corpus.LoadAsync(source, design =>
        {
            // As the server's editor after a load: it knows the base class's components.
            DesignerCodeEditor editor = new(source.DesignerText) { InheritedNames = design.Inheritance.Keys.Select(c => c.Site!.Name!).ToHashSet() };
            List<string> mismatches = [];
            int checkedValues = 0;
            foreach (DesignerStatement statement in design.Code.Statements.Where(s => s.Kind == StatementKind.Assign))
            {
                // References to components and values read from the resources are not values the writer produces.
                // Nor are decimals the same tokens: Visual Studio writes the parts, the designer the simplest constructor.
                if (!design.AssignedValues.TryGetValue(statement.Index, out object? value) || value is IComponent or decimal || ReadsResources(statement.Value!))
                {
                    continue;
                }

                string written = CodeValueWriter.Write(value);
                if (!SyntaxFactory.ParseExpression(written).IsEquivalentTo(statement.Value!, topLevel: false))
                {
                    mismatches.Add($"{statement.Component}.{statement.Member}: {statement.Value} <> {written}");
                    continue;
                }

                Assert.Empty(editor.SetProperty(statement.Component!, statement.Member!, written));
                checkedValues++;
            }

            Assert.Empty(mismatches);
            Assert.Equal(source.DesignerText, editor.Text);
            Assert.True(checkedValues > 0);
        });
    }

    [Theory]
    [MemberData(nameof(Corpus.FormData), MemberType = typeof(Corpus))]
    public void Parse_KeepsEveryCharacter(string form)
    {
        string text = Corpus.Source(form).DesignerText;
        DesignerCode code = DesignerCode.Parse(text);
        Assert.Equal(text, code.Text);
        Assert.Equal(text, code.Tree.GetRoot().ToFullString());
        Assert.Equal(text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n", code.NewLine);
    }

    private static bool ReadsResources(ExpressionSyntax value)
        => value.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(i => i.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "resources" } })
            // The project's resources (global::App.Properties.Resources.logo).
            || value is MemberAccessExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "Resources", Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "Properties" } } }
            // An application setting (global::App.Properties.Settings.Default.UserName).
            || value is MemberAccessExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "Default", Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "Settings" } } };
}
