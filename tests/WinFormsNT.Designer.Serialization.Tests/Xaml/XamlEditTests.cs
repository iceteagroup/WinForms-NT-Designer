// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Forms;
using WinFormsNT.Designer.Serialization.Xaml;

namespace WinFormsNT.Designer.Serialization.Tests.Xaml;

/// <summary>Edits of a XAML form through the code editor: only what the edit changes is written, into the XAML.</summary>
[Collection(CorpusCollection.Name)]
public sealed class XamlEditTests(Corpus corpus)
{
    private const string Code = """
        namespace Corpus
        {
            partial class OrderForm : System.Windows.Forms.Form
            {
                private System.ComponentModel.IContainer components = null;

                private void InitializeComponent()
                {
                    // The design is in OrderForm.Designer.xaml.
                    components = System.Windows.Forms.XamlLoader.Load(this, typeof(OrderForm));
                    this.nameBox.Text = Defaults.Name();
                }

                private System.Windows.Forms.TextBox nameBox;
                private System.Windows.Forms.Label nameLabel;
                private System.Windows.Forms.Panel panel1;
                private System.Windows.Forms.Button okButton;
                private System.Windows.Forms.ListBox list;
                private System.Windows.Forms.ToolTip toolTip1;
                private System.Windows.Forms.SplitContainer split;
            }
        }
        """;

    private const string Design = """
        <?xml version="1.0" encoding="utf-8"?>
        <Form x:Class="Corpus.OrderForm"
              xmlns="http://schemas.winforms-nt.org/xaml"
              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
              Text="Order" ClientSize="400, 300">

          <Form.Components>
            <ToolTip x:Name="toolTip1" />
          </Form.Components>

          <!-- The customer. -->
          <TextBox x:Name="nameBox" Location="80, 12" Size="200, 23" TabIndex="1"
                   toolTip1.ToolTip="The name" />
          <Label   x:Name="nameLabel" Text="Name:" Location="12, 12" /> <!-- keep -->

          <Panel x:Name="panel1" Location="12, 50" Size="300, 100">
            <Button x:Name="okButton" Text="OK" Location="8, 8" Click="okButton_Click" />
          </Panel>
          <ListBox x:Name="list" Location="12, 160" Size="100, 60">
            <ListBox.Items>
              <x:String>One</x:String>
              <x:String>Two</x:String>
            </ListBox.Items>
          </ListBox>
          <SplitContainer x:Name="split" Location="120, 160" Size="200, 60">
          </SplitContainer>
        </Form>
        """;

    private async Task<(string Code, string Xaml)> EditAsync(Action<DesignerCodeEditor> edit, string xaml = Design, string code = Code)
    {
        (string, string) result = default;
        await Corpus.Ui.InvokeAsync(() =>
        {
            DesignerSource source = new(code, null, "OrderForm.Designer.cs");
            XamlDesign design = XamlDesign.Project(source, xaml, corpus.Assemblies);
            Assert.Empty(design.Problems);
            DesignerCodeEditor editor = new(design.Shadow);
            edit(editor);
            result = design.Apply(editor.Text);

            // What was written says the design the editor has.
            XamlDesign after = XamlDesign.Project(source with { DesignerText = result.Item1 }, result.Item2, corpus.Assemblies);
            Assert.Empty(after.Problems);
            Assert.Equal((result.Item1, result.Item2), after.Apply(after.Shadow));
        });
        return result;
    }

