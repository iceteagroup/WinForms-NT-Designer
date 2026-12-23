// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>Loading every corpus form: every statement applies, and the values land on live components.</summary>
[Collection(CorpusCollection.Name)]
public sealed class LoadTests(Corpus corpus)
{
    [Fact]
    public void Corpus_HasTheForms()
    {
        // LowerCaseForm's designer file is spelled .designer.cs: found on Windows and macOS, whose file systems ignore case.
        Assert.Equal(OperatingSystem.IsLinux() ? 39 : 40, Corpus.Forms.Count);
    }

    [Theory]
    [MemberData(nameof(Corpus.FormData), MemberType = typeof(Corpus))]
    public Task Load_AppliesEveryStatement(string form) => corpus.LoadAsync(Corpus.Source(form), design =>
    {
        // The hand-edited form has two statements the designer keeps without understanding them (a loop and a call
        // to a method of the form); nothing else in the corpus may be reported.
        IEnumerable<Diagnostic> reported = design.Diagnostics;
        if (form == "HandEditedForm")
        {
            Assert.Equal(2, design.Diagnostics.Count(d => d is { Code: "WFD4002", Severity: DiagnosticSeverity.Info }));
            reported = reported.Where(d => d.Code != "WFD4002");
        }

        // The failing form's control throws in its constructor: its creation and its own property,
        // which the placeholder does not have, are reported; its Location and Size apply to the placeholder.
        if (form == "FailingForm")
        {
            Assert.Equal(2, design.Diagnostics.Count(d => d.Code == "WFD4001"));
            reported = reported.Where(d => d.Code != "WFD4001");
        }

        Assert.Empty(reported.Select(d => $"{d.Line}: {d.Code} {d.Message}"));
        // The root is an instance of the designed class's base: a framework type, or the corpus's base form.
        if (form is "InheritedForm" or "InheritedListsForm" or "CustomerAddressControl")
        {
            Assert.Equal(form switch { "InheritedForm" => "InheritedBaseForm", "InheritedListsForm" => "InheritedListsBaseForm", _ => "AddressControl" }, design.RootType.Name);
        }
        else
        {
            Assert.Equal(form == "AddressControl" ? typeof(UserControl) : typeof(Form), design.RootType);
            Assert.Empty(design.Inheritance);
        }
        // "components" is the container (the design container stands in for it), not a component.
        foreach (DesignerField field in design.Code.Fields.Where(f => f.Name != "components"))
        {
            Assert.True(design.Find(field.Name) is not null, $"{field.Name} was not created.");
        }
    });

    [Fact]
    public Task Load_SetsProperties() => corpus.LoadAsync(Corpus.Source("LoginForm"), design =>
    {
        Form root = (Form)design.Root;
        Assert.Equal("Sign in", root.Text);
        Assert.Same(design.Find("okButton"), root.AcceptButton);
        Assert.Equal("User name:", ((Label)design.Find("userLabel")!).Text);
        Assert.Equal(AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, ((TextBox)design.Find("userTextBox")!).Anchor);
        Assert.Equal(7, root.Controls.Count);
        Assert.Contains(new EventBinding("okButton", "Click", "okButton_Click"), design.Events);

        // Window placement is kept for saving, not applied to the designed form.
        Assert.Equal(FormStartPosition.CenterParent, design.Shadowed[("LoginForm", "StartPosition")]);
    });

