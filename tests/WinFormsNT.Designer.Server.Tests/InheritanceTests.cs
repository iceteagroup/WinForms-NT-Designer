// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Inherited forms. InheritedForm derives from InheritedBaseForm: okButton
///  (protected, "OK" at (273, 185) in the base, "Save" in the derived file), contentPanel (protected), titleLabel (private).
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class InheritanceTests : FormServerTests
{
    private const string SaveText = "            this.okButton.Text = \"Save\";\n";

    private async Task<JsonElement> PropertyAsync(TestClient client, int documentId, string id, string name)
        => (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { id } })).GetProperty("properties").EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == name);

    /// <summary>
    ///  a value set back to the base's removes the derived statement and shows as the default in the grid; a value
    ///  that is the property's default but not the base's is written; each is one undo step.
    /// </summary>
    [Fact]
    public async Task AnInheritedValue_IsWrittenAgainstTheBase()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string original = Text(documentId);
            Assert.Contains(SaveText, original, StringComparison.Ordinal);
            Assert.False((await PropertyAsync(client, documentId, "okButton", "Text")).GetProperty("isDefault").GetBoolean());

            // Back to the base's "OK": the derived statement goes, and the grid shows the base's value as the default.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Text", value = "OK" });
            Assert.Equal(original.Replace(SaveText, "", StringComparison.Ordinal), Text(documentId));
            JsonElement text = await PropertyAsync(client, documentId, "okButton", "Text");
            Assert.Equal("OK", text.GetProperty("valueText").GetString());
            Assert.True(text.GetProperty("isDefault").GetBoolean());

            // An empty Text is the property's default, but not the base's: it is written.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Text", value = "" });
            Assert.Contains("            this.okButton.Text = \"\";\n", Text(documentId), StringComparison.Ordinal);

            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>a private inherited control's events are read-only; a protected one's are not.</summary>
    [Fact]
    public async Task APrivateInheritedControlsEvents_AreReadOnly()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            JsonElement title = (await CallAsync(client, "event/list", new { documentId, componentId = "titleLabel" })).GetProperty("events");
            Assert.All(title.EnumerateArray(), e => Assert.True(e.GetProperty("isReadOnly").GetBoolean()));
            JsonElement ok = (await CallAsync(client, "event/list", new { documentId, componentId = "okButton" })).GetProperty("events");
            Assert.All(ok.EnumerateArray(), e => Assert.False(e.TryGetProperty("isReadOnly", out JsonElement r) && r.GetBoolean()));
        }
    }

    /// <summary>inherited components carry InheritanceAttribute.</summary>
    [Fact]
    public async Task InheritedComponents_CarryTheirInheritanceAttribute()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            var design = _server.Documents.Find(documentId)!.File!.Design!;
            System.ComponentModel.InheritanceAttribute Of(string id) => (System.ComponentModel.InheritanceAttribute)System.ComponentModel.TypeDescriptor.GetAttributes(design.Find(id)!)[typeof(System.ComponentModel.InheritanceAttribute)]!;
            Assert.Equal(System.ComponentModel.InheritanceLevel.InheritedReadOnly, Of("titleLabel").InheritanceLevel);
            Assert.Equal(System.ComponentModel.InheritanceLevel.Inherited, Of("okButton").InheritanceLevel);
        }
    }

    /// <summary>Delete and Cut are disabled on inherited controls; the layout commands too on a private (read-only) one.</summary>
    [Fact]
    public async Task InheritedControls_CannotBeDeletedOrCut_AndAPrivateOneCannotBeLaidOut()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            async Task<Dictionary<string, bool>> StatesAsync(params string[] ids)
            {
                await CallAsync(client, "selection/set", new { documentId, componentIds = ids });
                return (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray()
                    .ToDictionary(s => s.GetProperty("id").GetString()!, s => s.GetProperty("enabled").GetBoolean());
            }

            Dictionary<string, bool> inherited = await StatesAsync("okButton");
            Assert.False(inherited["edit.delete"]);
            Assert.False(inherited["edit.cut"]);
            Assert.True(inherited["edit.copy"]);
            Assert.True(inherited["format.bringToFront"]);

            Dictionary<string, bool> readOnly = await StatesAsync("titleLabel");
            Assert.False(readOnly["edit.delete"]);
            Assert.False(readOnly["format.bringToFront"]);
            Assert.False(readOnly["format.sizeToGrid"]);
        }
    }

    /// <summary>
    ///  moving an inherited control writes its Location in the derived file (no field, no creation), and moving it
    ///  back where the base puts it removes the statement.
    /// </summary>
    [Fact]
    public async Task AnInheritedControlMovedBack_LosesItsLocationStatement()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string original = Text(documentId);
            (string session, double left, double top) = await BeginMoveAsync(client, documentId, "okButton");
            await CallAsync(client, "drag/commit", new { sessionId = session, bounds = new[] { new { componentId = "okButton", bounds = new { x = left - 40, y = top, width = 75, height = 23 } } } });
            string moved = Text(documentId);
            Assert.Contains("            this.okButton.Location = new System.Drawing.Point(233, 185);\n", moved, StringComparison.Ordinal);
            Assert.DoesNotContain("this.okButton = new", moved, StringComparison.Ordinal);
            Assert.DoesNotContain("private System.Windows.Forms.Button okButton", moved, StringComparison.Ordinal);

            (session, left, top) = await BeginMoveAsync(client, documentId, "okButton");
            await CallAsync(client, "drag/commit", new { sessionId = session, bounds = new[] { new { componentId = "okButton", bounds = new { x = left + 40, y = top, width = 75, height = 23 } } } });
            Assert.Equal(original, Text(documentId));
        }
    }

    private async Task<(string Session, double Left, double Top)> BeginMoveAsync(TestClient client, int documentId, string id)
    {
        JsonElement package = await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { id }, pointer = new { x = 0, y = 0 } });
        JsonElement[] lines = [.. package.GetProperty("snapLines").EnumerateArray()];
        double Own(string type) => lines.Single(l => l.GetProperty("componentId").GetString() == id && l.GetProperty("type").GetString() == type && !l.TryGetProperty("filter", out _)).GetProperty("offset").GetDouble();
        return (package.GetProperty("sessionId").GetString()!, Own("left"), Own("top"));
    }

    /// <summary>
    ///  InheritedListsForm sets the inherited closeButton's Text before the first section header. The grid
    ///  shows it as changed; a set replaces that statement and adds none; the base's value and Reset remove it; each
    ///  is one undo step that gives the text back byte for byte.
    /// </summary>
    [Fact]
    public async Task AStatementOutsideASection_IsTheInheritedComponents()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            const string Done = "            this.closeButton.Text = \"Done\";\n";
            string original = Text(documentId);
            Assert.Contains("            this.SuspendLayout();\n" + Done, original, StringComparison.Ordinal);
            JsonElement text = await PropertyAsync(client, documentId, "closeButton", "Text");
            Assert.Equal("Done", text.GetProperty("valueText").GetString());
            Assert.False(text.GetProperty("isDefault").GetBoolean());

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "closeButton" }, name = "Text", value = "Go" });
            Assert.Equal(original.Replace(Done, "            this.closeButton.Text = \"Go\";\n", StringComparison.Ordinal), Text(documentId));

            // A second property goes into a section of the button's own; the statement outside it is still found.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "closeButton" }, name = "TabStop", value = false });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "closeButton" }, name = "Text", value = "Stop" });
            string twice = Text(documentId);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(twice, @"this\.closeButton\.Text = "));
            Assert.Contains("            this.SuspendLayout();\n            this.closeButton.Text = \"Stop\";\n", twice, StringComparison.Ordinal);
            Assert.Contains("            // closeButton\n            // \n            this.closeButton.TabStop = false;\n", twice, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // The base's "Close": the statement goes, and the grid shows the base's value as the default.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "closeButton" }, name = "Text", value = "Close" });
            Assert.Equal(original.Replace(Done, "", StringComparison.Ordinal), Text(documentId));
            Assert.True((await PropertyAsync(client, documentId, "closeButton", "Text")).GetProperty("isDefault").GetBoolean());
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "closeButton" }, name = "Text" });
            Assert.Equal(original.Replace(Done, "", StringComparison.Ordinal), Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // Visible and Enabled set there are kept for the source, not applied to the surface.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "closeButton" }, name = "Visible", value = false });
            Assert.Equal(["            this.closeButton.Visible = false;"], Text(documentId).Split('\n').Except(original.Split('\n')).Where(l => !l.Contains("//", StringComparison.Ordinal)));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  the form gives itself other colors than its base; the inherited label takes them from it, and they are
    ///  the base's for the label: shown as defaults, and not written by a change of another property. A color given to
    ///  the label is written, and Reset takes it away.
    /// </summary>
    [Fact]
    public async Task AnAmbientValueOfAnInheritedControl_IsNotWritten()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            string original = Text(documentId);
            foreach (string name in new[] { "BackColor", "ForeColor", "Font", "Visible", "Enabled", "Location" })
            {
                foreach (string id in new[] { "noteLabel", "closeButton", "itemsList" })
                {
                    Assert.True((await PropertyAsync(client, documentId, id, name)).GetProperty("isDefault").GetBoolean(), $"{id}.{name} shows as changed.");
                }
            }

            Assert.Equal("WhiteSmoke", (await PropertyAsync(client, documentId, "noteLabel", "BackColor")).GetProperty("valueText").GetString());

            // Another property: only its statement is written.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "noteLabel" }, name = "Text", value = "Remark" });
            Assert.Equal(["            this.noteLabel.Text = \"Remark\";"], Text(documentId).Split('\n').Except(original.Split('\n')).Where(l => !l.Contains("//", StringComparison.Ordinal)));
            await CallAsync(client, "undo", new { documentId });

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "noteLabel" }, name = "BackColor", value = "Red" });
            Assert.Equal(["            this.noteLabel.BackColor = System.Drawing.Color.Red;"], Text(documentId).Split('\n').Except(original.Split('\n')).Where(l => !l.Contains("//", StringComparison.Ordinal)));
            Assert.False((await PropertyAsync(client, documentId, "noteLabel", "BackColor")).GetProperty("isDefault").GetBoolean());
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "noteLabel" }, name = "BackColor" });
            Assert.True((await PropertyAsync(client, documentId, "noteLabel", "BackColor")).GetProperty("isDefault").GetBoolean());
            Assert.DoesNotContain("noteLabel.BackColor", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // B1 of the review: the color the base form has (and the base's label takes from it) given to the label is
            // the label's own here, where the form has another: it is written, and stays the label's.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "noteLabel" }, name = "BackColor", value = "Control" });
            Assert.Contains("            this.noteLabel.BackColor = System.Drawing.SystemColors.Control;\n", Text(documentId), StringComparison.Ordinal);
            JsonElement back = await PropertyAsync(client, documentId, "noteLabel", "BackColor");
            Assert.Equal("Control", back.GetProperty("valueText").GetString());
            Assert.False(back.GetProperty("isDefault").GetBoolean());
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "noteLabel" }, name = "ForeColor", value = "ControlText" });
            Assert.Contains("            this.noteLabel.ForeColor = System.Drawing.SystemColors.ControlText;\n", Text(documentId), StringComparison.Ordinal);
            Assert.False((await PropertyAsync(client, documentId, "noteLabel", "ForeColor")).GetProperty("isDefault").GetBoolean());

            // The font it shows is the family the code asks for (Segoe UI), the base's: given to it, nothing is written.
            // Another one given to it is its own from then on.
            string font = (await PropertyAsync(client, documentId, "noteLabel", "Font")).GetProperty("valueText").GetString()!;
            Assert.StartsWith("Segoe UI, ", font, StringComparison.Ordinal);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "noteLabel" }, name = "Font", value = font });
            Assert.DoesNotContain("noteLabel.Font", Text(documentId), StringComparison.Ordinal);
            font = font.Replace(", 9pt", ", 10pt", StringComparison.Ordinal);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "noteLabel" }, name = "Font", value = font });
            Assert.Contains("            this.noteLabel.Font = new System.Drawing.Font(\"Segoe UI\", 10F", Text(documentId), StringComparison.Ordinal);
            Assert.False((await PropertyAsync(client, documentId, "noteLabel", "Font")).GetProperty("isDefault").GetBoolean());
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "noteLabel" }, name = "Font" });
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "noteLabel" }, name = "ForeColor" });
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "noteLabel" }, name = "BackColor" });
            Assert.Equal(original, Text(documentId));
            Assert.Equal("WhiteSmoke", (await PropertyAsync(client, documentId, "noteLabel", "BackColor")).GetProperty("valueText").GetString());
        }
    }

    /// <summary>
    ///  the form is larger than its base, which anchors closeButton to its bottom right. Where the button is
    ///  shown is the base's place: a drag away writes its Location, and the drag back removes the statement.
    /// </summary>
    [Fact]
    public async Task AnAnchoredInheritedControl_InALargerForm_DragsBackToTheBasesPlace()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            string original = Text(documentId);
            (string session, double left, double top) = await BeginMoveAsync(client, documentId, "closeButton");
            await CallAsync(client, "drag/commit", new { sessionId = session, bounds = new[] { new { componentId = "closeButton", bounds = new { x = left - 40, y = top - 10, width = 75, height = 23 } } } });
            string moved = Text(documentId);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(moved, @"this\.closeButton\.Location = "));
            Assert.DoesNotContain("closeButton.Size", moved, StringComparison.Ordinal);

            (session, left, top) = await BeginMoveAsync(client, documentId, "closeButton");
            await CallAsync(client, "drag/commit", new { sessionId = session, bounds = new[] { new { componentId = "closeButton", bounds = new { x = left + 40, y = top + 10, width = 75, height = 23 } } } });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>A request that must be refused: its error message (nothing changed is checked by the caller).</summary>
    private static async Task<string> RefusedAsync(TestClient client, string method, object parameters)
    {
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9000 + Random.Shared.Next(1000), method, @params = parameters }));
        Assert.True(response.TryGetProperty("error", out JsonElement error), $"{method} was not refused.");
        return error.GetProperty("message").GetString()!;
    }

    /// <summary>
    ///  a protected inherited control is selected with handles and edited, but never deleted, cut, renamed,
    ///  moved to another container or reordered: each is refused with the reason, and the file does not change.
    /// </summary>
    [Fact]
    public async Task AnInheritedControl_IsNotDeletedRenamedOrReparented()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement[] glyphs = await SelectAsync(client, documentId, "okButton");
            Assert.Contains(glyphs, g => g.GetProperty("kind").GetString() == "grabHandle");
            Assert.True((await PropertyAsync(client, documentId, "okButton", "Name")).GetProperty("isReadOnly").GetBoolean());

            Assert.Contains("inherited from the base class", await RefusedAsync(client, "component/delete", new { documentId, componentIds = new[] { "okButton" } }), StringComparison.Ordinal);
            Assert.Contains("cannot be cut", await RefusedAsync(client, "clipboard/cut", new { documentId, componentIds = new[] { "contentPanel" } }), StringComparison.Ordinal);
            Assert.Contains("cannot be renamed", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Name", value = "acceptButton" }), StringComparison.Ordinal);
            Assert.Contains("moved in the outline", await RefusedAsync(client, "component/move", new { documentId, componentIds = new[] { "okButton" }, parentId = "contentPanel", index = 0 }), StringComparison.Ordinal);
            Assert.Equal(original, Text(documentId));

            // Bring to Front leaves an inherited control where the base put it.
            await SelectAsync(client, documentId, "okButton");
            await CallAsync(client, "command/invoke", new { documentId, commandId = "format.bringToFront" });
            Assert.Equal(original, Text(documentId));

            // The derived form's own control in the inherited panel is deleted as any other.
            await CallAsync(client, "component/delete", new { documentId, componentIds = new[] { "agreeCheckBox" } });
            Assert.DoesNotContain("agreeCheckBox", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  B3 of a shadowed property of an inherited form is written against what the base class
    ///  gives it. The base form is topmost and centered on the screen, shows okButton and hides hintLabel: those are the
    ///  values without a statement (the grid's defaults), and only another value is written.
    /// </summary>
    [Fact]
    public async Task AShadowedProperty_IsWrittenAgainstTheBaseClass()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string before = Text(documentId);
            JsonElement form = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { root } });
            JsonElement Row(JsonElement list, string name) => list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);
            Assert.True(Row(form, "TopMost").GetProperty("value").GetBoolean());
            Assert.True(Row(form, "TopMost").GetProperty("isDefault").GetBoolean());
            Assert.Equal("CenterScreen", Row(form, "StartPosition").GetProperty("valueText").GetString());
            Assert.True(Row(form, "StartPosition").GetProperty("isDefault").GetBoolean());

            // The base's value: no statement. Another: the statement, and back.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "TopMost", value = true });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "StartPosition", value = "CenterScreen" });
            Assert.Equal(before, Text(documentId));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "TopMost", value = false });
            Assert.Equal(["            this.TopMost = false;"], Text(documentId).Split('\n').Except(before.Split('\n')));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "TopMost", value = true });
            Assert.Equal(before, Text(documentId));

            // A control the base shows, on a form that base instance never showed: visible by itself.
            JsonElement shown = Row(await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "okButton" } }), "Visible");
            Assert.True(shown.GetProperty("value").GetBoolean());
            Assert.True(shown.GetProperty("isDefault").GetBoolean());
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Visible", value = false });
            Assert.Equal(["            this.okButton.Visible = false;"], Text(documentId).Split('\n').Except(before.Split('\n')));
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "okButton" }, name = "Visible" });
            Assert.Equal(before, Text(documentId));

            // A control the base hides: hidden by itself; showing it is the statement (in a section of its own).
            JsonElement hidden = Row(await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "hintLabel" } }), "Visible");
            Assert.False(hidden.GetProperty("value").GetBoolean());
            Assert.True(hidden.GetProperty("isDefault").GetBoolean());
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "hintLabel" }, name = "Visible", value = false });
            Assert.Equal(before, Text(documentId));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "hintLabel" }, name = "Visible", value = true });
            Assert.Equal(["            this.hintLabel.Visible = true;"], Text(documentId).Split('\n').Except(before.Split('\n')).Where(l => !l.Contains("//", StringComparison.Ordinal)));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // The source writer knows the base class's components after an edit and an undo too (a local of such
            // a name would not stand for the component).
            Assert.Equal(["baseToolTip", "contentPanel", "hintLabel", "okButton", "titleLabel"], _server.Documents.Find(documentId)!.File!.Editor.InheritedNames.Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    ///  a control inherited from a private field is shown only: no handles, its properties (and name) read-only,
    ///  and property, event and drag requests on it are refused.
    /// </summary>
    [Fact]
    public async Task AReadOnlyInheritedControl_IsShownOnly()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement[] glyphs = await SelectAsync(client, documentId, "titleLabel");
            Assert.Contains(glyphs, g => g.GetProperty("kind").GetString() == "selectionBorder");
            Assert.DoesNotContain(glyphs, g => g.GetProperty("kind").GetString() == "grabHandle");

            JsonElement[] items = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "titleLabel" } })).GetProperty("properties").EnumerateArray()];
            Assert.NotEmpty(items);
            Assert.All(items, i => Assert.True(i.GetProperty("isReadOnly").GetBoolean(), i.GetProperty("name").GetString()));
            Assert.Equal("Inherited base", items.Single(i => i.GetProperty("name").GetString() == "Text").GetProperty("valueText").GetString());

            Assert.Contains("inherited read-only", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "titleLabel" }, name = "Text", value = "Changed" }), StringComparison.Ordinal);
            Assert.Contains("inherited read-only", await RefusedAsync(client, "property/reset", new { documentId, componentIds = new[] { "titleLabel" }, name = "Text" }), StringComparison.Ordinal);
            Assert.Contains("inherited read-only", await RefusedAsync(client, "event/set", new { documentId, componentId = "titleLabel", eventName = "Click", handler = "titleLabel_Click" }), StringComparison.Ordinal);
            Assert.Contains("locked", await RefusedAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "titleLabel" }, pointer = new { x = 0, y = 0 } }), StringComparison.Ordinal);
            Assert.Contains("inherited from the base class", await RefusedAsync(client, "component/delete", new { documentId, componentIds = new[] { "titleLabel" } }), StringComparison.Ordinal);
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  the requests D-142 left open on a read-only inherited control are refused too (the tab order, a property's
    ///  editor), and the grid offers no editor on it.
    /// </summary>
    [Fact]
    public async Task AReadOnlyInheritedControl_HasNoEditorsAndNoTabOrder()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string original = Text(documentId);
            JsonElement[] items = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "titleLabel" } })).GetProperty("properties").EnumerateArray()];
            Assert.All(items, i => Assert.Equal("none", i.GetProperty("editor").GetString()));
            // The same properties have editors on a control the form may change.
            JsonElement[] own = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "okButton" } })).GetProperty("properties").EnumerateArray()];
            Assert.NotEqual("none", own.Single(i => i.GetProperty("name").GetString() == "Anchor").GetProperty("editor").GetString());

            Assert.Contains("inherited read-only", await RefusedAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "titleLabel" }, name = "Anchor" }), StringComparison.Ordinal);
            Assert.Contains("inherited read-only", await RefusedAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "titleLabel" }, name = "Font" }), StringComparison.Ordinal);

            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.tabOrder" });
            Assert.Contains("inherited read-only", await RefusedAsync(client, "tabOrder/set", new { documentId, componentId = "titleLabel" }), StringComparison.Ordinal);
            Assert.Equal(original, Text(documentId));

            // The next click still gives the first index: the refused one took none.
            await CallAsync(client, "tabOrder/set", new { documentId, componentId = "okButton" });
            Assert.Contains("            this.okButton.TabIndex = 0;\n", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  a component is not renamed to the name of an inherited one (the base's field is not in this file), nor to a
    ///  name that differs from one only by case; the file does not change.
    /// </summary>
    [Fact]
    public async Task ARename_ToAnInheritedName_IsRefused()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string original = Text(documentId);
            foreach (string taken in new[] { "okButton", "titleLabel", "baseToolTip", "OKBUTTON", "inheritedform" })
            {
                Assert.Contains("not a valid, unused name", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "agreeCheckBox" }, name = "Name", value = taken }), StringComparison.Ordinal);
            }

            Assert.Equal(original, Text(documentId));

            // A change of case alone is the component's own name still.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "agreeCheckBox" }, name = "Name", value = "AgreeCheckBox" });
            Assert.Contains("private System.Windows.Forms.CheckBox AgreeCheckBox;", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  the base sets okButton's tool tip ("Accept") with its protected ToolTip. That value is the default here;
    ///  clearing it writes the call with the empty text (dropping the edit would bring "Accept" back), and Reset removes it.
    /// </summary>
    [Fact]
    public async Task AnInheritedExtenderValue_IsWrittenAgainstTheBase()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            const string Tip = "ToolTip@baseToolTip";
            string original = Text(documentId);
            JsonElement tip = await PropertyAsync(client, documentId, "okButton", Tip);
            Assert.Equal("Accept", tip.GetProperty("valueText").GetString());
            Assert.True(tip.GetProperty("isDefault").GetBoolean());

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = Tip, value = "" });
            Assert.Contains("            this.baseToolTip.SetToolTip(this.okButton, \"\");\n", Text(documentId), StringComparison.Ordinal);
            tip = await PropertyAsync(client, documentId, "okButton", Tip);
            Assert.Equal("", tip.GetProperty("valueText").GetString());
            Assert.False(tip.GetProperty("isDefault").GetBoolean());

            // Back to the base's text: no statement; and Reset from another text goes to the base's too.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = Tip, value = "Accept" });
            Assert.Equal(original, Text(documentId));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = Tip, value = "Save it" });
            Assert.Contains("this.baseToolTip.SetToolTip(this.okButton, \"Save it\");", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "okButton" }, name = Tip });
            Assert.Equal(original, Text(documentId));
            Assert.Equal("Accept", (await PropertyAsync(client, documentId, "okButton", Tip)).GetProperty("valueText").GetString());

            // The form's own control: the tool tip's default is the empty text, as on any form.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "agreeCheckBox" }, name = Tip, value = "Agree" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "agreeCheckBox" }, name = Tip, value = "" });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>a copy of an inherited control is the derived form's own: pasted with a field and a creation.</summary>
    [Fact]
    public async Task ACopyOfAnInheritedControl_IsTheFormsOwn()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            await CallAsync(client, "clipboard/copy", new { documentId, componentIds = new[] { "okButton" } });
            JsonElement pasted = await CallAsync(client, "clipboard/paste", new { documentId });
            string name = pasted.GetProperty("componentIds")[0].GetString()!;
            Assert.NotEqual("okButton", name);
            string text = Text(documentId);
            Assert.Contains($"this.{name} = new System.Windows.Forms.Button();", text, StringComparison.Ordinal);
            Assert.Contains($"private System.Windows.Forms.Button {name};", text, StringComparison.Ordinal);
            Assert.Contains($"this.{name}.Text = \"Save\";", text, StringComparison.Ordinal);
        }
    }
}