    /// <summary>The lines that differ: <c>- old</c>, <c>+ new</c>.</summary>
    private static string Diff(string before, string after)
    {
        List<string> a = [.. before.ReplaceLineEndings("\n").Split('\n')], b = [.. after.ReplaceLineEndings("\n").Split('\n')];
        int[,] common = new int[a.Count + 1, b.Count + 1];
        for (int i = a.Count - 1; i >= 0; i--)
        {
            for (int j = b.Count - 1; j >= 0; j--)
            {
                common[i, j] = a[i] == b[j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
            }
        }

        List<string> lines = [];
        for (int i = 0, j = 0; i < a.Count || j < b.Count;)
        {
            if (i < a.Count && j < b.Count && a[i] == b[j])
            {
                (i, j) = (i + 1, j + 1);
            }
            else if (i < a.Count && (j == b.Count || common[i + 1, j] >= common[i, j + 1]))
            {
                lines.Add("-" + a[i++]);
            }
            else
            {
                lines.Add("+" + b[j++]);
            }
        }

        return string.Join('\n', lines);
    }

    private async Task Check(Action<DesignerCodeEditor> edit, string xamlDiff, string codeDiff = "")
    {
        (string code, string xaml) = await EditAsync(edit);
        Assert.True(xamlDiff.ReplaceLineEndings("\n") == Diff(Design, xaml), Diff(Design, xaml));
        Assert.Equal(codeDiff.ReplaceLineEndings("\n"), Diff(Code, code));
    }

    [Fact]
    public Task Nothing() => Check(_ => { }, "");

    /// <summary>A font's text settings are in its attribute.</summary>
    [Fact]
    public async Task SetProperty_AFontWithAllThatIsSet()
    {
        (string code, string xaml) = await EditAsync(e => e.SetProperty("okButton", "Font",
            "new System.Drawing.Font(\"Courier New\", 9F, System.Drawing.FontStyle.Italic, System.Drawing.GraphicsUnit.Point, ((byte)(1)), false, 600, 0.5F, 0F)"));
        Assert.Matches("Font=\"Courier New, 9pt, style=Italic, [^\"]*600[^\"]*0\\.5\"", xaml);
        Assert.Equal(Code, code);
    }

    /// <summary>What the XAML of a binding does not say in the designer leaves the binding in code, after the Load call.</summary>
    [Fact]
    public async Task SetBinding_WithAControlUpdateMode_IsCode()
    {
        const string Binding = "new System.Windows.Forms.Binding(\"Text\", this.list, \"Text\", true) { ControlUpdateMode = System.Windows.Forms.ControlUpdateMode.Never }";
        (string code, string xaml) = await EditAsync(e => e.SetBinding("okButton", "Tag", Binding.Replace("\"Text\", this", "\"Tag\", this", StringComparison.Ordinal)));
        Assert.Equal(Design, xaml);
        Assert.Contains("ControlUpdateMode = System.Windows.Forms.ControlUpdateMode.Never", code, StringComparison.Ordinal);
        Assert.True(code.IndexOf("XamlLoader.Load", StringComparison.Ordinal) < code.IndexOf("ControlUpdateMode", StringComparison.Ordinal));
    }

    [Fact]
    public Task SetProperty_ChangesTheAttribute() => Check(e => e.SetProperty("okButton", "Text", "\"Save \\\"all\\\"\""),
        """
        -    <Button x:Name="okButton" Text="OK" Location="8, 8" Click="okButton_Click" />
        +    <Button x:Name="okButton" Text="Save &quot;all&quot;" Location="8, 8" Click="okButton_Click" />
        """);

    [Fact]
    public Task SetProperty_AddsAnAttribute() => Check(e =>
        {
            e.SetProperty("nameLabel", "AutoSize", "true");
            e.SetProperty("this", "BackColor", "System.Drawing.Color.White");
        },
        """
        -      Text="Order" ClientSize="400, 300">
        +      Text="Order" ClientSize="400, 300" BackColor="White">
        -  <Label   x:Name="nameLabel" Text="Name:" Location="12, 12" /> <!-- keep -->
        +  <Label   x:Name="nameLabel" Text="Name:" Location="12, 12" AutoSize="True" /> <!-- keep -->
        """);

    [Fact]
    public Task ResetProperty_RemovesTheAttribute() => Check(e => e.ResetProperty("nameBox", "TabIndex"),
        """
        -  <TextBox x:Name="nameBox" Location="80, 12" Size="200, 23" TabIndex="1"
        +  <TextBox x:Name="nameBox" Location="80, 12" Size="200, 23"
        """);

    [Fact]
    public Task SetProperty_OfAPart() => Check(e => e.SetProperty("split.Panel1", "BackColor", "System.Drawing.Color.Red"),
        """
        -  <SplitContainer x:Name="split" Location="120, 160" Size="200, 60">
        +  <SplitContainer x:Name="split" Location="120, 160" Size="200, 60" Panel1.BackColor="Red">
        """);

    [Fact]
    public Task SetProperty_OfACodeStatement_ChangesTheCode() => Check(e => e.SetProperty("nameBox", "Text", "\"Ann\""), "",
        """
        -            this.nameBox.Text = Defaults.Name();
        +            this.nameBox.Text = "Ann";
        """);

    [Fact]
    public Task AddComponent_ToAContainer() => Check(e => e.AddComponent(new NewComponent("cancelButton", "System.Windows.Forms.Button", "panel1", [("Location", "new System.Drawing.Point(90, 8)"), ("Name", "\"cancelButton\""), ("Text", "\"Cancel\"")], IsControl: true)),
        """
        +    <Button x:Name="cancelButton" Location="90, 8" Text="Cancel" />
        """,
        """
        +        private System.Windows.Forms.Button cancelButton;
        """);

    [Fact]
    public Task AddComponent_ToAnEmptyPart() => Check(e => e.AddComponent(new NewComponent("tree", "System.Windows.Forms.TreeView", "split.Panel2", [("Dock", "System.Windows.Forms.DockStyle.Fill"), ("Name", "\"tree\"")], IsControl: true)),
        """
        +    <SplitContainer.Panel2>
        +      <TreeView x:Name="tree" Dock="Fill" />
        +    </SplitContainer.Panel2>
        """,
        """
        +        private System.Windows.Forms.TreeView tree;
        """);

    [Fact]
    public Task AddComponent_ToTheTray() => Check(e => e.AddComponent(new NewComponent("timer1", "System.Windows.Forms.Timer", null, [("Interval", "500")], "this.components", IsControl: false)),
        """
        +    <Timer x:Name="timer1" Interval="500" />
        """,
        """
        +        private System.Windows.Forms.Timer timer1;
        """);

    [Fact]
    public Task RemoveComponent_WithWhatRefersToIt() => Check(e =>
        {
            e.SetExtender("toolTip1", "ToolTip", "nameBox", null);
            e.RemoveComponent("toolTip1");
        },
        """
        -  <Form.Components>
        -    <ToolTip x:Name="toolTip1" />
        -  </Form.Components>
        -  <TextBox x:Name="nameBox" Location="80, 12" Size="200, 23" TabIndex="1"
        -           toolTip1.ToolTip="The name" />
        +  <TextBox x:Name="nameBox" Location="80, 12" Size="200, 23" TabIndex="1" />
        """,
        """
        -        private System.Windows.Forms.ToolTip toolTip1;
        """);

    [Fact]
    public Task RemoveTheLastChild_ClosesTheElement() => Check(e => e.RemoveComponent("okButton"),
        """
        -  <Panel x:Name="panel1" Location="12, 50" Size="300, 100">
        -    <Button x:Name="okButton" Text="OK" Location="8, 8" Click="okButton_Click" />
        -  </Panel>
        +  <Panel x:Name="panel1" Location="12, 50" Size="300, 100" />
        """,
        """
        -        private System.Windows.Forms.Button okButton;
        """);

    [Fact]
    public Task RenameComponent_InTheXamlAndTheCode() => Check(e =>
        {
            e.RenameComponent("nameBox", "customerBox");
            e.SetProperty("customerBox", "Name", "\"customerBox\"");
            e.RenameComponent("toolTip1", "hints");
        },
        """
        -    <ToolTip x:Name="toolTip1" />
        +    <ToolTip x:Name="hints" />
        -  <TextBox x:Name="nameBox" Location="80, 12" Size="200, 23" TabIndex="1"
        -           toolTip1.ToolTip="The name" />
        +  <TextBox x:Name="customerBox" Location="80, 12" Size="200, 23" TabIndex="1" hints.ToolTip="The name" />
        """,
        """
        -            this.nameBox.Text = Defaults.Name();
        +            this.customerBox.Text = Defaults.Name();
        -        private System.Windows.Forms.TextBox nameBox;
        +        private System.Windows.Forms.TextBox customerBox;
        -        private System.Windows.Forms.ToolTip toolTip1;
        +        private System.Windows.Forms.ToolTip hints;
        """);

    [Fact]
    public Task SetParent_MovesTheElement() => Check(e => e.SetParent("panel1", "split.Panel1"),
        """
        -  <Panel x:Name="panel1" Location="12, 50" Size="300, 100">
        -    <Button x:Name="okButton" Text="OK" Location="8, 8" Click="okButton_Click" />
        -  </Panel>
        +    <SplitContainer.Panel1>
        +      <Panel x:Name="panel1" Location="12, 50" Size="300, 100">
        +        <Button x:Name="okButton" Text="OK" Location="8, 8" Click="okButton_Click" />
        +      </Panel>
        +    </SplitContainer.Panel1>
        """);

    [Fact]
    public Task SetParent_AContainerAndItsChildTradePlaces() => Check(e =>
        {
            e.SetParent("okButton", null);
            e.SetParent("panel1", "okButton");
        },
        """
        +  <Button x:Name="okButton" Text="OK" Location="8, 8" Click="okButton_Click">
        +    <Panel x:Name="panel1" Location="12, 50" Size="300, 100" />
        +  </Button>
        -  <Panel x:Name="panel1" Location="12, 50" Size="300, 100">
        -    <Button x:Name="okButton" Text="OK" Location="8, 8" Click="okButton_Click" />
        -  </Panel>
        """);

    [Fact]
    public Task SendToBack_ReordersTheElements() => Check(e => e.SendToBack("nameLabel"),
        """
        -  <Label   x:Name="nameLabel" Text="Name:" Location="12, 12" /> <!-- keep -->
        -
        -  </Panel>
        +  </Panel> <!-- keep -->
        +
        +  <Label   x:Name="nameLabel" Text="Name:" Location="12, 12" />
        """);

    [Fact]
    public Task Events() => Check(e =>
        {
            e.AddEventHandler("list", "SelectedIndexChanged", "System.EventHandler", "list_SelectedIndexChanged");
            e.RemoveEventHandler("okButton", "Click", "okButton_Click");
        },
        """
        -    <Button x:Name="okButton" Text="OK" Location="8, 8" Click="okButton_Click" />
        +    <Button x:Name="okButton" Text="OK" Location="8, 8" />
        -  <ListBox x:Name="list" Location="12, 160" Size="100, 60">
        +  <ListBox x:Name="list" Location="12, 160" Size="100, 60" SelectedIndexChanged="list_SelectedIndexChanged">
        """);

    [Fact]
    public Task Items() => Check(e => e.SetCollection("list", "Items", ["\"One\"", "\"1½\"", "\"Two\"", "3"]),
        """
        +      <x:String>1½</x:String>
        +      <x:Int32>3</x:Int32>
        """);

    [Fact]
    public Task ValuesOfAnotherNamespace_DeclareIt() => Check(e => e.SetProperty("okButton", "Tag", "typeof(System.IO.File)"),
        """
        +      xmlns:io="clr-namespace:System.IO;assembly=System.Runtime"
        -    <Button x:Name="okButton" Text="OK" Location="8, 8" Click="okButton_Click" />
        +    <Button x:Name="okButton" Text="OK" Location="8, 8" Click="okButton_Click" Tag="{x:Type io:File}" />
        """);

    [Fact]
    public Task WhatXamlCannotSay_StaysCode() => Check(e => e.SetProperty("list", "DataSource", "Defaults.Items()"), "",
        """
        +            this.list.DataSource = Defaults.Items();
        """);

    // A form of the project's base class.

    private const string InheritedCode = """
        namespace Corpus
        {
            partial class OrderForm : Corpus.InheritedBaseForm
            {
                private System.ComponentModel.IContainer components = null;

                private void InitializeComponent()
                {
                    components = System.Windows.Forms.XamlLoader.Load(this, typeof(OrderForm));
                }
            }
        }
        """;

    private const string InheritedDesign = """
        <local:InheritedBaseForm x:Class="Corpus.OrderForm"
                                 xmlns="http://schemas.winforms-nt.org/xaml"
                                 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                                 xmlns:local="clr-namespace:Corpus"
                                 Text="Order">
          <!-- The base's button. -->
          <Button x:Name="okButton" Text="Save" />
        </local:InheritedBaseForm>
        """;

    private async Task CheckInherited(Action<DesignerCodeEditor> edit, string xamlDiff, string codeDiff = "")
    {
        (string code, string xaml) = await EditAsync(e =>
        {
            e.InheritedNames = new HashSet<string> { "okButton", "contentPanel", "titleLabel", "hintLabel" };
            edit(e);
        }, InheritedDesign, InheritedCode);
        Assert.True(xamlDiff.ReplaceLineEndings("\n") == Diff(InheritedDesign, xaml), Diff(InheritedDesign, xaml));
        Assert.Equal(codeDiff.ReplaceLineEndings("\n"), Diff(InheritedCode, code));
    }

    [Fact]
    public Task Inherited_ChangedForTheFirstTime_GetsAnElement() => CheckInherited(e =>
        {
            e.SetProperty("titleLabel", "Text", "\"Orders\"");
            e.SetProperty("okButton", "Enabled", "false");
        },
        """
        -  <Button x:Name="okButton" Text="Save" />
        +  <Button x:Name="okButton" Text="Save" Enabled="False" />
        +  <Label x:Name="titleLabel" Text="Orders" />
        """);

    [Fact]
    public Task Inherited_ResetToTheBase_LosesItsElement() => CheckInherited(e => e.ResetProperty("okButton", "Text"),
        """
        -  <Button x:Name="okButton" Text="Save" />
        """);

    [Fact]
    public Task Inherited_ANewControlInTheBasesPanel() => CheckInherited(e => e.AddComponent(new NewComponent("box", "System.Windows.Forms.TextBox", "contentPanel", [("Name", "\"box\""), ("Size", "new System.Drawing.Size(100, 23)")])),
        """
        +  <Panel x:Name="contentPanel">
        +    <TextBox x:Name="box" Size="100, 23" />
        +  </Panel>
        """,
        """
        +        private System.Windows.Forms.TextBox box;
        """);

    // Elements without a name.

    [Fact]
    public async Task Unnamed_GetsTheDesignersName()
    {
        const string Unnamed = """
            <Form x:Class="Corpus.OrderForm" xmlns="http://schemas.winforms-nt.org/xaml" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Label Text="One" />
              <Label Text="Two" />
            </Form>
            """;
        (string code, string xaml) = await EditAsync(e => e.SetProperty("label2", "Text", "\"Zwei\""), Unnamed, Code.Replace("            this.nameBox.Text = Defaults.Name();\n", "", StringComparison.Ordinal));
        Assert.Equal("""
            -  <Label Text="One" />
            -  <Label Text="Two" />
            +  <Label x:Name="label1" Text="One" />
            +  <Label x:Name="label2" Text="Zwei" />
            """.ReplaceLineEndings("\n"), Diff(Unnamed, xaml));
        Assert.DoesNotContain("label", code, StringComparison.Ordinal);
    }

    [Fact]
    public Task BrokenXaml_IsReportedAndNotChanged() => Corpus.Ui.InvokeAsync(() =>
    {
        XamlDesign design = XamlDesign.Project(new DesignerSource(Code, null, "OrderForm.Designer.cs"), "<Form>\n  <Label\n</Form>", corpus.Assemblies);
        Assert.True(design.IsBroken);
        Assert.Equal(3, Assert.Single(design.Problems).Line);
        Assert.DoesNotContain("XamlLoader", design.Shadow, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => design.Apply(design.Shadow + " "));
    });

    [Fact]
    public Task UnknownParts_AreReportedAtTheirLineAndStay() => Corpus.Ui.InvokeAsync(() =>
    {
        string xaml = Design.Replace("Text=\"Name:\"", "Text=\"Name:\" Txt=\"?\"", StringComparison.Ordinal);
        XamlDesign design = XamlDesign.Project(new DesignerSource(Code, null, "OrderForm.Designer.cs"), xaml, corpus.Assemblies);
        Assert.Equal((14, "Label has no property or event Txt."), (Assert.Single(design.Problems).Line, design.Problems[0].Message));
        DesignerCodeEditor editor = new(design.Shadow);
        editor.SetProperty("nameLabel", "Text", "\"Who?\"");
        Assert.Equal(xaml.Replace("Name:", "Who?", StringComparison.Ordinal), design.Apply(editor.Text).Xaml);
        Assert.Throws<NotSupportedException>(() => design.ToCode());
    });
}
