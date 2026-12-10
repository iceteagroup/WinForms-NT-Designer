// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Windows.Forms;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>
///  Forms in the style Visual Studio 2022 and later and <c>dotnet new winforms</c> write: no usings in the
///  designer file (the project's implicit global usings import System.Windows.Forms and System.Drawing), file-scoped
///  namespaces, and members written without <c>this.</c>. They load as the classic style does, and edits change the
///  statements that are there.
/// </summary>
[Collection(CorpusCollection.Name)]
public sealed class ModernStyleTests
{
    private static readonly string s_directory = Path.Combine(SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Serialization.Tests", "ModernStyle");

    private static readonly IReadOnlyList<string> s_sdkUsings = ProjectUsings.ImplicitDefaults;

    private static DesignerSource Source(string form, IReadOnlyList<string> globalUsings)
        => new(File.ReadAllText(Path.Combine(s_directory, form + ".Designer.cs")), $"namespace ModernStyle;\n\npublic partial class {form} : Form\n{{\n}}\n")
        {
            GlobalUsings = globalUsings,
        };

    private static Task LoadAsync(DesignerSource source, Action<LoadedDesign> check) => Corpus.Ui.InvokeAsync(() =>
    {
        LoadedDesign design = DesignerLoader.Load(source, []);
        try
        {
            check(design);
        }
        finally
        {
            design.Container.Dispose();
        }
    });

    [Fact]
    public Task BaseForm_LoadsEveryStatement() => LoadAsync(Source("ModernBaseForm", s_sdkUsings), design =>
    {
        Assert.Empty(design.Diagnostics.Select(d => $"{d.Line}: {d.Code} {d.Message}"));
        Form root = Assert.IsType<Form>(design.Root);
        Assert.Equal("ModernBaseForm", root.Text);
        Assert.Equal(AutoScaleMode.Font, root.AutoScaleMode);
        Assert.Equal(new System.Drawing.Size(800, 450), root.ClientSize);
        Assert.Equal(10, root.Controls.Count);
        Assert.Same(design.Find("okButton"), root.AcceptButton);
        Assert.Same(design.Find("menuStrip1"), root.MainMenuStrip);
        Assert.Equal("Options", ((GroupBox)design.Find("groupBox1")!).Text);
        Assert.Equal(2, ((GroupBox)design.Find("groupBox1")!).Controls.Count);
        Assert.Equal(2, ((MenuStrip)design.Find("menuStrip1")!).Items.Count);
        Assert.IsType<ContextMenuStrip>(design.Find("contextMenuStrip1"));
        Assert.Same(design.Find("contextMenuStrip1"), ((Panel)design.Find("panel1")!).ContextMenuStrip);
        Assert.Equal(1000, ((System.Windows.Forms.Timer)design.Find("timer1")!).Interval);
    });

    [Fact]
    public Task TemplateForm_FileScopedNamespace_Loads() => LoadAsync(Source("ModernTemplateForm", s_sdkUsings), design =>
    {
        Assert.Empty(design.Diagnostics.Select(d => $"{d.Line}: {d.Code} {d.Message}"));
        Form root = Assert.IsType<Form>(design.Root);
        Assert.Equal("Form1", root.Text);
        Assert.Equal(new System.Drawing.Size(800, 450), root.ClientSize);
    });

    /// <summary>Without the project's usings the short names cannot be known: they are reported, as before.</summary>
    [Fact]
    public Task WithoutTheProjectsUsings_ShortNamesAreReported() => LoadAsync(Source("ModernBaseForm", []), design =>
        Assert.Contains(design.Diagnostics, d => d.Message.Contains("MenuStrip", StringComparison.Ordinal)));

    [Fact]
    public Task Edits_ChangeTheStatementsThatAreThere() => Corpus.Ui.InvokeAsync(() =>
    {
        DesignerSource source = Source("ModernBaseForm", s_sdkUsings);
        DesignerCodeEditor editor = new(source.DesignerText);
        editor.SetProperty("ModernBaseForm", "Text", CodeValueWriter.Write("Renamed"));
        editor.SetProperty("okButton", "Text", CodeValueWriter.Write("Save"));
        Assert.Contains("            Text = \"Renamed\";", editor.Text, StringComparison.Ordinal);
        Assert.Contains("            okButton.Text = \"Save\";", editor.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("this.Text", editor.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("this.okButton.Text", editor.Text, StringComparison.Ordinal);

        LoadedDesign design = DesignerLoader.Load(source with { DesignerText = editor.Text }, []);
        try
        {
            Assert.Empty(design.Diagnostics);
            Assert.Equal("Renamed", ((Form)design.Root).Text);
            Assert.Equal("Save", ((Button)design.Find("okButton")!).Text);
        }
        finally
        {
            design.Container.Dispose();
        }
    });

    [Fact]
    public void GlobalUsingDirectives_AreRead()
    {
        Assert.Equal(["System.Windows.Forms", "MyApp.Controls"], ProjectUsings.Parse("""
            global using System.Windows.Forms;
            global using global::MyApp.Controls;
            global using static System.Math;
            global using Alias = System.Drawing;
            // global using Commented.Out;
            using Local.Only;
            """));
    }

    /// <summary>New code in a file that writes short names (global usings) names types the same way.</summary>
    [Fact]
    public void NewCode_WritesShortNames_AsTheFileDoes()
    {
        DesignerCodeEditor editor = new(File.ReadAllText(Path.Combine(s_directory, "ModernBaseForm.Designer.cs")));
        editor.AddComponent(new NewComponent("extraButton", "System.Windows.Forms.Button", null,
            [("Location", "new System.Drawing.Point(12, 12)"), ("Text", "\"System.Windows.Forms.Button\"")]));
        Assert.Contains("new Button()", editor.Text, StringComparison.Ordinal);
        Assert.Contains("new Point(12, 12)", editor.Text, StringComparison.Ordinal);
        Assert.Contains("\"System.Windows.Forms.Button\"", editor.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("new System.Windows.Forms.Button", editor.Text, StringComparison.Ordinal);

        // Timer stays in full: System.Threading's Timer is imported too.
        editor.AddComponent(new NewComponent("timer2", "System.Windows.Forms.Timer", null, [], "this.components", IsControl: false));
        Assert.Contains("timer2 = new System.Windows.Forms.Timer(", editor.Text, StringComparison.Ordinal);
    }

    /// <summary>
    ///  A .NET Framework form names the System.Drawing structs bare in new code, also in a file that writes full names:
    ///  there System.Drawing.Point does not compile (SystemDrawing-NT gives the framework's System.Drawing the alias sdc).
    ///  The structs the file creates bare do not make it a file of short names.
    /// </summary>
    [Fact]
    public void NewCode_InANetFrameworkForm_NamesTheDrawingStructsBare()
    {
        const string text = """
            namespace Classic
            {
                partial class ClassicForm
                {
                    private void InitializeComponent()
                    {
                        this.SuspendLayout();
                        //
                        // ClassicForm
                        //
                        this.ClientSize = new Size(284, 261);
                        this.Name = "ClassicForm";
                        this.ResumeLayout(false);
                    }
                }
            }
            """;
        DesignerCodeEditor editor = new(text) { BareTypes = DesignerCodeEditor.NetFrameworkDrawingTypes };
        editor.AddComponent(new NewComponent("okButton", "System.Windows.Forms.Button", null,
            [("Location", "new System.Drawing.Point(12, 12)"), ("BackColor", "System.Drawing.SystemColors.Control"),
             ("Font", "new System.Drawing.Font(\"Arial\", 9F, System.Drawing.FontStyle.Bold)"), ("Text", "\"System.Drawing.Point\"")]));

        Assert.Contains("new System.Windows.Forms.Button()", editor.Text, StringComparison.Ordinal);
        Assert.Contains("new Point(12, 12)", editor.Text, StringComparison.Ordinal);
        Assert.Contains("= SystemColors.Control;", editor.Text, StringComparison.Ordinal);
        // SDM's own types keep their full names, and literals stay as they are.
        Assert.Contains("new System.Drawing.Font(\"Arial\", 9F, System.Drawing.FontStyle.Bold)", editor.Text, StringComparison.Ordinal);
        Assert.Contains("\"System.Drawing.Point\"", editor.Text, StringComparison.Ordinal);
    }
}