    /// <summary>
    ///  what would hide the form or its controls while designing is kept, not applied. The corpus's
    ///  ShadowedForm is transparent, minimized, topmost, off the taskbar and an MDI container, with a hidden label and a
    ///  disabled button: the live form and controls have none of it, <see cref="LoadedDesign.Shadowed"/> has the code's
    ///  values, and a value is written against what the property has by itself, not against the live component.
    /// </summary>
    [Fact]
    public Task Load_ShadowedForm() => corpus.LoadAsync(Corpus.Source("ShadowedForm"), design =>
    {
        Assert.Empty(design.Diagnostics);
        Form root = (Form)design.Root;
        Assert.Equal(1.0, root.Opacity);
        Assert.Equal(FormWindowState.Normal, root.WindowState);
        Assert.False(root.IsMdiContainer);
        Assert.False(root.TopMost);
        Assert.True(root.ShowInTaskbar);
        Assert.Equal(3, root.Controls.Count);
        Assert.Equal(new Size(284, 82), root.ClientSize);
        Button disabled = (Button)design.Find("disabledButton")!;
        Label hidden = (Label)design.Find("hiddenLabel")!;
        Assert.True(disabled.Enabled);

        Assert.Equal(0.0, design.Shadowed[("ShadowedForm", "Opacity")]);
        Assert.Equal(FormWindowState.Minimized, design.Shadowed[("ShadowedForm", "WindowState")]);
        Assert.Equal(true, design.Shadowed[("ShadowedForm", "IsMdiContainer")]);
        Assert.Equal(true, design.Shadowed[("ShadowedForm", "TopMost")]);
        Assert.Equal(false, design.Shadowed[("ShadowedForm", "ShowInTaskbar")]);
        Assert.Equal(false, design.Shadowed[("hiddenLabel", "Visible")]);
        Assert.Equal(false, design.Shadowed[("disabledButton", "Enabled")]);
        Assert.False(design.Shadowed.ContainsKey(("shownTextBox", "Visible")));

        Assert.True(DesignerLoader.IsShadowed(isRoot: true, "WindowState"));
        Assert.True(DesignerLoader.IsShadowed(isRoot: false, "Visible"));
        Assert.False(DesignerLoader.IsShadowed(isRoot: false, "WindowState"));
        Assert.False(DesignerLoader.IsShadowed(isRoot: true, "Text"));

        // The value a shadowed property has by itself, and the code of another.
        PropertyDescriptor Property(object owner, string name) => TypeDescriptor.GetProperties(owner)[name]!;
        Assert.Equal(1.0, design.UnsetShadowedValue(root, Property(root, "Opacity")));
        Assert.Equal(FormWindowState.Normal, design.UnsetShadowedValue(root, Property(root, "WindowState")));
        Assert.Equal(true, design.UnsetShadowedValue(hidden, Property(hidden, "Visible")));
        Assert.Equal(true, design.UnsetShadowedValue(disabled, Property(disabled, "Enabled")));
        Assert.Null(design.ShadowedValueCode(root, Property(root, "WindowState"), FormWindowState.Normal));
        Assert.Equal("System.Windows.Forms.FormWindowState.Maximized", design.ShadowedValueCode(root, Property(root, "WindowState"), FormWindowState.Maximized));
        Assert.Equal("0.5D", design.ShadowedValueCode(root, Property(root, "Opacity"), 0.5));
        Assert.Null(design.ShadowedValueCode(hidden, Property(hidden, "Visible"), true));
        Assert.Equal("false", design.ShadowedValueCode(disabled, Property(disabled, "Enabled"), false));
    });

    /// <summary>
    ///  a component that is a local of InitializeComponent (GenerateMember False) is a component of the design
    ///  under the local's name, with its statements applied; a local that is not a component stays a value.
    /// </summary>
    [Fact]
    public Task Load_LocalComponent() => corpus.LoadAsync(Corpus.Source("LocalsForm"), design =>
    {
        Assert.Empty(design.Diagnostics);
        Assert.Equal(["captionLabel", "hintToolTip", "listViewItem1", "icons", "countUpDown", "buttonPanel"], design.Code.Locals.Select(l => l.Name));
        Assert.Equal("System.Windows.Forms.Label", design.Code.Locals[0].TypeName);
        Assert.Equal("var", design.Code.Locals[3].TypeName);
        Assert.True(design.Code.IsLocal("captionLabel"));
        Assert.False(design.Code.IsLocal("okButton"));

        Form root = (Form)design.Root;
        Label caption = Assert.IsType<Label>(design.Find("captionLabel"));
        Assert.Equal("captionLabel", caption.Site!.Name);
        Assert.True(caption.Site.DesignMode);
        Assert.Equal("Name:", caption.Text);
        Assert.Equal(new Point(12, 15), caption.Location);
        Assert.Same(root, caption.Parent);
        Assert.Equal(5, root.Controls.Count);

        // A var local; a local with BeginInit and EndInit; a local that parents a field's control.
        Button ok = (Button)design.Find("okButton")!;
        Assert.Same(Assert.IsType<ImageList>(design.Find("icons")), ok.ImageList);
        Assert.Equal(10, Assert.IsType<NumericUpDown>(design.Find("countUpDown")).Maximum);
        Panel panel = Assert.IsType<Panel>(design.Find("buttonPanel"));
        Assert.Same(panel, ok.Parent);
        Assert.Same(root, panel.Parent);

        // A local component that is not a control, used by the statements of others.
        ToolTip toolTip = Assert.IsType<ToolTip>(design.Find("hintToolTip"));
        Assert.Equal("Your name", toolTip.GetToolTip((TextBox)design.Find("nameTextBox")!));
        Assert.Equal("What to call you", toolTip.GetToolTip(caption));

        // The list item is a value: used, not a component of the design.
        Assert.Null(design.Find("listViewItem1"));
        Assert.Equal("First", Assert.Single(((ListView)design.Find("itemsListView")!).Items.Cast<ListViewItem>()).Text);
        Assert.Equal(["LocalsForm", "captionLabel", "hintToolTip", "icons", "countUpDown", "buttonPanel", "nameTextBox", "itemsListView", "okButton"], design.Container.Components.Cast<IComponent>().Select(c => c.Site!.Name));
    });

