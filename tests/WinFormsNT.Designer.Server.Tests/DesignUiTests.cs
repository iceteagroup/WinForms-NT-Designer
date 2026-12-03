// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The design's <c>IUIService</c> as a vendor's code meets it (D-310 and its review), with samples/ThirdPartyControl
///  changed in the test's copy: the dial's smart tag gets methods that use the service as an existing designer
///  does, and the dial a property whose <c>UITypeEditor</c> looks for the service. A designer's messages and
///  errors are reported as problems of the document and its change is written; what cannot be done from inside a
///  callback fails as any failing designer does; an editor finds no such service and works as it did before.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class DesignUiTests : FormServerTests
{
    private int _errorId = 9800;

    private protected override SampleProject CreateSample()
    {
        SampleProject sample = SampleProject.Copy("ThirdPartyControl", Path.Combine("App", "App.csproj"), typeof(WinFormsNT.Design.ComponentDesigner).Assembly.Location);

        // The dial's smart tag: Announce changes the dial and says so; Ask shows a dialog of its own.
        string actions = Path.Combine(sample.Directory, "Vendor.Gauges.Design", "DialActions.cs");
        string source = File.ReadAllText(actions);
        const string Reset = "        public void Reset() => SetProperty(nameof(Dial.Value), 0);";
        const string ResetItem = "            new DesignerActionMethodItem(nameof(Reset), \"Reset to zero\"),";
        Assert.Contains(Reset, source, StringComparison.Ordinal);
        Assert.Contains(ResetItem, source, StringComparison.Ordinal);
        File.WriteAllText(actions, source
            .Replace(Reset, Reset + """


                    private System.Windows.Forms.Design.IUIService Ui => (System.Windows.Forms.Design.IUIService)GetService(typeof(System.Windows.Forms.Design.IUIService))!;

                    public void Announce()
                    {
                        SetProperty(nameof(Dial.Value), 5);
                        System.Windows.Forms.Design.IUIService ui = Ui;
                        ui.ShowMessage("The dial was set to five.", "Dial");
                        ui.ShowError("The dial has no needle.");
                        if (ui.CanShowComponentEditor(Component) || ui.ShowComponentEditor(Component, (System.Windows.Forms.IWin32Window)Component)
                            || !(ui.Styles["DialogFont"] is System.Drawing.Font) || !(ui.Styles["HighlightColor"] is System.Drawing.Color))
                        {
                            throw new System.InvalidOperationException("The service did not answer as expected.");
                        }
                    }

                    public void Ask()
                    {
                        SetProperty(nameof(Dial.Value), 7);
                        using System.Windows.Forms.Form form = new System.Windows.Forms.Form();
                        Ui.ShowDialog(form);
                    }
            """, StringComparison.Ordinal)
            .Replace(ResetItem, ResetItem + "\n            new DesignerActionMethodItem(nameof(Announce), \"Announce\"),\n            new DesignerActionMethodItem(nameof(Ask), \"Ask\"),", StringComparison.Ordinal));

        // The dial's Probe: its editor says whether it was given an IUIService, by its provider or by its context.
        string dial = Path.Combine(sample.Directory, "Vendor.Gauges", "Dial.cs");
        source = File.ReadAllText(dial);
        const string Accent = "        /// <summary>The dial's color.";
        Assert.Contains(Accent, source, StringComparison.Ordinal);
        File.WriteAllText(dial, source.Replace(Accent, """
                    [Editor(typeof(ProbeEditor), typeof(System.Drawing.Design.UITypeEditor))]
                    [DefaultValue("")]
                    public string Probe { get; set; } = "";


            """ + Accent, StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(sample.Directory, "Vendor.Gauges", "ProbeEditor.cs"), """
            using System;
            using System.ComponentModel;
            using System.Drawing;
            using System.Drawing.Design;
            using System.Windows.Forms;
            using System.Windows.Forms.Design;

            namespace Vendor.Gauges
            {
                /// <summary>A drop-down editor as one written before the service existed: it asks for the UI service before it shows anything.</summary>
                public class ProbeEditor : UITypeEditor
                {
                    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context) => UITypeEditorEditStyle.DropDown;

                    public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
                    {
                        object ui = provider.GetService(typeof(IUIService)) ?? context.GetService(typeof(IUIService));
                        IWindowsFormsEditorService service = (IWindowsFormsEditorService)provider.GetService(typeof(IWindowsFormsEditorService));
                        Button close = new Button { Text = "Close", Size = new Size(120, 30) };
                        close.Click += (sender, e) => service.CloseDropDown();
                        service.DropDownControl(close);
                        return ui is null ? "no service" : "service";
                    }
                }
            }
            """);
        return sample;
    }

    private static IEnumerable<(string Severity, string Message)> Said(TestClient client)
        => client.Notifications.Where(n => n.GetProperty("method").GetString() == "diagnostics/update").TakeLast(1)
            .SelectMany(n => Params(n).GetProperty("diagnostics").EnumerateArray())
            .Where(d => d.GetProperty("code").GetString() == "WFD6002")
            .Select(d => (d.GetProperty("severity").GetString()!, d.GetProperty("message").GetString()!));

    private async Task<string> ActionAsync(TestClient client, int documentId, string name)
        => (await CallAsync(client, "action/list", new { documentId, componentId = "dial1" })).GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("displayName").GetString() == name).GetProperty("id").GetString()!;

    /// <summary>
    ///  A vendor's smart-tag method that changes its control and shows a message and an error: the change is written
    ///  (one undo step), the request succeeds, and what it said is reported as problems of the document, after the
    ///  reload its change caused. The service answers the rest of what the method asks without failing it.
    /// </summary>
    [Fact]
    public async Task AVendorsDesigner_ShowsMessagesAndErrors_AndItsChangeIsWritten()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            client.Notifications.Clear();
            await CallAsync(client, "action/invoke", new { documentId, componentId = "dial1", actionId = await ActionAsync(client, documentId, "Announce") });
            Assert.Contains("this.dial1.Value = 5;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal([("info", "Dial: The dial was set to five."), ("warning", "The dial has no needle.")], Said(client));
            Assert.DoesNotContain(client.Notifications.SelectMany(n => n.GetProperty("method").GetString() == "diagnostics/update" ? Params(n).GetProperty("diagnostics").EnumerateArray() : []),
                d => d.GetProperty("code").GetString() == "WFD6001");

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A dialog cannot be shown from inside a callback: the call is refused, which is the designer's failure as any
    ///  other (WFD6001, with the reason); nothing of the method's change is written, and the session goes on.
    /// </summary>
    [Fact]
    public async Task AVendorsDesigner_ThatShowsADialog_FailsAsAFailingDesignerDoes()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            string actionId = await ActionAsync(client, documentId, "Ask");
            client.Notifications.Clear();
            JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++_errorId, method = "action/invoke", @params = new { documentId, componentId = "dial1", actionId } }));
            Assert.True(response.TryGetProperty("error", out _), $"The action was not refused: {response}");
            Assert.Equal(original, Text(documentId));
            string fault = client.Notifications.Where(n => n.GetProperty("method").GetString() == "diagnostics/update").SelectMany(n => Params(n).GetProperty("diagnostics").EnumerateArray())
                .Last(d => d.GetProperty("code").GetString() == "WFD6001").GetProperty("message").GetString()!;
            Assert.Contains("IUIService.ShowDialog is not supported by this designer: a dialog shown from inside a designer's callback would reach no user.", fault, StringComparison.Ordinal);

            // The session goes on: the dial is as it was and can still be changed.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "dial1" }, name = "Value", value = 9 });
            Assert.Contains("this.dial1.Value = 9;", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  An editor is not given the design's IUIService, by its provider or by its descriptor context: an existing one
    ///  then shows its dialogs and messages itself, as it did before the design had the service.
    /// </summary>
    [Fact]
    public async Task AVendorsEditor_FindsNoUiService_AndWorksAsBefore()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "dial1" }, name = "Probe" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            object modifiers = new { ctrl = false, shift = false, alt = false, meta = false };
            foreach (string kind in new[] { "down", "up" })
            {
                await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = 60, y = 15 }, button = "left", modifiers, clickCount = 1 });
            }

            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Contains("this.dial1.Probe = \"no service\";", Text(documentId), StringComparison.Ordinal);
        }
    }
}
