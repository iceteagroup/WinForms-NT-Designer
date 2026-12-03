// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Design;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Input adorners, with the vendor's designers of samples/ThirdPartyControl: the dial's
///  rim handle (dragged), its button (clicked, with a menu), the deck's buttons (offered while something inside it is
///  selected; one standing for each of its dials) and the fragile control's button, whose callback throws. They arrive
///  with the glyphs, and each interaction is written as one undo step, or not at all when it changed nothing.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class AdornerTests : FormServerTests
{
    private int _errorId = 9000;

    private protected override SampleProject CreateSample()
        => SampleProject.Copy("ThirdPartyControl", Path.Combine("App", "App.csproj"), typeof(ComponentDesigner).Assembly.Location);

    /// <summary>Calls, and returns the notifications the call sent (all of them arrive before its answer).</summary>
    private async Task<List<JsonElement>> NotifiedAsync(TestClient client, string method, object parameters)
    {
        client.Notifications.Clear();
        await CallAsync(client, method, parameters);
        return [.. client.Notifications];
    }

    private async Task<(JsonElement Error, List<JsonElement> Notifications)> RefusedAsync(TestClient client, string method, object parameters)
    {
        client.Notifications.Clear();
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++_errorId, method, @params = parameters }));
        Assert.True(response.TryGetProperty("error", out JsonElement error), $"{method} was not refused: {response}");
        return (error, [.. client.Notifications]);
    }

    private static bool Has(IEnumerable<JsonElement> notifications, string method) => notifications.Any(n => n.GetProperty("method").GetString() == method);

    private static JsonElement Last(IEnumerable<JsonElement> notifications, string method) => Params(notifications.Last(n => n.GetProperty("method").GetString() == method));

    /// <summary>The adorners of the last <c>glyphs/update</c> among the notifications, by id (the member is absent when there are none).</summary>
    private static Dictionary<string, JsonElement> Adorners(IEnumerable<JsonElement> notifications)
        => Last(notifications, "glyphs/update").TryGetProperty("adorners", out JsonElement adorners) ? adorners.EnumerateArray().ToDictionary(a => a.GetProperty("id").GetString()!) : [];

    private Task<List<JsonElement>> SelectedAsync(TestClient client, int documentId, params string[] ids) => NotifiedAsync(client, "selection/set", new { documentId, componentIds = ids });

    private static (double X, double Y, double W, double H) Border(IEnumerable<JsonElement> notifications, string id)
        => Rect(Last(notifications, "glyphs/update").GetProperty("glyphs").EnumerateArray().First(g => g.GetProperty("id").GetString() == id + ":border"));

    [Fact]
    public async Task ADesignersAdorners_ArriveWithTheGlyphs_ByTheirScope()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            // The root selected: only what is always offered (the fragile control's button).
            Dictionary<string, JsonElement> adorners = Adorners(await SelectedAsync(client, documentId, root));
            JsonElement always = Assert.Single(adorners).Value;
            Assert.Equal(("fragile1:break", "fragile1", "click", "button", "pointer"),
                (always.GetProperty("id").GetString(), always.GetProperty("componentId").GetString(), always.GetProperty("kind").GetString(), always.GetProperty("look").GetString(), always.GetProperty("cursor").GetString()));
            Assert.Equal("collapse", always.GetProperty("click").GetProperty("icon").GetString());
            Assert.True(always.GetProperty("hasMenu").GetBoolean());
            Assert.False(always.TryGetProperty("toolTip", out _));

            // The dial selected: its handle where the value's arc ends (25: three o'clock) and its button under it.
            List<JsonElement> notified = await SelectedAsync(client, documentId, "dial1");
            adorners = Adorners(notified);
            Assert.Equal(["dial1:half", "dial1:rim", "fragile1:break"], adorners.Keys.Order(StringComparer.Ordinal));
            (double x, double y, _, _) = Border(notified, "dial1");

            JsonElement rim = adorners["dial1:rim"];
            Assert.Equal(("dial1", "drag", "box", "move"), (rim.GetProperty("componentId").GetString(), rim.GetProperty("kind").GetString(), rim.GetProperty("look").GetString(), rim.GetProperty("cursor").GetString()));
            Assert.Equal((x + 55, y + 27, 10, 10), Rect(rim));
            Assert.Equal(("both", -64, 64), (rim.GetProperty("drag").GetProperty("axis").GetString(), rim.GetProperty("drag").GetProperty("min").GetDouble(), rim.GetProperty("drag").GetProperty("max").GetDouble()));
            Assert.Equal("Drag around the dial to set its value", rim.GetProperty("toolTip").GetString());
            Assert.False(rim.GetProperty("hasMenu").GetBoolean());
            Assert.False(rim.TryGetProperty("click", out _));

            // The button lies outside its control, under it.
            JsonElement half = adorners["dial1:half"];
            Assert.Equal(("click", "button", "50", "none"), (half.GetProperty("kind").GetString(), half.GetProperty("look").GetString(), half.GetProperty("click").GetProperty("text").GetString(), half.GetProperty("click").GetProperty("icon").GetString()));
            Assert.Equal((x, y + 68, 40, 18), Rect(half));
            Assert.True(half.GetProperty("hasMenu").GetBoolean());
            Assert.False(half.TryGetProperty("drag", out _));
        }
    }

    [Fact]
    public async Task ADrag_WritesItsChange_AndOneUndoRestoresTheFile()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            List<JsonElement> selected = await SelectedAsync(client, documentId, "dial1");
            (double x, double y, _, _) = Border(selected, "dial1");

            // From three o'clock to six o'clock: half of the dial.
            List<JsonElement> notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "dial1:rim", delta = new { x = -28, y = 28 } });
            await AssertGoldenAsync("Adorner_DialDrag", documentId);
            Assert.Contains("this.dial1.Value = 50;", Text(documentId), StringComparison.Ordinal);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");

            // The adorners are sent again: the handle is where the new value's arc ends.
            Assert.Equal((x + 27, y + 55, 10, 10), Rect(Adorners(notified)["dial1:rim"]));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            JsonElement states = await CallAsync(client, "command/status", new { documentId });
            Assert.False(states.GetProperty("states").EnumerateArray().First(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean());
        }
    }

    [Fact]
    public async Task ADrag_IsClampedToTheAdornersLimits_AndRounded()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            await SelectedAsync(client, documentId, "dial1");

            // Beyond the minimum (-64): dropped at (-64, 56) from the handle, which is 59; unclamped it would be 73.
            await CallAsync(client, "adorner/drag", new { documentId, adornerId = "dial1:rim", delta = new { x = -500.4, y = 56.2 } });
            Assert.Contains("this.dial1.Value = 59;", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ADragsDelta_FollowsTheAxisAndTheLimits()
    {
        static DragAdorner Drag(DragAxis axis, int? min = null, int? max = null) => new("x", Rectangle.Empty, axis, _ => { }) { Minimum = min, Maximum = max };
        Assert.Equal(new Point(7, 0), DocumentHost.Clamp(Drag(DragAxis.Horizontal), new DesignPoint(6.6, 9)));
        Assert.Equal(new Point(0, -9), DocumentHost.Clamp(Drag(DragAxis.Vertical), new DesignPoint(6.6, -9.2)));
        Assert.Equal(new Point(4, -3), DocumentHost.Clamp(Drag(DragAxis.Both, -3, 4), new DesignPoint(60, -90)));
        Assert.Equal(new Point(-20, 0), DocumentHost.Clamp(Drag(DragAxis.Horizontal, max: 4), new DesignPoint(-20, 0)));
        Assert.Equal(new Point(int.MaxValue, 0), DocumentHost.Clamp(Drag(DragAxis.Horizontal), new DesignPoint(1e300, 0)));
    }

    [Fact]
    public async Task ACallbackThatChangesNothing_WritesNothing_AndAddsNoUndoStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "dial1");

            // Dropped where it was: the same value.
            List<JsonElement> notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "dial1:rim", delta = new { x = 0, y = 0 } });
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.False(Has(notified, "document/dirtyChanged"));
            Assert.Equal(original, Text(documentId));

            // The adorners are sent again all the same (a callback may change what is shown without changing the design).
            Assert.Contains("dial1:rim", Adorners(notified).Keys);
            Assert.False(Last(notified, "commands/changed").GetProperty("states").EnumerateArray().First(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean());
        }
    }

    [Fact]
    public async Task AClick_RunsItsCallback_AsOneUndoStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "dial1");
            await CallAsync(client, "adorner/click", new { documentId, adornerId = "dial1:half" });
            Assert.Contains("this.dial1.Value = 50;", Text(documentId), StringComparison.Ordinal);

            // Again: already 50, nothing to write.
            Assert.False(Has(await NotifiedAsync(client, "adorner/click", new { documentId, adornerId = "dial1:half" }), "document/sourceChanged"));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    [Fact]
    public async Task AnAdornersMenu_IsListed_AndItsItemsRun()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "dial1");
            JsonElement[] items = [.. (await CallAsync(client, "adorner/menu", new { documentId, adornerId = "dial1:half" })).GetProperty("items").EnumerateArray()];
            // An item's id: its place, and a hash of the texts on the way to it.
            string[] ids = [.. items.Select(i => i.GetProperty("id").GetString()!)];
            Assert.All(ids.Select((id, i) => (id, i)), x => Assert.Matches($"^{x.i}~[0-9a-f]{{8}}$", x.id));
            Assert.Equal(["Empty", "Full", "", "Select"], items.Select(i => i.GetProperty("label").GetString()));
            Assert.Equal([true, true, false, true], items.Select(i => i.GetProperty("enabled").GetBoolean()));
            Assert.Equal([false, false, true, false], items.Select(i => i.GetProperty("separator").GetBoolean()));
            Assert.All(items, i => Assert.False(i.GetProperty("checked").GetBoolean()));
            Assert.False(items[0].TryGetProperty("items", out _));
            JsonElement sub = Assert.Single(items[3].GetProperty("items").EnumerateArray());
            Assert.Equal("Container", sub.GetProperty("label").GetString());
            string container = sub.GetProperty("id").GetString()!;
            Assert.Matches("^3\\.0~[0-9a-f]{8}$", container);

            // An adorner without a menu has an empty one.
            Assert.Empty((await CallAsync(client, "adorner/menu", new { documentId, adornerId = "dial1:rim" })).GetProperty("items").EnumerateArray());

            // Full: one undo step; the menu then shows it checked.
            await CallAsync(client, "adorner/menuInvoke", new { documentId, adornerId = "dial1:half", itemId = ids[1] });
            Assert.Contains("this.dial1.Value = 100;", Text(documentId), StringComparison.Ordinal);
            items = [.. (await CallAsync(client, "adorner/menu", new { documentId, adornerId = "dial1:half" })).GetProperty("items").EnumerateArray()];
            Assert.True(items[1].GetProperty("checked").GetBoolean());
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // What cannot be run is refused: a separator, an item that only opens its sub-menu.
            foreach (string itemId in new[] { ids[2], ids[3] })
            {
                (JsonElement error, List<JsonElement> none) = await RefusedAsync(client, "adorner/menuInvoke", new { documentId, adornerId = "dial1:half", itemId });
                Assert.Equal(RpcErrorCodes.InvalidParams, error.GetProperty("code").GetInt32());
                Assert.DoesNotContain("stale", error.GetProperty("message").GetString(), StringComparison.Ordinal);
                Assert.False(Has(none, "glyphs/update"));
            }

            // An id that is not of this menu (no such place, or a place whose texts are others) is stale: the menu the
            // client has is not the adorner's, and the adorners are sent again.
            foreach (string itemId in new[] { "9", "1", "3.4~00000000", "x", "", ids[1].Replace("1~", "0~", StringComparison.Ordinal), container.Replace("3.0~", "3~", StringComparison.Ordinal) })
            {
                (JsonElement error, List<JsonElement> again) = await RefusedAsync(client, "adorner/menuInvoke", new { documentId, adornerId = "dial1:half", itemId });
                Assert.Equal(RpcErrorCodes.InvalidParams, error.GetProperty("code").GetInt32());
                Assert.Contains("stale", error.GetProperty("message").GetString(), StringComparison.Ordinal);
                Assert.True(Has(again, "glyphs/update"));
            }

            Assert.Equal(original, Text(documentId));

            // Empty at zero is disabled: refused too.
            await CallAsync(client, "adorner/menuInvoke", new { documentId, adornerId = "dial1:half", itemId = ids[0] });
            Assert.DoesNotContain("this.dial1.Value", Text(documentId), StringComparison.Ordinal);
            items = [.. (await CallAsync(client, "adorner/menu", new { documentId, adornerId = "dial1:half" })).GetProperty("items").EnumerateArray()];
            Assert.False(items[0].GetProperty("enabled").GetBoolean());
            Assert.Equal(RpcErrorCodes.InvalidParams, (await RefusedAsync(client, "adorner/menuInvoke", new { documentId, adornerId = "dial1:half", itemId = ids[0] })).Error.GetProperty("code").GetInt32());

            // An item of the sub-menu sets the selection (the selection service): nothing is written, the client is told.
            string before = Text(documentId);
            List<JsonElement> notified = await NotifiedAsync(client, "adorner/menuInvoke", new { documentId, adornerId = "dial1:half", itemId = container });
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.Equal(before, Text(documentId));
            Assert.Equal([root], Last(notified, "selection/changed").GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));
            Assert.DoesNotContain("dial1:half", Adorners(notified).Keys);
        }
    }

    [Fact]
    public async Task AStaleOrMismatchedAdorner_IsRefused_AndTheAdornersAreSentAgain()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "dial1");
            (string Method, object Parameters)[] stale =
            [
                ("adorner/click", new { documentId, adornerId = "dial1:nope" }),
                ("adorner/drag", new { documentId, adornerId = "nobody:rim", delta = new { x = 1, y = 0 } }),
                ("adorner/menu", new { documentId, adornerId = "dial1:nope" }),
                ("adorner/menuInvoke", new { documentId, adornerId = "dial1:nope", itemId = "0~00000000" }),
            ];
            foreach ((string method, object parameters) in stale)
            {
                (JsonElement error, List<JsonElement> notified) = await RefusedAsync(client, method, parameters);
                Assert.Equal(RpcErrorCodes.InvalidParams, error.GetProperty("code").GetInt32());
                Assert.Contains("stale", error.GetProperty("message").GetString(), StringComparison.Ordinal);
                Assert.Contains("dial1:rim", Adorners(notified).Keys);
            }

            // The wrong gesture for its kind: refused, nothing sent again (the adorner is not stale).
            (JsonElement mismatch, List<JsonElement> none) = await RefusedAsync(client, "adorner/click", new { documentId, adornerId = "dial1:rim" });
            Assert.Equal(RpcErrorCodes.InvalidParams, mismatch.GetProperty("code").GetInt32());
            Assert.False(Has(none, "glyphs/update"));
            Assert.Equal(RpcErrorCodes.InvalidParams, (await RefusedAsync(client, "adorner/drag", new { documentId, adornerId = "dial1:half", delta = new { x = 1, y = 0 } })).Error.GetProperty("code").GetInt32());

            // No longer offered (the dial is not selected any more): stale.
            await SelectedAsync(client, documentId, root);
            Assert.Contains("stale", (await RefusedAsync(client, "adorner/click", new { documentId, adornerId = "dial1:half" })).Error.GetProperty("message").GetString(), StringComparison.Ordinal);
            Assert.Equal(original, Text(documentId));

            // A text entry for it is stale the same way (text entries: TextEntryTests).
            (JsonElement text, List<JsonElement> sentAgain) = await RefusedAsync(client, "adorner/text", new { documentId, adornerId = "dial1:half", text = "a", key = "enter" });
            Assert.Equal(RpcErrorCodes.InvalidParams, text.GetProperty("code").GetInt32());
            Assert.Contains("stale", text.GetProperty("message").GetString(), StringComparison.Ordinal);
            Assert.True(Has(sentAgain, "glyphs/update"));
        }
    }

    [Fact]
    public async Task NoAdorners_WhileTheTabOrderIsShown_OrOnALockedControl()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            Assert.Equal(3, Adorners(await SelectedAsync(client, documentId, "dial1")).Count);

            // The tab order: none, and the member is absent; what was offered before is stale.
            List<JsonElement> notified = await NotifiedAsync(client, "command/invoke", new { documentId, commandId = "view.tabOrder" });
            Assert.False(Last(notified, "glyphs/update").TryGetProperty("adorners", out _));
            Assert.Equal(RpcErrorCodes.InvalidParams, (await RefusedAsync(client, "adorner/click", new { documentId, adornerId = "dial1:half" })).Error.GetProperty("code").GetInt32());
            Assert.Equal(3, Adorners(await NotifiedAsync(client, "command/invoke", new { documentId, commandId = "view.tabOrder" })).Count);

            // Lock Controls locks every control: none, those always offered included.
            notified = await NotifiedAsync(client, "command/invoke", new { documentId, commandId = "format.lockControls" });
            Assert.Empty(Adorners(notified));
            Assert.Equal(3, Adorners(await NotifiedAsync(client, "command/invoke", new { documentId, commandId = "format.lockControls" })).Count);
        }
    }

    [Fact]
    public async Task AThrowingCallback_FallsBack_IsReported_AndWritesNothing()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, root);

            // The callback disables the control, then throws: the request is answered, the failure reported.
            List<JsonElement> notified = await NotifiedAsync(client, "adorner/click", new { documentId, adornerId = "fragile1:break" });
            JsonElement fault = Assert.Single(Last(notified, "diagnostics/update").GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("code").GetString() == "WFD6001");
            string message = fault.GetProperty("message").GetString()!;
            Assert.Contains("Vendor.Gauges.Design.FragileDesigner", message, StringComparison.Ordinal);
            Assert.Contains("The fragile adorner failed on purpose.", message, StringComparison.Ordinal);
            Assert.Equal("fragile1", fault.GetProperty("componentId").GetString());

            // Nothing is written, and what the callback changed before it failed is gone: the design was loaded again.
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.Equal(original, Text(documentId));
            Control fragile = Assert.IsAssignableFrom<Control>(await Find(_server.Documents.Find(documentId)!.File!, "fragile1"));
            Assert.True(await Core.Platform.UiThread.Current.InvokeAsync(() => fragile.Enabled));
            JsonElement states = await CallAsync(client, "command/status", new { documentId });
            Assert.False(states.GetProperty("states").EnumerateArray().First(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean());

            // The session goes on.
            await SelectedAsync(client, documentId, "dial1");
            await CallAsync(client, "adorner/click", new { documentId, adornerId = "dial1:half" });
            Assert.Contains("this.dial1.Value = 50;", Text(documentId), StringComparison.Ordinal);
        }
    }


    /// <summary>
    ///  A callback's changes that cannot be turned into code (a value without a code form), or a smart-tag item that
    ///  throws all the way: the request fails, nothing is written, and the design is loaded again from the source inside
    ///  the same edit, so the live design never stays apart from it.
    /// </summary>
    [Fact]
    public async Task AChangeThatFailsAfterTheDesignersCodeRan_LeavesNoHalfChange()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, root);
            async Task<bool> EnabledAsync()
            {
                Control fragile = Assert.IsAssignableFrom<Control>(await Find(_server.Documents.Find(documentId)!.File!, "fragile1"));
                return await Core.Platform.UiThread.Current.InvokeAsync(() => fragile.Enabled);
            }

            // The adorner's menu item disables the control and sets a value that has no code.
            JsonElement item = Assert.Single((await CallAsync(client, "adorner/menu", new { documentId, adornerId = "fragile1:break" })).GetProperty("items").EnumerateArray());
            (JsonElement error, List<JsonElement> notified) = await RefusedAsync(client, "adorner/menuInvoke", new { documentId, adornerId = "fragile1:break", itemId = item.GetProperty("id").GetString() });
            Assert.DoesNotContain("stale", error.GetProperty("message").GetString(), StringComparison.Ordinal);
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.True(Has(notified, "glyphs/update"));
            Assert.Equal(original, Text(documentId));
            Assert.True(await EnabledAsync());

            // The smart tag's item disables the control, then throws (again from the designer that replaces its own).
            JsonElement action = Assert.Single((await CallAsync(client, "action/list", new { documentId, componentId = "fragile1" })).GetProperty("items").EnumerateArray());
            (_, notified) = await RefusedAsync(client, "action/invoke", new { documentId, componentId = "fragile1", actionId = action.GetProperty("id").GetString() });
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.Contains(Last(notified, "diagnostics/update").GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("code").GetString() == "WFD6001");
            Assert.Equal(original, Text(documentId));
            Assert.True(await EnabledAsync());
            JsonElement states = await CallAsync(client, "command/status", new { documentId });
            Assert.False(states.GetProperty("states").EnumerateArray().First(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean());

            // The session goes on.
            await SelectedAsync(client, documentId, "dial1");
            await CallAsync(client, "adorner/click", new { documentId, adornerId = "dial1:half" });
            Assert.Contains("this.dial1.Value = 50;", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ADropThatRoundsToNoDistance_RunsNothing()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "dial1");
            List<JsonElement> notified = await NotifiedAsync(client, "adorner/drag", new { documentId, adornerId = "dial1:rim", delta = new { x = 0.4, y = -0.4 } });
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>No adorners declared by or standing for an inherited component: those always offered included.</summary>
    [Fact]
    public async Task NoAdorners_OnInheritedComponents()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("InheritedGaugesForm");
        await using (client)
        {
            Assert.Empty(Adorners(await SelectedAsync(client, documentId, root)));
            List<JsonElement> notified = await SelectedAsync(client, documentId, "dial1");
            Assert.Empty(Adorners(notified));
            Assert.False(Last(notified, "glyphs/update").TryGetProperty("adorners", out _));
            Assert.Equal(RpcErrorCodes.InvalidParams, (await RefusedAsync(client, "adorner/click", new { documentId, adornerId = "dial1:half" })).Error.GetProperty("code").GetInt32());
        }
    }

    [Fact]
    public async Task AnAdornerOutsideWhatItsContainersShow_IsNotInView()
    {
        await Core.Platform.UiThread.Current.InvokeAsync(() =>
        {
            using Form form = new() { ClientSize = new Size(300, 300) };
            using Panel panel = new() { Bounds = new Rectangle(20, 30, 100, 100) };
            using Button shown = new() { Bounds = new Rectangle(10, 10, 50, 20) };
            using Button scrolledOut = new() { Bounds = new Rectangle(10, 400, 50, 20) };
            using Button onForm = new() { Bounds = new Rectangle(200, 200, 50, 20) };
            form.Controls.Add(panel);
            form.Controls.Add(onForm);
            panel.Controls.Add(shown);
            panel.Controls.Add(scrolledOut);

            // On the root: nothing clips (an adorner may lie beside the form).
            Assert.Null(DocumentHost.ViewOf(onForm, form, form));
            Assert.True(DocumentHost.IsInView(new Rectangle(-500, -500, 10, 10), null));

            // In a panel: the panel's client area on the surface.
            Rectangle view = Assert.NotNull(DocumentHost.ViewOf(shown, form, form));
            Assert.Equal(DesignSnapLines.ClientBounds(panel, form), view);
            Assert.True(DocumentHost.IsInView(DesignGeometry.Bounds(shown, form), view));
            Assert.False(DocumentHost.IsInView(DesignGeometry.Bounds(scrolledOut, form), view));

            // Partly inside counts; an empty rectangle is a point.
            Assert.True(DocumentHost.IsInView(new Rectangle(view.Right - 1, view.Bottom - 1, 40, 40), view));
            Assert.False(DocumentHost.IsInView(new Rectangle(view.Right, view.Y, 40, 40), view));
            Assert.True(DocumentHost.IsInView(new Rectangle(view.X, view.Y, 0, 0), view));
            return true;
        });
    }

    [Fact]
    public void AMenuItemsId_NamesItByPlaceAndTexts()
    {
        AdornerMenuItem[] menu = [new("Empty", () => { }), AdornerMenuItem.Separator, new("Select", null) { Items = [new("Container", () => { })] }];
        Assert.Null(DocumentHost.MenuItem(menu, "0"));
        Assert.Null(DocumentHost.MenuItem(menu, "0~"));
        Assert.Null(DocumentHost.MenuItem(menu, "7~00000000"));
        Assert.Null(DocumentHost.MenuItem(menu, "0~0~0"));
    }

    [Fact]
    public async Task AnAdornerForAnotherComponent_FollowsThatComponent_AndCallbacksAddAndRemoveComponents()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("DeckForm");
        await using (client)
        {
            string original = Text(documentId);

            // Nothing of the deck is selected: none of its adorners.
            Assert.Empty(Adorners(await SelectedAsync(client, documentId, root)));

            // The deck selected: its own button (offered while it or something in it is selected).
            Assert.Equal(["deck1:add"], Adorners(await SelectedAsync(client, documentId, "deck1")).Keys);

            // A dial of the deck selected: the deck's button still, the button the deck's designer declares for that
            // dial (its id keeps the deck's prefix, its component is the dial), and the dial's own.
            List<JsonElement> notified = await SelectedAsync(client, documentId, "dial1");
            Dictionary<string, JsonElement> adorners = Adorners(notified);
            Assert.Equal(["deck1:add", "deck1:remove:dial1", "dial1:half", "dial1:rim"], adorners.Keys.Order(StringComparer.Ordinal));
            Assert.Equal("deck1", adorners["deck1:add"].GetProperty("componentId").GetString());
            Assert.Equal("add", adorners["deck1:add"].GetProperty("click").GetProperty("icon").GetString());
            Assert.Equal("dial1", adorners["deck1:remove:dial1"].GetProperty("componentId").GetString());

            // Its place is relative to the declaring designer's control (the deck), beside the dial.
            (double x, double y, double w, _) = Border(notified, "dial1");
            Assert.Equal((x + w + 2, y, 14, 14), Rect(adorners["deck1:remove:dial1"]));

            // Add: a dial is created with the designer host, placed in the deck and selected, as one undo step.
            notified = await NotifiedAsync(client, "adorner/click", new { documentId, adornerId = "deck1:add" });
            await AssertGoldenAsync("Adorner_DeckAdd", documentId);
            Assert.Equal(["dial2"], Last(notified, "selection/changed").GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal(["deck1:add", "deck1:remove:dial2", "dial2:half", "dial2:rim"], Adorners(notified).Keys.Order(StringComparer.Ordinal));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // Remove: the dial's button destroys it with the designer host; one undo brings it back.
            await SelectedAsync(client, documentId, "dial1");
            notified = await NotifiedAsync(client, "adorner/click", new { documentId, adornerId = "deck1:remove:dial1" });
            Assert.DoesNotContain("dial1", Text(documentId), StringComparison.Ordinal);
            Assert.Equal([root], Last(notified, "selection/changed").GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    [Fact]
    public async Task TheSelectionService_TellsADesignerOfTheSelection_AndLetsItSetIt()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("DeckForm");
        await using (client)
        {
            await SelectedAsync(client, documentId, root);
            DesignDocument document = _server.Documents.Find(documentId)!;
            LoadedDesign design = document.File!.Design!;
            List<string> told = [];
            List<int> before = [];
            ISelectionService service = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                ISelectionService found = (ISelectionService)design.Find("dial1")!.Site!.GetService(typeof(ISelectionService))!;
                found.SelectionChanged += (_, _) => told.Add(string.Join(",", found.GetSelectedComponents().Cast<IComponent>().Select(c => c.Site!.Name)) + "|" + (found.PrimarySelection as IComponent)?.Site?.Name);
                // Changing is raised while the service still answers with the selection before the change.
                found.SelectionChanging += (_, _) => before.Add(found.SelectionCount);

                // A handler that fails is no longer told, and the others still are.
                found.SelectionChanged += (_, _) => throw new InvalidOperationException("A handler failed on purpose.");
                return found;
            });

            // Told once per change, with the primary selection first; not again when the selection is only sent again.
            await NotifiedAsync(client, "selection/set", new { documentId, componentIds = new[] { "deck1", "dial1" }, primaryId = "dial1" });
            await SelectedAsync(client, documentId, "deck1", "dial1");
            await SelectedAsync(client, documentId, "deck1", "dial1");
            await SelectedAsync(client, documentId, "deck1");
            Assert.Equal(["dial1,deck1|dial1", "deck1,dial1|deck1", "deck1|deck1"], told);
            Assert.Equal([1, 2, 2], before);
            Assert.True(await Core.Platform.UiThread.Current.InvokeAsync(() => service.GetComponentSelected(design.Find("deck1")!) && service.SelectionCount == 1));

            // Set by a designer: the document's selection changes (the client hears of it with the host's next notification).
            await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                service.SetSelectedComponents(new[] { design.Find("dial1")! });
                service.SetSelectedComponents(new[] { design.Find("deck1")! }, SelectionTypes.Add);
            });
            Assert.Equal(["dial1", "deck1"], document.Selection);
            Assert.Equal("deck1", document.PrimarySelection);

            // The designer's own changes raise the events at once.
            Assert.Equal(["dial1|dial1", "deck1,dial1|deck1"], told.Skip(3));
            await Core.Platform.UiThread.Current.InvokeAsync(() => service.SetSelectedComponents(new[] { design.Find("deck1")! }, SelectionTypes.Toggle));
            Assert.Equal(["dial1"], document.Selection);
            await Core.Platform.UiThread.Current.InvokeAsync(() => service.SetSelectedComponents(new[] { design.Find("dial1")! }, SelectionTypes.Remove));
            Assert.Equal([root], document.Selection);
            await Core.Platform.UiThread.Current.InvokeAsync(() => Assert.Throws<ArgumentException>(() => service.SetSelectedComponents(new[] { new Button() })));
        }
    }

    [Fact]
    public async Task WithinAComponent_IsWhatItContainsOrOwns()
    {
        await Core.Platform.UiThread.Current.InvokeAsync(() =>
        {
            using Panel outer = new();
            using Panel inner = new();
            using Button button = new();
            using Button other = new();
            outer.Controls.Add(inner);
            inner.Controls.Add(button);
            Assert.True(DocumentHost.IsWithin(outer, outer));
            Assert.True(DocumentHost.IsWithin(button, outer));
            Assert.False(DocumentHost.IsWithin(outer, button));
            Assert.False(DocumentHost.IsWithin(other, outer));

            using MenuStrip strip = new();
            ToolStripMenuItem file = new("File");
            ToolStripMenuItem recent = new("Recent");
            ToolStripMenuItem first = new("First");
            strip.Items.Add(file);
            file.DropDownItems.Add(recent);
            recent.DropDownItems.Add(first);
            outer.Controls.Add(strip);
            Assert.True(DocumentHost.IsWithin(first, recent));
            Assert.True(DocumentHost.IsWithin(first, file));
            Assert.True(DocumentHost.IsWithin(first, strip));
            Assert.True(DocumentHost.IsWithin(first, outer));
            Assert.False(DocumentHost.IsWithin(file, recent));

            using ListView list = new();
            ColumnHeader column = new();
            list.Columns.Add(column);
            Assert.True(DocumentHost.IsWithin(column, list));

            Assert.True(DocumentHost.InScope(AdornerScope.Always, outer, []));
            Assert.True(DocumentHost.InScope(AdornerScope.Selected, outer, [other, outer]));
            Assert.False(DocumentHost.InScope(AdornerScope.Selected, outer, [button]));
            Assert.True(DocumentHost.InScope(AdornerScope.SelectedWithin, outer, [other, first]));
            Assert.False(DocumentHost.InScope(AdornerScope.SelectedWithin, inner, [first]));
            return true;
        });
    }

    [Fact]
    public async Task TheApisEnums_MapToTheProtocols_AndTheNextTextEntryGetsItsDeclarersPrefix()
    {
        // Every value has its counterpart of the same name (the two sets are declared apart).
        Assert.All(Enum.GetValues<AdornerCursor>(), v => Assert.Equal(v.ToString(), DocumentHost.Map<AdornerCursor, InputAdornerCursor>(v).ToString()));
        Assert.All(Enum.GetValues<AdornerLook>(), v => Assert.Equal(v.ToString(), DocumentHost.Map<AdornerLook, InputAdornerLook>(v).ToString()));
        Assert.All(Enum.GetValues<DragAxis>(), v => Assert.Equal(v.ToString(), DocumentHost.Map<DragAxis, InputAdornerAxis>(v).ToString()));
        Assert.All(Enum.GetValues<AdornerIcon>(), v => Assert.Equal(v.ToString(), DocumentHost.Map<AdornerIcon, InputAdornerIcon>(v).ToString()));
        Assert.All(Enum.GetValues<TextActivation>().Where(v => v != TextActivation.None), v => Assert.Equal(v.ToString(), DocumentHost.Map<TextActivation, InputAdornerActivation>(v).ToString()));
        Assert.All(Enum.GetValues<TextEntryKey>(), v => Assert.Equal(v.ToString(), DocumentHost.Map<TextEntryKey, InputAdornerKey>(v).ToString()));

        (TestClient client, int documentId, _) = await OpenAsync("DeckForm");
        await using (client)
        {
            LoadedDesign design = _server.Documents.Find(documentId)!.File!.Design!;
            (string? none, string? own, string? others) = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                IComponent deck = design.Find("deck1")!;
                return (DocumentHost.EditNextId(design, deck, new TextEntry("a", TextEntryKey.Enter)),
                    DocumentHost.EditNextId(design, deck, new TextEntry("a", TextEntryKey.Enter) { EditNext = "new:1" }),
                    DocumentHost.EditNextId(design, deck, new TextEntry("a", TextEntryKey.Tab) { EditNext = "new:1", EditNextComponent = design.Find("dial1") }));
            });
            Assert.Null(none);
            Assert.Equal("deck1:new:1", own);
            Assert.Equal("dial1:new:1", others);
        }
    }
}
