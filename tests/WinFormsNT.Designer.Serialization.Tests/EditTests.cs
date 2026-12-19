// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>
///  Each edit the designer makes, applied to a corpus form and compared with a golden file in Golden/ (the expected
///  .Designer.cs, byte for byte). The edited file must load again with the change in effect and nothing new reported.
///  To accept new output after an intended change: <c>UPDATE_GOLDEN=1 dotnet test</c>, then review the diff.
/// </summary>
[Collection(CorpusCollection.Name)]
public sealed class EditTests(Corpus corpus)
{
    private static readonly string s_goldenDirectory = Path.Combine(SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Serialization.Tests", "Golden");

    [Fact]
    public Task SetProperty_ReplacesTheValue() => EditAsync("SetProperty_Replace", "LoginForm",
        e => e.SetProperty("userLabel", "Text", CodeValueWriter.Write("Login:")),
        d => Assert.Equal("Login:", ((Label)d.Find("userLabel")!).Text));

    [Fact]
    public Task SetProperty_InsertsInOrder() => EditAsync("SetProperty_Insert", "LoginForm",
        e => e.SetProperty("userTextBox", "MaxLength", CodeValueWriter.Write(32)),
        d => Assert.Equal(32, ((TextBox)d.Find("userTextBox")!).MaxLength));

    [Fact]
    public Task SetProperty_OnTheRoot_StaysBeforeEvents() => EditAsync("SetProperty_Root", "EventsForm",
        e => e.SetProperty("EventsForm", "BackColor", CodeValueWriter.Write(Color.FromArgb(240, 240, 255))),
        d => Assert.Equal(Color.FromArgb(240, 240, 255), ((Form)d.Root).BackColor));

    [Fact]
    public Task SetProperty_WritesFlagsAndFonts() => EditAsync("SetProperty_FlagsAndFont", "DataEntryForm",
        e =>
        {
            e.SetProperty("phoneMaskedTextBox", "Anchor", CodeValueWriter.Write(AnchorStyles.Top | AnchorStyles.Right));
            e.SetProperty("phoneLabel", "Font", CodeValueWriter.Write(new Font("Segoe UI", 9F, FontStyle.Italic)));
        },
        d => Assert.Equal(AnchorStyles.Top | AnchorStyles.Right, ((MaskedTextBox)d.Find("phoneMaskedTextBox")!).Anchor));

    [Fact]
    public Task SetBinding_AddsReplacesAndRemoves() => EditAsync("SetBinding", "BindingForm",
        e =>
        {
            e.SetBinding("customerComboBox", "SelectedValue", DesignerCodeEditor.BindingCode("SelectedValue", "this.customerBindingSource", "Id"));
            e.SetBinding("balanceTextBox", "Text", DesignerCodeEditor.BindingCode("Text", "this.customerBindingSource", "Balance", true, "OnPropertyChanged", null, "N2"));
            e.SetBinding("nameTextBox", "Text", null);
        },
        d =>
        {
            Binding selected = Assert.Single(((ComboBox)d.Find("customerComboBox")!).DataBindings.Cast<Binding>());
            Assert.Equal(("SelectedValue", "Id"), (selected.PropertyName, selected.BindingMemberInfo.BindingField));
            Binding balance = Assert.Single(((TextBox)d.Find("balanceTextBox")!).DataBindings.Cast<Binding>());
            Assert.Equal(("N2", DataSourceUpdateMode.OnPropertyChanged), (balance.FormatString, balance.DataSourceUpdateMode));
            Assert.Empty(((TextBox)d.Find("nameTextBox")!).DataBindings);
        });

    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, "System.Drawing.Bitmap")]
    [InlineData(new byte[] { 0xD7, 0xCD, 0xC6, 0x9A, 0, 0 }, "System.Drawing.Image")]
    [InlineData(new byte[] { 1, 0, 9, 0, 0, 3 }, "System.Drawing.Image")]
    [InlineData(new byte[] { 0x1F, 0x8B, 8, 0 }, "System.Drawing.Image")]
    public void ImagePropertyType_IsImage_ForVectorImages(byte[] bytes, string type) => Assert.Equal(type, ResxData.ImagePropertyType(bytes));

    [Fact]
    public void ImagePropertyType_KnowsSvgAndEmf()
    {
        Assert.True(ResxData.IsVectorImage(System.Text.Encoding.UTF8.GetBytes("\uFEFF<?xml version=\"1.0\"?>\n<svg xmlns=\"http://www.w3.org/2000/svg\"/>")));
        byte[] emf = new byte[44];
        emf[0] = 1;
        "\u0020EMF"u8.CopyTo(emf.AsSpan(40));
        Assert.True(ResxData.IsVectorImage(emf));
        Assert.False(ResxData.IsVectorImage("<html></html>"u8));
    }

    [Fact]
    public void BoundProperties_AreReadFromTheCode()
    {
        DesignerCodeEditor editor = new(File.ReadAllText(Path.Combine(Corpus.Directory, "BindingForm.Designer.cs")));
        Assert.Equal(["Text"], editor.BoundProperties("balanceTextBox"));
        Assert.Equal(["Checked"], editor.BoundProperties("activeCheckBox"));
        Assert.Empty(editor.BoundProperties("customerComboBox"));
        Assert.Empty(editor.SetBinding("nameTextBox", "Text", DesignerCodeEditor.BindingCode("Text", "this.customerBindingSource", "Name")));
    }

    [Fact]
    public Task SetCollection_ReplacesTheItems() => EditAsync("SetCollection_Replace", "ListsForm",
        e => e.SetCollection("fruitList", "Items", [CodeValueWriter.Write("Apple"), CodeValueWriter.Write("Mango")]),
        d => Assert.Equal(["Apple", "Mango"], ((ListBox)d.Find("fruitList")!).Items.Cast<string>()));

    [Fact]
    public Task SetCollection_EmptyRemovesTheStatement() => EditAsync("SetCollection_Empty", "ListsForm",
        e => e.SetCollection("fruitList", "Items", []),
        d => Assert.Empty(((ListBox)d.Find("fruitList")!).Items));

    [Fact]
    public Task ResetProperty_RemovesTheStatement() => EditAsync("ResetProperty", "LoginForm",
        e =>
        {
            e.ResetProperty("rememberCheckBox", "Checked");
            e.ResetProperty("rememberCheckBox", "CheckState");
        },
        d => Assert.False(((CheckBox)d.Find("rememberCheckBox")!).Checked));

    [Fact]
    public Task AddComponent_ToTheRoot() => EditAsync("AddComponent_Root", "LoginForm",
        e => e.AddComponent(new NewComponent("helpButton", "System.Windows.Forms.Button", null,
        [
            ("Location", CodeValueWriter.Write(new Point(12, 104))),
            ("Name", CodeValueWriter.Write("helpButton")),
            ("Size", CodeValueWriter.Write(new Size(75, 23))),
            ("TabIndex", CodeValueWriter.Write(7)),
            ("Text", CodeValueWriter.Write("Help")),
            ("UseVisualStyleBackColor", CodeValueWriter.Write(true)),
        ])),
        d =>
        {
            Button help = (Button)d.Find("helpButton")!;
            Assert.Same(d.Root, help.Parent);
            Assert.Equal("Help", help.Text);

            // A new control comes to the front of the z-order, like a dropped one.
            Assert.Same(help, ((Form)d.Root).Controls[0]);
        });

    /// <summary>
    ///  A form whose InitializeComponent has only its own section (no creation yet): the new control's creation comes
    ///  first, before its section and the form's header, not after the statements that use it.
    /// </summary>
    [Fact]
    public void AddComponent_ToAFormWithoutCreations_CreatesItFirst()
    {
        const string Before = """
            namespace Demo
            {
                partial class Form1
                {
                    private void InitializeComponent()
                    {
                        // 
                        // Form1
                        // 
                        this.ClientSize = new System.Drawing.Size(765, 514);
                    }
                }
            }

            """;
        const string After = """
            namespace Demo
            {
                partial class Form1
                {
                    private void InitializeComponent()
                    {
                        this.button1 = new System.Windows.Forms.Button();
                        // 
                        // button1
                        // 
                        this.button1.Location = new System.Drawing.Point(209, 118);
                        this.button1.Name = "button1";
                        // 
                        // Form1
                        // 
                        this.ClientSize = new System.Drawing.Size(765, 514);
                        this.Controls.Add(this.button1);
                    }
                    private System.Windows.Forms.Button button1;
                }
            }

            """;
        DesignerCodeEditor editor = new(Before.ReplaceLineEndings("\n"));
        editor.AddComponent(new NewComponent("button1", "System.Windows.Forms.Button", null,
        [
            ("Location", CodeValueWriter.Write(new Point(209, 118))),
            ("Name", CodeValueWriter.Write("button1")),
        ]));
        Assert.Equal(After.ReplaceLineEndings("\n"), editor.Text);
    }

    /// <summary>
    ///  A new ISupportInitialize component in a file that writes short names, with locals after the creations (a
    ///  TreeView's nodes): its BeginInit goes on a line of its own after its creation, not inside the next statement
    ///  (the creation is written shorter than asked, and the position after it counted the long name).
    /// </summary>
    [Fact]
    public void AddComponent_SupportInitialize_InAShortNamesFile_KeepsTheNextStatementWhole()
    {
        const string Before = """
            using System.Windows.Forms;

            namespace Demo
            {
                partial class Form1
                {
                    private void InitializeComponent()
                    {
                        this.treeView1 = new TreeView();
                        TreeNode treeNode1 = new TreeNode("Node2");
                        TreeNode treeNode2 = new TreeNode("Node0", new TreeNode[] {
                        treeNode1});
                        this.SuspendLayout();
                        // 
                        // treeView1
                        // 
                        this.treeView1.Name = "treeView1";
                        this.treeView1.Nodes.AddRange(new TreeNode[] {
                        treeNode2});
                        // 
                        // Form1
                        // 
                        this.Controls.Add(this.treeView1);
                        this.ResumeLayout(false);
                    }
                    private TreeView treeView1;
                }
            }

            """;
        DesignerCodeEditor editor = new(Before.ReplaceLineEndings("\n"));
        editor.AddComponent(new NewComponent("dataRepeater1", "System.Windows.Forms.DataRepeater", null,
        [
            ("Name", CodeValueWriter.Write("dataRepeater1")),
        ]) { SupportsInitialize = true });
        string[] lines = editor.Text.Split('\n').Select(l => l.Trim()).ToArray();
        Assert.Equal("this.dataRepeater1 = new DataRepeater();", lines[Array.IndexOf(lines, "this.treeView1 = new TreeView();") + 1]);
        Assert.Equal("((System.ComponentModel.ISupportInitialize)(this.dataRepeater1)).BeginInit();", lines[Array.IndexOf(lines, "this.dataRepeater1 = new DataRepeater();") + 1]);
        Assert.Contains("TreeNode treeNode1 = new TreeNode(\"Node2\");", lines);
        Assert.Contains("((System.ComponentModel.ISupportInitialize)(this.dataRepeater1)).EndInit();", lines);
    }

    /// <summary>A new ISupportInitialize component gets its BeginInit after the creations and its EndInit among the closing layout calls.</summary>
    [Fact]
    public Task AddComponent_SupportingInitialize_GetsBeginAndEndInit() => EditAsync("AddComponent_Initialize", "LoginForm",
        e => e.AddComponent(new NewComponent("logoBox", "System.Windows.Forms.PictureBox", null,
        [
            ("Location", CodeValueWriter.Write(new Point(250, 104))),
            ("Name", CodeValueWriter.Write("logoBox")),
            ("Size", CodeValueWriter.Write(new Size(32, 32))),
            ("TabIndex", CodeValueWriter.Write(7)),
            ("TabStop", CodeValueWriter.Write(false)),
        ]) { SupportsInitialize = true }),
        d => Assert.IsType<PictureBox>(d.Find("logoBox")));

    [Fact]
    public Task AddComponent_ToAContainer() => EditAsync("AddComponent_Container", "SettingsForm",
        e => e.AddComponent(new NewComponent("noteLabel", "System.Windows.Forms.Label", "generalPage",
        [
            ("AutoSize", CodeValueWriter.Write(true)),
            ("Location", CodeValueWriter.Write(new Point(9, 84))),
            ("Name", CodeValueWriter.Write("noteLabel")),
            ("Text", CodeValueWriter.Write("Changes apply after a restart.")),
        ])),
        d => Assert.Same(d.Find("generalPage"), ((Label)d.Find("noteLabel")!).Parent));

    /// <summary>a property of an inherited component goes into its section of the derived file, with no field or creation.</summary>
    [Fact]
    public Task Inherited_SetProperty_GoesIntoItsSection() => EditAsync("Inherited_SetProperty", "InheritedForm",
        e => e.SetProperty("okButton", "BackColor", CodeValueWriter.Write(Color.LightGreen)),
        d =>
        {
            Assert.Equal(Color.LightGreen, ((Button)d.Find("okButton")!).BackColor);
            Assert.Equal(System.ComponentModel.InheritanceLevel.Inherited, d.InheritanceOf(d.Find("okButton")!));
        },
        text => Assert.DoesNotContain("this.okButton = new", text, StringComparison.Ordinal));

    /// <summary>resetting an inherited component's property removes the derived statement; the base's value is back.</summary>
    [Fact]
    public Task Inherited_Reset_GivesTheBaseValueBack() => EditAsync("Inherited_Reset", "InheritedForm",
        e => e.ResetProperty("okButton", "Text"),
        d => Assert.Equal("OK", ((Button)d.Find("okButton")!).Text));

    /// <summary>an inherited component the derived file did not change yet gets a section of its own.</summary>
    [Fact]
    public Task Inherited_FirstChange_CreatesItsSection() => EditAsync("Inherited_NewSection", "InheritedForm",
        e => e.SetProperty("baseToolTip", "AutomaticDelay", CodeValueWriter.Write(1000)),
        d => Assert.Equal(1000, ((ToolTip)d.Find("baseToolTip")!).AutomaticDelay),
        text => Assert.Contains("            // baseToolTip\n", text.ReplaceLineEndings("\n"), StringComparison.Ordinal));

    /// <summary>a control added into an inherited panel is the derived form's own, added through the panel's section.</summary>
    [Fact]
    public Task Inherited_AddChild_GoesIntoTheInheritedPanel() => EditAsync("Inherited_AddChild", "InheritedForm",
        e => e.AddComponent(new NewComponent("noteLabel", "System.Windows.Forms.Label", "contentPanel",
        [
            ("AutoSize", CodeValueWriter.Write(true)),
            ("Location", CodeValueWriter.Write(new Point(12, 44))),
            ("Name", CodeValueWriter.Write("noteLabel")),
            ("Text", CodeValueWriter.Write("Read the terms first.")),
        ])),
        d =>
        {
            Label note = (Label)d.Find("noteLabel")!;
            Assert.Same(d.Find("contentPanel"), note.Parent);
            Assert.Equal(System.ComponentModel.InheritanceLevel.NotInherited, d.InheritanceOf(note));
        });

    /// <summary>
    ///  a statement on an inherited component that stands before the first section header is that component's.
    ///  The first edit gives the button a section (another property); the second, after the re-parse, still finds the
    ///  statement where it is and replaces its value instead of adding a second one.
    /// </summary>
    [Fact]
    public Task Inherited_Headerless_SetProperty_ReplacesTheStatement() => EditAsync("Inherited_Headerless_SetProperty", "InheritedListsForm",
        e =>
        {
            e.SetProperty("closeButton", "BackColor", CodeValueWriter.Write(Color.LightGreen));
            e.SetProperty("closeButton", "Text", CodeValueWriter.Write("Go"));
        },
        d =>
        {
            Assert.Equal("Go", ((Button)d.Find("closeButton")!).Text);
            Assert.Equal(Color.LightGreen, ((Button)d.Find("closeButton")!).BackColor);
        },
        text =>
        {
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, @"this\.closeButton\.Text = "));
            Assert.Contains("            this.SuspendLayout();\n            this.closeButton.Text = \"Go\";\n", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        });

    /// <summary>resetting it removes the statement that stands outside any section; the base's value is back.</summary>
    [Fact]
    public Task Inherited_Headerless_Reset_RemovesTheStatement() => EditAsync("Inherited_Headerless_Reset", "InheritedListsForm",
        e => e.ResetProperty("closeButton", "Text"),
        d => Assert.Equal("Close", ((Button)d.Find("closeButton")!).Text),
        text => Assert.DoesNotContain("closeButton", text, StringComparison.Ordinal));

    /// <summary>
    ///  without the names of the base class's components the statement reads as the root's (as before), and with
    ///  them as the component's; an editor keeps the names it was given across its re-parses.
    /// </summary>
    [Fact]
    public void Inherited_Headerless_NeedsTheInheritedNames()
    {
        string text = Corpus.Source("InheritedListsForm").DesignerText;
        Assert.Contains(DesignerCode.Parse(text).Statements, s => s is { Component: "this", Member: "closeButton.Text" });
        HashSet<string> names = ["closeButton", "InheritedListsForm"];
        DesignerCode code = DesignerCode.Parse(text, names);
        Assert.Contains(code.Statements, s => s is { Kind: StatementKind.Assign, Component: "closeButton", Member: "Text", Block: null });
        Assert.Same(code, code.WithInheritedNames(names));

        // The class's own name is the root, whatever the names say.
        Assert.Contains(code.Statements, s => s is { Kind: StatementKind.Assign, Component: "this", Member: "Name" });

        DesignerCodeEditor editor = new(text) { InheritedNames = names };
        Assert.Contains(editor.Code.Statements, s => s is { Component: "closeButton", Member: "Text" });
        editor.SetProperty("InheritedListsForm", "Tag", CodeValueWriter.Write("x"));
        Assert.Contains(editor.Code.Statements, s => s is { Component: "closeButton", Member: "Text" });
        Assert.Empty(editor.SetProperty("closeButton", "Text", CodeValueWriter.Write("Done")));
    }

    /// <summary>
    ///  an inherited component's section exists for what the file changes of it. When its last statement goes
    ///  (a property reset, an event unwired, a child removed) the header goes too: the file is as before the change,
    ///  and the next section's statements are still that section's. The form's own components keep theirs.
    /// </summary>
    [Fact]
    public void Inherited_EmptySection_LosesItsHeader()
    {
        string text = Corpus.Source("InheritedListsForm").DesignerText;
        HashSet<string> names = ["closeButton", "noteLabel", "pagesTab"];
        DesignerCodeEditor editor = new(text) { InheritedNames = names };
        editor.SetProperty("closeButton", "BackColor", CodeValueWriter.Write(Color.LightGreen));
        editor.AddEventHandler("noteLabel", "Click", "System.EventHandler", "noteLabel_Click");
        Assert.Contains("            // closeButton\n", editor.Text, StringComparison.Ordinal);
        Assert.Contains("            // noteLabel\n", editor.Text, StringComparison.Ordinal);
        editor.ResetProperty("closeButton", "BackColor");
        Assert.DoesNotContain("            // closeButton\n", editor.Text, StringComparison.Ordinal);
        editor.RemoveEventHandler("noteLabel", "Click", "noteLabel_Click");
        Assert.Equal(text, editor.Text);
        Assert.All(editor.Code.Statements.Where(s => s.Component == "this" && s.Kind == StatementKind.Assign), s => Assert.Equal("InheritedListsForm", s.Block));

        // A child of an inherited container: its Controls.Add is the container's only statement here.
        editor.AddComponent(new NewComponent("extraPage", "System.Windows.Forms.TabPage", "pagesTab", [("Name", CodeValueWriter.Write("extraPage"))]));
        Assert.Contains("            // pagesTab\n            // \n            this.pagesTab.Controls.Add(this.extraPage);\n", editor.Text, StringComparison.Ordinal);
        editor.RemoveComponent("extraPage");
        Assert.Equal(text, editor.Text);

        // Without the names (a form that inherits nothing) no header is ever removed.
        DesignerCodeEditor plain = new(Corpus.Source("InheritedForm").DesignerText);
        plain.ResetProperty("okButton", "Text");
        plain.RemoveEventHandler("okButton", "Click", "okButton_Click");
        Assert.Contains("            // okButton\n", plain.Text, StringComparison.Ordinal);

        // Two headers before one statement: the last one heads it, the first is a section left empty.
        Assert.Equal("InheritedForm", plain.Code.Statements.First(s => s is { Component: "this", Member: "ClientSize" }).Block);
        Assert.Equal(["contentPanel", "okButton", "agreeCheckBox", "InheritedForm"], plain.Code.Sections.Select(s => s.Name));
        Assert.DoesNotContain(plain.Code.Statements, s => s.Block == "okButton");
    }

    /// <summary>
    ///  items added to an inherited list box are written alone, as one AddRange in a section of the list's own;
    ///  the base class's code adds its two first, so the form has four, each once.
    /// </summary>
    [Fact]
    public Task Inherited_Collection_AddItems() => EditAsync("Inherited_Collection_AddItems", "InheritedListsForm",
        e => e.SetCollectionTail("itemsList", "Items", [CodeValueWriter.Write("Three"), CodeValueWriter.Write("Four")]),
        d =>
        {
            Assert.Equal(["One", "Two", "Three", "Four"], ((ListBox)d.Find("itemsList")!).Items.Cast<string>());
            Assert.Equal(["One", "Two"], d.BaseItems(d.Find("itemsList")!, "Items")!.Cast<string>());
        },
        text =>
        {
            Assert.DoesNotContain("\"One\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.itemsList = new", text, StringComparison.Ordinal);
        });

    /// <summary>a second edit of the added items replaces this file's AddRange; it does not add a second one.</summary>
    [Fact]
    public Task Inherited_Collection_EditTail() => EditAsync("Inherited_Collection_EditTail", "InheritedListsForm",
        e =>
        {
            e.SetCollectionTail("itemsList", "Items", [CodeValueWriter.Write("Three"), CodeValueWriter.Write("Four")]);
            e.SetProperty("itemsList", "Sorted", CodeValueWriter.Write(false));
            e.SetCollectionTail("itemsList", "Items", [CodeValueWriter.Write("Four"), CodeValueWriter.Write("Five"), CodeValueWriter.Write("Six")]);
        },
        d => Assert.Equal(["One", "Two", "Four", "Five", "Six"], ((ListBox)d.Find("itemsList")!).Items.Cast<string>()),
        text =>
        {
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, @"itemsList\.Items\.AddRange"));
            Assert.DoesNotContain("\"Three\"", text, StringComparison.Ordinal);
        });

    /// <summary>the added items taken away again leave the file as it was, without the section they made.</summary>
    [Fact]
    public void Inherited_Collection_NoAddedItems_LeavesNoStatement()
    {
        string text = Corpus.Source("InheritedListsForm").DesignerText;
        DesignerCodeEditor editor = new(text) { InheritedNames = new HashSet<string> { "itemsList", "closeButton" } };
        Assert.Empty(editor.SetCollectionTail("itemsList", "Items", []));
        editor.SetCollectionTail("itemsList", "Items", [CodeValueWriter.Write("Three")]);
        Assert.Contains("            // itemsList\n            // \n            this.itemsList.Items.AddRange(new object[] {\n                        \"Three\"});\n", editor.Text, StringComparison.Ordinal);
        editor.SetCollectionTail("itemsList", "Items", []);
        Assert.Equal(text, editor.Text);
    }

    /// <summary>
    ///  a column added to an inherited list view is the form's own component (field, creation, section); the
    ///  list's AddRange in this file names it alone, after the base's two columns.
    /// </summary>
    [Fact]
    public Task Inherited_Collection_AddColumn() => EditAsync("Inherited_Collection_AddColumn", "InheritedListsForm",
        e =>
        {
            e.AddComponent(new NewComponent("columnHeader1", "System.Windows.Forms.ColumnHeader", null, [("Text", CodeValueWriter.Write("Date"))], IsControl: false));
            e.SetCollectionTail("columnsView", "Columns", ["this.columnHeader1"], "System.Windows.Forms.ColumnHeader");
        },
        d =>
        {
            ListView view = (ListView)d.Find("columnsView")!;
            Assert.Equal(["Name", "Size", "Date"], view.Columns.Cast<ColumnHeader>().Select(c => c.Text));
            Assert.Same(d.Find("columnHeader1"), view.Columns[2]);
            Assert.Equal(System.ComponentModel.InheritanceLevel.NotInherited, d.InheritanceOf(view.Columns[2]));
            Assert.Equal(System.ComponentModel.InheritanceLevel.InheritedReadOnly, d.InheritanceOf(view.Columns[0]));
        },
        text => Assert.DoesNotContain("nameColumn", text, StringComparison.Ordinal));

    /// <summary>
    ///  a page added to an inherited tab control is the form's own control, added to the tab control in a section
    ///  of the tab control's own in this file; the base's page stays the first.
    /// </summary>
    [Fact]
    public Task Inherited_Collection_AddTabPage() => EditAsync("Inherited_Collection_AddTabPage", "InheritedListsForm",
        e =>
        {
            foreach (string name in new[] { "tabPage1", "tabPage2" })
            {
                e.AddComponent(new NewComponent(name, "System.Windows.Forms.TabPage", "pagesTab", [("Name", CodeValueWriter.Write(name)), ("Text", CodeValueWriter.Write(name))]));
            }

            // The pages this form adds, in their order (the server gives it after each edit of the pages).
            e.SetParent("tabPage1", "pagesTab", 0);
            e.SetParent("tabPage2", "pagesTab", 1);
        },
        d =>
        {
            TabControl tabs = (TabControl)d.Find("pagesTab")!;
            Assert.Equal(["First", "tabPage1", "tabPage2"], tabs.TabPages.Cast<TabPage>().Select(p => p.Text));
            Assert.Equal(System.ComponentModel.InheritanceLevel.NotInherited, d.InheritanceOf(tabs.TabPages[1]));
            Assert.Single(d.BaseItems(tabs, "TabPages")!);
        },
        text => Assert.DoesNotContain("firstPage", text, StringComparison.Ordinal));

    /// <summary>
    ///  N1, N2 and N4 of the review of D-340. After a section's header, a comment of a header's shape that names nothing
    ///  the file knows is the user's remark: the first header heads the statement, as it always did. Three comment
    ///  lines that are not on consecutive lines are no header. Moving a control out of an inherited container by its
    ///  place among the controls, or into a table's cell, also takes the emptied section's header away.
    /// </summary>
    [Fact]
    public void Headers_AUsersCommentIsNone_AndEveryRemovalPrunes()
    {
        string text = Corpus.Source("LoginForm").DesignerText;
        string remark = text.Replace("            // \n            // okButton\n            // \n", "            // \n            // okButton\n            // \n            //\n            // remember\n            //\n", StringComparison.Ordinal);
        Assert.NotEqual(text, remark);
        DesignerCode code = DesignerCode.Parse(remark);
        Assert.DoesNotContain(code.Sections, s => s.Name == "remember");
        Assert.Equal("okButton", code.Statements.First(s => s is { Component: "okButton", Member: "Location" }).Block);

        // A known name there is a header: the section before it is empty.
        string empty = text.Replace("            // \n            // okButton\n            // \n", "            // \n            // cancelButton\n            // \n            // \n            // okButton\n            // \n", StringComparison.Ordinal);
        Assert.Equal("okButton", DesignerCode.Parse(empty).Statements.First(s => s is { Component: "okButton", Member: "Location" }).Block);

        // Not on consecutive lines: comments, no header.
        string apart = text.Replace("            // \n            // okButton\n            // \n", "            // \n\n            // okButton\n\n            // \n", StringComparison.Ordinal);
        Assert.DoesNotContain(DesignerCode.Parse(apart).Sections, s => s.Name == "okButton");

        string lists = Corpus.Source("InheritedListsForm").DesignerText;
        DesignerCodeEditor editor = new(lists) { InheritedNames = new HashSet<string> { "pagesTab", "closeButton" } };
        editor.AddComponent(new NewComponent("extraButton", "System.Windows.Forms.Button", "pagesTab", [("Name", CodeValueWriter.Write("extraButton"))]));
        Assert.Contains("            // pagesTab\n", editor.Text, StringComparison.Ordinal);
        editor.SetParent("extraButton", null, 0);
        Assert.DoesNotContain("            // pagesTab\n", editor.Text, StringComparison.Ordinal);
        Assert.Contains("            this.Controls.Add(this.extraButton);\n", editor.Text, StringComparison.Ordinal);
        editor.SetParent("extraButton", "pagesTab");
        Assert.Contains("            // pagesTab\n", editor.Text, StringComparison.Ordinal);
        editor.SetCell("extraButton", "InheritedListsForm", 0, 0);
        Assert.DoesNotContain("            // pagesTab\n", editor.Text, StringComparison.Ordinal);
    }

    /// <summary>an event of an inherited component is wired in its section of the derived file.</summary>
    [Fact]
    public Task Inherited_AddEventHandler_GoesIntoItsSection() => EditAsync("Inherited_AddEventHandler", "InheritedForm",
        e => e.AddEventHandler("contentPanel", "Click", "System.EventHandler", "contentPanel_Click"),
        d => Assert.Contains(new EventBinding("contentPanel", "Click", "contentPanel_Click"), d.Events));

    /// <summary>
    ///  how an inherited component's values are written: the base's value needs no statement, any other value is
    ///  written even when it is the property's default (the base may have set something else); the form's own components
    ///  serialize as before.
    /// </summary>
    [Fact]
    public Task Inherited_ValuesAreWrittenAgainstTheBase() => corpus.LoadAsync(Corpus.Source("InheritedForm"), d =>
    {
        Button ok = (Button)d.Find("okButton")!;
        System.ComponentModel.PropertyDescriptor text = System.ComponentModel.TypeDescriptor.GetProperties(ok)["Text"]!;
        Assert.Null(d.ValueCode(ok, text, "OK"));
        Assert.Equal("\"\"", d.ValueCode(ok, text, ""));
        Assert.Equal("\"Save\"", d.ValueCode(ok, text, "Save"));
        Assert.False(d.IsDefaultValue(ok, text));
        Assert.True(d.IsBaseValue(ok, "Location", new Point(273, 185)));
        Assert.False(d.IsBaseValue(ok, "Location", new Point(200, 185)));

        CheckBox agree = (CheckBox)d.Find("agreeCheckBox")!;
        System.ComponentModel.PropertyDescriptor checkedProperty = System.ComponentModel.TypeDescriptor.GetProperties(agree)["Checked"]!;
        Assert.Null(d.ValueCode(agree, checkedProperty, false));
        Assert.False(d.IsBaseValue(agree, "Text", agree.Text));
    });

    [Fact]
    public Task AddComponent_NonVisual_CreatesTheContainer() => EditAsync("AddComponent_Timer", "LoginForm",
        e => e.AddComponent(new NewComponent("idleTimer", "System.Windows.Forms.Timer", null,
            [("Interval", CodeValueWriter.Write(60000))], ConstructorArguments: "this.components", IsControl: false)),
        d =>
        {
            System.Windows.Forms.Timer timer = (System.Windows.Forms.Timer)d.Find("idleTimer")!;
            Assert.Equal(60000, timer.Interval);
            Assert.Same(d.Container, timer.Site!.Container);
        });

    [Fact]
    public Task RemoveComponent_RemovesReferences() => EditAsync("RemoveComponent", "LoginForm",
        e => e.RemoveComponent("cancelButton"),
        d =>
        {
            Assert.Null(d.Find("cancelButton"));
            Assert.Null(((Form)d.Root).CancelButton);
        });

    [Fact]
    public Task RemoveComponent_FromAnArray() => EditAsync("RemoveComponent_ArrayElement", "SplitterForm",
        e => e.RemoveComponent("sizeColumn"),
        d => Assert.Equal(["Name"], ((ListView)d.Find("fileList")!).Columns.Cast<ColumnHeader>().Select(c => c.Text)));

    [Fact]
    public Task RenameComponent_RenamesEveryUse() => EditAsync("RenameComponent", "LoginForm",
        e => e.RenameComponent("okButton", "signInButton"),
        d =>
        {
            Button button = (Button)d.Find("signInButton")!;
            Assert.Equal("signInButton", button.Name);
            Assert.Same(button, ((Form)d.Root).AcceptButton);

            // The handler keeps its name (it is the user's method).
            Assert.Contains(new EventBinding("signInButton", "Click", "okButton_Click"), d.Events);
        });

    private static string ModifiersOf(LoadedDesign design, string name) => design.Code.Fields.Single(f => f.Name == name).Modifiers;

    /// <summary>Modifiers: the access of the component's field, and nothing else of the file.</summary>
    [Fact]
    public Task SetModifiers_Public() => EditAsync("SetModifiers_Public", "LoginForm",
        e => e.SetFieldModifiers("okButton", "public"),
        d =>
        {
            Assert.Equal("public", ModifiersOf(d, "okButton"));
            Assert.Equal("private", ModifiersOf(d, "cancelButton"));
        });

    [Fact]
    public Task SetModifiers_ProtectedInternal() => EditAsync("SetModifiers_ProtectedInternal", "LoginForm",
        e =>
        {
            // Two keywords, in either order and any case; then one keyword in place of two.
            e.SetFieldModifiers("userTextBox", "Internal  Protected");
            e.SetFieldModifiers("passwordTextBox", "protected internal");
            e.SetFieldModifiers("passwordTextBox", "internal");
        },
        d =>
        {
            Assert.Equal("protected internal", ModifiersOf(d, "userTextBox"));
            Assert.Equal("internal", ModifiersOf(d, "passwordTextBox"));
        });

    [Fact]
    public Task SetModifiers_SplitDeclaration() => EditAsync("SetModifiers_SplitDeclaration", "LoginForm",
        e => e.SetFieldModifiers("okButton", "protected"),
        d =>
        {
            Assert.Equal("protected", ModifiersOf(d, "okButton"));
            Assert.Equal("private", ModifiersOf(d, "rememberCheckBox"));
            Assert.Equal("private", ModifiersOf(d, "cancelButton"));
            Assert.IsType<Button>(d.Find("cancelButton"));
        },
        prepare: text => text.Replace(
            "private System.Windows.Forms.Button okButton;\n        private System.Windows.Forms.Button cancelButton;",
            "private System.Windows.Forms.Button okButton, cancelButton;", StringComparison.Ordinal));

    [Fact]
    public Task SetModifiers_KeepsAttributesAndComments() => EditAsync("SetModifiers_KeepsAttributesAndComments", "LoginForm",
        e =>
        {
            e.SetFieldModifiers("userTextBox", "public");
            // No access keyword: private, and the first keyword written goes before the other modifiers.
            Assert.Empty(e.SetFieldModifiers("passwordTextBox", "private"));
            e.SetFieldModifiers("passwordTextBox", "internal");
        },
        d =>
        {
            Assert.Equal("public", ModifiersOf(d, "userTextBox"));
            Assert.Equal("internal", ModifiersOf(d, "passwordTextBox"));
        },
        prepare: text => text
            .Replace("        private System.Windows.Forms.TextBox userTextBox;",
                "        /// <summary>Where the user's name is typed.</summary>\n        [System.ComponentModel.Browsable(false)]\n        protected   internal /* shown first */ System.Windows.Forms.TextBox userTextBox; // the name", StringComparison.Ordinal)
            .Replace("        private System.Windows.Forms.TextBox passwordTextBox;", "        new System.Windows.Forms.TextBox passwordTextBox;", StringComparison.Ordinal));

    [Fact]
    public void SetModifiers_RefusesAnUnknownNameAndAnInvalidValue()
    {
        string original = Corpus.Source("LoginForm").DesignerText;
        DesignerCodeEditor editor = new(original);
        Assert.Throws<InvalidOperationException>(() => editor.SetFieldModifiers("noSuchButton", "public"));
        Assert.Throws<ArgumentException>(() => editor.SetFieldModifiers("okButton", "static"));
        Assert.Throws<ArgumentException>(() => editor.SetFieldModifiers("okButton", "public private"));
        Assert.Throws<ArgumentException>(() => editor.SetFieldModifiers("okButton", ""));

        // The value it has: no edit.
        Assert.Empty(editor.SetFieldModifiers("okButton", "Private"));
        Assert.Equal(original, editor.Text);
    }

    /// <summary>
    ///  GenerateMember False: the field goes, the creation becomes a local declaration and InitializeComponent
    ///  names the component without <c>this.</c> (its statements, the form's AcceptButton, Controls.Add); nothing else.
    /// </summary>
    [Fact]
    public Task GenerateMember_Off() => EditAsync("GenerateMember_Off", "LoginForm",
        e =>
        {
            e.SetGenerateMember("userLabel", false);
            e.SetGenerateMember("okButton", false);
            Assert.Empty(e.SetGenerateMember("okButton", false));
            Assert.Empty(e.SetGenerateMember("cancelButton", true));
        },
        d =>
        {
            Assert.Equal(["userLabel", "okButton"], d.Code.Locals.Select(l => l.Name));
            Assert.DoesNotContain(d.Code.Fields, f => f.Name is "userLabel" or "okButton");
            Button ok = Assert.IsType<Button>(d.Find("okButton"));
            Assert.Same(ok, ((Form)d.Root).AcceptButton);
            Assert.Equal("User name:", ((Label)d.Find("userLabel")!).Text);
            Assert.Equal(7, ((Form)d.Root).Controls.Count);
            Assert.Contains(new EventBinding("okButton", "Click", "okButton_Click"), d.Events);
        });

    /// <summary>GenerateMember True: the local's declaration becomes the creation of a new private field, named with <c>this.</c> everywhere.</summary>
    [Fact]
    public Task GenerateMember_On() => EditAsync("GenerateMember_On", "LocalsForm",
        e =>
        {
            e.SetGenerateMember("captionLabel", true);
            e.SetGenerateMember("hintToolTip", true);

            // A var local takes its creation's type; one with BeginInit and EndInit; one that parents a control.
            e.SetGenerateMember("icons", true);
            e.SetGenerateMember("countUpDown", true);
            e.SetGenerateMember("buttonPanel", true);
        },
        d =>
        {
            Assert.Equal(["listViewItem1"], d.Code.Locals.Select(l => l.Name));
            Assert.Equal(["components", "nameTextBox", "itemsListView", "okButton", "captionLabel", "hintToolTip", "icons", "countUpDown", "buttonPanel"], d.Code.Fields.Select(f => f.Name));
            Assert.Equal("private", ModifiersOf(d, "captionLabel"));
            Assert.Equal("System.Windows.Forms.ImageList", d.Code.Fields.Single(f => f.Name == "icons").TypeName);
            ToolTip toolTip = Assert.IsType<ToolTip>(d.Find("hintToolTip"));
            Assert.Equal("What to call you", toolTip.GetToolTip((Label)d.Find("captionLabel")!));
            Assert.Same(d.Find("buttonPanel"), ((Button)d.Find("okButton")!).Parent);
            Assert.Same(d.Find("icons"), ((Button)d.Find("okButton")!).ImageList);
            Assert.Equal(10, ((NumericUpDown)d.Find("countUpDown")!).Maximum);
        },
        text => Assert.DoesNotContain("this.this.", text, StringComparison.Ordinal));

    /// <summary>
    ///  A file in the style of the .NET designer, which names fields without <c>this.</c>: a local is told from a field
    ///  by its declaration, not by how it is named. A field becomes a local and a local a field; the statements the
    ///  designer writes name a field with <c>this.</c>, as everywhere.
    /// </summary>
    [Fact]
    public Task GenerateMember_BareStyle() => EditAsync("GenerateMember_BareStyle", "LocalsForm",
        e =>
        {
            Assert.False(e.IsLocal("itemsListView"));
            Assert.True(e.IsLocal("captionLabel"));
            e.SetGenerateMember("itemsListView", false);
            e.SetGenerateMember("captionLabel", true);
            e.SetProperty("nameTextBox", "MaxLength", CodeValueWriter.Write(20));
            e.SetProperty("countUpDown", "Minimum", CodeValueWriter.Write(1m));
        },
        d =>
        {
            Assert.Equal(["hintToolTip", "listViewItem1", "icons", "countUpDown", "buttonPanel", "itemsListView"], d.Code.Locals.Select(l => l.Name));
            Assert.Contains(d.Code.Fields, f => f.Name == "captionLabel");
            Assert.Equal(20, ((TextBox)d.Find("nameTextBox")!).MaxLength);
            Assert.Equal(1, ((NumericUpDown)d.Find("countUpDown")!).Minimum);
            Assert.Single(((ListView)d.Find("itemsListView")!).Items);
            Assert.Equal("Name:", ((Label)d.Find("captionLabel")!).Text);
        },
        prepare: text => System.Text.RegularExpressions.Regex.Replace(text, @"this\.(nameTextBox|itemsListView|okButton)\b(?!_)", "$1"));

    /// <summary>
    ///  R5 of the review: code given with <c>this.</c> is localized by its syntax, so the hole of an interpolated string
    ///  is (it is code) and a string's text is not; a list of arguments and statements are read as such.
    /// </summary>
    [Fact]
    public void Localize_ReadsTheCodeGiven()
    {
        DesignerCodeEditor editor = new(Corpus.Source("LocalsForm").DesignerText);
        editor.SetProperty("LocalsForm", "Text", "$\"{this.captionLabel.Name} is this.captionLabel, not {this.okButton.Name}\"");
        Assert.Contains("            this.Text = $\"{captionLabel.Name} is this.captionLabel, not {this.okButton.Name}\";\n", editor.Text, StringComparison.Ordinal);
        editor.AddComponent(new NewComponent("timer1", "System.Windows.Forms.Timer", null, [("Tag", "this.icons")], "this.components, this.captionLabel", IsControl: false)
        {
            Statements = ["this.timer1.Tag = new object[] {\n            this.icons,\n            this.okButton};"],
        });
        Assert.Contains("            this.timer1 = new System.Windows.Forms.Timer(this.components, captionLabel);\n", editor.Text, StringComparison.Ordinal);
        Assert.Contains("            this.timer1.Tag = icons;\n", editor.Text, StringComparison.Ordinal);
        Assert.Contains("            this.timer1.Tag = new object[] {\n            icons,\n            this.okButton};\n", editor.Text, StringComparison.Ordinal);
    }

    /// <summary>
    ///  R4 of the review: a local that has the name of a field, or of a component of the base class, does not stand
    ///  for the component: the designer's statements keep naming the field.
    /// </summary>
    [Fact]
    public void ALocalThatHidesAField_IsNotTheComponent()
    {
        string text = Corpus.Source("LoginForm").DesignerText.Replace("            this.SuspendLayout();\n", "            object okButton = null;\n            object inheritedLabel = null;\n            this.SuspendLayout();\n", StringComparison.Ordinal);
        DesignerCodeEditor editor = new(text) { InheritedNames = new HashSet<string> { "inheritedLabel" } };
        Assert.False(editor.Code.IsLocal("okButton"));
        Assert.True(editor.Code.IsLocal("inheritedLabel"));
        Assert.False(editor.IsLocal("inheritedLabel"));
        editor.SetProperty("okButton", "Text", CodeValueWriter.Write("Go"));
        editor.SetProperty("inheritedLabel", "Text", CodeValueWriter.Write("Base"));
        editor.SetProperty("LoginForm", "Tag", "this.inheritedLabel");
        Assert.Contains("            this.okButton.Text = \"Go\";\n", editor.Text, StringComparison.Ordinal);
        Assert.Contains("            this.inheritedLabel.Text = \"Base\";\n", editor.Text, StringComparison.Ordinal);
        Assert.Contains("            this.Tag = this.inheritedLabel;\n", editor.Text, StringComparison.Ordinal);
        Assert.Empty(editor.SetGenerateMember("okButton", true));
        Assert.Throws<InvalidOperationException>(() => editor.SetGenerateMember("inheritedLabel", true));
        Assert.Throws<InvalidOperationException>(() => editor.AddComponent(new NewComponent("inheritedLabel", "System.Windows.Forms.Label", null, [])));
    }

    /// <summary>
    ///  Names a new component cannot take: every variable InitializeComponent declares, also one of several in a
    ///  declaration, one inside a block, a loop's and a lambda's.
    /// </summary>
    [Fact]
    public void DeclaredNames_AreEveryNameOfTheMethod()
    {
        string text = Corpus.Source("LoginForm").DesignerText.Replace("            this.SuspendLayout();\n", """
                        int first = 1, second = 2;
                        foreach (var each in new int[0]) { var inner = each; }
                        System.Action<int> act = given => { };
                        this.SuspendLayout();

            """, StringComparison.Ordinal);
        DesignerCode code = DesignerCode.Parse(text);
        Assert.All(new[] { "first", "second", "each", "inner", "act", "given", "okButton", "components" }, n => Assert.True(code.Declares(n), n));
        Assert.False(code.Declares("third"));
        Assert.False(code.IsLocal("first"));
        Assert.True(code.IsLocal("act"));
        Assert.Throws<InvalidOperationException>(() => new DesignerCodeEditor(text).RenameComponent("okButton", "inner"));
        Assert.Throws<InvalidOperationException>(() => new DesignerCodeEditor(text).AddComponent(new NewComponent("second", "System.Windows.Forms.Label", null, [])));
    }

    /// <summary>Off then on gives the file back but for the field's place (the last one) and its access.</summary>
    [Fact]
    public void GenerateMember_OffThenOn_KeepsTheStatements()
    {
        string original = Corpus.Source("LoginForm").DesignerText;
        DesignerCodeEditor editor = new(original);
        editor.SetGenerateMember("cancelButton", false);
        Assert.DoesNotContain("this.cancelButton", editor.Text, StringComparison.Ordinal);
        Assert.Contains("            System.Windows.Forms.Button cancelButton = new System.Windows.Forms.Button();\n", editor.Text, StringComparison.Ordinal);
        Assert.Contains("            this.CancelButton = cancelButton;\n", editor.Text, StringComparison.Ordinal);
        editor.SetGenerateMember("cancelButton", true);
        Assert.Equal(original, editor.Text);
    }

    [Fact]
    public void GenerateMember_RefusesWhatCannotBeALocalOrAField()
    {
        string original = Corpus.Source("LocalsForm").DesignerText;
        DesignerCodeEditor editor = new(original);
        Assert.Throws<InvalidOperationException>(() => editor.SetGenerateMember("noSuchLabel", false));
        Assert.Throws<InvalidOperationException>(() => editor.SetGenerateMember("listViewItem2", true));
        Assert.Throws<InvalidOperationException>(() => editor.SetGenerateMember("noSuchLabel", true));

        // A field the designer file uses outside InitializeComponent (Dispose), with the line; one no statement creates.
        InvalidOperationException used = Assert.Throws<InvalidOperationException>(() => new DesignerCodeEditor(original.Replace("base.Dispose(disposing);", "this.okButton.Dispose();", StringComparison.Ordinal)).SetGenerateMember("okButton", false));
        Assert.Contains("outside InitializeComponent (line 20 ", used.Message, StringComparison.Ordinal);
        Assert.Contains("attributes or comments", Assert.Throws<InvalidOperationException>(() => editor.SetGenerateMember("components", false)).Message, StringComparison.Ordinal);
        string initialized = original.Replace("private System.Windows.Forms.Button okButton;", "private System.Windows.Forms.Button okButton = null;", StringComparison.Ordinal);
        Assert.Contains("has an initializer", Assert.Throws<InvalidOperationException>(() => new DesignerCodeEditor(initialized).SetGenerateMember("okButton", false)).Message, StringComparison.Ordinal);
        string uncreated = original.Replace("            this.okButton = new System.Windows.Forms.Button();\n", "", StringComparison.Ordinal);
        Assert.Contains("not created", Assert.Throws<InvalidOperationException>(() => new DesignerCodeEditor(uncreated).SetGenerateMember("okButton", false)).Message, StringComparison.Ordinal);

        // A field a statement names before its creation.
        string early = original.Replace("            this.components = new System.ComponentModel.Container();\n", "            this.components = new System.ComponentModel.Container();\n            this.AcceptButton = this.okButton;\n", StringComparison.Ordinal);
        Assert.Contains("before it is created (line 31 ", Assert.Throws<InvalidOperationException>(() => new DesignerCodeEditor(early).SetGenerateMember("okButton", false)).Message, StringComparison.Ordinal);

        // A local that is not created with new stays a local.
        string alias = original.Replace("System.Windows.Forms.Label captionLabel = new System.Windows.Forms.Label();", "System.Windows.Forms.Label captionLabel = Make();", StringComparison.Ordinal);
        Assert.Equal("captionLabel is not a local that a new expression creates (new T(...)): it stays a local.", Assert.Throws<InvalidOperationException>(() => new DesignerCodeEditor(alias).SetGenerateMember("captionLabel", true)).Message);
        Assert.Equal(original, editor.Text);
    }

    /// <summary>
    ///  what a local cannot be or keep. A field that is not private (another class may name it), one
    ///  with attributes or comments; and the target-typed <c>new()</c> of a local, which becomes a written creation.
    /// </summary>
    [Fact]
    public void GenerateMember_RefusesAFieldOthersMaySee_AndKeepsWhatALocalCannot()
    {
        string original = Corpus.Source("LoginForm").DesignerText;
        const string Field = "        private System.Windows.Forms.Button okButton;";
        foreach (string access in new[] { "protected", "internal", "public", "protected internal" })
        {
            DesignerCodeEditor visible = new(original.Replace(Field, Field.Replace("private", access, StringComparison.Ordinal), StringComparison.Ordinal));
            string message = Assert.Throws<InvalidOperationException>(() => visible.SetGenerateMember("okButton", false)).Message;
            Assert.Equal($"The field okButton is {access}: other classes may use it. Set Modifiers to private first.", message);

            // As the message says.
            visible.SetFieldModifiers("okButton", "private");
            Assert.NotEmpty(visible.SetGenerateMember("okButton", false));
        }

        foreach (string decorated in new[]
        {
            "        [System.ComponentModel.Browsable(false)]\n" + Field,
            "        /// <summary>Accepts.</summary>\n" + Field,
            "        // accepts\n" + Field,
            Field + " // accepts",
            "        private /* accepts */ System.Windows.Forms.Button okButton;",
        })
        {
            string text = original.Replace(Field, decorated, StringComparison.Ordinal);
            DesignerCodeEditor editor = new(text);
            Assert.Contains("attributes or comments", Assert.Throws<InvalidOperationException>(() => editor.SetGenerateMember("okButton", false)).Message, StringComparison.Ordinal);
            Assert.Equal(text, editor.Text);
        }

        // Label x = new(); becomes this.x = new Label(); (a creation the designer reads); var x = new() is no code.
        string locals = Corpus.Source("LocalsForm").DesignerText;
        const string Declared = "System.Windows.Forms.Label captionLabel = new System.Windows.Forms.Label();";
        DesignerCodeEditor targetTyped = new(locals.Replace(Declared, "System.Windows.Forms.Label captionLabel = new();", StringComparison.Ordinal));
        targetTyped.SetGenerateMember("captionLabel", true);
        Assert.Contains("            this.captionLabel = new System.Windows.Forms.Label();\n", targetTyped.Text, StringComparison.Ordinal);
        Assert.Contains("        private System.Windows.Forms.Label captionLabel;\n", targetTyped.Text, StringComparison.Ordinal);
        DesignerCodeEditor untyped = new(locals.Replace(Declared, "var captionLabel = new();", StringComparison.Ordinal));
        Assert.Contains("new T(...)", Assert.Throws<InvalidOperationException>(() => untyped.SetGenerateMember("captionLabel", true)).Message, StringComparison.Ordinal);
    }

    /// <summary>A target-typed <c>new()</c> local is a component of the design as a written one is.</summary>
    [Fact]
    public Task Load_TargetTypedLocal()
    {
        DesignerSource source = Corpus.Source("LocalsForm");
        source = source with { DesignerText = source.DesignerText.Replace("System.Windows.Forms.Label captionLabel = new System.Windows.Forms.Label();", "System.Windows.Forms.Label captionLabel = new();", StringComparison.Ordinal) };
        return corpus.LoadAsync(source, design =>
        {
            Assert.Empty(design.Diagnostics);
            Assert.Equal("Name:", Assert.IsType<Label>(design.Find("captionLabel")).Text);
            Assert.Same(design.Root, ((Label)design.Find("captionLabel")!).Parent);
        });
    }

    /// <summary>Splitting a declaration keeps the comments beside each variable, on that variable's line.</summary>
    [Fact]
    public void SetModifiers_SplitDeclaration_KeepsTheCommentsOfEachVariable()
    {
        string text = Corpus.Source("LoginForm").DesignerText.Replace(
            "        private System.Windows.Forms.Button okButton;\n        private System.Windows.Forms.Button cancelButton;\n",
            "        private System.Windows.Forms.Button okButton /* accepts */, // the default\n            /* closes */ cancelButton; // last\n", StringComparison.Ordinal);
        DesignerCodeEditor editor = new(text);
        editor.SetFieldModifiers("cancelButton", "internal");
        Assert.Contains(
            "        private System.Windows.Forms.Button okButton; /* accepts */ // the default\n        internal System.Windows.Forms.Button cancelButton; /* closes */ // last\n",
            editor.Text, StringComparison.Ordinal);
    }

    /// <summary>
    ///  B1 of the review: components added together may name each other, whatever their order. A button pasted with the
    ///  image list it uses, the list (a local) after it: the button's statement names the local without <c>this.</c>.
    /// </summary>
    [Fact]
    public Task AddComponents_NamesALocalAddedLater() => EditAsync("AddComponents_Locals", "LocalsForm",
        e => e.AddComponents(
        [
            new NewComponent("okButton1", "System.Windows.Forms.Button", "buttonPanel",
            [
                ("ImageList", "this.icons1"),
                ("Location", CodeValueWriter.Write(new Point(13, 3))),
                ("Name", CodeValueWriter.Write("okButton1")),
                ("Size", CodeValueWriter.Write(new Size(75, 23))),
                ("TabIndex", CodeValueWriter.Write(1)),
                ("Text", CodeValueWriter.Write("OK")),
            ]),
            new NewComponent("icons1", "System.Windows.Forms.ImageList", null,
            [
                ("ColorDepth", CodeValueWriter.Write(ColorDepth.Depth32Bit)),
                ("ImageSize", CodeValueWriter.Write(new Size(16, 16))),
            ], "this.components", IsControl: false) { IsLocal = true },
        ]),
        d =>
        {
            Button copy = Assert.IsType<Button>(d.Find("okButton1"));
            Assert.Same(d.Find("icons1"), copy.ImageList);
            Assert.NotSame(d.Find("icons"), copy.ImageList);
            Assert.Same(d.Find("buttonPanel"), copy.Parent);
            Assert.True(d.Code.IsLocal("icons1"));
        },
        text =>
        {
            Assert.DoesNotContain("this.icons1", text, StringComparison.Ordinal);
            Assert.Contains("            buttonPanel.Controls.Add(this.okButton1);\n", text, StringComparison.Ordinal);
        });

    /// <summary>
    ///  Every writer names a local without <c>this.</c>: a replaced and an inserted property, a value that names
    ///  the local, an extender call of a local provider on a local and on a field, an event, a binding source, a cell.
    /// </summary>
    [Fact]
    public Task SetProperty_Local() => EditAsync("SetProperty_Local", "LocalsForm",
        e =>
        {
            e.SetProperty("captionLabel", "Text", CodeValueWriter.Write("Your name:"));
            e.SetProperty("captionLabel", "ForeColor", CodeValueWriter.Write(Color.Navy));
            e.SetProperty("LocalsForm", "Tag", "this.captionLabel");
            e.SetProperty("LocalsForm", "Text", CodeValueWriter.Write("this.captionLabel is a local"));
            e.SetExtender("hintToolTip", "ToolTip", "captionLabel", CodeValueWriter.Write("The label"));
            e.SetExtender("hintToolTip", "ToolTip", "okButton", CodeValueWriter.Write("Accept"));
            e.SetExtender("hintToolTip", "ToolTip", "nameTextBox", null);
            e.AddEventHandler("captionLabel", "Click", "System.EventHandler", "captionLabel_Click");
            e.SetCollection("itemsListView", "Items", ["listViewItem1", "new System.Windows.Forms.ListViewItem(\"Second\")"], "System.Windows.Forms.ListViewItem");
            e.BringToFront("captionLabel");
        },
        d =>
        {
            Label caption = (Label)d.Find("captionLabel")!;
            Assert.Equal("Your name:", caption.Text);
            Assert.Equal(Color.Navy, caption.ForeColor);
            Assert.Same(caption, ((Form)d.Root).Tag);
            Assert.Equal("this.captionLabel is a local", ((Form)d.Root).Text);
            Assert.Same(caption, ((Form)d.Root).Controls[0]);
            ToolTip toolTip = (ToolTip)d.Find("hintToolTip")!;
            Assert.Equal("The label", toolTip.GetToolTip(caption));
            Assert.Equal("Accept", toolTip.GetToolTip((Button)d.Find("okButton")!));
            Assert.Contains(new EventBinding("captionLabel", "Click", "captionLabel_Click"), d.Events);
            Assert.Equal(2, ((ListView)d.Find("itemsListView")!).Items.Count);
        });

    [Fact]
    public Task RenameComponent_Local() => EditAsync("RenameComponent_Local", "LocalsForm",
        e =>
        {
            e.RenameComponent("captionLabel", "nameLabel");
            e.RenameComponent("hintToolTip", "tips");
            e.RenameComponent("icons", "glyphs");
            e.RenameComponent("buttonPanel", "actions");
            Assert.Throws<InvalidOperationException>(() => e.RenameComponent("okButton", "listViewItem1"));
        },
        d =>
        {
            Label label = (Label)d.Find("nameLabel")!;
            Assert.Equal("nameLabel", label.Name);
            Assert.Null(d.Find("captionLabel"));
            Assert.Equal("What to call you", ((ToolTip)d.Find("tips")!).GetToolTip(label));
            Assert.Equal(["nameLabel", "tips", "listViewItem1", "glyphs", "countUpDown", "actions"], d.Code.Locals.Select(l => l.Name));
            Assert.Same(d.Find("glyphs"), ((Button)d.Find("okButton")!).ImageList);
            Assert.Same(d.Find("actions"), ((Button)d.Find("okButton")!).Parent);
        });

    [Fact]
    public Task RemoveComponent_Local() => EditAsync("RemoveComponent_Local", "LocalsForm",
        e =>
        {
            e.RemoveComponent("captionLabel");

            // With the statements of others that name it (okButton.ImageList), and its BeginInit and EndInit.
            e.RemoveComponent("icons");
            e.RemoveComponent("countUpDown");
        },
        d =>
        {
            Assert.Null(d.Find("captionLabel"));
            Assert.Equal(3, ((Form)d.Root).Controls.Count);
            Assert.Equal(["hintToolTip", "listViewItem1", "buttonPanel"], d.Code.Locals.Select(l => l.Name));
            Assert.Null(((Button)d.Find("okButton")!).ImageList);
            Assert.DoesNotContain("countUpDown", d.Code.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("icons", d.Code.Text, StringComparison.Ordinal);
        });

    /// <summary>A copy of a local is a local: no field, a declaration after the other locals, its statements and its references without <c>this.</c>.</summary>
    [Fact]
    public Task AddComponent_Local() => EditAsync("AddComponent_Local", "LocalsForm",
        e => e.AddComponent(new NewComponent("captionLabel1", "System.Windows.Forms.Label", null,
        [
            ("AutoSize", CodeValueWriter.Write(true)),
            ("Location", CodeValueWriter.Write(new Point(20, 23))),
            ("Name", CodeValueWriter.Write("captionLabel1")),
            ("TabIndex", CodeValueWriter.Write(4)),
            ("Tag", "this.captionLabel"),
            ("Text", CodeValueWriter.Write("Name:")),
        ])
        {
            IsLocal = true,
            Statements = ["this.captionLabel1.BringToFront();"],
        }),
        d =>
        {
            Label copy = Assert.IsType<Label>(d.Find("captionLabel1"));
            Assert.Same(copy, ((Form)d.Root).Controls[0]);
            Assert.Same(d.Find("captionLabel"), copy.Tag);
            Assert.DoesNotContain(d.Code.Fields, f => f.Name == "captionLabel1");
        },
        text => Assert.DoesNotContain("this.captionLabel1", text, StringComparison.Ordinal));

    [Fact]
    public Task SetParent_MovesTheControlsAdd() => EditAsync("SetParent", "NestedContainersForm",
        e => e.SetParent("deepButton", "innerGroup"),
        d =>
        {
            Button button = (Button)d.Find("deepButton")!;
            Assert.Same(d.Find("innerGroup"), button.Parent);

            // In front of the panel it shares the group with (it would be hidden behind it otherwise).
            Assert.Same(button, button.Parent!.Controls[0]);
        });

    [Fact]
    public Task SetParent_ToTheRoot() => EditAsync("SetParent_Root", "GroupsForm",
        e => e.SetParent("previewLabel", null),
        d => Assert.Same(d.Root, ((Label)d.Find("previewLabel")!).Parent));

    [Fact]
    public Task AddEventHandler_AfterTheComponentStatements() => EditAsync("AddEventHandler", "LoginForm",
        e =>
        {
            e.AddEventHandler("userTextBox", "TextChanged", "System.EventHandler", "userTextBox_TextChanged");
            e.AddEventHandler("LoginForm", "Load", "System.EventHandler", "LoginForm_Load");
        },
        d =>
        {
            Assert.Contains(new EventBinding("userTextBox", "TextChanged", "userTextBox_TextChanged"), d.Events);
            Assert.Contains(new EventBinding("LoginForm", "Load", "LoginForm_Load"), d.Events);
        });

    [Fact]
    public Task RemoveEventHandler_RemovesTheHookup() => EditAsync("RemoveEventHandler", "EventsForm",
        e => e.RemoveEventHandler("nameTextBox", "KeyDown", "nameTextBox_KeyDown"),
        d => Assert.DoesNotContain(d.Events, b => b.Event == "KeyDown"));

    [Fact]
    public Task Edits_KeepCrlfLineEndings() => EditAsync("Crlf", "EditorForm",
        e =>
        {
            e.SetProperty("statusLabel", "ToolTipText", CodeValueWriter.Write("Status"));
            e.AddComponent(new NewComponent("findButton", "System.Windows.Forms.ToolStripButton", null, [("Text", CodeValueWriter.Write("Find"))], IsControl: false));
        },
        d => Assert.Equal("Status", ((ToolStripStatusLabel)d.Find("statusLabel")!).ToolTipText),
        text => Assert.DoesNotMatch("[^\r]\n", text));

    [Fact]
    public void Edits_ReplayOnTheOriginalText()
    {
        // The returned edits are what a host applies to its buffer: replayed in order on the original text, they give
        // the editor's text exactly.
        string original = Corpus.Source("LoginForm").DesignerText;
        DesignerCodeEditor editor = new(original);
        List<TextEdit> edits = [.. editor.RemoveComponent("cancelButton"), .. editor.SetProperty("userLabel", "Text", "\"Login:\""), .. editor.RenameComponent("okButton", "signInButton")];
        string replayed = original;
        foreach (TextEdit edit in edits)
        {
            replayed = string.Concat(replayed.AsSpan(0, edit.Start), edit.NewText, replayed.AsSpan(edit.End));
        }

        Assert.Equal(editor.Text, replayed);
    }

    [Fact]
    public void Edits_ThatChangeNothing_ReturnNoEdits()
    {
        DesignerCodeEditor editor = new(Corpus.Source("LoginForm").DesignerText);
        Assert.Empty(editor.SetProperty("userLabel", "Text", "\"User name:\""));
        Assert.Empty(editor.ResetProperty("userLabel", "BackColor"));
        Assert.Empty(editor.AddEventHandler("okButton", "Click", "System.EventHandler", "okButton_Click"));
        Assert.Empty(editor.RemoveEventHandler("okButton", "Click", "noSuchHandler"));
    }

    /// <summary>
    ///  the items of a collection written as locals. The second group stays under its local with
    ///  another header, a new group comes first (a new local), and the first group leaves: its declaration and what
    ///  was set on it go, and the new group takes the name it gave up. The items that named it are rewritten before that
    ///  (<c>beforeRemoval</c>), so no item is lost with the local.
    /// </summary>
    [Fact]
    public Task SetCollectionLocals_Groups() => EditAsync("SetCollectionLocals_Groups", "ListGroupsForm",
        e =>
        {
            const string Group = "System.Windows.Forms.ListViewGroup";
            Assert.Equal(["listViewGroup1", "listViewGroup2"], e.CollectionLocals("produceList", "Groups"));
            Assert.Equal([null, null, null], e.CollectionLocals("produceList", "Items"));
            Assert.True(e.CollectionNames("produceList", "Items", ["listViewGroup1"]));
            Assert.False(e.CollectionNames("plainList", "Items", ["listViewGroup1"]));
            IReadOnlyList<string> names = e.SetCollectionLocals("produceList", "Groups",
            [
                new LocalItem(null, Group, $"new {Group}(\"Herbs\", System.Windows.Forms.HorizontalAlignment.Center)", [("Name", "\"herbs\""), ("Footer", "\"fresh\"")]),
                new LocalItem("listViewGroup2", Group, $"new {Group}(\"Greens\", System.Windows.Forms.HorizontalAlignment.Left)", [("Name", "\"listViewGroup2\"")]),
            ], Group, addRange: true, "listViewGroup", written => e.SetCollection("produceList", "Items",
            [
                "new System.Windows.Forms.ListViewItem(\"Apple\")",
                $"new System.Windows.Forms.ListViewItem(\"Carrot\", {written[1]})",
                $"new System.Windows.Forms.ListViewItem(\"Basil\", {written[0]})",
            ], "System.Windows.Forms.ListViewItem"));
            // The new group was written as listViewGroup3 while listViewGroup1 was still declared (the items were
            // rewritten with that name), then took the name the leaving group gave up.
            Assert.Equal(["listViewGroup1", "listViewGroup2"], names);
        },
        d =>
        {
            ListView list = (ListView)d.Find("produceList")!;
            Assert.Equal(["Herbs", "Greens"], list.Groups.Cast<ListViewGroup>().Select(g => g.Header));
            Assert.Equal(["herbs", "listViewGroup2"], list.Groups.Cast<ListViewGroup>().Select(g => g.Name));
            Assert.Equal("fresh", list.Groups[0].Footer);
            Assert.Equal(["Apple", "Carrot", "Basil"], list.Items.Cast<ListViewItem>().Select(i => i.Text));
            Assert.Null(list.Items[0].Group);
            Assert.Same(list.Groups[1], list.Items[1].Group);
            Assert.Same(list.Groups[0], list.Items[2].Group);
            Assert.Equal(["listViewGroup2", "listViewGroup1"], d.Code.Locals.Select(l => l.Name));
        },
        text =>
        {
            Assert.DoesNotContain("listViewGroup3", text, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Fruit\"", text, StringComparison.Ordinal);
            Assert.Contains("new System.Windows.Forms.ListViewItem(\"Basil\", listViewGroup1)", text, StringComparison.Ordinal);
        });

    /// <summary>
    ///  removing a component removes the locals its collections are filled with (a list view's groups,
    ///  also where an item's constructor names one) and what was set on them, when nothing that stays names them. A
    ///  local that is a component of the design is not such a value, whatever names it.
    /// </summary>
    [Fact]
    public Task RemoveComponent_CollectionLocals() => EditAsync("RemoveComponent_CollectionLocals", "ListGroupsForm",
        e =>
        {
            e.RemoveComponent("produceList", ["ListGroupsForm", "produceList", "nameColumn", "plainList"]);
            e.RemoveComponent("nameColumn", ["ListGroupsForm", "produceList", "nameColumn", "plainList"]);
        },
        d =>
        {
            Assert.Null(d.Find("produceList"));
            Assert.Empty(d.Code.Locals);
            Assert.Equal(2, ((ListView)d.Find("plainList")!).Items.Count);
        },
        text => Assert.DoesNotContain("listViewGroup", text, StringComparison.Ordinal));

    /// <summary>
    ///  a group another list view also names stays when the first list view is removed (only what
    ///  nothing else names goes), and a local that is a component is never taken for a value.
    /// </summary>
    [Fact]
    public Task RemoveComponent_KeepsLocalsOthersName() => EditAsync("RemoveComponent_KeepsLocalsOthersName", "ListGroupsForm",
        e =>
        {
            e.RemoveComponent("produceList", ["ListGroupsForm", "produceList", "nameColumn", "plainList", "listViewGroup2"]);
            e.RemoveComponent("nameColumn");
        },
        d => Assert.Equal(["listViewGroup1", "listViewGroup2"], d.Code.Locals.Select(l => l.Name)),
        text =>
        {
            // listViewGroup1 is still named by plainList's items; listViewGroup2 was given as a component.
            Assert.Contains("System.Windows.Forms.ListViewGroup listViewGroup1 = ", text, StringComparison.Ordinal);
            Assert.Contains("listViewGroup1.Name = \"listViewGroup1\";", text, StringComparison.Ordinal);
            Assert.Contains("System.Windows.Forms.ListViewGroup listViewGroup2 = ", text, StringComparison.Ordinal);
        },
        prepare: text => text.Replace("new System.Windows.Forms.ListViewItem(\"One\")", "new System.Windows.Forms.ListViewItem(\"One\", listViewGroup1)", StringComparison.Ordinal));

    /// <summary>
    ///  a file written with short type names under its usings. A group that stays keeps its
    ///  declaration as it is written (the same creation, spelled another way, is no change), one whose header changed
    ///  has its creation replaced, and a new one is declared; an item kept with <c>KeepCreation</c> keeps a creation
    ///  that says something else.
    /// </summary>
    [Fact]
    public Task SetCollectionLocals_ShortNames() => EditAsync("SetCollectionLocals_ShortNames", "ListGroupsForm",
        e =>
        {
            const string Group = "System.Windows.Forms.ListViewGroup";
            IReadOnlyList<string> names = e.SetCollectionLocals("produceList", "Groups",
            [
                new LocalItem("listViewGroup1", Group, $"new {Group}(\"Fruit\", System.Windows.Forms.HorizontalAlignment.Left)", [("Name", "\"listViewGroup1\"")]),
                new LocalItem("listViewGroup2", Group, $"new {Group}(\"Greens\", System.Windows.Forms.HorizontalAlignment.Left)", [("Name", "\"listViewGroup2\"")]) { KeepCreation = true },
                new LocalItem(null, Group, $"new {Group}(\"Herbs\", System.Windows.Forms.HorizontalAlignment.Left)", []),
            ], Group, addRange: true, "listViewGroup");
            Assert.Equal(["listViewGroup1", "listViewGroup2", "listViewGroup3"], names);
        },
        d => Assert.Equal(["Fruit", "Vegetables", "Herbs"], ((ListView)d.Find("produceList")!).Groups.Cast<ListViewGroup>().Select(g => g.Header)),
        text =>
        {
            Assert.Contains("            ListViewGroup listViewGroup1 = new ListViewGroup(\"Fruit\", HorizontalAlignment.Left);\n", text, StringComparison.Ordinal);
            Assert.Contains("            ListViewGroup listViewGroup2 = new ListViewGroup(\"Vegetables\", HorizontalAlignment.Left);\n", text, StringComparison.Ordinal);
        },
        prepare: text => "using System.Drawing;\nusing System.Windows.Forms;\n\n" + text.Replace("System.Windows.Forms.", "", StringComparison.Ordinal).Replace("System.Drawing.", "", StringComparison.Ordinal));

    /// <summary>
    ///  a component added with the value locals its statements name (a paste of a list view with groups):
    ///  the locals are declared after its creation, and each one's statements are written in its section just before
    ///  the first statement that names it.
    /// </summary>
    [Fact]
    public Task AddComponent_ValueLocals() => EditAsync("AddComponent_ValueLocals", "ListGroupsForm",
        e => e.AddComponent(new NewComponent("otherList", "System.Windows.Forms.ListView", null,
        [
            ("Location", CodeValueWriter.Write(new Point(12, 180))),
            ("Name", CodeValueWriter.Write("otherList")),
            ("TabIndex", CodeValueWriter.Write(2)),
        ])
        {
            Statements =
            [
                "this.otherList.Groups.AddRange(new System.Windows.Forms.ListViewGroup[] {\nlistViewGroup3});",
                "this.otherList.Items.AddRange(new System.Windows.Forms.ListViewItem[] {\nnew System.Windows.Forms.ListViewItem(\"Pear\", listViewGroup3)});",
            ],
            Locals = [new NewLocal("listViewGroup3", "System.Windows.Forms.ListViewGroup", "new System.Windows.Forms.ListViewGroup(\"Fruit\", System.Windows.Forms.HorizontalAlignment.Left)", ["listViewGroup3.Name = \"fruit\";"])],
        }),
        d =>
        {
            ListView list = (ListView)d.Find("otherList")!;
            Assert.Equal("fruit", Assert.Single(list.Groups.Cast<ListViewGroup>()).Name);
            Assert.Same(list.Groups[0], Assert.Single(list.Items.Cast<ListViewItem>()).Group);
        },
        text => Assert.Contains("            listViewGroup3.Name = \"fruit\";\n            this.otherList.Groups.AddRange(", text, StringComparison.Ordinal));

    private async Task EditAsync(string name, string form, Action<DesignerCodeEditor> edit, Action<LoadedDesign> check, Action<string>? checkText = null, Func<string, string>? prepare = null)
    {
        DesignerSource source = Corpus.Source(form);
        if (prepare is not null)
        {
            // A shape the corpus does not have: the corpus form's text, changed before the edit.
            string prepared = prepare(source.DesignerText);
            Assert.NotEqual(source.DesignerText, prepared);
            source = source with { DesignerText = prepared };
        }

        // The editor knows the base class's components, as the server's does after a load.
        int before = 0;
        HashSet<string> inherited = [];
        await corpus.LoadAsync(source, d =>
        {
            before = d.Diagnostics.Count;
            inherited = [.. d.Inheritance.Keys.Select(c => c.Site!.Name!)];
        });
        DesignerCodeEditor editor = new(source.DesignerText) { InheritedNames = inherited };
        edit(editor);
        string actual = editor.Text;
        Assert.NotEqual(source.DesignerText, actual);
        checkText?.Invoke(actual);

        string golden = Path.Combine(s_goldenDirectory, $"{name}.Designer.cs");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(s_goldenDirectory);
            await File.WriteAllTextAsync(golden, actual);
        }

        Assert.True(File.Exists(golden), $"{golden} is missing; run the tests with UPDATE_GOLDEN=1 and review it.");
        Assert.Equal(await File.ReadAllTextAsync(golden), actual);

        // The edited file loads, with the change, and reports nothing the original did not.
        await corpus.LoadAsync(source with { DesignerText = actual }, d =>
        {
            Assert.Equal(before, d.Diagnostics.Count);
            check(d);
        });
    }
}