    /// <summary>
    ///  a list view's groups are locals of InitializeComponent, values of the method (no components of the
    ///  design), with what is set on them applied; an item created with a group as its last argument is in that group.
    /// </summary>
    [Fact]
    public Task Load_ListViewGroups() => corpus.LoadAsync(Corpus.Source("ListGroupsForm"), design =>
    {
        Assert.Empty(design.Diagnostics);
        Assert.Equal(["listViewGroup1", "listViewGroup2"], design.Code.Locals.Select(l => l.Name));
        Assert.Null(design.Find("listViewGroup1"));
        ListView list = (ListView)design.Find("produceList")!;
        Assert.Equal(["Fruit", "Vegetables"], list.Groups.Cast<ListViewGroup>().Select(g => g.Header));
        Assert.Equal(["listViewGroup1", "listViewGroup2"], list.Groups.Cast<ListViewGroup>().Select(g => g.Name));
        Assert.Equal(["Apple", "Carrot", "Salt"], list.Items.Cast<ListViewItem>().Select(i => i.Text));
        Assert.Same(list.Groups[0], list.Items[0].Group);
        Assert.Same(list.Groups[1], list.Items[1].Group);
        Assert.Null(list.Items[2].Group);
        Assert.Equal(["ListGroupsForm", "produceList", "nameColumn", "plainList"], design.Container.Components.Cast<IComponent>().Select(c => c.Site!.Name));
    });

    /// <summary>
    ///  the form Visual Studio writes loads too: the items as locals, each put in its group by a statement
    ///  (<c>listViewItem1.Group = listViewGroup1;</c>), and the collection filled with the locals.
    /// </summary>
    [Fact]
    public Task Load_ListViewGroups_ItemsAsLocals()
    {
        DesignerSource source = Corpus.Source("ListGroupsForm");
        string text = source.DesignerText.ReplaceLineEndings("\n");
        const string Items = "            this.produceList.Items.AddRange(new System.Windows.Forms.ListViewItem[] {\n"
            + "                        new System.Windows.Forms.ListViewItem(\"Apple\", listViewGroup1),\n"
            + "                        new System.Windows.Forms.ListViewItem(\"Carrot\", listViewGroup2),\n"
            + "                        new System.Windows.Forms.ListViewItem(\"Salt\")});\n";
        const string Suspend = "            this.SuspendLayout();\n";
        Assert.Contains(Items, text, StringComparison.Ordinal);
        text = text.Replace(Suspend, "            System.Windows.Forms.ListViewItem listViewItem1 = new System.Windows.Forms.ListViewItem(\"Apple\");\n"
            + "            System.Windows.Forms.ListViewItem listViewItem2 = new System.Windows.Forms.ListViewItem(\"Salt\");\n" + Suspend, StringComparison.Ordinal)
            .Replace(Items, "            listViewItem1.Group = listViewGroup1;\n"
                + "            this.produceList.Items.AddRange(new System.Windows.Forms.ListViewItem[] {\n"
                + "            listViewItem1,\n"
                + "            listViewItem2});\n", StringComparison.Ordinal);
        return corpus.LoadAsync(source with { DesignerText = text }, design =>
        {
            Assert.Empty(design.Diagnostics);
            ListView list = (ListView)design.Find("produceList")!;
            Assert.Equal(["Apple", "Salt"], list.Items.Cast<ListViewItem>().Select(i => i.Text));
            Assert.Same(list.Groups[0], list.Items[0].Group);
            Assert.Null(list.Items[1].Group);
        });
    }