/// <summary>
///  Inherited members beyond the corpus's. The copy's base form gets a private ToolTip (baseToolTip, protected in
///  the corpus), a private list box (privateList), a protected one with an item (sharedList) and a protected image
///  list (baseImages), and a protected menu strip with one item (baseMenu). The collections of InheritedListsForm's
///  base are edited here.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class InheritedMembersTests : FormServerTests
{
    private protected override SampleProject CreateSample()
    {
        SampleProject sample = SampleProject.Copy("Corpus");
        string path = Path.Combine(sample.Directory, "InheritedBaseForm.Designer.cs");
        string text = File.ReadAllText(path);
        string changed = text
            .Replace("            this.SuspendLayout();\n", "            this.privateList = new System.Windows.Forms.ListBox();\n            this.sharedList = new System.Windows.Forms.ListBox();\n            this.baseImages = new System.Windows.Forms.ImageList(this.components);\n"
                + "            this.baseMenu = new System.Windows.Forms.MenuStrip();\n            this.baseFileItem = new System.Windows.Forms.ToolStripMenuItem();\n            this.baseMenu.SuspendLayout();\n            this.SuspendLayout();\n", StringComparison.Ordinal)
            .Replace("            this.Controls.Add(this.okButton);\n",
                "            this.privateList.Location = new System.Drawing.Point(120, 4);\n            this.privateList.Name = \"privateList\";\n            this.privateList.Size = new System.Drawing.Size(60, 24);\n"
                + "            this.sharedList.Items.AddRange(new object[] {\n            \"One\"});\n            this.sharedList.Location = new System.Drawing.Point(190, 4);\n            this.sharedList.Name = \"sharedList\";\n            this.sharedList.Size = new System.Drawing.Size(60, 24);\n"
                + "            this.baseMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {\n            this.baseFileItem});\n            this.baseMenu.Location = new System.Drawing.Point(0, 0);\n            this.baseMenu.Name = \"baseMenu\";\n            this.baseMenu.Size = new System.Drawing.Size(360, 24);\n"
                + "            this.baseFileItem.Name = \"baseFileItem\";\n            this.baseFileItem.Size = new System.Drawing.Size(37, 20);\n            this.baseFileItem.Text = \"File\";\n"
                + "            this.Controls.Add(this.privateList);\n            this.Controls.Add(this.sharedList);\n            this.Controls.Add(this.okButton);\n            this.Controls.Add(this.baseMenu);\n", StringComparison.Ordinal)
            .Replace("            this.ResumeLayout(false);\n", "            this.baseMenu.ResumeLayout(false);\n            this.baseMenu.PerformLayout();\n            this.ResumeLayout(false);\n", StringComparison.Ordinal)
            .Replace("        protected System.Windows.Forms.ToolTip baseToolTip;\n",
                "        private System.Windows.Forms.ToolTip baseToolTip;\n        private System.Windows.Forms.ListBox privateList;\n        protected System.Windows.Forms.ListBox sharedList;\n        protected System.Windows.Forms.ImageList baseImages;\n        protected System.Windows.Forms.MenuStrip baseMenu;\n        private System.Windows.Forms.ToolStripMenuItem baseFileItem;\n", StringComparison.Ordinal);
        Assert.Equal(5, new[] { "this.privateList = new", "this.Controls.Add(this.sharedList)", "private System.Windows.Forms.ToolTip baseToolTip", "this.baseMenu.PerformLayout();", "protected System.Windows.Forms.MenuStrip baseMenu;" }.Count(s => changed.Contains(s, StringComparison.Ordinal)));
        File.WriteAllText(path, changed);

        // a derived form that sets its size outside the layout calls (the anchored controls of the base follow it).
        string lists = Path.Combine(sample.Directory, "InheritedListsForm.Designer.cs");
        string sized = File.ReadAllText(lists)
            .Replace("            this.SuspendLayout();\n", "", StringComparison.Ordinal)
            .Replace("            this.ResumeLayout(false);\n            this.PerformLayout();\n", "", StringComparison.Ordinal);
        Assert.DoesNotContain("Layout", sized, StringComparison.Ordinal);
        File.WriteAllText(lists, sized);

        // values edited in place. The lists' base form gets a tree with one node and a list view with one item.
        string listsBase = Path.Combine(sample.Directory, "InheritedListsBaseForm.Designer.cs");
        string valued = File.ReadAllText(listsBase)
            .Replace("            this.closeButton = new System.Windows.Forms.Button();\n", "            this.closeButton = new System.Windows.Forms.Button();\n            this.baseTree = new System.Windows.Forms.TreeView();\n            this.baseView = new System.Windows.Forms.ListView();\n", StringComparison.Ordinal)
            .Replace("            this.Controls.Add(this.closeButton);\n",
                "            this.baseTree.Location = new System.Drawing.Point(60, 226);\n            this.baseTree.Name = \"baseTree\";\n            this.baseTree.Nodes.AddRange(new System.Windows.Forms.TreeNode[] {\n            new System.Windows.Forms.TreeNode(\"Root\")});\n            this.baseTree.Size = new System.Drawing.Size(100, 60);\n"
                + "            this.baseView.Items.AddRange(new System.Windows.Forms.ListViewItem[] {\n            new System.Windows.Forms.ListViewItem(\"Alpha\")});\n            this.baseView.Location = new System.Drawing.Point(170, 226);\n            this.baseView.Name = \"baseView\";\n            this.baseView.Size = new System.Drawing.Size(100, 60);\n"
                + "            this.Controls.Add(this.baseTree);\n            this.Controls.Add(this.baseView);\n            this.Controls.Add(this.closeButton);\n", StringComparison.Ordinal)
            .Replace("        protected System.Windows.Forms.Button closeButton;\n", "        protected System.Windows.Forms.Button closeButton;\n        protected System.Windows.Forms.TreeView baseTree;\n        protected System.Windows.Forms.ListView baseView;\n", StringComparison.Ordinal);
        Assert.Equal(3, new[] { "this.baseTree = new", "this.Controls.Add(this.baseView)", "protected System.Windows.Forms.ListView baseView;" }.Count(s => valued.Contains(s, StringComparison.Ordinal)));
        File.WriteAllText(listsBase, valued);
        return sample;
    }

    private async Task<JsonElement[]> PropertiesAsync(TestClient client, int documentId, string id)
        => [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { id } })).GetProperty("properties").EnumerateArray()];

    private async Task<JsonElement[]> ActionsAsync(TestClient client, int documentId, string id)
        => [.. (await CallAsync(client, "action/list", new { documentId, componentId = id })).GetProperty("items").EnumerateArray()];

    private static async Task<string> RefusedAsync(TestClient client, string method, object parameters)
    {
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9000 + Random.Shared.Next(1000), method, @params = parameters }));
        Assert.True(response.TryGetProperty("error", out JsonElement error), $"{method} was not refused.");
        return error.GetProperty("message").GetString()!;
    }

    /// <summary>
    ///  A list box has a smart tag (Edit Items); one the base keeps in a private field has none: no glyph when it is
    ///  selected, no items, and invoking one is refused.
    /// </summary>
    [Fact]
    public async Task AReadOnlyInheritedControl_HasNoSmartTag()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            JsonElement[] glyphs = await SelectAsync(client, documentId, "privateList");
            Assert.Contains(glyphs, g => g.GetProperty("kind").GetString() == "selectionBorder");
            Assert.DoesNotContain(glyphs, g => g.GetProperty("kind").GetString() == "smartTag");
            Assert.Empty(await ActionsAsync(client, documentId, "privateList"));
            Assert.Contains("inherited read-only", await RefusedAsync(client, "action/invoke", new { documentId, componentId = "privateList", actionId = "0:DisplayMember", value = "Name" }), StringComparison.Ordinal);

            // The protected one keeps its smart tag.
            glyphs = await SelectAsync(client, documentId, "sharedList");
            Assert.Contains(glyphs, g => g.GetProperty("kind").GetString() == "smartTag");
            Assert.NotEmpty(await ActionsAsync(client, documentId, "sharedList"));
        }
    }

    /// <summary>
    ///  an inherited control's collection has its editor again, in the grid and in the smart tag (the items this
    ///  form adds are written after the base's). An inherited image list's images are still the base's alone: no
    ///  editor, and opening one is refused with the reason.
    /// </summary>
    [Fact]
    public async Task AnInheritedCollection_HasItsEditor_AnInheritedImageListHasNone()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string original = Text(documentId);
            Assert.Equal("modal", (await PropertiesAsync(client, documentId, "sharedList")).Single(i => i.GetProperty("name").GetString() == "Items").GetProperty("editor").GetString());
            JsonElement edit = (await ActionsAsync(client, documentId, "sharedList")).Single(i => i.GetProperty("displayName").GetString() == "Edit Items").GetProperty("property");
            Assert.Equal("modal", edit.GetProperty("editor").GetString());

            Assert.Equal("none", (await PropertiesAsync(client, documentId, "baseImages")).Single(i => i.GetProperty("name").GetString() == "Images").GetProperty("editor").GetString());
            string message = await RefusedAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "baseImages" }, name = "Images" });
            Assert.Contains("collection inherited from the base class", message, StringComparison.Ordinal);
            Assert.Contains("base class's resources", message, StringComparison.Ordinal);

            // A private control's collection: nothing of it is edited here.
            Assert.Contains("inherited read-only", await RefusedAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "privateList" }, name = "Items" }), StringComparison.Ordinal);
            Assert.Equal(original, Text(documentId));

            // Its other properties are set as before.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "sharedList" }, name = "Sorted", value = true });
            Assert.Contains("            this.sharedList.Sorted = true;\n", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  a menu item added to an inherited menu strip by its smart tag is this form's component, and the strip's
    ///  AddRange in this file names it alone: the base class's code adds its own item, which is there once.
    /// </summary>
    [Fact]
    public async Task AnItemAddedToAnInheritedStrip_IsNamedAlone()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string original = Text(documentId);
            Task<string[]> ItemsAsync() => LiveAsync(documentId, d => ((System.Windows.Forms.MenuStrip)d.Find("baseMenu")!).Items.Cast<System.Windows.Forms.ToolStripItem>().Select(i => $"{i.Site?.Name}").ToArray());
            Assert.Equal(["baseFileItem"], await ItemsAsync());
            JsonElement add = (await ActionsAsync(client, documentId, "baseMenu")).Single(i => i.GetProperty("displayName").GetString() == "Add Menu Item");
            await CallAsync(client, "action/invoke", new { documentId, componentId = "baseMenu", actionId = add.GetProperty("id").GetString() });
            string text = Text(documentId);
            string name = System.Text.RegularExpressions.Regex.Match(text, @"this\.(\w+) = new System\.Windows\.Forms\.ToolStripMenuItem\(\);").Groups[1].Value;
            Assert.NotEqual("", name);
            Assert.Contains($"            this.baseMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {{\n                        this.{name}}});\n", text, StringComparison.Ordinal);
            Assert.DoesNotContain("baseFileItem", text, StringComparison.Ordinal);
            Assert.Equal(["baseFileItem", name], await ItemsAsync());

            // A second one joins the first in this file's AddRange.
            await CallAsync(client, "action/invoke", new { documentId, componentId = "baseMenu", actionId = add.GetProperty("id").GetString() });
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(Text(documentId), @"baseMenu\.Items\.AddRange"));
            Assert.Equal(3, (await ItemsAsync()).Length);
            Assert.Equal("baseFileItem", (await ItemsAsync())[0]);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(text, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>An open editor dialog: clicks in its client area (of the size given), keys, and its end.</summary>
    private sealed class Dialog(InheritedMembersTests tests, TestClient client, int editorId, int left, int top)
    {
        private static readonly object s_none = new { ctrl = false, shift = false, alt = false, meta = false };

        public async Task ClickAsync(int x, int y)
        {
            foreach (string kind in new[] { "down", "up" })
            {
                await tests.CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = left + x, y = top + y }, button = "left", modifiers = s_none, clickCount = 1 });
            }
        }

        public async Task PressAsync(string key, bool ctrl = false)
        {
            foreach (string kind in new[] { "down", "up" })
            {
                await tests.CallAsync(client, "input/key", new { documentId = editorId, kind, key, code = key, modifiers = new { ctrl, shift = false, alt = false, meta = false } });
            }
        }

        public async Task TypeAsync(string text)
        {
            foreach (char c in text)
            {
                await PressAsync(c.ToString());
            }
        }

        /// <summary>Clicks a part of winforms-nt's dialog by its name ("ok", "add", "down", "addRoot"...), wherever its layout puts it.</summary>
        public async Task ClickPartAsync(string part)
        {
            System.Drawing.Point at = await EditorControls.Part(part);
            await ClickAsync(at.X, at.Y);
        }

        /// <summary>Whether the editor closed as committed.</summary>
        public async Task<bool> ClosedAsync() => Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean();
    }

    /// <summary>Opens a property's dialog; its client area is found inside its frame and caption, its parts by name.</summary>
    private async Task<Dialog> OpenDialogAsync(TestClient client, int documentId, string id, string name)
    {
        Assert.Equal("modal", (await PropertiesAsync(client, documentId, id)).Single(i => i.GetProperty("name").GetString() == name).GetProperty("editor").GetString());
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { id }, name });
        int frameWidth = opened.GetProperty("size").GetProperty("width").GetInt32(), frameHeight = opened.GetProperty("size").GetProperty("height").GetInt32();
        System.Drawing.Point origin = await EditorControls.ClientOrigin(frameWidth, frameHeight);
        return new Dialog(this, client, opened.GetProperty("editorDocumentId").GetInt32(), origin.X, origin.Y);
    }

    /// <summary>winforms-nt's string collection editor: the text box has the focus; OK is the part "ok".</summary>
    private Task<Dialog> OpenStringsAsync(TestClient client, int documentId, string id, string name) => OpenDialogAsync(client, documentId, id, name);

    /// <summary>winforms-nt's collection editors (the Tree Node Editor too): "add" ("addRoot" for nodes), "down", "ok".</summary>
    private Task<Dialog> OpenCollectionAsync(TestClient client, int documentId, string id, string name) => OpenDialogAsync(client, documentId, id, name);

    /// <summary>
    ///  Renames a root node in the open Tree Node Editor, as the user does there: winforms-nt's editor edits copies of
    ///  the nodes (Cancel leaves the tree as it was), and OK puts the copies in the tree.
    /// </summary>
    private static Task RenameNodeInTheDialogAsync(int index, string text)
        => EditorControls.InEditorAsync(form => EditorTrees(form).Single().Nodes[index].Text = text);

    private static IEnumerable<System.Windows.Forms.TreeView> EditorTrees(System.Windows.Forms.Control control)
        => control.Controls.Cast<System.Windows.Forms.Control>().SelectMany(c => EditorTrees(c).Prepend(c)).OfType<System.Windows.Forms.TreeView>();

    private Task<T> LiveAsync<T>(int documentId, Func<Serialization.LoadedDesign, T> read)
        => Core.Platform.UiThread.Current.InvokeAsync(() => read(_server.Documents.Find(documentId)!.File!.Design!));

    /// <summary>The last WFD6002 problem (what the host said after an editor closed) among the notifications, or null.</summary>
    private static string? Said(TestClient client)
        => client.Notifications.Where(n => n.GetProperty("method").GetString() == "diagnostics/update")
            .SelectMany(n => Params(n).GetProperty("diagnostics").EnumerateArray())
            .LastOrDefault(d => d.GetProperty("code").GetString() == "WFD6002") is { ValueKind: JsonValueKind.Object } said ? said.GetProperty("message").GetString() : null;

    /// <summary>
    ///  the Items editor of an inherited list box shows the base's two items and what this form adds. A line
    ///  added after them is written alone, as one AddRange in the list's section of this file (golden), and the form
    ///  has the base's items once; a second edit replaces that AddRange; each is one undo step.
    /// </summary>
    [Fact]
    public async Task ItemsAddedToAnInheritedList_AreWrittenAlone()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            string original = Text(documentId);
            Task<string[]> ItemsAsync() => LiveAsync(documentId, d => ((System.Windows.Forms.ListBox)d.Find("itemsList")!).Items.Cast<string>().ToArray());
            Assert.Equal(["One", "Two"], await ItemsAsync());

            Dialog dialog = await OpenStringsAsync(client, documentId, "itemsList", "Items");
            await dialog.PressAsync("End", ctrl: true);
            await dialog.TypeAsync("\nThree");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            await AssertGoldenAsync("Inherited_ItemsEditor", documentId);
            string once = Text(documentId);
            Assert.DoesNotContain("\"One\"", once, StringComparison.Ordinal);
            Assert.Equal(["One", "Two", "Three"], await ItemsAsync());

            // Again: the editor shows the three; a fourth is added to this file's AddRange.
            dialog = await OpenStringsAsync(client, documentId, "itemsList", "Items");
            await dialog.PressAsync("End", ctrl: true);
            await dialog.TypeAsync("\nFour");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            Assert.Contains("            this.itemsList.Items.AddRange(new object[] {\n                        \"Three\",\n                        \"Four\"});\n", Text(documentId), StringComparison.Ordinal);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(Text(documentId), @"itemsList\.Items\.AddRange"));
            Assert.Equal(["One", "Two", "Three", "Four"], await ItemsAsync());

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(once, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.Equal(["One", "Two"], await ItemsAsync());
            await CallAsync(client, "redo", new { documentId });
            Assert.Equal(once, Text(documentId));
        }
    }

    /// <summary>
    ///  an item of the base class removed in the editor cannot be written here. The editor closes as not
    ///  committed, the file is unchanged, the reason is reported, and the design is loaded again: the list has the
    ///  base's items back (the editor had changed it in place). Nothing is left to undo, and the session goes on.
    /// </summary>
    [Fact]
    public async Task RemovingABaseItem_IsRefused_AndTheDesignIsLoadedAgain()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            string original = Text(documentId);
            Task<string[]> ItemsAsync() => LiveAsync(documentId, d => ((System.Windows.Forms.ListBox)d.Find("itemsList")!).Items.Cast<string>().ToArray());

            // "Two" and its line break are deleted, and a line is added: the base's second item is gone.
            Dialog dialog = await OpenStringsAsync(client, documentId, "itemsList", "Items");
            await dialog.PressAsync("End", ctrl: true);
            for (int i = 0; i < 3; i++)
            {
                await dialog.PressAsync("Backspace");
            }

            await dialog.TypeAsync("Mine");
            await dialog.ClickPartAsync("ok");
            Assert.False(await dialog.ClosedAsync());
            Assert.Equal(original, Text(documentId));
            Assert.Contains("The base class's items cannot be removed or changed here", Said(client), StringComparison.Ordinal);
            Assert.Equal(["One", "Two"], await ItemsAsync());
            Assert.False(_server.Documents.Find(documentId)!.File!.CanUndo);

            // The session goes on: an added item is written, and undone.
            dialog = await OpenStringsAsync(client, documentId, "itemsList", "Items");
            await dialog.PressAsync("End", ctrl: true);
            await dialog.TypeAsync("\nThree");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            Assert.Equal(["One", "Two", "Three"], await ItemsAsync());
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  a column added to an inherited list view in the collection editor is this form's component (its field,
    ///  creation and section), and the list's AddRange in this file names it alone (golden). The base's columns moved
    ///  in the editor are refused.
    /// </summary>
    [Fact]
    public async Task AColumnAddedToAnInheritedListView_IsTheFormsOwn()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            string original = Text(documentId);
            Task<string[]> ColumnsAsync() => LiveAsync(documentId, d => ((System.Windows.Forms.ListView)d.Find("columnsView")!).Columns.Cast<System.Windows.Forms.ColumnHeader>().Select(c => $"{c.Site?.Name}").ToArray());
            Assert.Equal(["nameColumn", "sizeColumn"], await ColumnsAsync());

            Dialog dialog = await OpenCollectionAsync(client, documentId, "columnsView", "Columns");
            await dialog.ClickPartAsync("add");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            await AssertGoldenAsync("Inherited_ColumnsEditor", documentId);
            string text = Text(documentId);
            Assert.Contains("            this.columnsView.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {\n                        this.columnHeader1});\n", text, StringComparison.Ordinal);
            Assert.Contains("        private System.Windows.Forms.ColumnHeader columnHeader1;\n", text, StringComparison.Ordinal);
            Assert.DoesNotContain("nameColumn", text, StringComparison.Ordinal);
            Assert.Equal(["nameColumn", "sizeColumn", "columnHeader1"], await ColumnsAsync());
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // The down arrow on the first column, the base's: its order is the base's. Nothing of it is written, the
            // design is loaded again, and the user is told.
            dialog = await OpenCollectionAsync(client, documentId, "columnsView", "Columns");
            await dialog.ClickPartAsync("down");
            await dialog.ClickPartAsync("ok");
            Assert.False(await dialog.ClosedAsync());
            Assert.Equal(original, Text(documentId));
            Assert.Contains("stay first and in the base's order", Said(client), StringComparison.Ordinal);
            Assert.Equal(["nameColumn", "sizeColumn"], await ColumnsAsync());

            // A change on a column kept in a private field of the base class (here made as the dialog's grid makes
            // it, on the column itself) is not written; the column added with it is, and the user is told.
            dialog = await OpenCollectionAsync(client, documentId, "columnsView", "Columns");
            await LiveAsync(documentId, d => ((System.Windows.Forms.ListView)d.Find("columnsView")!).Columns[0].Width = 77);
            await dialog.ClickPartAsync("add");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            Assert.Contains("Not written: nameColumn.Width", Said(client), StringComparison.Ordinal);
            Assert.Contains("        private System.Windows.Forms.ColumnHeader columnHeader1;\n", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("nameColumn", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(120, await LiveAsync(documentId, d => ((System.Windows.Forms.ListView)d.Find("columnsView")!).Columns[0].Width));
            Assert.Equal(["nameColumn", "sizeColumn", "columnHeader1"], await ColumnsAsync());
        }
    }

    /// <summary>Every WFD6002 message among the notifications so far.</summary>
    private static string[] AllSaid(TestClient client)
        => [.. client.Notifications.Where(n => n.GetProperty("method").GetString() == "diagnostics/update")
            .SelectMany(n => Params(n).GetProperty("diagnostics").EnumerateArray())
            .Where(d => d.GetProperty("code").GetString() == "WFD6002").Select(d => d.GetProperty("message").GetString()!)];

    /// <summary>
    ///  the user's work is not thrown away. A line typed before the base's items is this form's item:
    ///  it is written, and the design, loaded again, has it after the base's, with a warning. The dialog says on
    ///  opening which items are the base's.
    /// </summary>
    [Fact]
    public async Task AnItemPutBeforeTheBases_IsWrittenAfterThem_WithAWarning()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            string original = Text(documentId);
            Task<string[]> ItemsAsync() => LiveAsync(documentId, d => ((System.Windows.Forms.ListBox)d.Find("itemsList")!).Items.Cast<string>().ToArray());
            Dialog dialog = await OpenStringsAsync(client, documentId, "itemsList", "Items");
            Assert.Contains(AllSaid(client), m => m.StartsWith("The first 2 items of Items of itemsList are the base class's and cannot be changed here", StringComparison.Ordinal));
            await dialog.PressAsync("Home", ctrl: true);
            await dialog.TypeAsync("Zero\n");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            Assert.Contains("            this.itemsList.Items.AddRange(new object[] {\n                        \"Zero\"});\n", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("\"One\"", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("stay first and in the base's order", Said(client), StringComparison.Ordinal);
            Assert.Equal(["One", "Two", "Zero"], await ItemsAsync());
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));

            // A sorted list orders its items itself: an added item goes where the order puts it, and nothing is said.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "itemsList" }, name = "Sorted", value = true });
            int said = AllSaid(client).Count(m => m.Contains("stay first", StringComparison.Ordinal));
            dialog = await OpenStringsAsync(client, documentId, "itemsList", "Items");
            await dialog.PressAsync("End", ctrl: true);
            await dialog.TypeAsync("\nAlpha");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            Assert.Contains("            this.itemsList.Items.AddRange(new object[] {\n                        \"Alpha\"});\n", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(["Alpha", "One", "Two"], await ItemsAsync());
            Assert.Equal(said, AllSaid(client).Count(m => m.Contains("stay first", StringComparison.Ordinal)));

            // And it opens again, with the base's items among the others.
            dialog = await OpenStringsAsync(client, documentId, "itemsList", "Items");
            await dialog.PressAsync("End", ctrl: true);
            await dialog.TypeAsync("\nPear");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            Assert.Equal(["Alpha", "One", "Pear", "Two"], await ItemsAsync());
            Assert.DoesNotContain("\"One\"", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  B3 of the review: a value edited in place keeps its identity, so the editors compare the items' code too. A
    ///  tree node of the form's own tree renamed in the dialog (here as the dialog's grid does it, on the node itself)
    ///  is written.
    /// </summary>
    [Fact]
    public async Task ATreeNodeEditedInPlace_IsWritten()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            Dialog dialog = await OpenCollectionAsync(client, documentId, "folderTree", "Nodes");
            await dialog.ClickPartAsync("addRoot");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            string added = Text(documentId);
            Assert.Contains("this.folderTree.Nodes.AddRange", added, StringComparison.Ordinal);

            dialog = await OpenCollectionAsync(client, documentId, "folderTree", "Nodes");
            await RenameNodeInTheDialogAsync(0, "Renamed");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            Assert.Contains("new System.Windows.Forms.TreeNode(\"Renamed\")", Text(documentId), StringComparison.Ordinal);
            Assert.Equal("Renamed", await LiveAsync(documentId, d => ((System.Windows.Forms.TreeView)d.Find("folderTree")!).Nodes[0].Text));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(added, Text(documentId));
        }
    }

    /// <summary>
    ///  B3 and R5 of the review, on an inherited tree and list view. A node this form added, renamed in place, is
    ///  written (the tail's AddRange). The base's node renamed, or the base's list view item changed in a way its code
    ///  does not carry (checked), is refused: nothing is written and the design is loaded again.
    /// </summary>
    [Fact]
    public async Task InheritedValuesEditedInPlace_TheFormsOwnAreWritten_TheBasesAreRefused()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            Task<string[]> NodesAsync() => LiveAsync(documentId, d => ((System.Windows.Forms.TreeView)d.Find("baseTree")!).Nodes.Cast<System.Windows.Forms.TreeNode>().Select(n => n.Text).ToArray());
            Assert.Equal(["Root"], await NodesAsync());
            Dialog dialog = await OpenCollectionAsync(client, documentId, "baseTree", "Nodes");
            await dialog.ClickPartAsync("addRoot");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(Text(documentId), @"new System\.Windows\.Forms\.TreeNode\("));
            Assert.DoesNotContain("\"Root\"", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(2, (await NodesAsync()).Length);

            // The form's own node, renamed in place.
            dialog = await OpenCollectionAsync(client, documentId, "baseTree", "Nodes");
            await RenameNodeInTheDialogAsync(1, "Mine");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            string mine = Text(documentId);
            Assert.Contains("new System.Windows.Forms.TreeNode(\"Mine\")", mine, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Root\"", mine, StringComparison.Ordinal);
            Assert.Equal(["Root", "Mine"], await NodesAsync());

            // The base's node, renamed in place.
            dialog = await OpenCollectionAsync(client, documentId, "baseTree", "Nodes");
            await RenameNodeInTheDialogAsync(0, "Changed");
            await dialog.ClickPartAsync("ok");
            Assert.False(await dialog.ClosedAsync());
            Assert.Contains("The base class's items cannot be removed or changed here", Said(client), StringComparison.Ordinal);
            Assert.Equal(mine, Text(documentId));
            Assert.Equal(["Root", "Mine"], await NodesAsync());

            // The base's list view item, checked: its code is the same, the item is not.
            dialog = await OpenCollectionAsync(client, documentId, "baseView", "Items");
            await LiveAsync(documentId, d => ((System.Windows.Forms.ListView)d.Find("baseView")!).Items[0].Checked = true);
            await dialog.ClickPartAsync("ok");
            Assert.False(await dialog.ClosedAsync());
            Assert.Contains("The base class's items cannot be removed or changed here", Said(client), StringComparison.Ordinal);
            Assert.Equal(mine, Text(documentId));
            Assert.False(await LiveAsync(documentId, d => ((System.Windows.Forms.ListView)d.Find("baseView")!).Items[0].Checked));
        }
    }

    /// <summary>
    ///  N6 of the review: Reset of an inherited property removes its statement. Where there is none and the value is
    ///  still not the base's (an auto-sized label made wider by its text), the Reset is refused with the reason
    ///  instead of doing nothing.
    /// </summary>
    [Fact]
    public async Task AResetWithNothingToRemove_IsRefused_WhenTheValueIsNotTheBases()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            string original = Text(documentId);

            // At the base's value: nothing to do, and nothing is said.
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "closeButton" }, name = "Size" });
            Assert.Equal(original, Text(documentId));

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "noteLabel" }, name = "Text", value = "A remark that is a good deal longer than the note" });
            string longer = Text(documentId);
            Assert.False((await PropertiesAsync(client, documentId, "noteLabel")).Single(i => i.GetProperty("name").GetString() == "Size").GetProperty("isDefault").GetBoolean());
            Assert.Contains("is not set by a statement of this form", await RefusedAsync(client, "property/reset", new { documentId, componentIds = new[] { "noteLabel" }, name = "Size" }), StringComparison.Ordinal);
            Assert.Equal(longer, Text(documentId));
        }
    }

    /// <summary>a column added to an inherited grid is written the same way: its field and section, and an AddRange of it alone.</summary>
    [Fact]
    public async Task AColumnAddedToAnInheritedGrid_IsTheFormsOwn()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenCollectionAsync(client, documentId, "ordersGrid", "Columns");
            await dialog.ClickPartAsync("add");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            string text = Text(documentId);
            Assert.Contains("            this.ordersGrid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {\n                        this.Column1});\n", text, StringComparison.Ordinal);
            Assert.Contains("            this.Column1.Name = \"Column1\";\n", text, StringComparison.Ordinal);
            Assert.DoesNotContain("idColumn", text, StringComparison.Ordinal);
            Assert.Equal(["idColumn", "Column1"], await LiveAsync(documentId, d => ((System.Windows.Forms.DataGridView)d.Find("ordersGrid")!).Columns.Cast<System.Windows.Forms.DataGridViewColumn>().Select(c => c.Name).ToArray()));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  pages added to an inherited tab control are this form's controls, added to it in a section of the tab
    ///  control's own in this file, after the base's page and in the order they were added. The base's page moved in
    ///  the editor is refused.
    /// </summary>
    [Fact]
    public async Task APageAddedToAnInheritedTabControl_ComesAfterTheBases()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            string original = Text(documentId);
            Task<string[]> PagesAsync() => LiveAsync(documentId, d => ((System.Windows.Forms.TabControl)d.Find("pagesTab")!).TabPages.Cast<System.Windows.Forms.TabPage>().Select(p => $"{p.Site?.Name}:{p.Text}").ToArray());
            Assert.Equal(["firstPage:First"], await PagesAsync());

            Dialog dialog = await OpenCollectionAsync(client, documentId, "pagesTab", "TabPages");
            await dialog.ClickPartAsync("add");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            await AssertGoldenAsync("Inherited_TabPagesEditor", documentId);
            string one = Text(documentId);
            Assert.Contains("            // pagesTab\n            // \n            this.pagesTab.Controls.Add(this.tabPage1);\n", one, StringComparison.Ordinal);
            Assert.DoesNotContain("firstPage", one, StringComparison.Ordinal);
            Assert.DoesNotContain("TabPages.AddRange", one, StringComparison.Ordinal);
            Assert.Equal(["firstPage:First", "tabPage1:tabPage1"], await PagesAsync());

            dialog = await OpenCollectionAsync(client, documentId, "pagesTab", "TabPages");
            await dialog.ClickPartAsync("add");
            await dialog.ClickPartAsync("ok");
            Assert.True(await dialog.ClosedAsync(), Said(client));
            Assert.Contains("            this.pagesTab.Controls.Add(this.tabPage1);\n            this.pagesTab.Controls.Add(this.tabPage2);\n", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(["firstPage:First", "tabPage1:tabPage1", "tabPage2:tabPage2"], await PagesAsync());

            // The down arrow on the first page, the base's.
            string two = Text(documentId);
            dialog = await OpenCollectionAsync(client, documentId, "pagesTab", "TabPages");
            await dialog.ClickPartAsync("down");
            await dialog.ClickPartAsync("ok");
            Assert.False(await dialog.ClosedAsync());
            Assert.Equal(two, Text(documentId));
            Assert.Contains("stay first and in the base's order", Said(client), StringComparison.Ordinal);
            Assert.Equal(["firstPage:First", "tabPage1:tabPage1", "tabPage2:tabPage2"], await PagesAsync());

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(one, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
            Assert.Equal(["firstPage:First"], await PagesAsync());
        }
    }

    /// <summary>
    ///  this copy's InheritedListsForm sets its larger ClientSize outside SuspendLayout and ResumeLayout (see
    ///  <see cref="CreateSample"/>), so the base's anchored closeButton follows the form's corner, from (313, 265) to
    ///  (373, 305). That place is the base's: shown as the default, and not written when given as a value.
    /// </summary>
    [Fact]
    public async Task AnAnchoredInheritedControl_ThatFollowedTheFormsSize_HasItsShownPlaceAsTheBases()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedListsForm");
        await using (client)
        {
            string original = Text(documentId);
            Assert.DoesNotContain("SuspendLayout", original, StringComparison.Ordinal);
            JsonElement location = (await PropertiesAsync(client, documentId, "closeButton")).Single(i => i.GetProperty("name").GetString() == "Location");
            Assert.Equal("373, 305", location.GetProperty("valueText").GetString());
            Assert.True(location.GetProperty("isDefault").GetBoolean());

            // Its shown place given as a value is the base's: nothing is written. Another place is.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "closeButton" }, name = "Location", value = "373, 305" });
            Assert.Equal(original, Text(documentId));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "closeButton" }, name = "Location", value = "313, 265" });
            Assert.Contains("            this.closeButton.Location = new System.Drawing.Point(313, 265);\n", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(original, Text(documentId));
        }
    }

    /// <summary>
    ///  A provider the base keeps in a private field extends nothing here (<c>this.baseToolTip</c> does not compile in the
    ///  derived class): no "ToolTip on baseToolTip" on the form's own or inherited controls, and setting it is refused.
    /// </summary>
    [Fact]
    public async Task APrivateInheritedProvider_OffersNoExtenderProperties()
    {
        (TestClient client, int documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            string original = Text(documentId);
            foreach (string id in new[] { "agreeCheckBox", "okButton" })
            {
                Assert.DoesNotContain(await PropertiesAsync(client, documentId, id), i => i.GetProperty("name").GetString()!.EndsWith("@baseToolTip", StringComparison.Ordinal));
                Assert.Contains("has no property", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { id }, name = "ToolTip@baseToolTip", value = "Tip" }), StringComparison.Ordinal);
            }

            Assert.Equal(original, Text(documentId));
        }
    }
}
