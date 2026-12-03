// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Design;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Text typed in place, with the vendor's marker of samples/ThirdPartyControl: an entry
///  over a selected marker sets its text, a "Type Here" entry beside it adds a marker. <c>adorner/text</c> runs the
///  designer's callback with the text and the key that ended the entry; what it changes is one undo step, a text left
///  as it was writes nothing, and the answer names the entry to open next.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class TextEntryTests : FormServerTests
{
    private int _errorId = 9500;

    private protected override SampleProject CreateSample()
        => SampleProject.Copy("ThirdPartyControl", Path.Combine("App", "App.csproj"), typeof(ComponentDesigner).Assembly.Location);

    /// <summary>Calls, and returns the result with the notifications the call sent (all of them arrive before its answer).</summary>
    private async Task<(JsonElement Result, List<JsonElement> Notifications)> NotifiedAsync(TestClient client, string method, object parameters)
    {
        client.Notifications.Clear();
        JsonElement result = await CallAsync(client, method, parameters);
        return (result, [.. client.Notifications]);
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

    private static Dictionary<string, JsonElement> Adorners(IEnumerable<JsonElement> notifications)
        => Last(notifications, "glyphs/update").TryGetProperty("adorners", out JsonElement adorners) ? adorners.EnumerateArray().ToDictionary(a => a.GetProperty("id").GetString()!) : [];

    private static string[] Selection(IEnumerable<JsonElement> notifications)
        => [.. Last(notifications, "selection/changed").GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()!)];

    private async Task<List<JsonElement>> SelectedAsync(TestClient client, int documentId, params string[] ids)
        => (await NotifiedAsync(client, "selection/set", new { documentId, componentIds = ids })).Notifications;

    private Task<(JsonElement Result, List<JsonElement> Notifications)> EnteredAsync(TestClient client, int documentId, string adornerId, string text, string key)
        => NotifiedAsync(client, "adorner/text", new { documentId, adornerId, text, key });

    private async Task<bool> CanUndoAsync(TestClient client, int documentId)
        => (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray().First(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean();

    private static string? EditNext(JsonElement result) => result.TryGetProperty("editNext", out JsonElement next) ? next.GetString() : null;

    [Fact]
    public async Task TextAdorners_ArriveWithTheirText_Placeholder_AndActivation()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("MarkersForm");
        await using (client)
        {
            // Offered while their marker is selected.
            Assert.Empty(Adorners(await SelectedAsync(client, documentId, root)));
            List<JsonElement> notified = await SelectedAsync(client, documentId, "marker1");
            Dictionary<string, JsonElement> adorners = Adorners(notified);
            Assert.Equal(["marker1:caption", "marker1:new"], adorners.Keys.Order(StringComparer.Ordinal));
            JsonElement border = Last(notified, "glyphs/update").GetProperty("glyphs").EnumerateArray().First(g => g.GetProperty("id").GetString() == "marker1:border");
            (double x, double y, double w, double h) = Rect(border);

            // The caption's entry lies over the marker and starts with its text; a click on the selected marker or a
            // character typed opens it.
            JsonElement caption = adorners["marker1:caption"];
            Assert.Equal(("marker1", "text", "none", "default"), (caption.GetProperty("componentId").GetString(), caption.GetProperty("kind").GetString(), caption.GetProperty("look").GetString(), caption.GetProperty("cursor").GetString()));
            Assert.Equal((x, y, w, h), Rect(caption));
            Assert.Equal("North", caption.GetProperty("text").GetProperty("value").GetString());
            Assert.Equal(["clickWhenSelected", "typing"], caption.GetProperty("text").GetProperty("activation").EnumerateArray().Select(a => a.GetString()));
            Assert.False(caption.GetProperty("text").TryGetProperty("placeholder", out _));
            Assert.False(caption.TryGetProperty("click", out _));
            Assert.False(caption.TryGetProperty("drag", out _));

            // "Type Here" lies beside it, empty, and opens with a click.
            JsonElement add = adorners["marker1:new"];
            Assert.Equal(("text", "placeholder", "text"), (add.GetProperty("kind").GetString(), add.GetProperty("look").GetString(), add.GetProperty("cursor").GetString()));
            Assert.Equal((x + w + 6, y, 70, h), Rect(add));
            Assert.Equal(("", "Type Here"), (add.GetProperty("text").GetProperty("value").GetString(), add.GetProperty("text").GetProperty("placeholder").GetString()));
            Assert.Equal(["click"], add.GetProperty("text").GetProperty("activation").EnumerateArray().Select(a => a.GetString()));
        }
    }

    [Fact]
    public async Task ATextEntry_WritesItsText_AndOneUndoRestoresTheFile()
    {
        (TestClient client, int documentId, _) = await OpenAsync("MarkersForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "marker1");

            (JsonElement result, List<JsonElement> notified) = await EnteredAsync(client, documentId, "marker1:caption", "West \"1\"", "enter");
            await AssertGoldenAsync("Adorner_MarkerText", documentId);
            Assert.Contains("this.marker1.Text = \"West \\\"1\\\"\";", Text(documentId), StringComparison.Ordinal);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");
            Assert.Null(EditNext(result));

            // The adorners are sent again, before the answer: the entry now starts with the new text.
            Assert.Equal("West \"1\"", Adorners(notified)["marker1:caption"].GetProperty("text").GetProperty("value").GetString());

            // One entry, one undo step.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));

            // An entry that lost the focus (no key) is written the same way; an empty text is a text.
            await EnteredAsync(client, documentId, "marker1:caption", "", "none");
            Assert.DoesNotContain("this.marker1.Text", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    [Fact]
    public async Task ATextLeftAsItWas_WritesNothing_AndAddsNoUndoStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("MarkersForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "marker1");

            (JsonElement result, List<JsonElement> notified) = await EnteredAsync(client, documentId, "marker1:caption", "North", "enter");
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.False(Has(notified, "document/dirtyChanged"));
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
            Assert.Null(EditNext(result));

            // The adorners are sent again all the same (the callback may have changed what is shown).
            Assert.Contains("marker1:caption", Adorners(notified).Keys);

            // "Type Here" left empty (or blank) creates nothing.
            foreach (string blank in new[] { "", "  " })
            {
                (result, notified) = await EnteredAsync(client, documentId, "marker1:new", blank, "enter");
                Assert.False(Has(notified, "document/sourceChanged"));
                Assert.Null(EditNext(result));
            }

            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    [Fact]
    public async Task TheKey_ChoosesTheEntryToOpenNext_AlsoWhenNothingIsWritten()
    {
        (TestClient client, int documentId, _) = await OpenAsync("MarkersForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "marker1");

            // Tab on the unchanged caption: the next marker is selected and its caption's entry is the next one, by the
            // id it is sent with (the designer named its component and its plain id). Nothing is written.
            (JsonElement result, List<JsonElement> notified) = await EnteredAsync(client, documentId, "marker1:caption", "North", "tab");
            Assert.Equal("marker2:caption", EditNext(result));
            Assert.Equal(["marker2"], Selection(notified));
            Assert.Contains("marker2:caption", Adorners(notified).Keys);
            Assert.False(Has(notified, "document/sourceChanged"));
            Assert.Equal(original, Text(documentId));

            // The down arrow on the last marker has nowhere to go; the up arrow goes back, with the text written.
            (result, notified) = await EnteredAsync(client, documentId, "marker2:caption", "South", "down");
            Assert.Null(EditNext(result));
            (result, notified) = await EnteredAsync(client, documentId, "marker2:caption", "Below", "up");
            Assert.Equal("marker1:caption", EditNext(result));
            Assert.Equal(["marker1"], Selection(notified));
            Assert.Contains("this.marker2.Text = \"Below\";", Text(documentId), StringComparison.Ordinal);
            Assert.Single(notified, n => n.GetProperty("method").GetString() == "document/sourceChanged");

            // Shift+Tab on the first marker: nowhere to go. Enter never moves on.
            Assert.Null(EditNext((await EnteredAsync(client, documentId, "marker1:caption", "North", "backTab")).Result));
            Assert.Null(EditNext((await EnteredAsync(client, documentId, "marker1:caption", "North", "enter")).Result));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    [Fact]
    public async Task TypeHere_CreatesAComponent_AndItsOwnEntryIsNext()
    {
        (TestClient client, int documentId, _) = await OpenAsync("MarkersForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "marker1");

            // Enter: a marker under the last one with the text typed, selected; its own "Type Here" opens next (an
            // adorner of a component that did not exist when the entry began).
            (JsonElement result, List<JsonElement> notified) = await EnteredAsync(client, documentId, "marker1:new", "East", "enter");
            await AssertGoldenAsync("Adorner_MarkerNew", documentId);
            Assert.Equal("marker3:new", EditNext(result));
            Assert.Equal(["marker3"], Selection(notified));
            Assert.Equal(["marker3:caption", "marker3:new"], Adorners(notified).Keys.Order(StringComparer.Ordinal));
            Assert.Equal("East", Adorners(notified)["marker3:caption"].GetProperty("text").GetProperty("value").GetString());

            // Typed on: the next marker, from the new one's entry. Tab opens the new marker's caption instead.
            (result, notified) = await EnteredAsync(client, documentId, "marker3:new", "Up", "tab");
            Assert.Equal("marker4:caption", EditNext(result));
            Assert.Equal(["marker4"], Selection(notified));
            Assert.Contains("this.marker4.Location = new System.Drawing.Point(12, 96);", Text(documentId), StringComparison.Ordinal);

            // An entry that lost the focus creates its marker and selects it; no entry follows.
            (result, notified) = await EnteredAsync(client, documentId, "marker4:new", "Down", "none");
            Assert.Null(EditNext(result));
            Assert.Equal(["marker5"], Selection(notified));

            // An entry asked for that is not offered afterwards is not named: Shift+Tab asks for the first marker's
            // caption again, but the new marker is the selection now.
            await SelectedAsync(client, documentId, "marker1");
            (result, notified) = await EnteredAsync(client, documentId, "marker1:new", "Back", "backTab");
            Assert.Null(EditNext(result));
            Assert.Equal(["marker6"], Selection(notified));
            Assert.DoesNotContain("marker1:caption", Adorners(notified).Keys);
            await CallAsync(client, "undo", new { documentId });

            // Each entry was one undo step.
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            await AssertGoldenAsync("Adorner_MarkerNew", documentId);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.False(await CanUndoAsync(client, documentId));
        }
    }

    [Fact]
    public async Task AnEntryThatIsNotOffered_IsRefused()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "dial1");

            // Text for an adorner that is clicked or dragged: refused, and nothing is sent again (it is not stale).
            foreach (string adornerId in new[] { "dial1:half", "dial1:rim" })
            {
                (JsonElement error, List<JsonElement> none) = await RefusedAsync(client, "adorner/text", new { documentId, adornerId, text = "a", key = "enter" });
                Assert.Equal(RpcErrorCodes.InvalidParams, error.GetProperty("code").GetInt32());
                Assert.Contains("takes no text", error.GetProperty("message").GetString(), StringComparison.Ordinal);
                Assert.False(Has(none, "glyphs/update"));
            }

            // An id that is not among the adorners sent is stale: they are sent again.
            (JsonElement stale, List<JsonElement> again) = await RefusedAsync(client, "adorner/text", new { documentId, adornerId = "dial1:caption", text = "a", key = "enter" });
            Assert.Equal(RpcErrorCodes.InvalidParams, stale.GetProperty("code").GetInt32());
            Assert.Contains("stale", stale.GetProperty("message").GetString(), StringComparison.Ordinal);
            Assert.True(Has(again, "glyphs/update"));

            // A key the protocol does not know, and a missing text, are refused as malformed.
            Assert.Equal(RpcErrorCodes.InvalidParams, (await RefusedAsync(client, "adorner/text", new { documentId, adornerId = "dial1:half", text = "a", key = "escape" })).Error.GetProperty("code").GetInt32());
            Assert.Equal(RpcErrorCodes.InvalidParams, (await RefusedAsync(client, "adorner/text", new { documentId, adornerId = "dial1:half", key = "enter" })).Error.GetProperty("code").GetInt32());
            Assert.Equal(original, Text(documentId));
        }
    }

    [Fact]
    public async Task AnEntryOfAMarkerNoLongerSelected_IsStale()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("MarkersForm");
        await using (client)
        {
            string original = Text(documentId);
            await SelectedAsync(client, documentId, "marker1");
            await SelectedAsync(client, documentId, root);

            // The entry was open when the selection left its marker (another view changed it): its text is not written.
            (JsonElement error, List<JsonElement> again) = await RefusedAsync(client, "adorner/text", new { documentId, adornerId = "marker1:caption", text = "Lost", key = "none" });
            Assert.Contains("stale", error.GetProperty("message").GetString(), StringComparison.Ordinal);
            Assert.True(Has(again, "glyphs/update"));
            Assert.Equal(original, Text(documentId));
        }
    }
}
