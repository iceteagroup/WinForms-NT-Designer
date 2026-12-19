// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>
///  The "Write modern C#" style (<see cref="DesignerCodeStyle.Modern"/>): what the designer writes uses target-typed
///  <c>new()</c>, method group event handlers and collection expressions, where they compile to the same thing; the
///  code loads back as the classic style does. And the designer reads that code when it is written by hand.
/// </summary>
[Collection(CorpusCollection.Name)]
public sealed class ModernCodeTests(Corpus corpus)
{
    /// <summary>Edits a corpus form in the modern style, with the types of its last load, and loads the result.</summary>
    private async Task<string> EditAsync(string form, Action<DesignerCodeEditor> edit, Action<LoadedDesign>? check = null, string? langVersion = null)
    {
        DesignerSource source = Corpus.Source(form);
        string text = "";
        await corpus.LoadAsync(source, design =>
        {
            DesignerCodeEditor editor = new(source.DesignerText)
            {
                Style = DesignerCodeStyle.Modern(langVersion),
                Types = name => name is null ? design.RootType : design.Types!.Resolve(name),
            };
            edit(editor);
            text = editor.Text;
        });

        await corpus.LoadAsync(source with { DesignerText = text }, design =>
        {
            Assert.DoesNotContain(design.Diagnostics, d => d.Code is "WFD4002" or "WFD4003" or "WFD4004");
            check?.Invoke(design);
        });
        return text;
    }

