// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>
///  The "Rewrite in Modern C#" commands (<see cref="DesignerCodeEditor.RewriteModern"/>, <see cref="DesignerCodeEditor.RewriteShort"/>):
///  the code InitializeComponent already has, written again in today's C#, loads as the same form.
/// </summary>
[Collection(CorpusCollection.Name)]
public sealed class RewriteModernTests(Corpus corpus)
{
    private static readonly string[] s_implicitUsings =
        ["System", "System.Collections.Generic", "System.Drawing", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks", "System.Windows.Forms"];

    /// <summary>Rewrites a corpus form, loads the result and compares it with the form as it was.</summary>
    private async Task<string> RewriteAsync(string form, bool shortNames, string? langVersion = null)
    {
        // The implicit usings of a Windows Forms project.
        DesignerSource source = Corpus.Source(form) with { GlobalUsings = s_implicitUsings };
        string text = "";
        await corpus.LoadAsync(source, before =>
        {
            DesignerCodeEditor editor = new(source.DesignerText)
            {
                Style = DesignerCodeStyle.Modern(langVersion),
                Types = name => name is null ? before.RootType : before.Types!.Resolve(name),
                InheritedNames = before.Inheritance.Keys.Select(c => c.Site!.Name!).ToHashSet(),
            };
            editor.RewriteModern();
            if (shortNames)
            {
                editor.RewriteShort(source.GlobalUsings);
            }

            text = editor.Text;

            // Both loads at once: the components of the first are still sited when the second is compared with it.
            LoadedDesign after = DesignerLoader.Load(source with { DesignerText = text }, corpus.Assemblies);
            try
            {
                Assert.Equal("", string.Join(Environment.NewLine, DesignComparison.Differences(before, after)));
            }
            finally
            {
                after.Container.Dispose();
            }
        });

        return text;
    }

    [Theory]
    [MemberData(nameof(Corpus.FormData), MemberType = typeof(Corpus))]
    public Task EveryForm_LoadsTheSame_RewrittenInModernCSharp(string form) => RewriteAsync(form, shortNames: false);

    [Theory]
    [MemberData(nameof(Corpus.FormData), MemberType = typeof(Corpus))]
    public Task EveryForm_LoadsTheSame_RewrittenWithShortNames(string form) => RewriteAsync(form, shortNames: true);

    [Fact]
    public async Task Creations_Events_AndLists_AreRewritten_TheRestStays()
    {
        string original = Corpus.Source("LoginForm").DesignerText;
        string text = await RewriteAsync("LoginForm", shortNames: false);
        Assert.Contains("this.okButton = new();", text, StringComparison.Ordinal);
        Assert.Contains("this.okButton.Click += this.okButton_Click;", text, StringComparison.Ordinal);
        Assert.DoesNotContain("new System.EventHandler", text, StringComparison.Ordinal);
        Assert.Contains("private System.Windows.Forms.Button okButton;", text, StringComparison.Ordinal);
        // Comments and the order of the lines stay.
        Assert.Equal(original.Split('\n').Count(l => l.TrimStart().StartsWith("//", StringComparison.Ordinal)), text.Split('\n').Count(l => l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        Assert.Equal(original.Split('\n').Length, text.Split('\n').Length);
    }

    [Fact]
    public async Task ShortNames_DropThis_AndTheNamespacesTheFileImports()
    {
        string text = await RewriteAsync("LoginForm", shortNames: true);
        Assert.Contains("okButton = new();", text, StringComparison.Ordinal);
        Assert.Contains("okButton.Click += okButton_Click;", text, StringComparison.Ordinal);
        Assert.DoesNotContain("this.okButton", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CSharp8_KeepsTheTypes_ButEventsAreMethodGroups()
    {
        string text = await RewriteAsync("LoginForm", shortNames: false, langVersion: "8.0");
        Assert.Contains("this.okButton = new System.Windows.Forms.Button();", text, StringComparison.Ordinal);
        Assert.Contains("this.okButton.Click += this.okButton_Click;", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AContainerAssignedToIContainer_KeepsItsType()
    {
        const string code = """
            namespace N
            {
                partial class F
                {
                    private System.ComponentModel.IContainer components = null;

                    private void InitializeComponent()
                    {
                        this.components = new System.ComponentModel.Container();
                        this.Text = "F";
                    }
                }
            }
            """;
        DesignerCodeEditor editor = new(code)
        {
            Style = DesignerCodeStyle.Modern(),
            Types = name => name is null ? typeof(System.Windows.Forms.Form) : Type.GetType(name + ", System") ?? typeof(System.ComponentModel.Container).Assembly.GetType(name),
        };
        editor.RewriteModern();
        Assert.Contains("this.components = new System.ComponentModel.Container();", editor.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("this.okButton.Text = \"Sign in\";", "this.okButton.Text = \"Log in\";", "gives another value")]
    [InlineData("this.okButton.Click += new System.EventHandler(this.okButton_Click);", "this.okButton.Click += this.cancelButton_Click;", "event handlers")]
    [InlineData("this.Controls.Add(this.okButton);", "", "statements instead of")]
    public Task Differences_AreFound(string line, string changed, string expected)
    {
        DesignerSource source = Corpus.Source("LoginForm");
        Assert.Contains(line, source.DesignerText, StringComparison.Ordinal);
        return corpus.LoadAsync(source, before =>
        {
            LoadedDesign after = DesignerLoader.Load(source with { DesignerText = source.DesignerText.Replace(line, changed, StringComparison.Ordinal) }, corpus.Assemblies);
            try
            {
                Assert.Contains(DesignComparison.Differences(before, after), d => d.Contains(expected, StringComparison.Ordinal));
            }
            finally
            {
                after.Container.Dispose();
            }
        });
    }
}