    /// <summary>
    ///  a form derived from another form of the project. The base's components are sited under their fields'
    ///  names (protected ones inherited, the private one read-only, the tool tip of the base's components too), the
    ///  derived file's statements on them are applied (a changed Text, a child in the base's panel, an event recorded),
    ///  and its own components are created as in any form.
    /// </summary>
    [Fact]
    public Task Load_InheritedForm() => corpus.LoadAsync(Corpus.Source("InheritedForm"), design =>
    {
        Form root = (Form)design.Root;
        Assert.Equal("InheritedForm", root.Text);

        Button ok = Assert.IsType<Button>(design.Find("okButton"));
        Panel content = Assert.IsType<Panel>(design.Find("contentPanel"));
        Label title = Assert.IsType<Label>(design.Find("titleLabel"));
        ToolTip tip = Assert.IsType<ToolTip>(design.Find("baseToolTip"));
        Assert.Equal(InheritanceLevel.Inherited, design.InheritanceOf(ok));
        Assert.Equal(InheritanceLevel.Inherited, design.InheritanceOf(content));
        Assert.Equal(InheritanceLevel.InheritedReadOnly, design.InheritanceOf(title));
        Assert.Equal(InheritanceLevel.Inherited, design.InheritanceOf(tip));
        Label hint = Assert.IsType<Label>(design.Find("hintLabel"));
        Assert.Equal(InheritanceLevel.Inherited, design.InheritanceOf(hint));
        Assert.Equal(5, design.Inheritance.Count);
        Assert.Equal(InheritanceLevel.NotInherited, design.InheritanceOf(root));

        // what a shadowed property has by itself is what the base class gives it. The root's, from the base's
        // own instance (the base form is topmost and centered on the screen); a control's Visible, from the control
        // itself and not from the form it is on, which is never shown (the base hides hintLabel only).
        PropertyDescriptor Property(object owner, string name) => TypeDescriptor.GetProperties(owner)[name]!;
        Assert.Equal(true, design.UnsetShadowedValue(root, Property(root, "TopMost")));
        Assert.Equal(FormStartPosition.CenterScreen, design.UnsetShadowedValue(root, Property(root, "StartPosition")));
        Assert.Equal(FormWindowState.Normal, design.UnsetShadowedValue(root, Property(root, "WindowState")));
        Assert.Null(design.ShadowedValueCode(root, Property(root, "TopMost"), true));
        Assert.Equal("false", design.ShadowedValueCode(root, Property(root, "TopMost"), false));
        Assert.Equal(true, design.UnsetShadowedValue(ok, Property(ok, "Visible")));
        Assert.Equal(true, design.UnsetShadowedValue(ok, Property(ok, "Enabled")));
        Assert.Equal(false, design.UnsetShadowedValue(hint, Property(hint, "Visible")));
        Assert.Equal("false", design.ShadowedValueCode(ok, Property(ok, "Visible"), false));
        Assert.Equal("true", design.ShadowedValueCode(hint, Property(hint, "Visible"), true));
        Assert.Null(design.ShadowedValueCode(hint, Property(hint, "Visible"), false));

        // The base's values, then the derived file's.
        Assert.Equal("Inherited base", title.Text);
        Assert.Equal("Save", ok.Text);
        Assert.Equal("Accept", tip.GetToolTip(ok));
        Assert.Same(root, ok.Parent);

        // The derived form's own component, created and put in the base's panel.
        CheckBox agree = Assert.IsType<CheckBox>(design.Find("agreeCheckBox"));
        Assert.Equal(InheritanceLevel.NotInherited, design.InheritanceOf(agree));
        Assert.Same(content, agree.Parent);
        Assert.True(agree.Site?.DesignMode);
        Assert.True(ok.Site?.DesignMode);
        Assert.Contains(new EventBinding("okButton", "Click", "okButton_Click"), design.Events);

        // The file's statements on inherited components are theirs (by their sections' names), not the root's.
        Assert.Contains(design.Code.Statements, s => s is { Kind: StatementKind.Assign, Component: "okButton", Member: "Text" });
        Assert.Contains(design.Code.Statements, s => s is { Kind: StatementKind.Call, Component: "contentPanel", Member: "Controls.Add" });
        Assert.Contains(design.Code.Statements, s => s is { Kind: StatementKind.Call, Component: "contentPanel", Member: "SuspendLayout" });
        Assert.DoesNotContain(design.Code.Statements, s => s.Component == "this" && s.Member is { } m && (m.StartsWith("okButton.", StringComparison.Ordinal) || m.StartsWith("contentPanel.", StringComparison.Ordinal)));
    });

    /// <summary>
    ///  InheritedListsForm is larger than its base, has its own colors,
    ///  and sets the inherited closeButton's Text in a statement that stands before the first section header.
    /// </summary>
    [Fact]
    public Task Load_InheritedForm_HeaderlessStatementsAndBaseValues() => corpus.LoadAsync(Corpus.Source("InheritedListsForm"), design =>
    {
        Form root = (Form)design.Root;
        Button close = Assert.IsType<Button>(design.Find("closeButton"));
        Label note = Assert.IsType<Label>(design.Find("noteLabel"));
        PropertyDescriptor Property(object owner, string name) => TypeDescriptor.GetProperties(owner)[name]!;

        // the statement is the button's although no section is headed by its name; none reads as the root's.
        DesignerStatement text = Assert.Single(design.Code.Statements, s => s is { Kind: StatementKind.Assign, Component: "closeButton", Member: "Text" });
        Assert.Null(text.Block);
        Assert.DoesNotContain(design.Code.Statements, s => s.Component == "this" && s.Member?.StartsWith("closeButton.", StringComparison.Ordinal) == true);
        Assert.Contains("closeButton", design.Code.InheritedNames);
        Assert.Equal("Done", close.Text);
        Assert.False(design.IsDefaultValue(close, Property(close, "Text")));
        Assert.Null(design.ValueCode(close, Property(close, "Text"), "Close"));

        // the base anchors the button to the bottom right of a 400 x 300 form, at (313, 265). This form is
        // 460 x 340; where the button is here is the base's place, whatever the file's layout calls made of the anchor.
        Assert.Equal(new Size(460, 340), root.ClientSize);
        Assert.True(design.IsDefaultValue(close, Property(close, "Location")));
        Assert.True(design.IsBaseValue(close, "Location", close.Location));
        Assert.Null(design.ValueCode(close, Property(close, "Location"), close.Location));
        Assert.NotNull(design.ValueCode(close, Property(close, "Location"), close.Location + new Size(5, 0)));

        // the label takes its colors from the form, which has others here than the base's: they are not the
        // label's own on either side, so they are the base's and are not written; a color given to it is.
        Assert.Equal(Color.WhiteSmoke, note.BackColor);
        Assert.Equal(Color.Navy, note.ForeColor);
        Assert.True(design.IsDefaultValue(note, Property(note, "BackColor")));
        Assert.True(design.IsDefaultValue(note, Property(note, "ForeColor")));
        Assert.True(design.IsDefaultValue(note, Property(note, "Font")));
        Assert.Null(design.ValueCode(note, Property(note, "BackColor"), note.BackColor));
        Assert.Equal("System.Drawing.Color.Red", design.ValueCode(note, Property(note, "BackColor"), Color.Red));
        note.BackColor = Color.Red;
        Assert.False(design.IsDefaultValue(note, Property(note, "BackColor")));
        Assert.Equal("System.Drawing.Color.Red", design.ValueCode(note, Property(note, "BackColor"), Color.Red));

        // B2 of the review: a cell style is written as a constructor call that says nothing of its content, so only an
        // equal style is the base's: one changed in place (the same object, the same code) is not.
        DataGridView grid = (DataGridView)design.Find("ordersGrid")!;
        Assert.True(design.IsDefaultValue(grid, Property(grid, "DefaultCellStyle")));
        grid.DefaultCellStyle.BackColor = Color.MistyRose;
        Assert.False(design.IsDefaultValue(grid, Property(grid, "DefaultCellStyle")));
        Assert.False(design.IsBaseValue(grid, "DefaultCellStyle", grid.DefaultCellStyle));
        grid.DefaultCellStyle.BackColor = Color.Empty;

        // Only the collections an editor adds to are read (N7): not a control's Controls.
        Assert.NotNull(design.BaseItems(grid, "Columns"));
        Assert.Null(design.BaseItems(grid, "Controls"));
        Assert.Null(design.BaseItems(close, "Controls"));

        // The base's collections are the base's (step 6 reads them): once each.
        Assert.Equal(["One", "Two"], ((ListBox)design.Find("itemsList")!).Items.Cast<string>());
        Assert.Equal(2, ((ListView)design.Find("columnsView")!).Columns.Count);
        Assert.Empty(design.Diagnostics);
    });

