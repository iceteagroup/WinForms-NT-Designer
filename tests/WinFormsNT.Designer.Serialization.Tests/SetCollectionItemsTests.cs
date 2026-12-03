// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>
///  <see cref="DesignerCodeEditor.SetCollectionItems"/> writes a collection one <c>Add</c> statement per item, as
///  Visual Studio writes a table's RowStyles and ColumnStyles, with a minimal diff whatever the existing statements look
///  like (Visual Studio's .NET designer writes them without <c>this.</c> and namespaces).
/// </summary>
public sealed class SetCollectionItemsTests
{
    private const string Percent50 = "new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 50F)";
    private const string Percent25 = "new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 25F)";
    private const string Absolute30 = "new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 30F)";

    /// <summary>A designer file whose table section holds <paramref name="statements"/> (one per line), in the given line endings.</summary>
    private static string Form(string newLine, params string[] statements)
    {
        string[] lines =
        [
            "namespace Sample",
            "{",
            "    partial class Form1",
            "    {",
            "        private void InitializeComponent()",
            "        {",
            "            this.tableLayoutPanel1 = new System.Windows.Forms.TableLayoutPanel();",
            "            this.SuspendLayout();",
            "            // ",
            "            // tableLayoutPanel1",
            "            // ",
            "            this.tableLayoutPanel1.ColumnCount = 1;",
            "            this.tableLayoutPanel1.Name = \"tableLayoutPanel1\";",
            "            this.tableLayoutPanel1.RowCount = 2;",
            .. statements.Select(s => "            " + s),
            "            this.tableLayoutPanel1.Size = new System.Drawing.Size(200, 100);",
            "            // ",
            "            // Form1",
            "            // ",
            "            this.Controls.Add(this.tableLayoutPanel1);",
            "            this.Name = \"Form1\";",
            "            this.ResumeLayout(false);",
            "        }",
            "",
            "        private System.Windows.Forms.TableLayoutPanel tableLayoutPanel1;",
            "    }",
            "}",
            "",
        ];
        return string.Join(newLine, lines);
    }

    private static (string Text, int Edits) Set(string text, params string[] items)
    {
        DesignerCodeEditor editor = new DesignerCodeEditor(text);
        IReadOnlyList<WinFormsNT.Designer.Protocol.Messages.TextEdit> edits = editor.SetCollectionItems("tableLayoutPanel1", "RowStyles", items);
        return (editor.Text, edits.Count);
    }

    [Fact]
    public void ItemsWrittenTheShortWay_ThatStayTheSame_AreNotTouched()
    {
        string text = Form("\n",
            "tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));",
            "this.tableLayoutPanel1.RowStyles.Add(new System.Windows.Forms.RowStyle( System.Windows.Forms.SizeType.Percent,  50F ));");

        (string result, int edits) = Set(text, Percent50, Percent50);

        Assert.Equal(0, edits);
        Assert.Equal(text, result);
    }

    [Fact]
    public void AChangedItem_HasOnlyItsArgumentReplaced_KeepingItsReceiverAndComment()
    {
        string text = Form("\n",
            "tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Percent, 50F)); // top",
            "tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));");

        (string result, _) = Set(text, Percent25, Percent50);

        Assert.Equal(Form("\n",
            $"tableLayoutPanel1.RowStyles.Add({Percent25}); // top",
            "tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));"), result);
    }

    [Fact]
    public void NewItems_FollowTheLastAdd_WrittenAsTheExistingOnesAre()
    {
        string text = Form("\n", "tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));");

        (string result, _) = Set(text, Absolute30, Percent50, Percent25);

        Assert.Equal(Form("\n",
            "tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));",
            $"tableLayoutPanel1.RowStyles.Add({Percent50});",
            $"tableLayoutPanel1.RowStyles.Add({Percent25});"), result);
    }

    [Fact]
    public void AnAddRange_BecomesOneAddPerItem_InOrder()
    {
        string text = Form("\n", $"this.tableLayoutPanel1.RowStyles.AddRange(new System.Windows.Forms.TableLayoutStyle[] {{ {Absolute30}, {Percent50} }});");

        (string result, _) = Set(text, Absolute30, Percent50);

        Assert.Equal(Form("\n",
            $"this.tableLayoutPanel1.RowStyles.Add({Absolute30});",
            $"this.tableLayoutPanel1.RowStyles.Add({Percent50});"), result);
    }

    [Fact]
    public void WithoutStatements_TheItemsAreInsertedByMemberName()
    {
        (string result, _) = Set(Form("\n"), Percent50, Percent50);

        // RowStyles sorts after RowCount and before Size, as Visual Studio orders a component's statements.
        Assert.Equal(Form("\n",
            $"this.tableLayoutPanel1.RowStyles.Add({Percent50});",
            $"this.tableLayoutPanel1.RowStyles.Add({Percent50});"), result);
    }

    [Fact]
    public void ACrlfFile_KeepsItsLineEndings()
    {
        string text = Form("\r\n", $"this.tableLayoutPanel1.RowStyles.Add({Absolute30});");

        (string result, _) = Set(text, Absolute30, Percent50);

        Assert.Equal(Form("\r\n",
            $"this.tableLayoutPanel1.RowStyles.Add({Absolute30});",
            $"this.tableLayoutPanel1.RowStyles.Add({Percent50});"), result);
        Assert.DoesNotContain("\r\r", result, StringComparison.Ordinal);
        Assert.Equal(result.Split('\n').Length - 1, result.Split("\r\n").Length - 1);
    }

    [Fact]
    public void FewerItems_RemoveTheExtraStatements()
    {
        string text = Form("\n",
            $"this.tableLayoutPanel1.RowStyles.Add({Absolute30});",
            $"this.tableLayoutPanel1.RowStyles.Add({Percent50});",
            $"this.tableLayoutPanel1.RowStyles.Add({Percent25});");

        (string result, _) = Set(text, Absolute30);

        Assert.Equal(Form("\n", $"this.tableLayoutPanel1.RowStyles.Add({Absolute30});"), result);
    }
}
