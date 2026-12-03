// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  (ApplicationSettings), as a property grid has it: a property bound to a setting of the project's
///  Settings.settings is written as Visual Studio writes it, a binding to <c>Properties.Settings.Default</c> with
///  <c>OnPropertyChanged</c> and the property set from the setting, and such a form, written by Visual Studio, loads and
///  keeps both statements.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class ApplicationSettingsTests : FormServerTests
{
    private const string Binding = "this.userTextBox.DataBindings.Add(new System.Windows.Forms.Binding(\"Text\", global::Corpus.Properties.Settings.Default, \"UserName\", true, System.Windows.Forms.DataSourceUpdateMode.OnPropertyChanged));";
    private const string Assignment = "this.userTextBox.Text = global::Corpus.Properties.Settings.Default.UserName;";

    [Fact]
    public async Task AFormBoundToASetting_Loads_AndAnEditKeepsTheBindingAndTheAssignment()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SettingsBoundForm");
        await using (client)
        {
            string original = Text(documentId);
            Assert.Contains(Binding, original, StringComparison.Ordinal);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "userTextBox" }, name = "Location", value = "20, 12" });
            string text = Text(documentId);
            Assert.Contains("this.userTextBox.Location = new System.Drawing.Point(20, 12);", text, StringComparison.Ordinal);
            Assert.Contains(Binding, text, StringComparison.Ordinal);
            Assert.Contains(Assignment, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheGrid_ShowsApplicationSettings_WithTheBoundProperty()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SettingsBoundForm");
        await using (client)
        {
            JsonElement list = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "userTextBox" } });
            JsonElement settings = list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "(ApplicationSettings)");
            Assert.Equal("Data", settings.GetProperty("category").GetString());
            JsonElement[] children = [.. settings.GetProperty("children").EnumerateArray()];
            JsonElement binding = children.Single(c => c.GetProperty("name").GetString() == "(ApplicationSettings).(PropertyBinding)");
            Assert.Equal("modal", binding.GetProperty("editor").GetString());
            JsonElement text = children.Single(c => c.GetProperty("name").GetString() == "(ApplicationSettings).Text");
            Assert.Equal("UserName", text.GetProperty("valueText").GetString());
            Assert.Equal(["(none)", "UserName", "(New...)"], text.GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()));
        }
    }

    /// <summary>
    ///  In the grid, "(none)" unbinds: the binding goes and Text keeps the value it shows (the setting's), written as a
    ///  value; the setting chosen again binds it as Visual Studio writes it: the same two statements as before.
    /// </summary>
    [Fact]
    public async Task ARowOfApplicationSettings_UnbindsAndBindsAgain()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SettingsBoundForm");
        await using (client)
        {
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "userTextBox" }, name = "(ApplicationSettings).Text", value = "(none)" });
            string unbound = Text(documentId);
            Assert.DoesNotContain("Settings.Default", unbound, StringComparison.Ordinal);
            Assert.Contains("this.userTextBox.Text = \"guest\";", unbound, StringComparison.Ordinal);

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "userTextBox" }, name = "(ApplicationSettings).Text", value = "UserName" });
            string bound = Text(documentId);
            Assert.Contains(Binding, bound, StringComparison.Ordinal);
            Assert.Contains(Assignment, bound, StringComparison.Ordinal);
            Assert.DoesNotContain("this.userTextBox.Text = \"guest\";", bound, StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  (PropertyBinding)'s "…": the Application Settings dialog. Text unbound, ForeColor bound to a setting made with
    ///  (New...), and OK: one undo step writes both, and the new setting goes to Settings.settings and its class.
    /// </summary>
    [Fact]
    public async Task TheApplicationSettingsDialog_UnbindsBindsAndCreatesASetting()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SettingsBoundForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "userTextBox" }, name = "(ApplicationSettings).(PropertyBinding)" });
            Assert.True(opened.GetProperty("size").GetProperty("width").GetInt32() > 0);
            Assert.Equal("Application Settings for 'userTextBox'", await UiThread.Current.InvokeAsync(() => Dialog("Application Settings").Text));

            // Text: "(none)". ForeColor: "(New...)", whose dialog (shown over this one) makes the setting UserColor.
            await UiThread.Current.InvokeAsync(() => Combo(Dialog("Application Settings"), "settingText").SelectedItem = "(none)");
            UiThread.Current.Post(() => Combo(Dialog("Application Settings"), "settingForeColor").SelectedItem = "(New...)");
            Form? created = null;
            for (int i = 0; i < 200 && created is null; i++)
            {
                await Task.Delay(25);
                created = await UiThread.Current.InvokeAsync(() => Application.OpenForms.Cast<Form>().LastOrDefault(f => f.Text == "New Application Setting" && !f.IsDisposed));
            }

            Assert.NotNull(created);
            await UiThread.Current.InvokeAsync(() =>
            {
                ((TextBox)created!.Controls.Find("name", true).Single()).Text = "UserColor";
                ((Button)created.Controls.Find("ok", true).Single()).PerformClick();
            });
            await Task.Delay(200);
            Assert.Equal("UserColor", await UiThread.Current.InvokeAsync(() => (string)Combo(Dialog("Application Settings"), "settingForeColor").SelectedItem!));

            client.Notifications.Clear();
            UiThread.Current.Post(() => ((Button)Dialog("Application Settings").Controls.Find("ok", true).Single()).PerformClick());
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());

            string text = Text(documentId);
            Assert.DoesNotContain(Binding, text, StringComparison.Ordinal);
            Assert.Contains("this.userTextBox.Text = \"guest\";", text, StringComparison.Ordinal);
            Assert.Contains("this.userTextBox.DataBindings.Add(new System.Windows.Forms.Binding(\"ForeColor\", global::Corpus.Properties.Settings.Default, \"UserColor\", true, System.Windows.Forms.DataSourceUpdateMode.OnPropertyChanged));", text, StringComparison.Ordinal);
            Assert.Contains("this.userTextBox.ForeColor = global::Corpus.Properties.Settings.Default.UserColor;", text, StringComparison.Ordinal);

            Documents.DesignerFile file = _server.Documents.Find(documentId)!.File!;
            string settings = file.ProjectText(Path.Combine(_sample.Directory, "Properties", "Settings.settings"))!;
            Assert.Contains("<Setting Name=\"UserColor\" Type=\"System.Drawing.Color\" Scope=\"User\">", settings, StringComparison.Ordinal);
            Assert.Contains("<Setting Name=\"UserName\"", settings, StringComparison.Ordinal);
            string code = file.ProjectText(Path.Combine(_sample.Directory, "Properties", "Settings.Designer.cs"))!;
            Assert.Contains("public global::System.Drawing.Color UserColor {", code, StringComparison.Ordinal);
            Assert.Contains("return ((global::System.Drawing.Color)(this[\"UserColor\"]));", code, StringComparison.Ordinal);
            Assert.Contains("public string UserName {", code, StringComparison.Ordinal);

            // One undo: the form and both settings files as they were.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.DoesNotContain("UserColor", file.ProjectText(Path.Combine(_sample.Directory, "Properties", "Settings.settings"))!, StringComparison.Ordinal);
        }

        static Form Dialog(string title) => Application.OpenForms.Cast<Form>().Last(f => f.Modal && !f.IsDisposed && f.Text.StartsWith(title, StringComparison.Ordinal));
        static ComboBox Combo(Form form, string name) => (ComboBox)form.Controls.Find(name, true).Single();
    }
}