    [Fact]
    public Task Load_DataBindings() => corpus.LoadAsync(Corpus.Source("BindingForm"), design =>
    {
        // A BindingSource on a project type (typeof), a list control on it, and simple bindings with and without formatting.
        BindingSource source = (BindingSource)design.Find("customerBindingSource")!;
        Assert.Equal("Corpus.Customer", Assert.IsAssignableFrom<Type>(source.DataSource).FullName);
        ComboBox combo = (ComboBox)design.Find("customerComboBox")!;
        Assert.Same(source, combo.DataSource);
        Assert.Equal("Name", combo.DisplayMember);
        Assert.Equal("Id", combo.ValueMember);

        Binding name = Assert.Single(((TextBox)design.Find("nameTextBox")!).DataBindings.Cast<Binding>());
        Assert.Equal(("Text", "Name", true), (name.PropertyName, name.BindingMemberInfo.BindingField, name.FormattingEnabled));
        Assert.Same(source, name.DataSource);
        Binding balance = Assert.Single(((TextBox)design.Find("balanceTextBox")!).DataBindings.Cast<Binding>());
        Assert.Equal(("Balance", "C2", DataSourceUpdateMode.OnValidation), (balance.BindingMemberInfo.BindingField, balance.FormatString, balance.DataSourceUpdateMode));

        DataGridView grid = (DataGridView)design.Find("customersGrid")!;
        Assert.Same(source, grid.DataSource);
        Assert.Equal(["Id", "Name", "Active"], grid.Columns.Cast<DataGridViewColumn>().Select(c => c.DataPropertyName));
    });

    [Fact]
    public Task Load_NestedContainersAndCollections() => corpus.LoadAsync(Corpus.Source("SplitterForm"), design =>
    {
        SplitContainer split = (SplitContainer)design.Find("splitContainer1")!;
        Assert.Same(design.Find("folderTree"), Assert.Single(split.Panel1.Controls.Cast<Control>()));
        ListView list = (ListView)design.Find("fileList")!;
        Assert.Equal(["Name", "Size"], list.Columns.Cast<ColumnHeader>().Select(c => c.Text));
        Assert.Equal(200, split.SplitterDistance);
    });

    [Fact]
    public Task Load_DecimalsAndTabPages() => corpus.LoadAsync(Corpus.Source("SettingsForm"), design =>
    {
        NumericUpDown timeout = (NumericUpDown)design.Find("timeoutNumeric")!;
        Assert.Equal(30m, timeout.Value);
        Assert.Equal(600m, timeout.Maximum);
        TabControl tabs = (TabControl)design.Find("tabControl1")!;
        Assert.Equal(["General", "Advanced"], tabs.TabPages.Cast<TabPage>().Select(p => p.Text));
        Assert.Equal(["Light", "Dark", "System"], ((ComboBox)design.Find("themeComboBox")!).Items.Cast<string>());
    });

    [Fact]
    public Task Load_TableLayoutCells() => corpus.LoadAsync(Corpus.Source("LayoutGridForm"), design =>
    {
        TableLayoutPanel table = (TableLayoutPanel)design.Find("tableLayoutPanel1")!;
        Assert.Equal(new TableLayoutPanelCellPosition(1, 2), table.GetCellPosition((Control)design.Find("saveButton")!));
        Assert.Equal(3, table.RowStyles.Count);
        Assert.Equal(SizeType.Percent, table.ColumnStyles[1].SizeType);
    });

