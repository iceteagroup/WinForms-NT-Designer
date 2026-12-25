// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 7.1: the property grid's protocol. <c>property/list</c> describes the selection's properties (sub-properties,
///  flags, mixed values); <c>property/set</c> and <c>property/reset</c> change the source as one undoable step (golden
///  files); <c>document/attach</c> lets a second view follow and edit the same document.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class PropertyTests : FormServerTests
{
    private static JsonElement Property(JsonElement list, string name)
        => list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);

    private Task<JsonElement> ListAsync(TestClient client, int documentId, params string[] ids)
        => CallAsync(client, "property/list", new { documentId, componentIds = ids });

    private Task<JsonElement> SetAsync(TestClient client, int documentId, string name, object value, params string[] ids)
        => CallAsync(client, "property/set", new { documentId, componentIds = ids, name, value });

    [Fact]
    public async Task TheList_DescribesNames_Flags_StandardValues_AndSubProperties()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement list = await ListAsync(client, documentId, "okButton");
            Assert.Equal("okButton", Property(list, "Name").GetProperty("valueText").GetString());
            Assert.Equal("Sign in", Property(list, "Text").GetProperty("valueText").GetString());

            JsonElement anchor = Property(list, "Anchor");
            Assert.True(anchor.GetProperty("isFlags").GetBoolean());
            Assert.Equal(["Top", "Bottom", "Left", "Right"], anchor.GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()));
            Assert.Equal("Bottom, Right", anchor.GetProperty("valueText").GetString());
            Assert.False(anchor.GetProperty("isDefault").GetBoolean());

            // As in a .NET app (ApplicationConfiguration.Initialize): not compatible text rendering, which is the default.
            JsonElement compatible = Property(list, "UseCompatibleTextRendering");
            Assert.Equal("False", compatible.GetProperty("valueText").GetString());
            Assert.True(compatible.GetProperty("isDefault").GetBoolean());

            Assert.Contains("Fill", Property(list, "Dock").GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()));
            JsonElement font = Property(list, "Font");
            Assert.Contains(font.GetProperty("children").EnumerateArray(), c => c.GetProperty("name").GetString() == "Font.Size");
            Assert.Contains(font.GetProperty("children").EnumerateArray(), c => c.GetProperty("name").GetString() == "Font.Bold");
            // The default font is shown as the family it asks for, not the one drawn where Segoe UI is not installed.
            Assert.StartsWith("Segoe UI, 9", font.GetProperty("valueText").GetString(), StringComparison.Ordinal);
            Assert.Equal("Segoe UI", font.GetProperty("children").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Font.Name").GetProperty("valueText").GetString());
            // A font is made anew from its parts: each part is edited in the grid, as in Visual Studio's.
            Assert.All(font.GetProperty("children").EnumerateArray(), c => Assert.False(c.GetProperty("isReadOnly").GetBoolean(), c.GetProperty("name").GetString()));
        }
    }

    /// <summary>a color's swatch as its editor paints it; the root form shows no Anchor, Dock or tab order.</summary>
    [Fact]
    public async Task Colors_HaveTheirSwatch_AndTheFormHasNoAnchorOrDock()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement button = await ListAsync(client, documentId, "okButton");
            string swatch = Property(button, "BackColor").GetProperty("paintValue").GetString()!;
            Assert.StartsWith("data:image/png;base64,", swatch, StringComparison.Ordinal);
            Assert.False(Property(button, "Text").TryGetProperty("paintValue", out JsonElement none) && none.ValueKind != JsonValueKind.Null);

            // Enabled is shadowed while designing (the control stays enabled): the grid shows the code's value.
            await SetAsync(client, documentId, "Enabled", false, "okButton");
            Assert.Equal("False", Property(await ListAsync(client, documentId, "okButton"), "Enabled").GetProperty("valueText").GetString());

            JsonElement form = await ListAsync(client, documentId, root);
            string[] names = [.. form.GetProperty("properties").EnumerateArray().Select(p => p.GetProperty("name").GetString()!)];
            Assert.DoesNotContain("Anchor", names);
            Assert.DoesNotContain("Dock", names);
            Assert.DoesNotContain("TabIndex", names);
            Assert.Contains("BackColor", names);
        }
    }

    [Fact]
    public async Task AMultiSelection_ShowsCommonProperties_WithMixedValuesBlank()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement list = await ListAsync(client, documentId, "okButton", "cancelButton");
            Assert.DoesNotContain(list.GetProperty("properties").EnumerateArray(), p => p.GetProperty("name").GetString() == "Name");
            JsonElement text = Property(list, "Text");
            Assert.True(text.GetProperty("isMixed").GetBoolean());
            Assert.Equal("", text.GetProperty("valueText").GetString());
            Assert.False(Property(list, "Anchor").GetProperty("isMixed").GetBoolean());

            // Both get the value, in one transaction.
            await SetAsync(client, documentId, "Text", "Go", "okButton", "cancelButton");
            await AssertGoldenAsync("Property_TextOfTwo", documentId);
        }
    }

    [Theory]
    [InlineData("Text", "&Log in", "Property_Text")]
    [InlineData("Anchor", "Top, Right", "Property_Anchor")]
    [InlineData("Dock", "Bottom", "Property_Dock")]
    public async Task SettingAProperty_ChangesTheSource_AndUndoesInOneStep(string name, object value, string golden)
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = Text(documentId);
            await SetAsync(client, documentId, name, value, "okButton");
            await AssertGoldenAsync(golden, documentId);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>
    ///  Font sub-properties, on a label whose font is in the source: a font from the ambient one would depend on the
    ///  machine's default font (Selawik here, Segoe UI on Windows).
    /// </summary>
    [Theory]
    [InlineData("Font.Size", "12", "Property_FontSize")]
    [InlineData("Font.Bold", true, "Property_FontBold")]
    public async Task SettingAFontSubProperty_WritesTheWholeFont(string name, object value, string golden)
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            string before = Text(documentId);
            await SetAsync(client, documentId, name, value, "titleLabel");
            await AssertGoldenAsync(golden, documentId);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>The weight, letter spacing and line height of a font: empty while unset, and kept when another part changes.</summary>
    [Fact]
    public async Task TheTextSettingsOfAFont_AreEditedThroughItsConverter()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            JsonElement font = Property(await ListAsync(client, documentId, "titleLabel"), "Font");
            JsonElement weight = font.GetProperty("children").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Font.Weight");
            Assert.False(weight.GetProperty("isReadOnly").GetBoolean());
            Assert.True(string.IsNullOrEmpty(weight.GetProperty("valueText").GetString()));

            await SetAsync(client, documentId, "Font.Weight", "600", "titleLabel");
            await SetAsync(client, documentId, "Font.LetterSpacing", "0.5", "titleLabel");
            await SetAsync(client, documentId, "Font.Size", "12", "titleLabel");
            Assert.Contains("this.titleLabel.Font = new System.Drawing.Font(\"Segoe UI\", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)), false, 600, 0.5F, 0F);", Text(documentId), StringComparison.Ordinal);
        }
    }

    private static async Task<string> RefusedAsync(TestClient client, string method, object parameters)
    {
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9000 + Random.Shared.Next(1000), method, @params = parameters }));
        Assert.True(response.TryGetProperty("error", out JsonElement error), $"{method} was not refused.");
        Assert.Equal(-32602, error.GetProperty("code").GetInt32());
        return error.GetProperty("message").GetString()!;
    }

    private static bool Has(JsonElement list, string name)
        => list.GetProperty("properties").EnumerateArray().Any(p => p.GetProperty("name").GetString() == name);

    /// <summary>
    ///  Modifiers is the access of the component's field. The row is in the Design category for the form's own
    ///  components, with the accesses to choose from; the root and a part have none; an inherited component shows its
    ///  base field's access, read-only.
    /// </summary>
    [Fact]
    public async Task Modifiers_IsShownForComponentsWithAField()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement modifiers = Property(await ListAsync(client, documentId, "okButton"), "Modifiers");
            Assert.Equal("private", modifiers.GetProperty("valueText").GetString());
            Assert.Equal("Design", modifiers.GetProperty("category").GetString());
            Assert.False(modifiers.GetProperty("isReadOnly").GetBoolean());
            Assert.True(modifiers.GetProperty("isDefault").GetBoolean());
            Assert.Equal(["private", "protected", "internal", "protected internal", "public"], modifiers.GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()));
            Assert.False(Has(await ListAsync(client, documentId, root), "Modifiers"));
            // Where the row does not apply, the name is a property of the component (which has none of that name).
            Assert.Contains("has no property Modifiers", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Modifiers", value = "public" }), StringComparison.Ordinal);
        }

        (client, documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            Assert.True(Has(await ListAsync(client, documentId, "splitContainer1"), "Modifiers"));
            Assert.False(Has(await ListAsync(client, documentId, "splitContainer1.Panel1"), "Modifiers"));
            Assert.False(Has(await ListAsync(client, documentId, "splitContainer1", "splitContainer1.Panel1"), "Modifiers"));
            string text = Text(documentId);
            Assert.Contains("has no property Modifiers", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "splitContainer1.Panel1" }, name = "Modifiers", value = "public" }), StringComparison.Ordinal);
            Assert.Equal(text, Text(documentId));
        }

        (client, documentId, _) = await OpenAsync("InheritedForm");
        await using (client)
        {
            // The base's protected field, its private one (read-only as every row of it), and the form's own.
            JsonElement inherited = Property(await ListAsync(client, documentId, "okButton"), "Modifiers");
            Assert.Equal("protected", inherited.GetProperty("valueText").GetString());
            Assert.True(inherited.GetProperty("isReadOnly").GetBoolean());
            JsonElement readOnly = Property(await ListAsync(client, documentId, "titleLabel"), "Modifiers");
            Assert.Equal("private", readOnly.GetProperty("valueText").GetString());
            Assert.True(readOnly.GetProperty("isReadOnly").GetBoolean());
            Assert.False(Property(await ListAsync(client, documentId, "agreeCheckBox"), "Modifiers").GetProperty("isReadOnly").GetBoolean());
            Assert.True(Property(await ListAsync(client, documentId, "agreeCheckBox", "okButton"), "Modifiers").GetProperty("isReadOnly").GetBoolean());

            string text = Text(documentId);
            Assert.Contains("inherited from the base class", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Modifiers", value = "public" }), StringComparison.Ordinal);
            Assert.Contains("inherited from the base class", await RefusedAsync(client, "property/reset", new { documentId, componentIds = new[] { "agreeCheckBox", "okButton" }, name = "Modifiers" }), StringComparison.Ordinal);
            Assert.Contains("inherited read-only", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "titleLabel" }, name = "Modifiers", value = "public" }), StringComparison.Ordinal);
            Assert.Equal(text, Text(documentId));
        }
    }

    /// <summary>setting Modifiers changes the field's access and nothing else, for one or several, as one undo step; Reset writes private.</summary>
    [Fact]
    public async Task SettingModifiers_ChangesTheFieldsAccess_AndUndoesInOneStep()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = Text(documentId);
            await SetAsync(client, documentId, "Modifiers", "public", "okButton");
            Assert.Equal(before.Replace("private System.Windows.Forms.Button okButton;", "public System.Windows.Forms.Button okButton;", StringComparison.Ordinal), Text(documentId));

            // A mixed selection shows no value; a set gives both the access, in one step.
            JsonElement mixed = Property(await ListAsync(client, documentId, "okButton", "cancelButton"), "Modifiers");
            Assert.True(mixed.GetProperty("isMixed").GetBoolean());
            Assert.Equal("", mixed.GetProperty("valueText").GetString());
            await SetAsync(client, documentId, "Modifiers", "protected internal", "okButton", "cancelButton");
            await AssertGoldenAsync("Property_Modifiers", documentId);
            JsonElement both = Property(await ListAsync(client, documentId, "okButton", "cancelButton"), "Modifiers");
            Assert.Equal("protected internal", both.GetProperty("valueText").GetString());
            Assert.False(both.GetProperty("isDefault").GetBoolean());

            await CallAsync(client, "undo", new { documentId });
            Assert.Contains("public System.Windows.Forms.Button okButton;", Text(documentId), StringComparison.Ordinal);
            Assert.Contains("private System.Windows.Forms.Button cancelButton;", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // An access that is none is refused, and nothing changes.
            Assert.Contains("Modifiers is one of", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Modifiers", value = "static" }), StringComparison.Ordinal);
            Assert.Contains("Modifiers is one of", await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Modifiers", value = true }), StringComparison.Ordinal);
            Assert.Equal(before, Text(documentId));

            // Reset: private.
            await SetAsync(client, documentId, "Modifiers", "internal", "okButton", "cancelButton");
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "okButton", "cancelButton" }, name = "Modifiers" });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>What the surface shows of LoginForm: the live form's window and the live OK button, read on the UI thread.</summary>
    private Task<string> SurfaceAsync(int documentId) => Core.Platform.UiThread.Current.InvokeAsync(() =>
    {
        Documents.DesignDocument document = _server.Documents.Find(documentId)!;
        System.Windows.Forms.Form form = (System.Windows.Forms.Form)document.File!.Design!.Root;
        System.Windows.Forms.Control ok = (System.Windows.Forms.Control)document.File.Design.Find("okButton")!;
        return $"{document.RootBounds} {form.WindowState} {form.Bounds} {form.Opacity} {form.TopMost} {form.ShowInTaskbar} {form.IsMdiContainer} {form.Controls.Count} | {ok.Bounds} {ok.Visible} {ok.Enabled}";
    });

    /// <summary>
    ///  a shadowed property (the root's window state and placement, a control's Visible and Enabled) is set in the
    ///  source only. Exactly one statement is written, the surface stays as it was (the live form is not maximized, made
    ///  transparent or an MDI container; the control is not hidden or disabled), the grid shows the code's value, and one
    ///  Undo takes the statement back. Setting the value the property has by itself, or Reset, removes the statement.
    /// </summary>
    [Theory]
    [InlineData("LoginForm", "WindowState", "Maximized", "this.WindowState = System.Windows.Forms.FormWindowState.Maximized;", "Normal")]
    [InlineData("LoginForm", "WindowState", "Minimized", "this.WindowState = System.Windows.Forms.FormWindowState.Minimized;", "Normal")]
    [InlineData("LoginForm", "Opacity", 0.25, "this.Opacity = 0.25D;", 1.0)]
    [InlineData("LoginForm", "ShowInTaskbar", false, "this.ShowInTaskbar = false;", true)]
    [InlineData("LoginForm", "IsMdiContainer", true, "this.IsMdiContainer = true;", false)]
    [InlineData("LoginForm", "TopMost", true, "this.TopMost = true;", false)]
    [InlineData("okButton", "Visible", false, "this.okButton.Visible = false;", true)]
    [InlineData("okButton", "Enabled", false, "this.okButton.Enabled = false;", true)]
    public async Task SettingAShadowedProperty_WritesOnlyIt(string component, string name, object value, string statement, object byItself)
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = Text(documentId);
            string surface = await SurfaceAsync(documentId);
            Assert.True(Property(await ListAsync(client, documentId, component), name).GetProperty("isDefault").GetBoolean());

            await SetAsync(client, documentId, name, value, component);

            // The source diff is one line: the statement.
            string[] added = [.. Text(documentId).Split('\n').Except(before.Split('\n'))];
            Assert.Equal([new string(' ', 12) + statement], added);
            Assert.Equal(before.Split('\n').Length + 1, Text(documentId).Split('\n').Length);
            Assert.Equal(surface, await SurfaceAsync(documentId));

            // The grid shows the code's value.
            JsonElement item = Property(await ListAsync(client, documentId, component), name);
            Assert.False(item.GetProperty("isDefault").GetBoolean());
            Assert.Equal(JsonSerializer.Serialize(value), value is string ? JsonSerializer.Serialize(item.GetProperty("valueText").GetString()) : item.GetProperty("value").GetRawText());

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));
            Assert.Equal(surface, await SurfaceAsync(documentId));

            // The value the property has by itself needs no statement; nor does Reset.
            await CallAsync(client, "redo", new { documentId });
            await SetAsync(client, documentId, name, byItself, component);
            Assert.Equal(before, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Contains(statement, Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { component }, name });
            Assert.Equal(before, Text(documentId));
            Assert.Equal(surface, await SurfaceAsync(documentId));
            Assert.True(Property(await ListAsync(client, documentId, component), name).GetProperty("isDefault").GetBoolean());
        }
    }

    /// <summary>
    ///  B2 of a menu item in a drop-down reports Visible false while the drop-down is closed, and
    ///  has no default value attribute. It is visible by itself: the grid says so, and hiding it writes the statement.
    /// </summary>
    [Fact]
    public async Task HidingAMenuItemOfADropDown_WritesItsStatement()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            string before = Text(documentId);
            JsonElement visible = Property(await ListAsync(client, documentId, "openMenuItem"), "Visible");
            Assert.True(visible.GetProperty("value").GetBoolean());
            Assert.True(visible.GetProperty("isDefault").GetBoolean());

            await SetAsync(client, documentId, "Visible", false, "openMenuItem");
            Assert.Equal(["            this.openMenuItem.Visible = false;\r"], Text(documentId).Split('\n').Except(before.Split('\n')));
            visible = Property(await ListAsync(client, documentId, "openMenuItem"), "Visible");
            Assert.False(visible.GetProperty("value").GetBoolean());
            Assert.False(visible.GetProperty("isDefault").GetBoolean());

            await SetAsync(client, documentId, "Enabled", false, "openMenuItem");
            Assert.Contains("this.openMenuItem.Enabled = false;", Text(documentId), StringComparison.Ordinal);
            await SetAsync(client, documentId, "Enabled", true, "openMenuItem");
            await SetAsync(client, documentId, "Visible", true, "openMenuItem");
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>
    ///  the form's Location is shadowed too (the surface keeps the form at its origin). A part of it (Location.X)
    ///  is changed in the code's value, not in the live form's, and the grid shows the code's parts.
    /// </summary>
    [Fact]
    public async Task TheFormsLocation_IsSetInTheSource_AndItsPartsAreTheCodes()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            string before = Text(documentId);
            string surface = await SurfaceAsync(documentId);
            await SetAsync(client, documentId, "Location", "40, 50", root);
            Assert.Equal(["            this.Location = new System.Drawing.Point(40, 50);"], Text(documentId).Split('\n').Except(before.Split('\n')));

            await SetAsync(client, documentId, "Location.X", 60, root);
            Assert.Equal(["            this.Location = new System.Drawing.Point(60, 50);"], Text(documentId).Split('\n').Except(before.Split('\n')));
            Assert.Equal(surface, await SurfaceAsync(documentId));

            JsonElement location = Property(await ListAsync(client, documentId, root), "Location");
            Assert.Equal("60, 50", location.GetProperty("valueText").GetString());
            Assert.Equal(["60", "50"], location.GetProperty("children").EnumerateArray().Select(c => c.GetProperty("valueText").GetString()));

            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { root }, name = "Location" });
            Assert.Equal(before, Text(documentId));
        }
    }

    /// <summary>
    ///  a form the code makes invisible, minimized and an MDI container, with a hidden and a disabled control, is
    ///  designed as any other: shown whole at the origin, its controls hit, and the grid shows the code's values.
    /// </summary>
    [Fact]
    public async Task AFormWithShadowedValues_OpensVisible_AndTheGridShowsThem()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("ShadowedForm");
        await using (client)
        {
            string surface = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                Documents.DesignDocument document = _server.Documents.Find(documentId)!;
                System.Windows.Forms.Form form = (System.Windows.Forms.Form)document.File!.Design!.Root;
                System.Windows.Forms.Control hidden = (System.Windows.Forms.Control)document.File.Design.Find("hiddenLabel")!;
                System.Windows.Forms.Control disabled = (System.Windows.Forms.Control)document.File.Design.Find("disabledButton")!;
                return $"{form.Location} {form.ClientSize} {form.WindowState} {form.Opacity} {form.Visible} {form.IsMdiContainer} {form.Controls.Count} | {hidden.Visible} {disabled.Enabled}";
            });
            Assert.Equal("{X=0,Y=0} {Width=284, Height=82} Normal 1 True False 3 | True True", surface);

            JsonElement form = await ListAsync(client, documentId, root);
            Assert.Equal(0, Property(form, "Opacity").GetProperty("value").GetDouble());
            Assert.Equal("Minimized", Property(form, "WindowState").GetProperty("valueText").GetString());
            Assert.True(Property(form, "IsMdiContainer").GetProperty("value").GetBoolean());
            Assert.True(Property(form, "TopMost").GetProperty("value").GetBoolean());
            Assert.False(Property(form, "ShowInTaskbar").GetProperty("value").GetBoolean());
            Assert.False(Property(form, "Opacity").GetProperty("isDefault").GetBoolean());

            // What no statement sets shows the value it has by itself, not what the surface did to the live form.
            JsonElement start = Property(form, "StartPosition");
            Assert.Equal("WindowsDefaultLocation", start.GetProperty("valueText").GetString());
            Assert.True(start.GetProperty("isDefault").GetBoolean());

            Assert.False(Property(await ListAsync(client, documentId, "hiddenLabel"), "Visible").GetProperty("value").GetBoolean());
            Assert.False(Property(await ListAsync(client, documentId, "disabledButton"), "Enabled").GetProperty("value").GetBoolean());
            Assert.True(Property(await ListAsync(client, documentId, "disabledButton"), "Visible").GetProperty("isDefault").GetBoolean());

            // The hidden and the disabled control are on the surface: selected, with a border, and hit.
            foreach (string id in new[] { "hiddenLabel", "disabledButton" })
            {
                JsonElement border = (await SelectAsync(client, documentId, id)).Single(g => g.GetProperty("kind").GetString() == "selectionBorder");
                (double x, double y) = Center(border);
                Assert.Equal(id, await HitAsync(client, documentId, x, y));
            }

            // Showing the label again removes its statement and nothing else.
            string before = Text(documentId);
            await SetAsync(client, documentId, "Visible", true, "hiddenLabel");
            Assert.Equal(before.Replace("            this.hiddenLabel.Visible = false;\n", "", StringComparison.Ordinal), Text(documentId));
        }
    }

    [Fact]
    public async Task Resetting_RemovesTheStatement()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            Assert.Contains("this.okButton.Anchor", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "okButton" }, name = "Anchor" });
            Assert.DoesNotContain("this.okButton.Anchor", Text(documentId), StringComparison.Ordinal);
            Assert.True(Property(await ListAsync(client, documentId, "okButton"), "Anchor").GetProperty("isDefault").GetBoolean());
        }
    }

    [Fact]
    public async Task SettingTheName_RenamesTheComponent_AndTheSelectionFollows()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await SelectAsync(client, documentId, "okButton");
            await SetAsync(client, documentId, "Name", "signInButton", "okButton");
            await AssertGoldenAsync("Property_Rename", documentId);
            JsonElement changed = await client.WaitForNotificationAsync("selection/changed");
            Assert.Equal(["signInButton"], Params(changed).GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));

            // A used name or an invalid one is refused, and nothing changes.
            string text = Text(documentId);
            foreach (string bad in new[] { "cancelButton", "1button", "" })
            {
                JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 900, method = "property/set", @params = new { documentId, componentIds = new[] { "signInButton" }, name = "Name", value = bad } }));
                Assert.Equal(-32602, response.GetProperty("error").GetProperty("code").GetInt32());
            }

            Assert.Equal(text, Text(documentId));
        }
    }

    [Fact]
    public async Task AnInvalidValue_IsRefused_AndNothingChanges()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string text = Text(documentId);
            JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 901, method = "property/set", @params = new { documentId, componentIds = new[] { "okButton" }, name = "Dock", value = "Sideways" } }));
            Assert.Equal(-32602, response.GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal(text, Text(documentId));
        }
    }

    [Fact]
    public async Task AnAttachedView_FollowsTheSelection_AndEditsTheSameDocument()
    {
        (TestClient first, int documentId, string root) = await OpenAsync("LoginForm");
        await using (first)
        {
            await using TestClient second = await TestClient.ConnectAsync(_server.Port, Token);
            await second.RequestAsync(TestClient.InitializeJson);
            JsonElement attached = await CallAsync(second, "document/attach", new { documentId });
            Assert.Equal(root, attached.GetProperty("rootComponentId").GetString());
            Assert.Equal([root], attached.GetProperty("selection").EnumerateArray().Select(e => e.GetString()));

            // A selection made in the first view reaches the second.
            await SelectAsync(first, documentId, "userTextBox");
            JsonElement changed = await second.WaitForNotificationAsync("selection/changed");
            Assert.Equal(["userTextBox"], Params(changed).GetProperty("componentIds").EnumerateArray().Select(e => e.GetString()));

            // The second view reads and edits the same document; the first hears of the change.
            Assert.Equal("userTextBox", Property(await ListAsync(second, documentId, "userTextBox"), "Name").GetProperty("valueText").GetString());
            await SetAsync(second, documentId, "Text", "guest", "userTextBox");
            Assert.Contains("this.userTextBox.Text = \"guest\";", Text(documentId), StringComparison.Ordinal);
            await first.WaitForNotificationAsync("document/sourceChanged");

            // It gets no frames, and cannot drive the first view's viewport: its viewport/set says only whether its
            // page is shown (it was refused before).
            JsonElement viewport = await second.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 902, method = "viewport/set", @params = new { documentId, zoom = 1, dpr = 1, scrollX = 0, scrollY = 0, width = 100, height = 100 } }));
            Assert.False(viewport.TryGetProperty("error", out _));
            Assert.Empty(second.Frames);

            // Closing the view detaches it; the document stays open in the first.
            await CallAsync(second, "document/close", new { documentId });
            Assert.NotNull(_server.Documents.Find(documentId));
            JsonElement after = await second.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 903, method = "property/list", @params = new { documentId, componentIds = new[] { "userTextBox" } } }));
            Assert.True(after.TryGetProperty("error", out _));
        }
    }

    /// <summary>
    ///  An attached view (a tool window's property grid) opens an editor: its frames go to the view, which drives its
    ///  viewport and input, and closes it; the owner's page gets no frame of it.
    /// </summary>
    [Fact]
    public async Task AnAttachedView_OpensAnEditor_WhoseFramesItGets()
    {
        (TestClient first, int documentId, _) = await OpenAsync("LoginForm");
        await using (first)
        {
            await using TestClient second = await TestClient.ConnectAsync(_server.Port, Token);
            await second.RequestAsync(TestClient.InitializeJson);
            await CallAsync(second, "document/attach", new { documentId });

            JsonElement opened = await CallAsync(second, "property/openEditor", new { documentId, componentIds = new[] { "userTextBox" }, name = "Dock" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            await CallAsync(second, "viewport/set", new { documentId = editorId, zoom = 1, dpr = 1, scrollX = 0, scrollY = 0, width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32() });
            byte[] frame = await second.ReceiveFrameAsync();
            Assert.Equal((uint)editorId, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(8)));

            // Input from the view reaches the editor.
            await CallAsync(second, "input/pointer", new { documentId = editorId, kind = "move", position = new { x = 10, y = 10 }, button = "left", modifiers = new { ctrl = false, shift = false, alt = false, meta = false }, clickCount = 0 });

            // Closing it from the view cancels it; the view hears of it.
            await CallAsync(second, "document/close", new { documentId = editorId });
            Assert.False(Params(await second.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
        }
    }

    /// <summary>Every component of every corpus form can be listed (a property that cannot be read is left out, never an error).</summary>
    [Fact]
    public async Task EveryComponentOfTheCorpus_CanBeListed()
    {
        foreach (string form in Directory.EnumerateFiles(_sample.Directory, "*.Designer.cs").Select(f => Path.GetFileName(f)[..^".Designer.cs".Length]).Order())
        {
            (TestClient client, int documentId, string root) = await OpenAsync(form);
            await using (client)
            {
                // The root and every component field of the designer file.
                IEnumerable<string> ids = [root, .. System.Text.RegularExpressions.Regex.Matches(Text(documentId), @"private [\w.<>]+ (\w+);").Select(m => m.Groups[1].Value).Distinct()];
                foreach (string id in ids)
                {
                    JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 950, method = "property/list", @params = new { documentId, componentIds = new[] { id } } }));
                    Assert.False(response.TryGetProperty("error", out JsonElement error), $"{form}.{id}: {error}");
                }
            }
        }
    }

    /// <summary>
    ///  winforms-nt's own color editor (a drop-down <c>UITypeEditor</c>) is streamed like a vendor's editor: a click in its
    ///  System list commits the color as one transaction, and the surface closes (Phase 7.3).
    /// </summary>
    [Fact]
    public async Task TheColorEditor_IsStreamed_AndAClickCommitsTheColor()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement backColor = Property(await ListAsync(client, documentId, "okButton"), "BackColor");
            Assert.Equal("dropDown", backColor.GetProperty("editor").GetString());

            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "okButton" }, name = "BackColor" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            Assert.True(opened.GetProperty("size").GetProperty("width").GetDouble() > 100);

            // The System tab lists the system colors, the current one (Control) selected; ControlDark is found in the list,
            // not by place (its rows differ between versions of winforms-nt).
            System.Drawing.Point at = await EditorControls.ColorItem("ControlDark");
            object modifiers = new { ctrl = false, shift = false, alt = false, meta = false };
            foreach (string kind in new[] { "down", "up" })
            {
                await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = at.X, y = at.Y }, button = "left", modifiers, clickCount = 1 });
            }

            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.True(closed.GetProperty("committed").GetBoolean());
            Assert.Contains("this.okButton.BackColor = System.Drawing.SystemColors.ControlDark;", Text(documentId), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ClosingTheColorEditor_CancelsIt_AndNothingChanges()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string text = Text(documentId);
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "okButton" }, name = "BackColor" });
            await CallAsync(client, "document/close", new { documentId = opened.GetProperty("editorDocumentId").GetInt32() });
            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.False(closed.GetProperty("committed").GetBoolean());
            Assert.Equal(text, Text(documentId));

            // The session goes on.
            await SetAsync(client, documentId, "Text", "OK", "okButton");
            Assert.Contains("this.okButton.Text = \"OK\";", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  winforms-nt's font editor (a modal <c>UITypeEditor</c>): its FontDialog's window is the streamed surface. Bold and
    ///  OK commit the font, keeping the family the file names (the dialog shows the installed substitute).
    /// </summary>
    [Fact]
    public async Task TheFontDialog_IsStreamed_AndOkCommitsTheFont()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            Assert.Equal("modal", Property(await ListAsync(client, documentId, "titleLabel"), "Font").GetProperty("editor").GetString());
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "titleLabel" }, name = "Font" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();

            // The dialog's Bold in its style list, then its OK: found in the dialog, not by place (its fields differ
            // between versions of winforms-nt).
            static IEnumerable<System.Windows.Forms.Control> Inside(System.Windows.Forms.Control parent)
                => parent.Controls.Cast<System.Windows.Forms.Control>().SelectMany(c => Inside(c).Prepend(c));
            System.Drawing.Point[] presses = await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                System.Windows.Forms.Form dialog = _server.Documents.Find(editorId)!.Form;
                System.Windows.Forms.ListBox styles = Inside(dialog).OfType<System.Windows.Forms.ListBox>().Single(l => l.Visible && l.FindStringExact("Bold") >= 0);
                System.Windows.Forms.Control ok = (System.Windows.Forms.Control)dialog.AcceptButton!;
                System.Drawing.Rectangle bold = styles.GetItemRectangle(styles.FindStringExact("Bold"));
                System.Drawing.Point InDialog(System.Windows.Forms.Control control, int x, int y)
                {
                    System.Drawing.Point at = control.PointToScreen(new System.Drawing.Point(x, y));
                    return new System.Drawing.Point(at.X - dialog.Left, at.Y - dialog.Top);
                }

                return new[] { InDialog(styles, 20, bold.Top + (bold.Height / 2)), InDialog(ok, ok.Width / 2, ok.Height / 2) };
            });
            object modifiers = new { ctrl = false, shift = false, alt = false, meta = false };
            foreach (System.Drawing.Point at in presses)
            {
                foreach (string kind in new[] { "down", "up" })
                {
                    await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = at.X, y = at.Y }, button = "left", modifiers, clickCount = 1 });
                }
            }

            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.True(closed.GetProperty("committed").GetBoolean());
            string font = System.Text.RegularExpressions.Regex.Match(Text(documentId), @"this\.titleLabel\.Font = [^;]*;").Value;
            Assert.StartsWith("this.titleLabel.Font = new System.Drawing.Font(\"Segoe UI\", 14.25F, System.Drawing.FontStyle.Bold", font, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ClosingTheFontDialog_CancelsIt_AndNothingChanges()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            string text = Text(documentId);
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "titleLabel" }, name = "Font" });
            await CallAsync(client, "document/close", new { documentId = opened.GetProperty("editorDocumentId").GetInt32() });
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Equal(text, Text(documentId));
        }
    }
    /// <summary>
    ///  winforms-nt's string collection editor (request R-2) on a list box's Items, which the editor changes in
    ///  place: the last line is deleted in the streamed dialog and OK writes the items as one <c>AddRange</c>.
    /// </summary>
    [Fact]
    public async Task TheItemsEditor_IsStreamed_AndOkWritesTheItems()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ListsForm");
        await using (client)
        {
            Assert.Equal("modal", Property(await ListAsync(client, documentId, "fruitList"), "Items").GetProperty("editor").GetString());
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "fruitList" }, name = "Items" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();

            // The dialog's client area inside its frame, the caption above it; its parts are found by name, not by place.
            int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();
            System.Drawing.Point origin = await EditorControls.ClientOrigin(width, height);
            int left = origin.X, top = origin.Y;
            object modifiers = new { ctrl = false, shift = false, alt = false, meta = false };
            async Task ClickAsync(int x, int y)
            {
                foreach (string kind in new[] { "down", "up" })
                {
                    await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = left + x, y = top + y }, button = "left", modifiers, clickCount = 1 });
                }
            }

            async Task PressAsync(string key, bool ctrl = false)
            {
                foreach (string kind in new[] { "down", "up" })
                {
                    await CallAsync(client, "input/key", new { documentId = editorId, kind, key, code = key, modifiers = new { ctrl, shift = false, alt = false, meta = false } });
                }
            }

            // The text box has the focus: Ctrl+End puts the caret after "Date"; Backspace deletes it and its line break.
            await PressAsync("End", ctrl: true);
            for (int i = 0; i < 5; i++)
            {
                await PressAsync("Backspace");
            }

            System.Drawing.Point ok = await EditorControls.Part("ok");
            await ClickAsync(ok.X, ok.Y);
            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.True(closed.GetProperty("committed").GetBoolean());
            await AssertGoldenAsync("Property_ItemsEditor", documentId);
        }
    }
    /// <summary>
    ///  Phase 8.3: a collection of components (ListView.Columns) in winforms-nt's collection editor. The first
    ///  column moves down, a new one is added, and OK writes the new column's field and section and the AddRange in the
    ///  new order (golden file).
    /// </summary>
    [Fact]
    public async Task TheColumnsEditor_AddsAndReordersColumnHeaders()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            Assert.Equal("modal", Property(await ListAsync(client, documentId, "fileList"), "Columns").GetProperty("editor").GetString());
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "fileList" }, name = "Columns" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();
            System.Drawing.Point origin = await EditorControls.ClientOrigin(width, height);
            int left = origin.X, top = origin.Y;
            object modifiers = new { ctrl = false, shift = false, alt = false, meta = false };
            async Task ClickAsync(int x, int y)
            {
                foreach (string kind in new[] { "down", "up" })
                {
                    await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = left + x, y = top + y }, button = "left", modifiers, clickCount = 1 });
                }
            }

            // A part of winforms-nt's dialog by its name ("add", "down", "ok"...), wherever its layout puts it.
            async Task ClickPartAsync(string part)
            {
                System.Drawing.Point at = await EditorControls.Part(part);
                await ClickAsync(at.X, at.Y);
            }

            await ClickPartAsync("down");  // ▼: nameColumn after sizeColumn
            await ClickPartAsync("add");
            await ClickPartAsync("ok");
            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.True(closed.GetProperty("committed").GetBoolean());
            await AssertGoldenAsync("Property_ColumnsEditor", documentId);

            await CallAsync(client, "undo", new { documentId });
            Assert.DoesNotContain("columnHeader1", Text(documentId), StringComparison.Ordinal);
        }
    }
    /// <summary>
    ///  a tab control's pages in the collection editor. Add and OK write the new page as Visual Studio writes a
    ///  page: its field, creation, section (Text = its name) and the tab control's Controls.Add, no TabPages.AddRange.
    /// </summary>
    [Fact]
    public async Task TheTabPagesEditor_AddsAPageAsAControlOfTheTabControl()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SettingsForm");
        await using (client)
        {
            string tabs = TabControlName(Text(documentId));
            Assert.Equal("modal", Property(await ListAsync(client, documentId, tabs), "TabPages").GetProperty("editor").GetString());
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { tabs }, name = "TabPages" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();
            System.Drawing.Point origin = await EditorControls.ClientOrigin(width, height);
            int left = origin.X, top = origin.Y;
            object modifiers = new { ctrl = false, shift = false, alt = false, meta = false };
            async Task ClickAsync(int x, int y)
            {
                foreach (string kind in new[] { "down", "up" })
                {
                    await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = left + x, y = top + y }, button = "left", modifiers, clickCount = 1 });
                }
            }

            // A part of winforms-nt's dialog by its name ("add", "down", "ok"...), wherever its layout puts it.
            async Task ClickPartAsync(string part)
            {
                System.Drawing.Point at = await EditorControls.Part(part);
                await ClickAsync(at.X, at.Y);
            }

            string before = Text(documentId);
            int pages = System.Text.RegularExpressions.Regex.Matches(before, @"new System\.Windows\.Forms\.TabPage\(\)").Count;
            string name = $"tabPage{Enumerable.Range(1, 100).First(n => !before.Contains($"tabPage{n}", StringComparison.Ordinal))}";
            await ClickPartAsync("add");
            await ClickPartAsync("ok");
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            string text = Text(documentId);
            Assert.Equal(pages + 1, System.Text.RegularExpressions.Regex.Matches(text, @"new System\.Windows\.Forms\.TabPage\(\)").Count);
            Assert.Contains($"this.{name} = new System.Windows.Forms.TabPage();", text, StringComparison.Ordinal);
            Assert.Contains($"this.{tabs}.Controls.Add(this.{name});", text, StringComparison.Ordinal);
            Assert.Contains($"this.{name}.Text = \"{name}\";", text, StringComparison.Ordinal);
            Assert.DoesNotContain("TabPages.AddRange", text, StringComparison.Ordinal);

            // As the smart tag's Add Tab writes a page: named, padded, the visual style's back color, and last.
            Assert.Contains($"this.{name}.Name = \"{name}\";", text, StringComparison.Ordinal);
            Assert.Contains($"this.{name}.Padding = new System.Windows.Forms.Padding(3);", text, StringComparison.Ordinal);
            Assert.Contains($"this.{name}.UseVisualStyleBackColor = true;", text, StringComparison.Ordinal);
            Assert.Equal(name, System.Text.RegularExpressions.Regex.Matches(text, $@"this\.{tabs}\.Controls\.Add\(this\.(\w+)\);").Last().Groups[1].Value);

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(before, Text(documentId));

            // ▼ on the first page: the pages' Controls.Add are written in the new order.
            string[] pagesBefore = [.. System.Text.RegularExpressions.Regex.Matches(before, $@"this\.{tabs}\.Controls\.Add\(this\.(\w+)\);").Select(m => m.Groups[1].Value)];
            opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { tabs }, name = "TabPages" });
            editorId = opened.GetProperty("editorDocumentId").GetInt32();
            await ClickPartAsync("down");  // ▼
            await ClickPartAsync("ok");
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            string[] pagesAfter = [.. System.Text.RegularExpressions.Regex.Matches(Text(documentId), $@"this\.{tabs}\.Controls\.Add\(this\.(\w+)\);").Select(m => m.Groups[1].Value)];
            Assert.Equal([pagesBefore[1], pagesBefore[0], .. pagesBefore[2..]], pagesAfter);
        }
    }

    /// <summary>
    ///  An item added in a tool strip's Items editor shows its name, as Visual Studio's editor makes it
    ///  (toolStripButton1: Name and Text).
    /// </summary>
    [Fact]
    public async Task TheItemsEditor_NamesANewStripItem_InItsText()
    {
        (TestClient client, int documentId, _) = await OpenAsync("EditorForm");
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "toolStrip1" }, name = "Items" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();
            System.Drawing.Point origin = await EditorControls.ClientOrigin(width, height);
            object modifiers = new { ctrl = false, shift = false, alt = false, meta = false };
            async Task ClickPartAsync(string part)
            {
                System.Drawing.Point at = await EditorControls.Part(part);
                foreach (string kind in new[] { "down", "up" })
                {
                    await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = origin.X + at.X, y = origin.Y + at.Y }, button = "left", modifiers, clickCount = 1 });
                }
            }

            await ClickPartAsync("add");
            await ClickPartAsync("ok");
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            System.Text.RegularExpressions.Match added = System.Text.RegularExpressions.Regex.Match(Text(documentId), @"this\.(toolStrip\w+1) = new System\.Windows\.Forms\.(ToolStrip\w+)\(\);");
            Assert.True(added.Success, Text(documentId));
            string name = added.Groups[1].Value;
            Assert.True(Text(documentId).Contains($"this.{name}.Name = \"{name}\";", StringComparison.Ordinal), Text(documentId));
            Assert.True(Text(documentId).Contains($"this.{name}.Text = \"{name}\";", StringComparison.Ordinal), Text(documentId));
        }
    }

    private static string TabControlName(string text)
        => System.Text.RegularExpressions.Regex.Match(text, @"this\.(\w+) = new System\.Windows\.Forms\.TabControl\(\)").Groups[1].Value;

    /// <summary>
    ///  Items that are not components (TreeView.Nodes): winforms-nt's Tree Node Editor adds two root nodes, written in the
    ///  AddRange as constructor calls from their converter (golden file).
    /// </summary>
    [Fact]
    public async Task TheNodesEditor_WritesTheNodesAsConstructorCalls()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SplitterForm");
        await using (client)
        {
            Assert.Equal("modal", Property(await ListAsync(client, documentId, "folderTree"), "Nodes").GetProperty("editor").GetString());
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "folderTree" }, name = "Nodes" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();
            System.Drawing.Point origin = await EditorControls.ClientOrigin(width, height);
            int left = origin.X, top = origin.Y;
            object modifiers = new { ctrl = false, shift = false, alt = false, meta = false };
            async Task ClickAsync(int x, int y)
            {
                foreach (string kind in new[] { "down", "up" })
                {
                    await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = left + x, y = top + y }, button = "left", modifiers, clickCount = 1 });
                }
            }

            // A part of winforms-nt's dialog by its name ("add", "down", "ok"...), wherever its layout puts it.
            async Task ClickPartAsync(string part)
            {
                System.Drawing.Point at = await EditorControls.Part(part);
                await ClickAsync(at.X, at.Y);
            }

            await ClickPartAsync("addRoot");
            await ClickPartAsync("addRoot");
            await ClickPartAsync("ok");
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            await AssertGoldenAsync("Property_NodesEditor", documentId);
        }
    }
    /// <summary>
    ///  DataGridView.Columns (Phase 8.3): winforms-nt's column editor adds a text box column (the type chosen by default);
    ///  OK writes it as a component with its header text and Name, and the Columns AddRange (golden file).
    /// </summary>
    [Fact]
    public async Task TheColumnEditor_AddsADataGridViewColumn()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.DataGridView", bounds = new { x = 20, y = 40, width = 200, height = 100 }, parentId = root });
            Assert.Equal("modal", Property(await ListAsync(client, documentId, "dataGridView1"), "Columns").GetProperty("editor").GetString());
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "dataGridView1" }, name = "Columns" });
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            int width = opened.GetProperty("size").GetProperty("width").GetInt32(), height = opened.GetProperty("size").GetProperty("height").GetInt32();
            System.Drawing.Point origin = await EditorControls.ClientOrigin(width, height);
            int left = origin.X, top = origin.Y;
            object modifiers = new { ctrl = false, shift = false, alt = false, meta = false };
            async Task ClickAsync(int x, int y)
            {
                foreach (string kind in new[] { "down", "up" })
                {
                    await CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x = left + x, y = top + y }, button = "left", modifiers, clickCount = 1 });
                }
            }

            // A part of winforms-nt's dialog by its name ("add", "down", "ok"...), wherever its layout puts it.
            async Task ClickPartAsync(string part)
            {
                System.Drawing.Point at = await EditorControls.Part(part);
                await ClickAsync(at.X, at.Y);
            }

            await ClickPartAsync("add");
            await ClickPartAsync("ok");
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            await AssertGoldenAsync("Property_GridColumnsEditor", documentId);
        }
    }
}
