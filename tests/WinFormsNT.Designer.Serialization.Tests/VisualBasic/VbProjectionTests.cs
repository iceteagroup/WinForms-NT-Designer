// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Serialization.VisualBasic;

namespace WinFormsNT.Designer.Serialization.Tests.VisualBasic;

/// <summary>
///  The projection of single VB statements (review of PR 61): what VB evaluates differently from C# is kept as
///  written rather than run with C#'s meaning, a string with VB's other quotation marks is written so VB reads it back (as ChrW: VB reads a doubled one as '"'),
///  and a large edit is matched line by line in linear space.
/// </summary>
public sealed class VbProjectionTests
{
    private static string Form(string statement) => $"""
        Partial Class Form1
            Inherits System.Windows.Forms.Form

            Private Sub InitializeComponent()
                Me.Label1 = New System.Windows.Forms.Label()
                {statement}
                Me.Controls.Add(Me.Label1)
            End Sub

            Friend WithEvents Label1 As System.Windows.Forms.Label
        End Class

        """;

    [Theory]
    [InlineData("Me.Label1.Width = 7 / 2")]
    [InlineData("Me.Label1.Width = CInt(2.5)")]
    [InlineData("Me.Label1.Width = CType(10 / 4, Integer)")]
    [InlineData("Me.Label1.Anchor = Not System.Windows.Forms.AnchorStyles.Top")]
    public void WhatVbEvaluatesOtherwise_IsKeptAsWritten(string statement)
    {
        VisualBasicDesign design = VisualBasicDesign.Parse(Form(statement));
        Assert.Contains("/*vb*/", design.Shadow, StringComparison.Ordinal);
        Assert.Equal(Form(statement), design.Apply(design.Shadow).Text);
    }

    [Theory]
    [InlineData("Me.Label1.Width = 7 \\ 2", "this.Label1.Width = 7 / 2;")]
    [InlineData("Me.Label1.Width = CInt(3)", "this.Label1.Width = ((int)(3));")]
    [InlineData("Me.Label1.Visible = Not (1 = 2)", "this.Label1.Visible = !(1 == 2);")]
    [InlineData("Me.Label1.Text = Chr(65) & ChrW(200)", "this.Label1.Text = \"AÈ\";")]
    public void WhatBothEvaluateAlike_IsTranslated(string statement, string shadow)
    {
        VisualBasicDesign design = VisualBasicDesign.Parse(Form(statement));
        Assert.Contains(shadow, design.Shadow, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Say \u201Chi\u201D now", "\"Say \" & Global.Microsoft.VisualBasic.ChrW(8220) & \"hi\" & Global.Microsoft.VisualBasic.ChrW(8221) & \" now\"")]
    [InlineData("full\uFF02width", "\"full\" & Global.Microsoft.VisualBasic.ChrW(65282) & \"width\"")]
    [InlineData("a \"b\"", "\"a \"\"b\"\"\"")]
    public void QuotationMarks_AreWrittenSoVbReadsThemBack(string value, string literal)
    {
        Assert.Equal(literal, CSharpToVisualBasic.String(value));
        VisualBasicDesign design = VisualBasicDesign.Parse(Form($"Me.Label1.Text = {literal}"));
        Assert.Contains($"this.Label1.Text = {Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, quote: true)};", design.Shadow, StringComparison.Ordinal);
    }

    [Fact]
    public void ALargeEdit_IsMatchedInLinearSpace_AsTheTableWould()
    {
        Random random = new(61);
        string[] before = [.. Enumerable.Range(0, 3000).Select(i => "line " + random.Next(400))];
        List<string> after = [.. before];
        for (int k = 0; k < 300; k++)
        {
            int at = random.Next(after.Count);
            if (random.Next(2) == 0)
            {
                after.RemoveAt(at);
            }
            else
            {
                after.Insert(at, "new " + random.Next(400));
            }
        }

        Assert.True((long)before.Length * after.Count > VisualBasicDesign.LargeDiff);
        int[] match = VisualBasicDesign.Match(before, [.. after]);

        // A valid matching (equal lines, in order) as long as the longest one.
        int previous = -1;
        for (int j = 0; j < match.Length; j++)
        {
            if (match[j] >= 0)
            {
                Assert.Equal(before[match[j]], after[j]);
                Assert.True(match[j] > previous);
                previous = match[j];
            }
        }

        Assert.Equal(LongestCommon(before, [.. after]), match.Count(m => m >= 0));
    }

    private static int LongestCommon(string[] a, string[] b)
    {
        int[] row = new int[b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = 0;
            for (int j = 1; j <= b.Length; j++)
            {
                int above = row[j];
                row[j] = a[i - 1] == b[j - 1] ? diagonal + 1 : Math.Max(row[j], row[j - 1]);
                diagonal = above;
            }
        }

        return row[b.Length];
    }
}