    [Fact]
    public Task Load_ComponentsAndExtenders() => corpus.LoadAsync(Corpus.Source("TimerForm"), design =>
    {
        System.Windows.Forms.Timer timer = (System.Windows.Forms.Timer)design.Find("refreshTimer")!;
        Assert.Equal(500, timer.Interval);
        Assert.False(timer.Enabled);
        ToolTip tip = (ToolTip)design.Find("toolTip1")!;
        Assert.Equal("Start the countdown", tip.GetToolTip((Control)design.Find("startButton")!));

        // Components created with "this.components" join the design container, sited in design mode.
        Assert.True(timer.Site!.DesignMode);
        Assert.Same(design.Container, timer.Site.Container);
    });

    [Fact]
    public Task Load_LocalizedResources() => corpus.LoadAsync(Corpus.Source("LocalizedForm"), design =>
    {
        Label greeting = (Label)design.Find("greetingLabel")!;
        Assert.Equal("Your name:", greeting.Text);
        Assert.Equal(new Point(12, 15), greeting.Location);
        Assert.Equal("Localized", ((Form)design.Root).Text);
        Assert.Equal(new Size(252, 79), ((Form)design.Root).ClientSize);
    });

    /// <summary>
    ///  a form shown in a language reads that culture's file over the neutral
    ///  one. LocalizedForm.it.resx has two texts and one size; everything else is the neutral file's.
    /// </summary>
    [Fact]
    public Task Load_LocalizedForm_Italian() => corpus.LoadAsync(Corpus.Source("LocalizedForm").WithLanguage("it"), design =>
    {
        Label greeting = (Label)design.Find("greetingLabel")!;
        Button hello = (Button)design.Find("helloButton")!;
        Assert.Equal("Il tuo nome:", greeting.Text);
        Assert.Equal("Salve", hello.Text);
        Assert.Equal(new Size(90, 23), hello.Size);

        // What the Italian file does not say is the neutral file's.
        Assert.Equal(new Point(12, 15), greeting.Location);
        Assert.Equal(new Point(165, 44), hello.Location);
        Assert.Equal("Localized", ((Form)design.Root).Text);
        Assert.Equal(new Size(252, 79), ((Form)design.Root).ClientSize);
        Assert.Empty(design.Diagnostics);
    });

    /// <summary>A culture without a file of its own reads its parent's: "it" under "it-IT".</summary>
    [Fact]
    public Task Load_LocalizedForm_ParentCulture()
    {
        DesignerSource source = Corpus.Source("LocalizedForm").WithLanguage("it-IT");
        Assert.Equal(["it"], source.Cultures.Select(c => c.Culture));
        return corpus.LoadAsync(source, design =>
        {
            Assert.Equal("Salve", ((Button)design.Find("helloButton")!).Text);
            Assert.Equal("Il tuo nome:", ((Label)design.Find("greetingLabel")!).Text);
        });
    }

    /// <summary>A culture with no file at all, and the default language, read the neutral file alone.</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("fr-FR")]
    [InlineData(null)]
    public Task Load_LocalizedForm_MissingCultureFile(string? language)
    {
        DesignerSource source = Corpus.Source("LocalizedForm").WithLanguage(language);
        Assert.Empty(source.Cultures);
        return corpus.LoadAsync(source, design =>
        {
            Assert.Equal("Hello", ((Button)design.Find("helloButton")!).Text);
            Assert.Equal(new Size(75, 23), ((Button)design.Find("helloButton")!).Size);
            Assert.Equal("Your name:", ((Label)design.Find("greetingLabel")!).Text);
        });
    }

