// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The grid's Property Pages, as Visual Studio's toolbar has it: offered for a component with its own editor of
///  its properties (a ComponentEditor; a DataGridView's is the designer's Columns editor); what the pages change is
///  written as the grid writes values, in one undo step.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class PropertyPagesTests : FormServerTests
{
    /// <summary>A component editor of the tests: a dialog of pages whose OK sets the label's Text.</summary>
    private sealed class TextPages : ComponentEditor
    {
        public override bool EditComponent(ITypeDescriptorContext? context, object component)
        {
            using Form pages = new() { Text = "Pages", FormBorderStyle = FormBorderStyle.FixedDialog, ClientSize = new System.Drawing.Size(240, 120), StartPosition = FormStartPosition.Manual };
            Button ok = new() { Name = "ok", Text = "OK", DialogResult = DialogResult.OK, Bounds = new System.Drawing.Rectangle(150, 80, 75, 25) };
            pages.Controls.Add(ok);
            pages.AcceptButton = ok;
            if (pages.ShowDialog() != DialogResult.OK)
            {
                return false;
            }

            ((Control)component).Text = "From the pages";
            return true;
        }
    }

    /// <summary>Gives one instance a component editor: a provider of that instance alone, seen by no other test.</summary>
    private sealed class PagesOfOne(TypeDescriptionProvider parent) : TypeDescriptionProvider(parent)
    {
        public override ICustomTypeDescriptor GetTypeDescriptor(Type objectType, object? instance) => new Descriptor(base.GetTypeDescriptor(objectType, instance)!);

        private sealed class Descriptor(ICustomTypeDescriptor parent) : CustomTypeDescriptor(parent)
        {
            public override object? GetEditor(Type editorBaseType) => editorBaseType == typeof(ComponentEditor) ? new TextPages() : base.GetEditor(editorBaseType);
        }
    }

    [Fact]
    public async Task AComponentEditor_IsOffered_AndWhatItChangesIsWritten()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement plain = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "titleLabel" } });
            Assert.False(plain.GetProperty("hasPropertyPages").GetBoolean());

            (object label, TypeDescriptionProvider provider) = await UiThread.Current.InvokeAsync(() =>
            {
                object component = _server.Documents.Find(documentId)!.File!.Design!.Find("titleLabel")!;
                PagesOfOne added = new(TypeDescriptor.GetProvider(component));
                TypeDescriptor.AddProvider(added, component);
                return (component, (TypeDescriptionProvider)added);
            });
            try
            {
                JsonElement list = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "titleLabel" } });
                Assert.True(list.GetProperty("hasPropertyPages").GetBoolean());

                // The pages' dialog is the editor's surface; its OK ends it, committed.
                JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "titleLabel" }, name = "(PropertyPages)" });
                Assert.True(opened.GetProperty("size").GetProperty("width").GetInt32() > 0);
                client.Notifications.Clear();
                UiThread.Current.Post(() => ((Button)Application.OpenForms.Cast<Form>().Last(f => f.Text == "Pages").Controls.Find("ok", true).Single()).PerformClick());
                Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
                Assert.Contains("this.titleLabel.Text = \"From the pages\";", Text(documentId), StringComparison.Ordinal);
            }
            finally
            {
                await UiThread.Current.InvokeAsync(() => TypeDescriptor.RemoveProvider(provider, label));
            }

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    [Fact]
    public async Task ADataGridView_HasPropertyPages_TheColumnsEditor()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.DataGridView", bounds = new { x = 20, y = 40, width = 200, height = 100 }, parentId = root });
            JsonElement list = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "dataGridView1" } });
            Assert.True(list.GetProperty("hasPropertyPages").GetBoolean());
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "dataGridView1" }, name = "(PropertyPages)" });
            Assert.True(opened.GetProperty("size").GetProperty("width").GetInt32() > 0);
            Assert.Equal("ok", await EditorControls.Part("ok").ContinueWith(_ => "ok"));
            client.Notifications.Clear();
            await CallAsync(client, "document/close", new { documentId = opened.GetProperty("editorDocumentId").GetInt32() });
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
        }
    }
}
