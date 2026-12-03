// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.Serialization.VisualBasic;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Serialization.Tests.VisualBasic;

/// <summary>
///  The designer's edits on VB forms: made on the projection by the C# editor, written back into the
///  <c>.Designer.vb</c> (and the code file's Handles clauses), compared with golden files in Golden/VB, compiled by the
///  VB compiler, and loaded again with the change. <c>UPDATE_GOLDEN=1 dotnet test</c> rewrites the golden files.
/// </summary>
[Collection(CorpusCollection.Name)]
public sealed class VbEditTests(Corpus corpus)
{
    private static readonly string s_goldenDirectory = Path.Combine(SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Serialization.Tests", "Golden", "VB");

    [Fact]
    public Task SetProperty_ReplacesTheValue() => EditAsync("SetProperty_Replace", "LoginForm",
        e => e.SetProperty("userLabel", "Text", CodeValueWriter.Write("Login:")),
        d => Assert.Equal("Login:", ((Label)d.Find("userLabel")!).Text));

    [Fact]
    public Task SetProperty_WritesVbValues() => EditAsync("SetProperty_Values", "DataEntryForm",
        e =>
        {
            e.SetProperty("phoneMaskedTextBox", "Anchor", CodeValueWriter.Write(AnchorStyles.Top | AnchorStyles.Right));
            e.SetProperty("phoneLabel", "Font", CodeValueWriter.Write(new Font("Segoe UI", 9.5F, FontStyle.Italic)));
            e.SetProperty("phoneLabel", "Text", CodeValueWriter.Write("Phone\r\n\"mobile\""));
            e.SetProperty("phoneLabel", "BackColor", CodeValueWriter.Write(Color.FromArgb(240, 240, 255)));
        },
        d =>
        {
            Assert.Equal(AnchorStyles.Top | AnchorStyles.Right, ((MaskedTextBox)d.Find("phoneMaskedTextBox")!).Anchor);
            Label phone = (Label)d.Find("phoneLabel")!;
            Assert.Equal((9.5F, FontStyle.Italic), (phone.Font.Size, phone.Font.Style));
            Assert.Equal("Phone\r\n\"mobile\"", phone.Text);
            Assert.Equal(Color.FromArgb(240, 240, 255), phone.BackColor);
        });

    /// <summary>VB reads typographic quotes as '"' too: they are doubled, and the file compiles (review of PR 61).</summary>
    [Fact]
    public Task SetProperty_TypographicQuotes_Compile() => EditAsync("SetProperty_Quotes", "LoginForm",
        e => e.SetProperty("userLabel", "Text", CodeValueWriter.Write("Say \u201Chi\u201D now")),
        d => Assert.Equal("Say \u201Chi\u201D now", ((Label)d.Find("userLabel")!).Text));

    [Fact]
    public Task ResetProperty_RemovesTheStatement() => EditAsync("ResetProperty", "LoginForm",
        e =>
        {
            e.ResetProperty("rememberCheckBox", "Checked");
            e.ResetProperty("rememberCheckBox", "CheckState");
        },
        d => Assert.False(((CheckBox)d.Find("rememberCheckBox")!).Checked));

    [Fact]
    public Task SetCollection_WritesAnArray() => EditAsync("SetCollection", "ListsForm",
        e => e.SetCollection("fruitList", "Items", [CodeValueWriter.Write("Apple"), CodeValueWriter.Write("Mango")]),
        d => Assert.Equal(["Apple", "Mango"], ((ListBox)d.Find("fruitList")!).Items.Cast<string>()));

    [Fact]
    public Task SetBinding_WritesTheBinding() => EditAsync("SetBinding", "BindingForm",
        e => e.SetBinding("balanceTextBox", "Text", DesignerCodeEditor.BindingCode("Text", "this.customerBindingSource", "Balance", true, "OnPropertyChanged", null, "N2")),
        d => Assert.Equal("N2", Assert.Single(((TextBox)d.Find("balanceTextBox")!).DataBindings.Cast<Binding>()).FormatString));

    /// <summary>A new component's field is <c>Friend WithEvents</c>, as Visual Studio writes it.</summary>
    [Fact]
    public Task AddComponent_DeclaresAWithEventsField() => EditAsync("AddComponent", "LoginForm",
        e =>
        {
            e.AddComponent(new NewComponent("helpButton", "System.Windows.Forms.Button", null,
            [
                ("Location", CodeValueWriter.Write(new Point(12, 104))),
                ("Name", CodeValueWriter.Write("helpButton")),
                ("Size", CodeValueWriter.Write(new Size(75, 23))),
                ("TabIndex", CodeValueWriter.Write(7)),
                ("Text", CodeValueWriter.Write("Help")),
                ("UseVisualStyleBackColor", CodeValueWriter.Write(true)),
            ]));
            e.AddComponent(new NewComponent("idleTimer", "System.Windows.Forms.Timer", null,
                [("Interval", CodeValueWriter.Write(60000))], ConstructorArguments: "this.components", IsControl: false));
        },
        d =>
        {
            Button help = (Button)d.Find("helpButton")!;
            Assert.Same(d.Root, help.Parent);
            Assert.Equal("Help", help.Text);
            Assert.Equal(60000, ((System.Windows.Forms.Timer)d.Find("idleTimer")!).Interval);
        },
        result =>
        {
            Assert.Contains("    Friend WithEvents helpButton As System.Windows.Forms.Button\r\n", result.Text);
            Assert.Contains("    Friend WithEvents idleTimer As System.Windows.Forms.Timer\r\n", result.Text);
            Assert.Contains("Me.components = New System.ComponentModel.Container()", result.Text);
        });

    [Fact]
    public Task RemoveComponent_RemovesReferences() => EditAsync("RemoveComponent", "LoginForm",
        e => e.RemoveComponent("cancelButton_"),
        d =>
        {
            Assert.Null(d.Find("cancelButton_"));
            Assert.Null(((Form)d.Root).CancelButton);
        });

    /// <summary>A removed component's Handles items go from the code file; the handler stays (it is the user's code).</summary>
    [Fact]
    public Task RemoveComponent_RemovesItsHandles() => EditAsync("RemoveComponent_Handles", "EventsForm",
        e => e.RemoveComponent("nameTextBox"),
        d => Assert.DoesNotContain(d.Events, b => b.Component == "nameTextBox"),
        result =>
        {
            string code = Assert.Single(result.Parts).Value;
            Assert.Contains("Private Sub nameTextBox_TextChanged(sender As Object, e As EventArgs)\r\n", code);
            Assert.DoesNotContain("nameTextBox.", code);
        });

    [Fact]
    public Task RenameComponent_RenamesTheHandlesItems() => EditAsync("RenameComponent", "EventsForm",
        e => e.RenameComponent("goButton", "searchButton"),
        d =>
        {
            Assert.Equal("searchButton", d.Find("searchButton")!.Site!.Name);
            Assert.Contains(new EventBinding("searchButton", "Click", "goButton_Click"), d.Events);
        },
        result => Assert.Contains("Handles searchButton.Click", Assert.Single(result.Parts).Value));

    /// <summary>An event of a WithEvents field or of the form is a Handles item on the handler, in the code file.</summary>
    [Fact]
    public Task AddEventHandler_AddsAHandlesItem() => EditAsync("AddEventHandler", "EventsForm",
        e =>
        {
            e.AddEventHandler("goButton", "MouseEnter", "System.EventHandler", "goButton_Click");
            e.AddEventHandler("EventsForm", "Shown", "System.EventHandler", "EventsForm_Load");
        },
        d =>
        {
            Assert.Contains(new EventBinding("goButton", "MouseEnter", "goButton_Click"), d.Events);
            Assert.Contains(new EventBinding("EventsForm", "Shown", "EventsForm_Load"), d.Events);
        },
        result =>
        {
            string code = Assert.Single(result.Parts).Value;
            Assert.Contains("Handles goButton.Click, goButton.MouseEnter\r\n", code);
            Assert.Contains("Handles MyBase.Load, MyBase.Shown\r\n", code);
        });

    [Fact]
    public Task RemoveEventHandler_RemovesTheHandlesItem() => EditAsync("RemoveEventHandler", "EventsForm",
        e =>
        {
            e.RemoveEventHandler("goButton", "Click", "goButton_Click");
            e.RemoveEventHandler("EventsForm", "Load", "EventsForm_Load");
        },
        d =>
        {
            Assert.DoesNotContain(d.Events, b => b.Handler == "goButton_Click");
            Assert.DoesNotContain(d.Events, b => b.Handler == "EventsForm_Load");
        },
        result =>
        {
            string code = Assert.Single(result.Parts).Value;
            Assert.Contains("Private Sub goButton_Click(sender As Object, e As EventArgs)\r\n", code);
            Assert.Contains("Private Sub EventsForm_Load(sender As Object, e As EventArgs)\r\n", code);
        });

    /// <summary>A base class's component is no WithEvents field of the form: its event is an AddHandler statement.</summary>
    [Fact]
    public Task AddEventHandler_OnAnInheritedComponent_WritesAddHandler() => EditAsync("Inherited_AddEventHandler", "InheritedForm",
        e => e.AddEventHandler("contentPanel", "Click", "System.EventHandler", "okButton_Click"),
        d => Assert.Contains(new EventBinding("contentPanel", "Click", "okButton_Click"), d.Events),
        result =>
        {
            Assert.Contains("AddHandler Me.contentPanel.Click, AddressOf Me.okButton_Click\r\n", result.Text);
            Assert.Empty(result.Parts);
        });

    [Fact]
    public Task SetModifiers_WritesVbAccess() => EditAsync("SetModifiers", "LoginForm",
        e =>
        {
            e.SetFieldModifiers("okButton", "public");
            e.SetFieldModifiers("userTextBox", "protected internal");
            e.SetFieldModifiers("passwordTextBox", "private");
        },
        d => Assert.NotNull(d.Find("okButton")),
        result =>
        {
            Assert.Contains("    Public WithEvents okButton As System.Windows.Forms.Button\r\n", result.Text);
            Assert.Contains("    Protected Friend WithEvents userTextBox As System.Windows.Forms.TextBox\r\n", result.Text);
            Assert.Contains("    Private WithEvents passwordTextBox As System.Windows.Forms.TextBox\r\n", result.Text);
        });

    [Fact]
    public Task SetParent_MovesTheControl() => EditAsync("SetParent", "GroupsForm",
        e => e.SetParent("previewLabel", "optionsGroup"),
        d => Assert.Same(d.Find("optionsGroup"), ((Control)d.Find("previewLabel")!).Parent));

    private async Task EditAsync(string name, string form, Action<DesignerCodeEditor> edit, Action<LoadedDesign> check, Action<VisualBasicEdit>? checkEdit = null, Func<string, string>? prepare = null)
    {
        VbForm vb = VbForm.FromCorpus(form);
        if (prepare is not null)
        {
            vb = vb with { DesignerText = prepare(vb.DesignerText) };
        }

        VisualBasicDesign design = vb.Project();
        int before = 0;
        HashSet<string> inherited = [];
        await corpus.LoadAsync(vb.Source(design), d =>
        {
            before = d.Diagnostics.Count;
            inherited = [.. d.Inheritance.Keys.Select(c => c.Site!.Name!)];
        });
        DesignerCodeEditor editor = new(design.Shadow) { InheritedNames = inherited };
        edit(editor);
        VisualBasicEdit result = design.Apply(editor.Text, new Dictionary<string, string> { [vb.CodePath] = vb.CodeText });
        Assert.True(result.Text != vb.DesignerText || result.Parts.Count > 0, "The edit changed nothing.");
        checkEdit?.Invoke(result);
        string code = result.Parts.TryGetValue(vb.CodePath, out string? changed) ? changed : vb.CodeText;

        Golden($"{name}.Designer.vb", result.Text);
        if (result.Parts.Count > 0)
        {
            Golden($"{name}.vb", code);
        }

        // What Visual Studio would build: no errors.
        IReadOnlyList<string> errors = VbForm.CompileErrors(corpus.Assemblies, result.Text, code);
        Assert.True(errors.Count == 0, string.Join("\n", errors));

        // The edited file projects and loads, with the change, and reports nothing the original did not.
        VbForm edited = vb with { DesignerText = result.Text, CodeText = code };
        VisualBasicDesign again = edited.Project();
        await corpus.LoadAsync(edited.Source(again), d =>
        {
            Assert.Equal(before, d.Diagnostics.Count);
            check(d);
        });

        // And the edited file round-trips unchanged.
        Assert.Equal(result.Text, again.Apply(again.Shadow).Text);
    }

    private static void Golden(string file, string actual)
    {
        string golden = Path.Combine(s_goldenDirectory, file);
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(s_goldenDirectory);
            File.WriteAllText(golden, actual);
        }

        Assert.True(File.Exists(golden), $"{golden} is missing; run the tests with UPDATE_GOLDEN=1 and review it.");
        Assert.Equal(File.ReadAllText(golden), actual);
    }
}