    /// <summary>
    ///  a file is a culture's when the runtime knows the culture, not by the shape of its name
    ///  alone (Form1.old.resx), and not when it is another form's neutral file (Order.New.resx of Order.New).
    /// </summary>
    [Fact]
    public void CultureFiles_AreRealCultures()
    {
        Assert.True(CultureResx.IsCulture("it"));
        Assert.True(CultureResx.IsCulture("pt-BR"));
        // A region this machine does not list: the language is known, so the file is that language's anywhere.
        Assert.True(CultureResx.IsCulture("it-XX"));
        Assert.False(CultureResx.IsCulture("old"));
        Assert.False(CultureResx.IsCulture("tmp"));
        Assert.False(CultureResx.IsCulture("bak"));
        Assert.False(CultureResx.IsCulture("Designer"));
        Assert.False(CultureResx.IsCulture(null));

        string folder = Directory.CreateTempSubdirectory("designer-cultures-").FullName;
        try
        {
            foreach (string name in (string[])["Order.resx", "Order.it.resx", "Order.it-XX.resx", "Order.pt-BR.resx", "Order.old.resx", "Order.de.resx", "Order.de.Designer.cs", "Order.New.resx", "Order.New.Designer.cs", "Order.txt.resx", "OrderLine.it.resx"])
            {
                File.WriteAllText(Path.Combine(folder, name), "");
            }

            // "de" is a culture (and "new" a language), but Order.de.resx and Order.New.resx are the neutral files of
            // the forms Order.de and Order.New.
            Assert.Equal(["it", "it-XX", "pt-BR"], CultureResx.Existing(Path.Combine(folder, "Order.resx")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    ///  (B1): an element with a comment is read and edited, and keeps its comment; an element in a
    ///  form the designer does not edit (CDATA, an empty value element) is never doubled nor left behind: SetValue
    ///  refuses, and the names an XML reader gives say it is there.
    /// </summary>
    [Fact]
    public void ResxData_CommentsAreKept_AndUneditableElementsAreRefused()
    {
        string resx = "<root>\n  <data name=\"a.Text\" xml:space=\"preserve\">\n    <value>Hello</value>\n    <comment>The greeting</comment>\n  </data>\n"
            + "  <data name=\"b.Text\" xml:space=\"preserve\">\n    <value><![CDATA[Salve]]></value>\n  </data>\n"
            + "  <data name=\"c.Text\" xml:space=\"preserve\">\n    <value />\n  </data>\n"
            + "  <data name=\"d.Text\">\n    <value>Plain</value>\n  </data>\n</root>\n";
        Assert.Equal(["a.Text", "d.Text"], ResxData.Names(resx));
        Assert.Equal(["a.Text", "b.Text", "c.Text", "d.Text"], ResxData.AllNames(resx));
        Assert.Equal(["b.Text", "c.Text"], ResxData.UneditableNames(resx));
        Assert.Equal("Hello", ResxData.GetValue(resx, "a.Text"));

        // The value changes, the comment stays; one element of the name.
        string changed = ResxData.SetValue(resx, "a.Text", null, "Ciao");
        Assert.Contains("<value>Ciao</value>\n    <comment>The greeting</comment>", changed, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(changed, "name=\"a.Text\""));

        // Removed whole, with its comment.
        Assert.Equal(["d.Text"], ResxData.Names(ResxData.SetValue(resx, "a.Text", null, null)));
        Assert.DoesNotContain("The greeting", ResxData.SetValue(resx, "a.Text", null, null), StringComparison.Ordinal);

        // Neither a second element nor a removal that leaves the first.
        Assert.Throws<InvalidOperationException>(() => ResxData.SetValue(resx, "b.Text", null, "Ciao"));
        Assert.Throws<InvalidOperationException>(() => ResxData.SetValue(resx, "b.Text", null, null));
        Assert.Throws<InvalidOperationException>(() => ResxData.SetValue(resx, "c.Text", null, "x"));

        // A name the file does not have is added as before.
        Assert.Equal(["a.Text", "d.Text", "e.Text"], ResxData.Names(ResxData.SetValue(resx, "e.Text", null, "new")));
    }

    /// <summary>
    ///  An element inside an XML comment is no element (the sample of the header Visual Studio writes, a copy someone
    ///  commented out): it is not listed, not read, and never edited or removed.
    /// </summary>
    [Fact]
    public void ResxData_LeavesCommentedOutElementsAlone()
    {
        const string Sample = "  <!--\n    <data name=\"Name1\"><value>this is my long string</value><comment>this is a comment</comment></data>\n"
            + "  <data name=\"a.Text\">\n    <value>Old copy</value>\n  </data>\n  <data name=\"gone.Text\">\n    <value>Kept as a note</value>\n  </data>\n  -->\n";
        string resx = "<root>\n" + Sample + "  <data name=\"a.Text\">\n    <value>Hello</value>\n  </data>\n</root>\n";
        Assert.Equal(["a.Text"], ResxData.Names(resx));
        Assert.Equal(["a.Text"], ResxData.AllNames(resx));
        Assert.Empty(ResxData.UneditableNames(resx));
        Assert.Equal("Hello", ResxData.GetValue(resx, "a.Text"));
        Assert.Null(ResxData.GetValue(resx, "gone.Text"));
        Assert.Null(ResxData.GetRaw(resx, "Name1"));

        // The real element is the one changed and the one removed; the comment is as it was, each time.
        string changed = ResxData.SetValue(resx, "a.Text", null, "Ciao");
        Assert.Equal("<root>\n" + Sample + "  <data name=\"a.Text\">\n    <value>Ciao</value>\n  </data>\n</root>\n", changed);
        Assert.Equal("<root>\n" + Sample + "</root>\n", ResxData.SetValue(resx, "a.Text", null, null));

        // A name that is only in the comment is not in the file: it is added, and its "removal" changes nothing.
        string added = ResxData.SetValue(resx, "gone.Text", null, "Back");
        Assert.Contains(Sample, added, StringComparison.Ordinal);
        Assert.Equal(["a.Text", "gone.Text"], ResxData.Names(added));
        Assert.Equal(resx, ResxData.SetValue(resx, "gone.Text", null, null));
        Assert.Equal(resx, ResxData.SetValue(resx, "Name1", null, null));
    }

    /// <summary>The chain is the runtime's: a culture, then its parents; a text the designer holds wins over the file.</summary>
    [Fact]
    public Task Load_LocalizedForm_CultureTextNotSaved()
    {
        Assert.Equal(["it-IT", "it"], CultureResx.Chain("it-IT"));
        Assert.Empty(CultureResx.Chain(null));
        Assert.Contains("it", CultureResx.Existing(Path.Combine(Corpus.Directory, "LocalizedForm.resx")));
        Assert.True(CultureResx.IsName("pt-BR"));
        Assert.False(CultureResx.IsName("Designer"));

        DesignerSource source = Corpus.Source("LocalizedForm").WithLanguage("it-IT");
        string italian = File.ReadAllText(source.Cultures[0].Path).Replace("Salve", "Ciao", StringComparison.Ordinal);
        string specific = italian[..italian.IndexOf("  <data name=", StringComparison.Ordinal)] + "  <data name=\"greetingLabel.Text\">\n    <value>Nome:</value>\n  </data>\n</root>\n";
        source = source with
        {
            Cultures = [new CultureResx("it-IT", CultureResx.PathOf(source.ResxPath!, "it-IT"), specific), source.Cultures[0] with { Text = italian }],
        };
        return corpus.LoadAsync(source, design =>
        {
            Assert.Equal("Ciao", ((Button)design.Find("helloButton")!).Text);
            Assert.Equal("Nome:", ((Label)design.Find("greetingLabel")!).Text);
            Assert.Equal(new Size(90, 23), ((Button)design.Find("helloButton")!).Size);
        });
    }

    [Fact]
    public Task Load_ResourceValues() => corpus.LoadAsync(Corpus.Source("ResourcesForm"), design =>
    {
        Label details = (Label)design.Find("detailsLabel")!;
        Assert.Equal("Details, also from the resources.", details.Text);
        Assert.Equal(new Padding(2), details.Padding);
    });

    [Fact]
    public Task Load_ProjectControl() => corpus.LoadAsync(Corpus.Source("BadgeForm"), design =>
    {
        Control badge = (Control)design.Find("inboxBadge")!;
        Assert.Equal("Corpus.Controls.Badge", badge.GetType().FullName);
        Assert.Equal(3, TypeDescriptor.GetProperties(badge)["Count"]!.GetValue(badge));
    });

    /// <summary>
    ///  a control whose constructor throws is a placeholder in its place, under its name, with its
    ///  Control statements applied; a statement of its own type's is kept as written (WFD4001), and the failure is said.
    /// </summary>
    [Fact]
    public Task Load_AControlWhoseConstructorThrows_IsAPlaceholder() => corpus.LoadAsync(Corpus.Source("FailingForm"), design =>
    {
        DesignErrorPlaceholder placeholder = Assert.IsType<DesignErrorPlaceholder>(design.Find("licensedControl"));
        Assert.Equal("FailingControl", placeholder.FailedType.Name);
        Assert.Equal("The license file was not found.", placeholder.Failure);
        Assert.Equal(new System.Drawing.Rectangle(12, 12, 200, 60), placeholder.Bounds);
        Assert.Same(design.Root, placeholder.Parent);
        Assert.Contains(design.Diagnostics, d => d.Code == "WFD4001" && d.Message.Contains("licensedControl could not be created", StringComparison.Ordinal)
            && d.Message.Contains("The license file was not found.", StringComparison.Ordinal));
        // Level is FailingControl's own: not applied, reported, kept.
        Assert.Contains(design.Diagnostics, d => d.Code == "WFD4001" && d.Message.Contains("Level", StringComparison.Ordinal));
        Assert.IsType<Button>(design.Find("okButton"));
    });

    /// <summary>a C# 14 extension property is set through its static setter.</summary>
    [Fact]
    public Task Load_ExtensionProperties() => corpus.LoadAsync(Corpus.Source("StyledForm"), design =>
    {
        Control title = (Control)design.Find("titleLabel")!;
        Assert.Equal(System.Drawing.Color.Red, title.ForeColor);
        Assert.DoesNotContain(design.Diagnostics, d => d.Code == "WFD4001");
    });

    [Fact]
    public Task Load_ColorsAndFonts() => corpus.LoadAsync(Corpus.Source("ColorsForm"), design =>
    {
        Label title = (Label)design.Find("titleLabel")!;
        Assert.Equal(Color.FromArgb(0, 122, 204), title.BackColor);
        Assert.Equal(14.25f, title.Font.Size);
        Assert.Equal(Color.FromArgb(128, 255, 128, 0), ((Panel)design.Find("accentPanel")!).BackColor);
    });

    [Fact]
    public Task Load_RootEvents() => corpus.LoadAsync(Corpus.Source("EventsForm"), design =>
    {
        Assert.Equal(5, design.Events.Count);
        Assert.Contains(new EventBinding("EventsForm", "Load", "EventsForm_Load"), design.Events);
        Assert.Contains(new EventBinding("nameTextBox", "KeyDown", "nameTextBox_KeyDown"), design.Events);
    });

    [Fact]
    public Task Load_CrlfFile() => corpus.LoadAsync(Corpus.Source("EditorForm"), design =>
    {
        Assert.Equal("\r\n", design.Code.NewLine);
        MenuStrip menu = (MenuStrip)design.Find("menuStrip1")!;
        Assert.Same(menu, ((Form)design.Root).MainMenuStrip);
        ToolStripMenuItem file = (ToolStripMenuItem)menu.Items[0];
        Assert.Equal(4, file.DropDownItems.Count);
        Assert.Equal(Keys.Control | Keys.S, ((ToolStripMenuItem)design.Find("saveMenuItem")!).ShortcutKeys);
    });
}