    [Fact]
    public async Task EventHandler_IsAMethodGroup()
    {
        string text = await EditAsync("LoginForm", e => e.AddEventHandler("cancelButton", "Click", "System.EventHandler", "cancelButton_Click"),
            d => Assert.Contains(d.Events, b => b is { Component: "cancelButton", Event: "Click", Handler: "cancelButton_Click" }));
        Assert.Contains("this.cancelButton.Click += this.cancelButton_Click;", text, StringComparison.Ordinal);
        // The file's own line is not rewritten.
        Assert.Contains("this.okButton.Click += new System.EventHandler(this.okButton_Click);", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NewComponent_IsCreatedWithTargetTypedNew_AndItsValuesOfTheirPropertysType()
    {
        string text = await EditAsync("LoginForm", e => e.AddComponent(new NewComponent("helpButton", "System.Windows.Forms.Button", null,
            [
                ("Location", CodeValueWriter.Write(new Point(12, 120))),
                ("Size", CodeValueWriter.Write(new Size(75, 23))),
                ("Text", CodeValueWriter.Write("Help")),
            ])),
            d =>
            {
                Button help = Assert.IsType<Button>(d.Find("helpButton"));
                Assert.Equal((new Point(12, 120), new Size(75, 23), "Help"), (help.Location, help.Size, help.Text));
            });
        Assert.Contains("this.helpButton = new();", text, StringComparison.Ordinal);
        Assert.Contains("private System.Windows.Forms.Button helpButton;", text, StringComparison.Ordinal);
        Assert.Contains("this.helpButton.Location = new(12, 120);", text, StringComparison.Ordinal);
        Assert.Contains("this.helpButton.Size = new(75, 23);", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetProperty_WritesAValueOfThePropertysTypeAsNew()
    {
        string text = await EditAsync("LoginForm", e =>
        {
            e.SetProperty("userLabel", "Location", CodeValueWriter.Write(new Point(20, 30)));
            e.SetProperty("userLabel", "Font", CodeValueWriter.Write(new Font("Segoe UI", 9F, FontStyle.Italic)));
            e.SetProperty("LoginForm", "ClientSize", CodeValueWriter.Write(new Size(400, 300)));
        },
        d =>
        {
            Assert.Equal(new Point(20, 30), ((Label)d.Find("userLabel")!).Location);
            Assert.True(((Label)d.Find("userLabel")!).Font.Italic);
            Assert.Equal(new Size(400, 300), ((Form)d.Root).ClientSize);
        });
        Assert.Contains("this.userLabel.Location = new(20, 30);", text, StringComparison.Ordinal);
        Assert.Contains("this.userLabel.Font = new(\"Segoe UI\", 9F, System.Drawing.FontStyle.Italic", text, StringComparison.Ordinal);
        Assert.Contains("this.ClientSize = new(400, 300);", text, StringComparison.Ordinal);
    }

    /// <summary>A value set again unchanged leaves the file's own line as it is written, in the classic style too.</summary>
    [Fact]
    public async Task SetProperty_ToTheValueItHas_ChangesNothing()
    {
        string original = Corpus.Source("LoginForm").DesignerText;
        Assert.Contains("this.userLabel.Location = new System.Drawing.Point(", original, StringComparison.Ordinal);
        string text = await EditAsync("LoginForm", e => Assert.Empty(e.SetProperty("userLabel", "Location", CodeValueWriter.Write(Location(original)))));
        Assert.Equal(original, text);
    }

    /// <summary>The Location userLabel has in the corpus file.</summary>
    private static Point Location(string text)
    {
        System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(text, @"this\.userLabel\.Location = new System\.Drawing\.Point\((\d+), (\d+)\);");
        return new Point(int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>A property of another type than the value's (object, a base class) keeps the type written: new() would make the property's.</summary>
    [Fact]
    public async Task SetProperty_OfAnotherType_KeepsTheTypeWritten()
    {
        string text = await EditAsync("LoginForm", e => e.SetProperty("userLabel", "Tag", CodeValueWriter.Write(new Point(1, 2))),
            d => Assert.Equal(new Point(1, 2), ((Label)d.Find("userLabel")!).Tag));
        Assert.Contains("this.userLabel.Tag = new System.Drawing.Point(1, 2);", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Collection_IsACollectionExpression()
    {
        string text = await EditAsync("LoginForm", e => e.SetCollection("userTextBox", "AutoCompleteCustomSource", ["\"One\"", "\"Two\""], "string"),
            d => Assert.Equal(["One", "Two"], ((TextBox)d.Find("userTextBox")!).AutoCompleteCustomSource.Cast<string>()));
        Assert.Contains("this.userTextBox.AutoCompleteCustomSource.AddRange([", text, StringComparison.Ordinal);
    }

    /// <summary>A list the file writes as an array stays one: only what changed is rewritten.</summary>
    [Fact]
    public async Task Collection_WrittenAsAnArray_StaysAnArray()
    {
        string text = await EditAsync("ListsForm", e => e.SetCollection("fruitList", "Items", ["\"Red\""]),
            d => Assert.Equal(["Red"], ((ListBox)d.Find("fruitList")!).Items.Cast<object>()));
        Assert.Contains("this.fruitList.Items.AddRange(new object[] {", text, StringComparison.Ordinal);
    }

    /// <summary>A LangVersion before C# 9 and 12 gets the classic forms of what it does not have.</summary>
    [Fact]
    public async Task OlderLangVersion_KeepsWhatItCannotCompile()
    {
        string text = await EditAsync("LoginForm", e =>
        {
            e.SetProperty("userLabel", "Location", CodeValueWriter.Write(new Point(20, 30)));
            e.AddEventHandler("cancelButton", "Click", "System.EventHandler", "cancelButton_Click");
        }, langVersion: "8.0");
        Assert.Contains("this.userLabel.Location = new System.Drawing.Point(20, 30);", text, StringComparison.Ordinal);
        Assert.Contains("this.cancelButton.Click += this.cancelButton_Click;", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Classic_IsVisualStudiosStyle()
    {
        DesignerCodeEditor editor = new(Corpus.Source("LoginForm").DesignerText);
        editor.AddEventHandler("cancelButton", "Click", "System.EventHandler", "cancelButton_Click");
        Assert.Contains("this.cancelButton.Click += new System.EventHandler(this.cancelButton_Click);", editor.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, true, true)]
    [InlineData("latest", true, true)]
    [InlineData("preview", true, true)]
    [InlineData("11.0", true, false)]
    [InlineData("8", false, false)]
    public void Modern_FollowsTheLangVersion(string? langVersion, bool targetTypedNew, bool collectionExpressions)
    {
        DesignerCodeStyle style = DesignerCodeStyle.Modern(langVersion);
        Assert.Equal((targetTypedNew, collectionExpressions, true), (style.TargetTypedNew, style.CollectionExpressions, style.MethodGroupEvents));
    }

    /// <summary>Code written by hand in the modern style loads: <c>new()</c> of a field, values and lists of their target's type.</summary>
    [Fact]
    public Task HandWrittenModernCode_Loads()
    {
        DesignerSource source = Corpus.Source("LoginForm");
        string text = source.DesignerText
            .Replace("this.userLabel = new System.Windows.Forms.Label();", "this.userLabel = new();", StringComparison.Ordinal)
            .Replace("this.okButton = new System.Windows.Forms.Button();", "this.okButton = new() { Text = \"Go\" };", StringComparison.Ordinal);
        Assert.NotEqual(source.DesignerText, text);
        int resume = text.IndexOf("            this.ResumeLayout(false);", StringComparison.Ordinal);
        text = text.Insert(resume,
            "            this.userLabel.Location = new(5, 6);\n"
            + "            this.userLabel.Padding = new(1, 2, 3, 4);\n"
            + "            this.userTextBox.AutoCompleteCustomSource.AddRange([\"a\", \"b\"]);\n"
            + "            this.okButton.Click += this.okButton_Click;\n");
        return corpus.LoadAsync(source with { DesignerText = text }, design =>
        {
            Assert.DoesNotContain(design.Diagnostics, d => d.Code is "WFD4002" or "WFD4003");
            Label user = Assert.IsType<Label>(design.Find("userLabel"));
            Assert.Equal(new Point(5, 6), user.Location);
            Assert.Equal(new Padding(1, 2, 3, 4), user.Padding);
            Assert.Equal(["a", "b"], ((TextBox)design.Find("userTextBox")!).AutoCompleteCustomSource.Cast<string>());
            Assert.Contains(design.Events, b => b is { Component: "okButton", Event: "Click", Handler: "okButton_Click" });
        });
    }
}
