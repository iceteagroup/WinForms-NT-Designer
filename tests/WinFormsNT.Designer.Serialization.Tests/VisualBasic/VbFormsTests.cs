// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.Serialization.VisualBasic;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Serialization.Tests.VisualBasic;

/// <summary>
///  samples/VbForms: VB forms as Visual Studio writes them and as people edit them by hand. Each loads with
///  nothing reported, round-trips byte for byte, and keeps building after the designer's edits (golden files in
///  Golden/VB, the project compiled again with the edited files).
/// </summary>
[Collection(VbFormsCollection.Name)]
public sealed class VbFormsTests(VbFormsProject project)
{
    private static readonly string s_goldenDirectory = Path.Combine(SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Serialization.Tests", "Golden", "VB");

    public static TheoryData<string> Forms() =>
    [
        .. Directory.EnumerateFiles(VbFormsProject.Directory, "*.Designer.vb").Select(f => Path.GetFileName(f)[..^".Designer.vb".Length]).Order(StringComparer.Ordinal),
    ];

    /// <summary>
    ///  The statements of a form the designer keeps as written and does not run (WFD4002), as it says: a With block and a
    ///  loop someone wrote by hand. Visual Studio's own VB writes neither.
    /// </summary>
    private static readonly Dictionary<string, int> s_keptAsWritten = new() { ["MainForm"] = 1, ["HandEditedForm"] = 2 };

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task EveryForm_LoadsWithoutProblems_AndRoundTrips(string form)
    {
        (string designer, string code, VisualBasicDesign design) = project.Form(form);
        Assert.Equal(designer, design.Apply(design.Shadow).Text);
        await project.LoadAsync(project.Source(form, design, code), d => AssertNoProblems(form, d));
    }

    private static void AssertNoProblems(string form, LoadedDesign design)
    {
        string problems = string.Join("\n", design.Diagnostics.Select(x => $"{x.Code} line {x.Line}: {x.Message}"));
        Assert.True(design.Diagnostics.All(x => x is { Code: "WFD4002", Severity: Protocol.Messages.DiagnosticSeverity.Info }), problems);
        Assert.True(design.Diagnostics.Count == s_keptAsWritten.GetValueOrDefault(form), problems);
    }

    [Fact]
    public Task LoginForm_HasItsHandlesEvents_ExtendersAndComponents() => LoadAsync("LoginForm", d =>
    {
        Assert.Contains(new EventBinding("OkButton", "Click", "OkButton_Click"), d.Events);
        Assert.Contains(new EventBinding("UserTextBox", "TextChanged", "Credentials_TextChanged"), d.Events);
        Assert.Contains(new EventBinding("PasswordTextBox", "TextChanged", "Credentials_TextChanged"), d.Events);
        Assert.Contains(new EventBinding("IdleTimer", "Tick", "IdleTimer_Tick"), d.Events);
        Assert.Contains(new EventBinding("LoginForm", "FormClosing", "LoginForm_FormClosing"), d.Events);
        Form root = (Form)d.Root;
        Assert.Same(d.Find("OkButton"), root.AcceptButton);
        Assert.Same(d.Find("CancelButton_"), root.CancelButton);
        Assert.Equal("Your account's name", ((ToolTip)d.Find("HelpToolTip")!).GetToolTip((Control)d.Find("UserTextBox")!));
        Assert.Equal('*', ((TextBox)d.Find("PasswordTextBox")!).PasswordChar);
        Assert.Equal(AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, ((TextBox)d.Find("UserTextBox")!).Anchor);
        Assert.Same(d.Find("ButtonsPanel"), ((Control)d.Find("OkButton")!).Parent);
        Assert.Equal(60000, ((System.Windows.Forms.Timer)d.Find("IdleTimer")!).Interval);
    });

    [Fact]
    public Task ListsForm_HasItsItemsAndColumns() => LoadAsync("ListsForm", d =>
    {
        Assert.Equal(["Apple", "Banana", "Cherry"], ((ListBox)d.Find("FruitList")!).Items.Cast<string>());
        ListView view = (ListView)d.Find("FruitView")!;
        Assert.Equal(["Name", "Color"], view.Columns.Cast<ColumnHeader>().Select(c => c.Text));
        Assert.Equal(["Apple", "Banana"], view.Items.Cast<ListViewItem>().Select(i => i.Text));
    });

    [Fact]
    public Task ContactForm_HasTheProjectsUserControl() => LoadAsync("ContactForm", d =>
        Assert.Equal("VbForms.AddressControl", d.Find("HomeAddress")!.GetType().FullName));

    [Fact]
    public Task LocalizedForm_AppliesItsResources() => LoadAsync("LocalizedForm", d =>
        Assert.False(string.IsNullOrEmpty(((Label)d.Find("greetingLabel")!).Text)));

    [Fact]
    public Task DerivedForm_ShowsTheBaseFormsComponents() => LoadAsync("DerivedForm", d =>
    {
        Assert.Equal("VbForms.BaseForm", d.RootType.FullName);
        Assert.Equal("Save", ((Button)d.Find("OkButton")!).Text);
        Assert.Equal("Derived", ((Label)d.Find("HeaderLabel")!).Text);
        Assert.Contains(new EventBinding("OkButton", "Click", "OkButton_Click"), d.Events);
    });

    /// <summary>Other spellings of names, an AddHandler, a With block and two statements on one line read as they run.</summary>
    [Fact]
    public Task HandEditedForm_ReadsAsItRuns() => LoadAsync("HandEditedForm", d =>
    {
        Label title = (Label)d.Find("TitleLabel")!;
        Assert.Equal("titleLabel", title.Name);
        Assert.Equal("Items: 3", title.Text);
        Assert.Equal((10.5F, FontStyle.Bold), (title.Font.Size, title.Font.Style));
        Button add = (Button)d.Find("addButton")!;
        Assert.Equal(new Point(137, 132), add.Location);
        Assert.Equal(new Size(75, 23), add.Size);
        Assert.Contains(new EventBinding("addButton", "Click", "AddItem"), d.Events);
        Assert.Contains(new EventBinding("ItemsList", "DoubleClick", "ItemsList_DoubleClick"), d.Events);
        Assert.Equal(3, ((Form)d.Root).Controls.Count);
    });

    [Fact]
    public Task HandEdited_SetProperty_KeepsTheRestAsWritten() => EditAsync("HandEdited_SetProperty", "HandEditedForm",
        e =>
        {
            e.SetProperty("TitleLabel", "Text", CodeValueWriter.Write("Your items"));
            e.SetProperty("addButton", "Text", CodeValueWriter.Write("&Add"));
            e.SetProperty("ItemsList", "TabIndex", CodeValueWriter.Write(2));
        },
        d =>
        {
            Assert.Equal("Your items", ((Label)d.Find("TitleLabel")!).Text);
            Assert.Equal("&Add", ((Button)d.Find("addButton")!).Text);
            Assert.Equal(2, ((ListBox)d.Find("ItemsList")!).TabIndex);
        });

    /// <summary>A change of one of two statements on a line joined by ':' writes both back (review of PR 61).</summary>
    [Fact]
    public Task HandEdited_SetProperty_OnAJoinedLine_KeepsBothStatements() => EditAsync("HandEdited_JoinedLine", "HandEditedForm",
        e => e.SetProperty("addButton", "Size", CodeValueWriter.Write(new Size(90, 23))),
        d =>
        {
            Button add = (Button)d.Find("addButton")!;
            Assert.Equal(new Point(137, 132), add.Location);
            Assert.Equal(new Size(90, 23), add.Size);
        });

    /// <summary>A rename reaches the With block, the loop, the Controls array and the code file's Handles, in any spelling.</summary>
    [Fact]
    public Task HandEdited_Rename_RenamesEveryUse() => EditAsync("HandEdited_Rename", "HandEditedForm",
        e => e.RenameComponent("ItemsList", "EntriesList"),
        d =>
        {
            Assert.Equal("EntriesList", ((ListBox)d.Find("EntriesList")!).Name);
            Assert.Contains(new EventBinding("EntriesList", "DoubleClick", "ItemsList_DoubleClick"), d.Events);
        },
        code => code.Replace("ItemsList", "EntriesList", StringComparison.OrdinalIgnoreCase).Replace("Sub EntriesList_DoubleClick", "Sub ItemsList_DoubleClick", StringComparison.Ordinal));

    /// <summary>Removing a component removes its AddHandler and its element of the Controls array.</summary>
    [Fact]
    public Task HandEdited_Remove_RemovesItsAddHandler() => EditAsync("HandEdited_Remove", "HandEditedForm",
        e => e.RemoveComponent("addButton"),
        d =>
        {
            Assert.Null(d.Find("addButton"));
            Assert.Equal(2, ((Form)d.Root).Controls.Count);
            Assert.DoesNotContain(d.Events, b => b.Handler == "AddItem");
        });

    /// <summary>An event of a component that is no WithEvents field is wired with AddHandler (it cannot have Handles).</summary>
    [Fact]
    public Task HandEdited_AddEventHandler_OnAPlainField_WritesAddHandler() => EditAsync("HandEdited_AddHandler", "HandEditedForm",
        e => e.AddEventHandler("addButton", "MouseEnter", "System.EventHandler", "AddItem"),
        d => Assert.Contains(new EventBinding("addButton", "MouseEnter", "AddItem"), d.Events));

    [Fact]
    public Task Derived_SetInheritedProperty() => EditAsync("Derived_SetProperty", "DerivedForm",
        e => e.SetProperty("HeaderLabel", "Text", CodeValueWriter.Write("Notes")),
        d => Assert.Equal("Notes", ((Label)d.Find("HeaderLabel")!).Text));

    [Fact]
    public Task Login_RemoveWithHandles_RemovesTheHandlesItem() => EditAsync("Login_Remove", "LoginForm",
        e => e.RemoveComponent("PasswordTextBox"),
        d => Assert.Contains(new EventBinding("UserTextBox", "TextChanged", "Credentials_TextChanged"), d.Events));

    private Task LoadAsync(string form, Action<LoadedDesign> check)
    {
        (_, string code, VisualBasicDesign design) = project.Form(form);
        return project.LoadAsync(project.Source(form, design, code), check);
    }

    /// <param name="codeChange">What the server does to the code file before the edit (a rename's uses in it), or null.</param>
    private async Task EditAsync(string name, string form, Action<DesignerCodeEditor> edit, Action<LoadedDesign> check, Func<string, string>? codeChange = null)
    {
        (string designer, string code, VisualBasicDesign design) = project.Form(form);
        HashSet<string> inherited = [];
        await project.LoadAsync(project.Source(form, design, code), d => inherited = [.. d.Inheritance.Keys.Select(c => c.Site!.Name!)]);
        DesignerCodeEditor editor = new(design.Shadow) { InheritedNames = inherited };
        edit(editor);
        string codePath = Path.Combine(VbFormsProject.Directory, form + ".vb");
        string codeBefore = codeChange?.Invoke(code) ?? code;
        VisualBasicEdit result = design.Apply(editor.Text, new Dictionary<string, string> { [codePath] = codeBefore });
        string codeAfter = result.Parts.TryGetValue(codePath, out string? changed) ? changed : codeBefore;

        Golden($"{name}.Designer.vb", result.Text);
        if (!string.Equals(codeAfter, code, StringComparison.Ordinal))
        {
            Golden($"{name}.vb", codeAfter);
        }

        IReadOnlyList<string> errors = project.CompileErrors(new Dictionary<string, string> { [form + ".Designer.vb"] = result.Text, [form + ".vb"] = codeAfter });
        Assert.True(errors.Count == 0, string.Join("\n", errors));

        VisualBasicDesign again = VisualBasicDesign.Parse(result.Text, project.Outputs.RootNamespace, [codeAfter]);
        await project.LoadAsync(project.Source(form, again, codeAfter), d =>
        {
            AssertNoProblems(form, d);
            check(d);
        });
        Assert.Equal(result.Text, again.Apply(again.Shadow).Text);
        Assert.True(result.Text != designer || codeAfter != code, "The edit changed nothing.");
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
