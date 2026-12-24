// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  "Add New Data Source...": the wizard's dialogs over the protocol, the files it writes, the build, and the form bound
///  to the result. The project has a SQLite database, northwind.db.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class DataSourceWizardTests : FormServerTests
{
    private protected override SampleProject CreateSample()
    {
        SampleProject sample = base.CreateSample();
        File.Copy(Path.Combine(SampleProject.RepoRoot, "tests", "Shared", "northwind.db"), Path.Combine(sample.Directory, "northwind.db"));
        return sample;
    }

    private static Task<T> OnUi<T>(Func<T> read) => UiThread.Current.InvokeAsync(read);

    /// <summary>Waits until something is so on the UI thread, where the dialogs' work ends.</summary>
    private static async Task UntilAsync(Func<bool> condition, string what, int seconds = 30)
    {
        for (int i = 0; i < seconds * 20; i++)
        {
            if (await OnUi(condition))
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"Timed out: {what}. {await OnUi(() => string.Join(" | ", Application.OpenForms.Cast<Form>().Select(f => $"{f.Text}: {Find<Label>(f, "status")?.Text}")))}");
    }

    private static T? Find<T>(Control parent, string name) where T : Control => parent.Controls.Find(name, searchAllChildren: true).OfType<T>().FirstOrDefault();

    private static T? Open<T>() where T : Form => Application.OpenForms.OfType<T>().LastOrDefault();

    /// <summary>Presses a button once the current event is over, as a click does: a dialog it opens runs its own loop.</summary>
    private static void Press(Form form, string button) => form.BeginInvoke(() => Find<Button>(form, button)!.PerformClick());

    private async Task<DataSourceWizardDialog> OpenWizardAsync(TestClient client, int documentId, string component)
    {
        await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { component }, name = DocumentHost.DataSourceWizardRow });
        await UntilAsync(() => Open<DataSourceWizardDialog>() is not null, "the wizard opens");
        return await OnUi(() => Open<DataSourceWizardDialog>()!);
    }

    private static async Task NextAsync(DataSourceWizardDialog wizard, string button = "next")
    {
        await UntilAsync(() => Find<Button>(wizard, button)!.Enabled, $"{button} on {await OnUi(() => wizard.Page.Title)}", seconds: 120);
        await OnUi(() => { Press(wizard, button); return true; });
    }

    /// <summary>Goes through the wizard with all tables of the project's database, up to the last page.</summary>
    private async Task<DataSourceWizardDialog> ToFinishAsync(TestClient client, int documentId, string component, int kind)
    {
        DataSourceWizardDialog wizard = await OpenWizardAsync(client, documentId, component);
        await OnUi(() => Find<ListBox>(wizard, "kinds")!.SelectedIndex = kind);
        await NextAsync(wizard);

        // The dialog starts on the database file of the project; OK connects.
        await UntilAsync(() => wizard.Page is ConnectionPage, "the connection page");
        await NextAsync(wizard, "newConnection");
        await UntilAsync(() => Open<ConnectionDialog>() is not null, "the connection dialog");
        await OnUi(() => { Press(Open<ConnectionDialog>()!, "ok"); return true; });
        await UntilAsync(() => Open<ConnectionDialog>() is null, "it connects", seconds: 180);
        await NextAsync(wizard);

        await UntilAsync(() => wizard.Page is TablesPage && Find<TreeView>(wizard, "tables")!.Nodes.Count == 2, "the tables", seconds: 60);
        Assert.False(await OnUi(() => Find<Button>(wizard, "next")!.Enabled));
        await OnUi(() => Find<TreeView>(wizard, "tables")!.Nodes["tables"]!.Checked = true);
        Assert.Equal("5 of 6 chosen", await OnUi(() => Find<Label>(wizard, "count")!.Text));
        await NextAsync(wizard);

        await UntilAsync(() => wizard.Page is FinishPage { IsComplete: true }, "the plan", seconds: 60);
        return wizard;
    }

    /// <summary>Waits for the build and the edit that follow the wizard; the edit changes the code file last.</summary>
    private async Task<string> CodeWithAsync(int documentId, string expected)
    {
        for (int i = 0; i < 1200; i++)
        {
            if (_server.Documents.Find(documentId)!.File!.CodeText is { } code && code.Contains(expected, StringComparison.Ordinal))
            {
                return code;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"The code file has no {expected}.");
    }

    [Fact]
    public async Task ATypedDataSet_IsPutOnTheForm_AndUsedAgain()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.DataGridView", bounds = new { x = 12, y = 260, width = 360, height = 100 } });
            string grid = added.GetProperty("componentId").GetString()!;
            DataSourceWizardDialog wizard = await ToFinishAsync(client, documentId, grid, kind: 2);
            await OnUi(() => Find<ComboBox>(wizard, "source")!.SelectedItem = "Customers");
            await NextAsync(wizard);
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Contains("customersTableAdapter.Fill(northwindDataSet.Customers);", await CodeWithAsync(documentId, "LoadCustomers"), StringComparison.Ordinal);
            string text = Text(documentId);
            Assert.Contains("this.customersBindingSource.DataMember = \"Customers\";", text, StringComparison.Ordinal);
            Assert.Contains("this.customersBindingSource.DataSource = this.northwindDataSet;", text, StringComparison.Ordinal);
            Assert.Contains($"this.{grid}.DataSource = this.customersBindingSource;", text, StringComparison.Ordinal);
            Assert.Contains(".DataPropertyName = \"CompanyName\";", text, StringComparison.Ordinal);
            Assert.Empty(_server.Documents.Find(documentId)!.DesignerFaults);

            // The DataSet is one of the project's sources now. Another table of it shares the DataSet on the form.
            wizard = await OpenWizardAsync(client, documentId, "customerComboBox");
            await NextAsync(wizard);
            await UntilAsync(() => wizard.Page is ProjectClassPage, "the classes");
            await OnUi(() =>
            {
                TreeView classes = Find<TreeView>(wizard, "classes")!;
                return classes.SelectedNode = classes.Nodes.Find("Corpus.Data.NorthwindDataSet.Orders", searchAllChildren: true).Single();
            });
            await NextAsync(wizard);
            string code = await CodeWithAsync(documentId, "LoadOrders");
            Assert.Contains("LoadCustomers();", code, StringComparison.Ordinal);
            Assert.Contains("ordersTableAdapter.Fill(northwindDataSet.Orders);", code, StringComparison.Ordinal);
            Assert.DoesNotContain("northwindDataSet1", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("this.customerComboBox.DataSource = this.ordersBindingSource;", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ADatabase_BecomesClasses_AndTheGridShowsOne()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.DataGridView", bounds = new { x = 12, y = 260, width = 360, height = 100 } });
            string grid = added.GetProperty("componentId").GetString()!;
            DataSourceWizardDialog wizard = await ToFinishAsync(client, documentId, grid, kind: 1);
            await OnUi(() => Find<ComboBox>(wizard, "source")!.SelectedItem = "Customer");
            Assert.False(File.Exists(Path.Combine(_sample.Directory, "App.config")));
            await NextAsync(wizard);

            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            string code = await CodeWithAsync(documentId, "LoadCustomers");
            string text = Text(documentId);
            Assert.Contains("this.customerBindingSource1.DataSource = typeof(Corpus.Data.Customer);", text, StringComparison.Ordinal);
            Assert.Contains($"this.{grid}.DataSource = this.customerBindingSource1;", text, StringComparison.Ordinal);
            Assert.Contains("this.Load += new System.EventHandler(this.BindingForm_Load);", text, StringComparison.Ordinal);
            Assert.Contains(".DataPropertyName = \"CompanyName\";", text, StringComparison.Ordinal);
            Assert.DoesNotContain(".DataPropertyName = \"Orders\";", text, StringComparison.Ordinal); // a list, no column
            Assert.Contains("customerBindingSource1.DataSource = _northwindContext.Customers.Local.ToBindingList();", code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AService_IsRead_AndTheGridShowsItsList()
    {
        string description = Path.Combine(_sample.Directory, "shop.yaml");
        await File.WriteAllTextAsync(description, """
            openapi: 3.0.1
            info: { title: Shop API, version: "1" }
            servers: [{ url: "https://localhost/api" }]
            paths:
              /items:
                get:
                  operationId: listItems
                  responses: { "200": { description: ok, content: { application/json: { schema: { type: array, items: { $ref: "#/components/schemas/Item" } } } } } }
            components:
              schemas:
                Item: { type: object, properties: { sku: { type: string }, price: { type: number } } }
            """);
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.DataGridView", bounds = new { x = 12, y = 260, width = 360, height = 100 } });
            string grid = added.GetProperty("componentId").GetString()!;
            DataSourceWizardDialog wizard = await OpenWizardAsync(client, documentId, grid);
            await OnUi(() => Find<ListBox>(wizard, "kinds")!.SelectedIndex = 3);
            await NextAsync(wizard);
            await UntilAsync(() => wizard.Page is ServicePage, "the service page");

            // Enter reads what is typed; the list is then chosen already.
            await OnUi(() => Find<TextBox>(wizard, "address")!.Text = "nowhere");
            Assert.Equal("read", await OnUi(() => ((Button)wizard.AcceptButton!).Name));
            await NextAsync(wizard, "read");
            await UntilAsync(() => Find<Label>(wizard, "message")!.Text.Contains("nowhere", StringComparison.Ordinal) || Find<Label>(wizard, "message")!.ForeColor != System.Drawing.SystemColors.GrayText, "what is wrong");
            await OnUi(() => Find<TextBox>(wizard, "address")!.Text = description);
            await NextAsync(wizard, "read");
            await UntilAsync(() => wizard.Page.IsComplete, "the description", seconds: 180);
            Assert.Equal(("https://localhost/api", "next"), await OnUi(() => (Find<TextBox>(wizard, "baseUrl")!.Text, ((Button)wizard.AcceptButton!).Name)));
            await NextAsync(wizard);
            await UntilAsync(() => wizard.Page is FinishPage { IsComplete: true }, "the plan", seconds: 60);
            await NextAsync(wizard);

            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            string code = await CodeWithAsync(documentId, "LoadListItems");
            Assert.Contains("var data = await ShopService.Client.ListItemsAsync();", code, StringComparison.Ordinal);
            string text = Text(documentId);
            Assert.Contains("this.itemBindingSource.DataSource = typeof(Corpus.Data.Item);", text, StringComparison.Ordinal);
            Assert.Contains($"this.{grid}.DataSource = this.itemBindingSource;", text, StringComparison.Ordinal);
            Assert.Contains(".DataPropertyName = \"Sku\";", text, StringComparison.Ordinal);
        }
    }

    /// <summary>A form whose design is in XAML gets the source, the columns and the Load event in its XAML.</summary>
    [Fact]
    public async Task AFormInXaml_IsBoundInItsXaml()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        Func<string, bool> hasLoader = DocumentHost.HasLoader;
        await using (client)
        {
            try
            {
                DocumentHost.HasLoader = _ => true;
                await CallAsync(client, "command/invoke", new { documentId, commandId = DocumentHost.ConvertToXamlCommand });
            }
            finally
            {
                DocumentHost.HasLoader = hasLoader;
            }

            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            string code = file.Text;
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.DataGridView", bounds = new { x = 12, y = 260, width = 360, height = 100 } });
            string grid = added.GetProperty("componentId").GetString()!;
            DataSourceWizardDialog wizard = await ToFinishAsync(client, documentId, grid, kind: 1);
            await OnUi(() => Find<ComboBox>(wizard, "source")!.SelectedItem = "Customer");
            await NextAsync(wizard);
            await CodeWithAsync(documentId, "LoadCustomers");
            string xaml = file.XamlText!;
            Assert.Contains("<BindingSource x:Name=\"customerBindingSource1\"", xaml, StringComparison.Ordinal);
            Assert.Contains("DataSource=\"{x:Reference customerBindingSource1}\"", xaml, StringComparison.Ordinal);
            Assert.Contains("DataPropertyName=\"CompanyName\"", xaml, StringComparison.Ordinal);
            Assert.Contains("Load=\"BindingForm_Load\"", xaml, StringComparison.Ordinal);
            Assert.DoesNotContain("customerBindingSource1.", file.Text, StringComparison.Ordinal);
            Assert.Contains("XamlLoader.Load", code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AProjectClass_IsBound_AndCancelChangesNothing()
    {
        (TestClient client, int documentId, _) = await OpenAsync("BindingForm");
        await using (client)
        {
            string before = Text(documentId);
            DataSourceWizardDialog wizard = await OpenWizardAsync(client, documentId, "customerComboBox");
            await OnUi(() => { Press(wizard, "cancel"); return true; });
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Equal(before, Text(documentId));

            wizard = await OpenWizardAsync(client, documentId, "customerComboBox");
            await NextAsync(wizard);
            await UntilAsync(() => wizard.Page is ProjectClassPage, "the classes");
            await OnUi(() =>
            {
                TreeView classes = Find<TreeView>(wizard, "classes")!;
                return classes.SelectedNode = classes.Nodes.Find("Corpus.Customer", searchAllChildren: true).Single();
            });
            await NextAsync(wizard);
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Contains("this.customerBindingSource1.DataSource = typeof(Corpus.Customer);", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AConnectionThatFails_KeepsTheDialog_WithItsFocus()
    {
        await UiThread.Current.InvokeAsync(() => { });
        string directory = Directory.CreateTempSubdirectory("designer-wizard-").FullName;
        string file = Path.Combine(directory, "text.db");
        await File.WriteAllTextAsync(file, "This is not a database, only text that is long enough.");
        WinFormsNT.Designer.DataSources.DatabaseClient database = new(new(Path.Combine(Path.GetTempPath(), "designer-data-tools-tests")), 10, directory);
        ConnectionDialog dialog = await OnUi(() =>
        {
            ConnectionDialog created = new(database, directory, dark: false);
            created.Show();
            Find<Button>(created, "ok")!.Focus();
            Find<Button>(created, "ok")!.PerformClick();
            return created;
        });
        try
        {
            await UntilAsync(() => Find<Label>(dialog, "status")!.Text.Contains("not a database", StringComparison.Ordinal), "the database's message", seconds: 120);
            Assert.True(await OnUi(() => dialog.Visible && dialog.Connection is null && dialog.ActiveControl!.Name == "ok"));
        }
        finally
        {
            await UiThread.Current.InvokeAsync(dialog.Dispose);
            Directory.Delete(directory, recursive: true);
        }
    }
}
