// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Rpc;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>a Localizable form keeps its components' localizable values in its .resx, as Visual Studio does.</summary>
[Collection(nameof(ProjectTests))]
public sealed class LocalizedTests : FormServerTests
{
    [Fact]
    public async Task ALocalizableValue_IsWrittenToTheResx_NotToTheCode()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            string designer = Text(documentId);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Hi there" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "TabIndex", value = 7 });

            // The designer file is as it was; the .resx has the new values (the string keeps its element, the number too).
            Assert.Equal(designer, Text(documentId));
            await CallAsync(client, "document/save", new { documentId });
            string resx = File.ReadAllText(Path.Combine(_sample.Directory, "LocalizedForm.resx"));
            Assert.Contains("<data name=\"helloButton.Text\">\n    <value>Hi there</value>", resx.ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.Contains("<data name=\"helloButton.TabIndex\" type=\"System.Int32, mscorlib\">\n    <value>7</value>", resx.ReplaceLineEndings("\n"), StringComparison.Ordinal);

            // The design reads them back.
            JsonElement list = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "helloButton" } });
            Assert.Equal("Hi there", list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Text").GetProperty("valueText").GetString());

            // Each change is one undo step of the .resx: two undos restore the text.
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            list = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "helloButton" } });
            Assert.Equal("Hello", list.GetProperty("properties").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Text").GetProperty("valueText").GetString());
        }
    }

    /// <summary>
    ///  a document whose file has a language loads the design with that
    ///  culture's values over the neutral ones (LocalizedForm.it.resx: two texts and one size), also through a parent
    ///  culture, and a culture without a file reads as the neutral one.
    /// </summary>
    [Theory]
    [InlineData("it", "Salve", "90, 23")]
    [InlineData("it-IT", "Salve", "90, 23")]
    [InlineData("fr", "Hello", "75, 23")]
    public async Task ADocumentWithALanguage_LoadsThatCulturesValues(string language, string text, string size)
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            await SetLanguageAsync(client, documentId, language);
            JsonElement[] properties = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "helloButton" } })).GetProperty("properties").EnumerateArray()];
            Assert.Equal(text, properties.Single(p => p.GetProperty("name").GetString() == "Text").GetProperty("valueText").GetString());
            Assert.Equal(size, properties.Single(p => p.GetProperty("name").GetString() == "Size").GetProperty("valueText").GetString());
            Assert.Equal("165, 44", properties.Single(p => p.GetProperty("name").GetString() == "Location").GetProperty("valueText").GetString());
        }
    }

    private const string StructureRefusal = "Switch Language to (Default) to add, delete, rename or re-parent components.";

    private DesignerFile FileOf(int documentId) => _server.Documents.Find(documentId)!.File!;

    private string SamplePath(string name) => Path.Combine(_sample.Directory, name);

    /// <summary>Chooses a language in the root's Language row and waits for <c>document/languageChanged</c>.</summary>
    private async Task<JsonElement> SetLanguageAsync(TestClient client, int documentId, string? language)
    {
        client.Notifications.RemoveAll(n => n.GetProperty("method").GetString() == "document/languageChanged");
        await CallAsync(client, "property/set", new { documentId, componentIds = new[] { FileOf(documentId).Editor.Code.ClassName }, name = "Language", value = language ?? "(Default)" });
        return Params(await client.WaitForNotificationAsync("document/languageChanged"));
    }

    private async Task<string> ValueAsync(TestClient client, int documentId, string component, string property)
        => (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { component } })).GetProperty("properties").EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == property).GetProperty("valueText").GetString()!;

    private async Task<(int Code, string Message)> RefusedAsync(TestClient client, string method, object parameters)
    {
        JsonElement error = (await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9000 + Random.Shared.Next(1000), method, @params = parameters }))).GetProperty("error");
        return (error.GetProperty("code").GetInt32(), error.GetProperty("message").GetString()!);
    }

    /// <summary>Compares a culture file's text, as the server has it, with Golden/<paramref name="name"/> (UPDATE_GOLDEN=1 writes it).</summary>
    private Task AssertCultureGoldenAsync(string name, int documentId, string culture)
        => AssertGoldenTextAsync(name, FileOf(documentId).CultureText(culture) ?? "");

    /// <summary>Compares a text with Golden/<paramref name="name"/> (UPDATE_GOLDEN=1 writes it).</summary>
    private static async Task AssertGoldenTextAsync(string name, string actual)
    {
        string path = Path.Combine(SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Server.Tests", "Golden", name);
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            await File.WriteAllTextAsync(path, actual);
        }

        Assert.True(File.Exists(path), $"{path} is missing; run the tests with UPDATE_GOLDEN=1 and review it.");
        Assert.Equal(await File.ReadAllTextAsync(path), actual);
    }

    /// <summary>
    ///  Step 20: Language is a row of a Localizable form's root: "(Default)", the cultures that have a file,
    ///  then the others. Not of another component, and not of a form that is not Localizable.
    /// </summary>
    [Fact]
    public async Task Language_ListsTheCultures_ForALocalizableRoot()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            JsonElement row = (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { root } })).GetProperty("properties").EnumerateArray()
                .Single(p => p.GetProperty("name").GetString() == "Language");
            Assert.Equal("(Default)", row.GetProperty("valueText").GetString());
            Assert.Equal("Design", row.GetProperty("category").GetString());
            Assert.True(row.GetProperty("isDefault").GetBoolean());
            string[] values = [.. row.GetProperty("standardValues").EnumerateArray().Select(v => v.GetString()!)];
            Assert.Equal(["(Default)", "it"], values[..2]);
            Assert.Contains("it-IT", values);
            Assert.Equal(values.Length, values.Distinct(StringComparer.OrdinalIgnoreCase).Count());

            JsonElement child = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "helloButton" } });
            Assert.DoesNotContain(child.GetProperty("properties").EnumerateArray(), p => p.GetProperty("name").GetString() == "Language");
        }

        (client, documentId, root) = await OpenAsync("LoginForm");
        await using (client)
        {
            JsonElement plain = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { root } });
            Assert.DoesNotContain(plain.GetProperty("properties").EnumerateArray(), p => p.GetProperty("name").GetString() == "Language");
        }
    }

    /// <summary>
    ///  Choosing a language loads the surface in it and tells the owner and its views; it is no edit (nothing to undo,
    ///  nothing to save). The open and the attach results carry the language.
    /// </summary>
    [Fact]
    public async Task ChoosingALanguage_ReloadsTheSurface_AndNotifies()
    {
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "document/open", new { path = "LocalizedForm.cs" });
            int documentId = opened.GetProperty("documentId").GetInt32();
            Assert.False(opened.TryGetProperty("language", out _));

            await using TestClient view = await TestClient.ConnectAsync(_server.Port, Token);
            await view.RequestAsync(TestClient.InitializeJson);
            Assert.False((await CallAsync(view, "document/attach", new { documentId })).TryGetProperty("language", out _));

            JsonElement changed = await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("it", changed.GetProperty("language").GetString());
            Assert.Equal(["it"], changed.GetProperty("languages").EnumerateArray().Select(l => l.GetString()));
            Assert.Equal("it", Params(await view.WaitForNotificationAsync("document/languageChanged")).GetProperty("language").GetString());
            Assert.Equal("Salve", await ValueAsync(client, documentId, "helloButton", "Text"));
            Assert.Equal("it", await ValueAsync(client, documentId, "LocalizedForm", "Language"));

            // Not an edit.
            Assert.False(FileOf(documentId).CanUndo);
            Assert.False(FileOf(documentId).IsDirty);

            // A view that attaches now learns the language.
            await using TestClient late = await TestClient.ConnectAsync(_server.Port, Token);
            await late.RequestAsync(TestClient.InitializeJson);
            Assert.Equal("it", (await CallAsync(late, "document/attach", new { documentId })).GetProperty("language").GetString());

            // A name in another case is the same language; a text that is no culture is refused, and so is a
            // language for a form that is not Localizable (it has no Language row: the name is no property of it).
            Assert.Equal("it", (await SetLanguageAsync(client, documentId, "IT")).GetProperty("language").GetString());
            (int code, _) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "LocalizedForm" }, name = "Language", value = "not a culture" });
            Assert.Equal(RpcErrorCodes.InvalidParams, code);
            Assert.Equal("it", FileOf(documentId).Language);

            // Back to the default language: the notification has no language, and the neutral text is back.
            changed = await SetLanguageAsync(client, documentId, null);
            Assert.False(changed.TryGetProperty("language", out _));
            Assert.Equal("Hello", await ValueAsync(client, documentId, "helloButton", "Text"));

            // Reset is (Default) too.
            await SetLanguageAsync(client, documentId, "it");
            client.Notifications.RemoveAll(n => n.GetProperty("method").GetString() == "document/languageChanged");
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "LocalizedForm" }, name = "Language" });
            Assert.False(Params(await client.WaitForNotificationAsync("document/languageChanged")).TryGetProperty("language", out _));
            Assert.Null(FileOf(documentId).Language);
        }
    }

    /// <summary>
    ///  A text set, a drag and a nudge in Italian change only LocalizedForm.it.resx. The golden files are the
    ///  culture file after a text, after a move, and after both are set back: the last is the file as it began.
    /// </summary>
    [Fact]
    public async Task ATextADragAndANudge_InItalian_ChangeOnlyTheCultureFile()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string designer = Text(documentId), neutral = file.ResxText!, start = file.CultureText("it")!;
            await SetLanguageAsync(client, documentId, "it");

            // A text.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Ciao" });
            Assert.Equal("Ciao", await ValueAsync(client, documentId, "helloButton", "Text"));
            await AssertCultureGoldenAsync("Localized_Text.it.resx", documentId, "it");

            // A drag: the button moves by (-20, 6).
            JsonElement package = await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "helloButton" }, pointer = new { x = 0, y = 0 } });
            double Own(string type) => package.GetProperty("snapLines").EnumerateArray()
                .Single(l => l.GetProperty("componentId").GetString() == "helloButton" && l.GetProperty("type").GetString() == type && !l.TryGetProperty("filter", out _)).GetProperty("offset").GetDouble();
            await CallAsync(client, "drag/commit", new { sessionId = package.GetProperty("sessionId").GetString(), bounds = new[] { new { componentId = "helloButton", bounds = new { x = Own("left") - 20, y = Own("top") + 6, width = 90, height = 23 } } } });
            Assert.Equal("145, 50", await ValueAsync(client, documentId, "helloButton", "Location"));
            await AssertCultureGoldenAsync("Localized_Move.it.resx", documentId, "it");

            // A nudge of the label.
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "greetingLabel" } });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveDown" });
            Assert.Contains("<data name=\"greetingLabel.Location\" type=\"System.Drawing.Point, System.Drawing\">\n    <value>12, 16</value>", file.CultureText("it")!, StringComparison.Ordinal);

            // Only the culture file changed.
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(neutral, file.ResxText);

            // Each value set back to what the file began with, or to the neutral file's: the file is as it began.
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveUp" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Location", value = "165, 44" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Salve" });
            await AssertCultureGoldenAsync("Localized_Revert.it.resx", documentId, "it");
            Assert.Equal(start, file.CultureText("it"));
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(neutral, file.ResxText);
        }
    }

    /// <summary>A culture's file is created by the first value written in that language, with that value alone; Save writes it.</summary>
    [Fact]
    public async Task ACultureFile_IsCreatedWhenMissing()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            JsonElement changed = await SetLanguageAsync(client, documentId, "fr");
            Assert.Equal(["it"], changed.GetProperty("languages").EnumerateArray().Select(l => l.GetString()));
            Assert.Equal("Hello", await ValueAsync(client, documentId, "helloButton", "Text"));
            Assert.Null(file.CultureText("fr"));

            // A value the neutral file already gives writes nothing, and creates no file.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Hello" });
            Assert.Null(file.CultureText("fr"));
            Assert.False(file.IsDirty);

            client.Notifications.Clear();
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Bonjour" });
            string french = file.CultureText("fr")!;
            Assert.Equal(["helloButton.Text"], ResxNames(french));
            Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root>\n  <resheader name=\"resmimetype\">", french, StringComparison.Ordinal);
            Assert.Equal("Bonjour", await ValueAsync(client, documentId, "helloButton", "Text"));

            // The host is told of the new file as of any side file: one edit of an empty text.
            JsonElement source = Params(await client.WaitForNotificationAsync("document/sourceChanged"));
            Assert.Equal(file.CulturePath("fr"), source.GetProperty("path").GetString());
            Assert.Equal(french, ApplyEdits("", source.GetProperty("edits")));

            Assert.False(File.Exists(SamplePath("LocalizedForm.fr.resx")));
            await CallAsync(client, "document/save", new { documentId });
            Assert.Equal(french, File.ReadAllText(SamplePath("LocalizedForm.fr.resx")));
            Assert.Equal(["fr", "it"], (await SetLanguageAsync(client, documentId, "fr")).GetProperty("languages").EnumerateArray().Select(l => l.GetString()));

            // The value is read under a more specific culture, and written there over it.
            await SetLanguageAsync(client, documentId, "fr-CA");
            Assert.Equal("Bonjour", await ValueAsync(client, documentId, "helloButton", "Text"));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Allo" });
            Assert.Equal(["helloButton.Text"], ResxNames(file.CultureText("fr-CA")!));
            Assert.Equal(french, file.CultureText("fr"));

            // Back at the parent's value: the element goes; the emptied file stays.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Bonjour" });
            Assert.Empty(ResxNames(file.CultureText("fr-CA")!));
        }
    }

    private static string[] ResxNames(string resx) => [.. Serialization.ResxData.Names(resx)];

    /// <summary>
    ///  A culture's file holds only its differences: a value set back to the neutral one loses its element, a Reset
    ///  removes it, and a value at the property's own default is written when the neutral file says otherwise.
    /// </summary>
    [Fact]
    public async Task AValueSetBackToTheNeutralOne_LosesItsElement()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            await SetLanguageAsync(client, documentId, "it");
            Assert.Equal(["greetingLabel.Text", "helloButton.Size", "helloButton.Text"], ResxNames(file.CultureText("it")!));

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Hello" });
            Assert.Equal(["greetingLabel.Text", "helloButton.Size"], ResxNames(file.CultureText("it")!));

            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "greetingLabel" }, name = "Text" });
            Assert.Equal(["helloButton.Size"], ResxNames(file.CultureText("it")!));
            Assert.Equal("Your name:", await ValueAsync(client, documentId, "greetingLabel", "Text"));

            // A Reset of a value the culture does not say changes no file, and the surface still shows the neutral value.
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "greetingLabel" }, name = "Text" });
            Assert.Equal("Your name:", await ValueAsync(client, documentId, "greetingLabel", "Text"));

            // An empty text is the property's default: the neutral file would have no element, the Italian one says it.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "" });
            Assert.Contains("<data name=\"helloButton.Text\" xml:space=\"preserve\">\n    <value></value>", file.CultureText("it")!, StringComparison.Ordinal);
            Assert.Equal("", await ValueAsync(client, documentId, "helloButton", "Text"));
            Assert.Contains("<value>Hello</value>", file.ResxText!, StringComparison.Ordinal);
        }
    }

    /// <summary>A property that is not localizable is common to all languages: it is written to the code in any of them.</summary>
    [Fact]
    public async Task ANonLocalizableProperty_GoesToTheCode_InAnyLanguage()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string designer = Text(documentId), italian = file.CultureText("it")!, neutral = file.ResxText!;
            await SetLanguageAsync(client, documentId, "it");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "UseVisualStyleBackColor", value = false });
            Assert.Equal(designer.Replace("this.helloButton.UseVisualStyleBackColor = true;", "this.helloButton.UseVisualStyleBackColor = false;", StringComparison.Ordinal), Text(documentId));
            Assert.Equal(italian, file.CultureText("it"));
            Assert.Equal(neutral, file.ResxText);

            // It shows in every language.
            await SetLanguageAsync(client, documentId, null);
            Assert.Equal("False", await ValueAsync(client, documentId, "helloButton", "UseVisualStyleBackColor"));
        }
    }

    /// <summary>
    ///  The structure is the default language's: add, paste, delete, rename and re-parent are refused while a
    ///  language is shown, their commands are disabled, and nothing changes. A transaction that changes the fields is
    ///  refused by the file itself, whatever handler made it.
    /// </summary>
    [Fact]
    public async Task InALanguage_TheStructureIsRefused()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string designer = Text(documentId), italian = file.CultureText("it")!, neutral = file.ResxText!;
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "helloButton" } });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.copy" });
            await SetLanguageAsync(client, documentId, "it");

            (int Code, string Message)[] refusals =
            [
                await RefusedAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = 20, y = 60, width = 0, height = 0 }, parentId = root }),
                await RefusedAsync(client, "clipboard/paste", new { documentId }),
                await RefusedAsync(client, "command/invoke", new { documentId, commandId = "edit.paste" }),
                await RefusedAsync(client, "component/delete", new { documentId, componentIds = new[] { "helloButton" } }),
                await RefusedAsync(client, "command/invoke", new { documentId, commandId = "edit.delete" }),
                await RefusedAsync(client, "command/invoke", new { documentId, commandId = "edit.cut" }),
                await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Name", value = "ciaoButton" }),
                await RefusedAsync(client, "component/move", new { documentId, componentIds = new[] { "helloButton" }, parentId = root, index = 0 }),
                await RefusedAsync(client, "command/invoke", new { documentId, commandId = "format.sendToBack" }),
                await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Modifiers", value = "public" }),
                await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "GenerateMember", value = false }),
            ];
            Assert.All(refusals, r => Assert.Equal((RpcErrorCodes.InvalidParams, StructureRefusal), r));
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(italian, file.CultureText("it"));
            Assert.Equal(neutral, file.ResxText);
            Assert.False(file.CanUndo);

            // The design is whole after the refusals: the button is still there, in Italian.
            Assert.Equal("Salve", await ValueAsync(client, documentId, "helloButton", "Text"));

            // The structural commands report disabled; Copy, the nudges and Undo follow their own rules.
            Dictionary<string, bool> states = (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray()
                .ToDictionary(s => s.GetProperty("id").GetString()!, s => s.GetProperty("enabled").GetBoolean());
            Assert.All(new[] { "edit.delete", "edit.cut", "edit.paste", "format.bringToFront", "format.sendToBack", "outline.moveUp", "outline.moveDown", "outline.promote", "outline.demote" }, id => Assert.False(states[id], id));
            Assert.True(states["edit.copy"]);
            Assert.True(states["edit.moveLeft"]);

            // The file's own check: a transaction that changes a field, a creation or a Controls.Add.
            Assert.Equal(StructureRefusal, Assert.Throws<RpcException>(() => file.Apply("fields", editor => editor.SetFieldModifiers("helloButton", "public"))).Message);
            Assert.Equal(StructureRefusal, Assert.Throws<RpcException>(() => file.Apply("order", editor => editor.SendToBack("helloButton"))).Message);
            Assert.Equal(StructureRefusal, Assert.Throws<RpcException>(() => file.Apply("remove", editor => editor.RemoveComponent("helloButton"))).Message);
            Assert.Equal(designer, Text(documentId));

            // In the default language they are enabled again, and work.
            await SetLanguageAsync(client, documentId, null);
            states = (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray()
                .ToDictionary(s => s.GetProperty("id").GetString()!, s => s.GetProperty("enabled").GetBoolean());
            Assert.True(states["edit.delete"]);
            Assert.True(states["edit.paste"]);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Modifiers", value = "public" });
            Assert.Contains("public System.Windows.Forms.Button helloButton;", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>One Undo restores the culture file, also when another language is shown by then; Redo writes it again.</summary>
    [Fact]
    public async Task Undo_RestoresTheCultureFile_AlsoInAnotherLanguage()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string italian = file.CultureText("it")!;
            await SetLanguageAsync(client, documentId, "it");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Ciao" });
            string changed = file.CultureText("it")!;
            Assert.NotEqual(italian, changed);

            // The same language: one undo, and the surface shows the file's value again.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(italian, file.CultureText("it"));
            Assert.Equal("Salve", await ValueAsync(client, documentId, "helloButton", "Text"));
            await CallAsync(client, "redo", new { documentId });
            Assert.Equal(changed, file.CultureText("it"));

            // Another language shown by then.
            await SetLanguageAsync(client, documentId, null);
            Assert.True(file.CanUndo);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(italian, file.CultureText("it"));
            Assert.Equal("Hello", await ValueAsync(client, documentId, "helloButton", "Text"));
            Assert.False(file.IsDirty);
            await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("Salve", await ValueAsync(client, documentId, "helloButton", "Text"));

            // A file the edit created goes with its undo.
            await SetLanguageAsync(client, documentId, "fr");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Bonjour" });
            Assert.Contains("fr", file.Languages);
            await CallAsync(client, "undo", new { documentId });
            Assert.Null(file.CultureText("fr"));
            Assert.DoesNotContain("fr", file.Languages);
            Assert.False(file.IsDirty);
        }
    }

    /// <summary>Save writes every file that changed: the designer file, the neutral .resx and each culture's.</summary>
    [Fact]
    public async Task Save_WritesEveryFile()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            await SetLanguageAsync(client, documentId, "it");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Ciao" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "UseVisualStyleBackColor", value = false });
            await SetLanguageAsync(client, documentId, "fr");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "greetingLabel" }, name = "Text", value = "Votre nom :" });
            await SetLanguageAsync(client, documentId, null);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Hi" });
            Assert.True(file.IsDirty);

            client.Notifications.Clear();
            await CallAsync(client, "document/save", new { documentId });
            Assert.False(Params(await client.WaitForNotificationAsync("document/dirtyChanged")).GetProperty("isDirty").GetBoolean());
            Assert.False(file.IsDirty);
            Assert.Contains("UseVisualStyleBackColor = false;", File.ReadAllText(SamplePath("LocalizedForm.Designer.cs")), StringComparison.Ordinal);
            Assert.Contains("<value>Hi</value>", File.ReadAllText(SamplePath("LocalizedForm.resx")), StringComparison.Ordinal);
            Assert.Contains("<value>Ciao</value>", File.ReadAllText(SamplePath("LocalizedForm.it.resx")), StringComparison.Ordinal);
            Assert.Contains("<value>Votre nom :</value>", File.ReadAllText(SamplePath("LocalizedForm.fr.resx")), StringComparison.Ordinal);

            // The saved files are the form: opened again, each language reads its own.
            await CallAsync(client, "document/close", new { documentId });
            JsonElement reopened = await CallAsync(client, "document/open", new { path = "LocalizedForm.cs" });
            int again = reopened.GetProperty("documentId").GetInt32();
            Assert.Equal("Hi", await ValueAsync(client, again, "helloButton", "Text"));
            await SetLanguageAsync(client, again, "fr");
            Assert.Equal("Votre nom :", await ValueAsync(client, again, "greetingLabel", "Text"));
            Assert.Equal("Hi", await ValueAsync(client, again, "helloButton", "Text"));
        }
    }

    /// <summary>
    ///  The extender route: a tool tip whose call reads its text from the .resx
    ///  (<c>resources.GetString("helloButton.ToolTip")</c>, as Visual Studio writes it in a Localizable form) is written
    ///  there, in the shown language's file, and the call is left as it is.
    /// </summary>
    [Fact]
    public async Task AnExtenderTextReadFromTheResx_IsWrittenToTheLanguagesFile()
    {
        // The form gets a tool tip on its button, the way Visual Studio writes one in a Localizable form.
        string designerPath = SamplePath("LocalizedForm.Designer.cs"), resxPath = SamplePath("LocalizedForm.resx");
        string code = File.ReadAllText(designerPath)
            .Replace("            this.greetingLabel = new System.Windows.Forms.Label();\n", "            this.components = new System.ComponentModel.Container();\n            this.toolTip1 = new System.Windows.Forms.ToolTip(this.components);\n            this.greetingLabel = new System.Windows.Forms.Label();\n", StringComparison.Ordinal)
            .Replace("            this.helloButton.Name = \"helloButton\";\n", "            this.helloButton.Name = \"helloButton\";\n            this.toolTip1.SetToolTip(this.helloButton, resources.GetString(\"helloButton.ToolTip\"));\n", StringComparison.Ordinal)
            .Replace("        private System.Windows.Forms.Button helloButton;\n", "        private System.Windows.Forms.Button helloButton;\n        private System.Windows.Forms.ToolTip toolTip1;\n", StringComparison.Ordinal);
        Assert.Contains("resources.GetString(\"helloButton.ToolTip\")", code, StringComparison.Ordinal);
        Assert.Contains("private System.Windows.Forms.ToolTip toolTip1;", code, StringComparison.Ordinal);
        File.WriteAllText(designerPath, code);
        File.WriteAllText(resxPath, File.ReadAllText(resxPath).Replace("</root>", "  <data name=\"helloButton.ToolTip\" xml:space=\"preserve\">\n    <value>Says hello</value>\n  </data>\n</root>", StringComparison.Ordinal));

        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string designer = Text(documentId), neutral = file.ResxText!;
            Assert.Equal("Says hello", await ValueAsync(client, documentId, "helloButton", "ToolTip@toolTip1"));

            await SetLanguageAsync(client, documentId, "it");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "ToolTip@toolTip1", value = "Saluta" });
            Assert.Equal("Saluta", await ValueAsync(client, documentId, "helloButton", "ToolTip@toolTip1"));
            Assert.Contains("<data name=\"helloButton.ToolTip\" xml:space=\"preserve\">\n    <value>Saluta</value>", file.CultureText("it")!, StringComparison.Ordinal);
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(neutral, file.ResxText);

            // Reset: the Italian element goes, the neutral text shows.
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "helloButton" }, name = "ToolTip@toolTip1" });
            Assert.DoesNotContain("helloButton.ToolTip", file.CultureText("it")!, StringComparison.Ordinal);

            // In the default language the text goes to the neutral file; the call still reads it from there.
            await SetLanguageAsync(client, documentId, null);
            Assert.Equal("Says hello", await ValueAsync(client, documentId, "helloButton", "ToolTip@toolTip1"));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "ToolTip@toolTip1", value = "Greets you" });
            Assert.Contains("<value>Greets you</value>", file.ResxText!, StringComparison.Ordinal);
            Assert.Equal(designer, Text(documentId));
            Assert.Equal("Greets you", await ValueAsync(client, documentId, "helloButton", "ToolTip@toolTip1"));
        }
    }

    private async Task<JsonElement?> RowAsync(TestClient client, int documentId, string component, string property)
    {
        JsonElement[] rows = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { component } })).GetProperty("properties").EnumerateArray().Where(p => p.GetProperty("name").GetString() == property)];
        return rows.Length == 0 ? null : rows[0];
    }

    /// <summary>
    ///  Step 22: Localizable True on a plain form moves the localizable values that have a statement to the
    ///  .resx (created here: LoginForm has none) and writes the ApplyResources calls; the design is the same. False
    ///  writes the statements back: LoginForm is in the designer's own shape, so the file is as it began, byte for
    ///  byte. One undo each.
    /// </summary>
    [Fact]
    public async Task Localizable_OnAndOff_MovesTheValuesAndBack()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string start = Text(documentId);
            Assert.Null(file.ResxText);
            JsonElement row = (await RowAsync(client, documentId, root, "Localizable"))!.Value;
            Assert.Equal("False", row.GetProperty("valueText").GetString());
            Assert.Equal("Design", row.GetProperty("category").GetString());
            Assert.True(row.GetProperty("isDefault").GetBoolean());
            Assert.Null(await RowAsync(client, documentId, root, "Language"));
            Assert.Null(await RowAsync(client, documentId, "okButton", "Localizable"));

            // On.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Localizable", value = true });
            await AssertGoldenAsync("Localizable_On", documentId);
            await AssertGoldenTextAsync("Localizable_On.resx", file.ResxText!);
            string on = Text(documentId), onResx = file.ResxText!;
            Assert.Contains("resources.ApplyResources(this.okButton, \"okButton\");", on, StringComparison.Ordinal);
            Assert.Contains("resources.ApplyResources(this, \"$this\");", on, StringComparison.Ordinal);
            Assert.DoesNotContain("this.okButton.Text = ", on, StringComparison.Ordinal);
            Assert.Contains("<data name=\"okButton.Text\" xml:space=\"preserve\">\n    <value>Sign in</value>", onResx, StringComparison.Ordinal);

            // The rows say so, the Language row is there, and the design is what it was.
            Assert.Equal("True", (await RowAsync(client, documentId, root, "Localizable"))!.Value.GetProperty("valueText").GetString());
            Assert.Equal("(Default)", (await RowAsync(client, documentId, root, "Language"))!.Value.GetProperty("valueText").GetString());
            Assert.Equal("Sign in", await ValueAsync(client, documentId, "okButton", "Text"));
            Assert.Equal("164, 104", await ValueAsync(client, documentId, "okButton", "Location"));
            Assert.Equal("75, 23", await ValueAsync(client, documentId, "okButton", "Size"));
            Assert.Equal("Bottom, Right", await ValueAsync(client, documentId, "okButton", "Anchor"));
            Assert.Equal("Sign in", await ValueAsync(client, documentId, root, "Text"));

            // A value set now goes to the .resx, and another language can be chosen.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Text", value = "Log in" });
            Assert.Equal(on, Text(documentId));
            Assert.Contains("<value>Log in</value>", file.ResxText!, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(onResx, file.ResxText);

            // One undo of On: the file as it began, and no .resx; redo.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(start, Text(documentId));
            Assert.Null(file.ResxText);
            Assert.False(file.IsDirty);
            await CallAsync(client, "redo", new { documentId });
            Assert.Equal(on, Text(documentId));
            Assert.Equal(onResx, file.ResxText);

            // Off: byte for byte the file it began as; the .resx keeps its headers and no value.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Localizable", value = false });
            await AssertGoldenAsync("Localizable_Off", documentId);
            Assert.Equal(start, Text(documentId));
            Assert.Empty(ResxNames(file.ResxText!));
            Assert.Equal("False", (await RowAsync(client, documentId, root, "Localizable"))!.Value.GetProperty("valueText").GetString());
            Assert.Null(await RowAsync(client, documentId, root, "Language"));
            Assert.Equal("Sign in", await ValueAsync(client, documentId, "okButton", "Text"));

            // One undo of Off; Reset is Off too.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(on, Text(documentId));
            Assert.Equal(onResx, file.ResxText);
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { root }, name = "Localizable" });
            Assert.Equal(start, Text(documentId));

            // Setting it to what it is changes nothing.
            int steps = 0;
            while (file.CanUndo)
            {
                await CallAsync(client, "undo", new { documentId });
                steps++;
            }

            Assert.True(steps > 0);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Localizable", value = false });
            Assert.False(file.CanUndo);
        }
    }

    /// <summary>
    ///  Localizable False is refused while a culture's file holds values, naming the files, and in a language; without
    ///  such values a form in the shape Visual Studio writes goes back to statements.
    /// </summary>
    [Fact]
    public async Task Localizable_Off_IsRefusedWhileCultureFilesHoldValues()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string designer = Text(documentId), neutral = file.ResxText!;
            Assert.Equal("True", (await RowAsync(client, documentId, root, "Localizable"))!.Value.GetProperty("valueText").GetString());

            (int code, string message) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Localizable", value = false });
            Assert.Equal(RpcErrorCodes.InvalidParams, code);
            Assert.Equal("Localizable cannot be set to False while LocalizedForm.it.resx holds values of another language: remove that file, or its values, first.", message);
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(neutral, file.ResxText);
            Assert.False(file.CanUndo);

            // A second culture, created by an edit and not saved yet, is named too.
            await SetLanguageAsync(client, documentId, "fr");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Bonjour" });
            (_, message) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Localizable", value = false });
            Assert.Equal("Switch Language to (Default) to change Localizable.", message);
            await SetLanguageAsync(client, documentId, null);
            (_, message) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Localizable", value = false });
            Assert.Equal("Localizable cannot be set to False while LocalizedForm.fr.resx, LocalizedForm.it.resx hold values of other languages: remove those files, or their values, first.", message);
            Assert.Equal(designer, Text(documentId));
        }

        // Without the Italian file's values: the statements come back and the calls go, with the resource manager.
        File.Delete(SamplePath("LocalizedForm.it.resx"));
        (client, documentId, root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string designer = Text(documentId), neutral = file.ResxText!;
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Localizable", value = false });
            string off = Text(documentId);
            Assert.DoesNotContain("resources", off, StringComparison.Ordinal);
            Assert.Contains("            this.helloButton.Location = new System.Drawing.Point(165, 44);\n            this.helloButton.Name = \"helloButton\";\n            this.helloButton.Size = new System.Drawing.Size(75, 23);\n            this.helloButton.TabIndex = 2;\n            this.helloButton.Text = \"Hello\";\n            this.helloButton.UseVisualStyleBackColor = true;\n", off, StringComparison.Ordinal);
            Assert.Contains("            this.greetingLabel.AutoSize = true;\n", off, StringComparison.Ordinal);
            Assert.Contains("            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);\n            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;\n            this.ClientSize = new System.Drawing.Size(252, 79);\n", off, StringComparison.Ordinal);
            Assert.Contains("            this.Text = \"Localized\";\n", off, StringComparison.Ordinal);
            Assert.Empty(ResxNames(file.ResxText!));
            Assert.Equal("Hello", await ValueAsync(client, documentId, "helloButton", "Text"));
            Assert.Equal("Localized", await ValueAsync(client, documentId, root, "Text"));

            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(neutral, file.ResxText);
        }
    }

    /// <summary>
    ///  A component the toolbox adds to a Localizable form is written the localized way (by D-370's rule): its
    ///  ApplyResources call, its localizable values in the .resx, the rest in code. One undo restores both files.
    /// </summary>
    [Fact]
    public async Task AddComponent_Localizable_IsWrittenTheLocalizedWay()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string designer = Text(documentId), neutral = file.ResxText!;
            JsonElement added = await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = 20, y = 70, width = 0, height = 0 }, parentId = root });
            Assert.Equal("button1", added.GetProperty("componentId").GetString());
            await AssertGoldenAsync("AddComponent_Localizable", documentId);
            await AssertGoldenTextAsync("AddComponent_Localizable.resx", file.ResxText!);

            string text = Text(documentId);
            Assert.Contains("            // \n            // button1\n            // \n            resources.ApplyResources(this.button1, \"button1\");\n            this.button1.Name = \"button1\";\n            this.button1.UseVisualStyleBackColor = true;\n", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.button1.Text = ", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.button1.Location = ", text, StringComparison.Ordinal);
            Assert.Equal(["button1.Location", "button1.Size", "button1.TabIndex", "button1.Text"], ResxNames(file.ResxText!).Where(n => n.StartsWith("button1.", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

            // It is a localized component from now on: loaded with its values, and edited in the .resx, in any language.
            Assert.Equal("button1", await ValueAsync(client, documentId, "button1", "Text"));
            Assert.Equal("75, 23", await ValueAsync(client, documentId, "button1", "Size"));
            await SetLanguageAsync(client, documentId, "it");
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "button1" }, name = "Text", value = "Nuovo" });
            Assert.Contains("<data name=\"button1.Text\" xml:space=\"preserve\">\n    <value>Nuovo</value>", file.CultureText("it")!, StringComparison.Ordinal);
            Assert.Equal(text, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            await SetLanguageAsync(client, documentId, null);

            // One undo of the add: both files as they were.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(neutral, file.ResxText);

            // A component with nothing localizable gets no call.
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Timer", bounds = new { x = 20, y = 70, width = 0, height = 0 } });
            Assert.Contains("this.timer1 = new System.Windows.Forms.Timer(this.components);", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("ApplyResources(this.timer1", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(neutral, file.ResxText);
        }

        // A plain form's add is as it always was.
        (client, documentId, root) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = 20, y = 70, width = 0, height = 0 }, parentId = root });
            Assert.Contains("this.button1.Text = \"button1\";", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("ApplyResources", Text(documentId), StringComparison.Ordinal);
            Assert.Null(FileOf(documentId).ResxText);
        }
    }

    // ------------------------------------------------------------------ the review of steps 19 to 22

    /// <summary>Rewrites a file of the sample before the form is opened.</summary>
    private void Rewrite(string name, Func<string, string> change)
    {
        string before = File.ReadAllText(SamplePath(name));
        string after = change(before);
        Assert.NotEqual(before, after);
        File.WriteAllText(SamplePath(name), after);
    }

    private async Task<Dictionary<string, bool>> StatesAsync(TestClient client, int documentId)
        => (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray()
            .ToDictionary(s => s.GetProperty("id").GetString()!, s => s.GetProperty("enabled").GetBoolean());

    private Task SetAsync(TestClient client, int documentId, string component, string property, object value)
        => CallAsync(client, "property/set", new { documentId, componentIds = new[] { component }, name = property, value });

    /// <summary>
    ///  B1: an element with a comment is edited in place (one element, the comment kept) and counts as a culture's
    ///  value; an element the designer does not edit (CDATA) is never doubled, and stands in the way of Localizable
    ///  False instead of being lost.
    /// </summary>
    [Fact]
    public async Task ResxElementsWithCommentsOrCData_AreNeitherDoubledNorLost()
    {
        Rewrite("LocalizedForm.it.resx", t => t.Replace("    <value>Salve</value>\n", "    <value>Salve</value>\n    <comment>Informal</comment>\n", StringComparison.Ordinal));
        Rewrite("LocalizedForm.resx", t => t.Replace("    <value>Hello</value>\n", "    <value>Hello</value>\n    <comment>The button</comment>\n", StringComparison.Ordinal));
        (TestClient client, int documentId, string root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("Salve", await ValueAsync(client, documentId, "helloButton", "Text"));
            await SetAsync(client, documentId, "helloButton", "Text", "Ciao");
            string italian = file.CultureText("it")!;
            Assert.Contains("<value>Ciao</value>\n    <comment>Informal</comment>", italian, StringComparison.Ordinal);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(italian, "name=\"helloButton.Text\""));

            // Back at the neutral value: the element goes, whole.
            await SetAsync(client, documentId, "helloButton", "Text", "Hello");
            Assert.DoesNotContain("helloButton.Text", file.CultureText("it")!, StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            await SetLanguageAsync(client, documentId, null);

            // The culture's commented value stands in the way of False, as any value of it.
            (_, string message) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Localizable", value = false });
            Assert.StartsWith("Localizable cannot be set to False while LocalizedForm.it.resx holds values", message, StringComparison.Ordinal);
        }

        // The Italian file holds its one value as CDATA: the designer does not edit that form of it.
        File.WriteAllText(SamplePath("LocalizedForm.it.resx"), File.ReadAllText(SamplePath("LocalizedForm.it.resx"))
            .Replace("    <value>Salve</value>\n    <comment>Informal</comment>\n", "    <value><![CDATA[Salve]]></value>\n", StringComparison.Ordinal));
        (client, documentId, root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string italian = file.CultureText("it")!;
            Assert.Contains("<![CDATA[Salve]]>", italian, StringComparison.Ordinal);
            await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("Salve", await ValueAsync(client, documentId, "helloButton", "Text"));
            (int code, string message) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Ciao" });
            Assert.Equal(RpcErrorCodes.InvalidParams, code);
            Assert.Contains("helloButton.Text is written in a form the designer does not edit", message, StringComparison.Ordinal);
            Assert.Equal(italian, file.CultureText("it"));
            Assert.False(file.CanUndo);

            // The surface shows the file's value again (the refused edit had set the live button).
            Assert.Equal("Salve", await ValueAsync(client, documentId, "helloButton", "Text"));
            await SetLanguageAsync(client, documentId, null);
            (_, message) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Localizable", value = false });
            Assert.StartsWith("Localizable cannot be set to False while LocalizedForm.it.resx holds values", message, StringComparison.Ordinal);
        }

        // The same in the neutral file, and no culture file: False names the value it cannot read, and changes nothing.
        File.Delete(SamplePath("LocalizedForm.it.resx"));
        Rewrite("LocalizedForm.resx", t => t.Replace("    <value>Hello</value>\n    <comment>The button</comment>\n", "    <value><![CDATA[Hello]]></value>\n", StringComparison.Ordinal));
        (client, documentId, root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            string designer = Text(documentId), neutral = FileOf(documentId).ResxText!;
            (_, string message) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Localizable", value = false });
            Assert.Equal("Localizable cannot be set to False: helloButton.Text in LocalizedForm.resx cannot be written as code.", message);
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(neutral, FileOf(documentId).ResxText);
        }
    }

    /// <summary>
    ///  B2: a form that stops being Localizable while a language is shown (an undo of the switch) is shown in the
    ///  default language again, and the views are told; nothing is stuck.
    /// </summary>
    [Fact]
    public async Task AFormNoLongerLocalizable_GoesBackToTheDefaultLanguage()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string start = Text(documentId);
            await SetAsync(client, documentId, root, "Localizable", true);
            client.Notifications.RemoveAll(n => n.GetProperty("method").GetString() == "document/languageChanged");
            await SetAsync(client, documentId, root, "Language", "it");
            Assert.Equal("it", Params(await client.WaitForNotificationAsync("document/languageChanged")).GetProperty("language").GetString());


            // Undo of the switch, in Italian.
            await CallAsync(client, "undo", new { documentId });
            Assert.False(Params(await client.WaitForNotificationAsync("document/languageChanged")).TryGetProperty("language", out _));
            Assert.Equal(start, Text(documentId));
            Assert.Null(file.Language);
            Assert.Equal("False", (await RowAsync(client, documentId, root, "Localizable"))!.Value.GetProperty("valueText").GetString());
            Assert.Null(await RowAsync(client, documentId, root, "Language"));

            // The structure is editable again.
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "okButton" } });
            Assert.True((await StatesAsync(client, documentId))["edit.delete"]);
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = 20, y = 70, width = 0, height = 0 }, parentId = root });
            Assert.Contains("this.button1.Text = \"button1\";", Text(documentId), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });

            // The switch again, then Italian, then the host's text of the plain form (document/reload): the same.
            await SetAsync(client, documentId, root, "Localizable", true);
            await SetLanguageAsync(client, documentId, "it");
            client.Notifications.RemoveAll(n => n.GetProperty("method").GetString() == "document/languageChanged");
            await CallAsync(client, "document/reload", new { documentId, path = file.DesignerPath, text = start });
            Assert.False(Params(await client.WaitForNotificationAsync("document/languageChanged")).TryGetProperty("language", out _));
            Assert.Null(file.Language);
        }
    }

    /// <summary>
    ///  B3 and B4: Localizable True moves only values written out. A computed one (Application.ProductName, a
    ///  concatenation, an expression of the location) stays a statement, and False gives the file back byte for byte.
    ///  A localizable property that keeps its statement, or that the designer keeps instead of applying (Visible,
    ///  StartPosition), is edited in the code, in any language: the .resx would not win over the statement.
    /// </summary>
    [Fact]
    public async Task Localizable_LeavesComputedValuesAsStatements_AndEditsThemInTheCode()
    {
        Rewrite("LoginForm.Designer.cs", t => t
            .Replace("this.okButton.Text = \"Sign in\";", "this.okButton.Text = System.Windows.Forms.Application.ProductName;", StringComparison.Ordinal)
            .Replace("this.cancelButton.Text = \"Cancel\";", "this.cancelButton.Text = \"Can\" + \"cel\";", StringComparison.Ordinal)
            .Replace("this.okButton.Location = new System.Drawing.Point(164, 104);", "this.okButton.Location = new System.Drawing.Point(164, 100 + 4);", StringComparison.Ordinal)
            .Replace("            this.cancelButton.UseVisualStyleBackColor = true;\n", "            this.cancelButton.UseVisualStyleBackColor = true;\n            this.cancelButton.Visible = false;\n", StringComparison.Ordinal));
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string start = Text(documentId);
            string product = await ValueAsync(client, documentId, "okButton", "Text");
            await SetAsync(client, documentId, root, "Localizable", true);
            string on = Text(documentId);
            Assert.Contains("this.okButton.Text = System.Windows.Forms.Application.ProductName;", on, StringComparison.Ordinal);
            Assert.Contains("this.cancelButton.Text = \"Can\" + \"cel\";", on, StringComparison.Ordinal);
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(164, 100 + 4);", on, StringComparison.Ordinal);
            Assert.Contains("this.cancelButton.Visible = false;", on, StringComparison.Ordinal);
            string[] names = ResxNames(file.ResxText!);
            Assert.DoesNotContain("okButton.Text", names);
            Assert.DoesNotContain("cancelButton.Text", names);
            Assert.DoesNotContain("okButton.Location", names);
            Assert.DoesNotContain("cancelButton.Visible", names);
            Assert.Contains("okButton.Size", names);
            Assert.DoesNotContain(product, file.ResxText!, StringComparison.Ordinal);
            Assert.Equal(product, await ValueAsync(client, documentId, "okButton", "Text"));

            // False: byte for byte.
            await SetAsync(client, documentId, root, "Localizable", false);
            Assert.Equal(start, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(on, Text(documentId));
            string resx = file.ResxText!;

            // B4. A property whose statement stayed is edited there.
            await SetAsync(client, documentId, "okButton", "Text", "Go");
            Assert.Contains("this.okButton.Text = \"Go\";", Text(documentId), StringComparison.Ordinal);
            Assert.Equal("Go", await ValueAsync(client, documentId, "okButton", "Text"));
            Assert.Equal(resx, file.ResxText);

            // What the designer keeps instead of applying: the statement goes and comes, never the .resx.
            Assert.Equal("False", await ValueAsync(client, documentId, "cancelButton", "Visible"));
            await SetAsync(client, documentId, "cancelButton", "Visible", true);
            Assert.Equal("True", await ValueAsync(client, documentId, "cancelButton", "Visible"));
            Assert.DoesNotContain("this.cancelButton.Visible", Text(documentId), StringComparison.Ordinal);
            await SetAsync(client, documentId, "userTextBox", "Visible", false);
            Assert.Equal("False", await ValueAsync(client, documentId, "userTextBox", "Visible"));
            Assert.Contains("this.userTextBox.Visible = false;", Text(documentId), StringComparison.Ordinal);
            await SetAsync(client, documentId, "userTextBox", "Enabled", false);
            Assert.Contains("this.userTextBox.Enabled = false;", Text(documentId), StringComparison.Ordinal);
            await SetAsync(client, documentId, root, "StartPosition", "CenterScreen");
            Assert.Equal("CenterScreen", await ValueAsync(client, documentId, root, "StartPosition"));
            Assert.Contains("this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(resx, file.ResxText);

            // A drag of a control whose Location is a statement edits the statement.
            JsonElement package = await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "okButton" }, pointer = new { x = 0, y = 0 } });
            double Own(string type) => package.GetProperty("snapLines").EnumerateArray()
                .Single(l => l.GetProperty("componentId").GetString() == "okButton" && l.GetProperty("type").GetString() == type && !l.TryGetProperty("filter", out _)).GetProperty("offset").GetDouble();
            await CallAsync(client, "drag/commit", new { sessionId = package.GetProperty("sessionId").GetString(), bounds = new[] { new { componentId = "okButton", bounds = new { x = Own("left") - 10, y = Own("top"), width = 75, height = 23 } } } });
            Assert.Contains("this.okButton.Location = new System.Drawing.Point(154, 104);", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(resx, file.ResxText);

            // Also in a language: the statement is every language's.
            await SetLanguageAsync(client, documentId, "it");
            await SetAsync(client, documentId, "okButton", "Text", "Vai");
            Assert.Contains("this.okButton.Text = \"Vai\";", Text(documentId), StringComparison.Ordinal);
            Assert.Null(file.CultureText("it"));
            Assert.Equal("Vai", await ValueAsync(client, documentId, "okButton", "Text"));

            // And a value the .resx holds goes to the language's file, as before.
            await SetAsync(client, documentId, "userLabel", "Text", "Nome utente:");
            Assert.Equal(["userLabel.Text"], ResxNames(file.CultureText("it")!));
        }
    }

    /// <summary>
    ///  R1: a localized table whose styles are statements is edited as any table (being localized does not put the
    ///  styles in the .resx), its counts stay statements with them, and in a language its tracks are the default
    ///  language's.
    /// </summary>
    [Fact]
    public async Task ALocalizedTableWithStylesInCode_IsEdited_AndItsTracksAreTheDefaultLanguages()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("DialogButtonsForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            await SetAsync(client, documentId, root, "Localizable", true);
            string on = Text(documentId);
            Assert.Contains("resources.ApplyResources(this.buttonsTable, \"buttonsTable\");", on, StringComparison.Ordinal);
            Assert.Contains("this.buttonsTable.RowCount = 1;", on, StringComparison.Ordinal);
            Assert.Contains("this.buttonsTable.ColumnCount = 2;", on, StringComparison.Ordinal);
            Assert.DoesNotContain("buttonsTable.RowCount", ResxNames(file.ResxText!));

            async Task<string> ActionAsync(string name)
                => (await CallAsync(client, "action/list", new { documentId, componentId = "buttonsTable" })).GetProperty("items").EnumerateArray()
                    .Single(i => i.GetProperty("displayName").GetString() == name).GetProperty("id").GetString()!;

            // The default language: Add Row writes the count and the style, both in the code.
            string resx = file.ResxText!;
            await CallAsync(client, "action/invoke", new { documentId, componentId = "buttonsTable", actionId = await ActionAsync("Add Row") });
            Assert.Contains("this.buttonsTable.RowCount = 2;", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(Text(documentId), "buttonsTable\\.RowStyles\\.Add").Count);
            // The .resx gets what the new row did to the buttons' sizes, nothing of the table's tracks.
            Assert.DoesNotContain(ResxNames(file.ResxText!), n => n.StartsWith("buttonsTable.Row", StringComparison.Ordinal) || n.StartsWith("buttonsTable.Column", StringComparison.Ordinal) || n.EndsWith("LayoutSettings", StringComparison.Ordinal));
            Assert.NotNull(resx);
            string twoRows = Text(documentId);

            // A language: the tracks are refused, by the action and by the count in the grid; nothing changes.
            await SetLanguageAsync(client, documentId, "it");
            (int code, string message) = await RefusedAsync(client, "action/invoke", new { documentId, componentId = "buttonsTable", actionId = await ActionAsync("Add Column") });
            Assert.Equal((RpcErrorCodes.InvalidParams, "Switch Language to (Default) to change the rows and columns of a table."), (code, message));
            Assert.Equal(twoRows, Text(documentId));
            Assert.Null(file.CultureText("it"));
            Assert.Equal("2", await ValueAsync(client, documentId, "buttonsTable", "ColumnCount"));

        }
    }

    /// <summary>
    ///  R1, the other half: a count the .resx holds beside styles that are statements (a hand-made mix) is not a
    ///  language's to change either.
    /// </summary>
    [Fact]
    public async Task ATablesCountInTheResx_WithStylesInCode_IsRefusedInALanguage()
    {
        File.Delete(SamplePath("LocalizedForm.it.resx"));
        Rewrite("LocalizedForm.Designer.cs", t => t
            .Replace("            this.greetingLabel = new System.Windows.Forms.Label();\n", "            this.greetingLabel = new System.Windows.Forms.Label();\n            this.table1 = new System.Windows.Forms.TableLayoutPanel();\n", StringComparison.Ordinal)
            .Replace("            // \n            // LocalizedForm\n", "            // \n            // table1\n            // \n            resources.ApplyResources(this.table1, \"table1\");\n            this.table1.Name = \"table1\";\n            this.table1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 50F));\n            this.table1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 50F));\n            // \n            // LocalizedForm\n", StringComparison.Ordinal)
            .Replace("            this.Controls.Add(this.helloButton);\n", "            this.Controls.Add(this.table1);\n            this.Controls.Add(this.helloButton);\n", StringComparison.Ordinal)
            .Replace("        private System.Windows.Forms.Button helloButton;\n", "        private System.Windows.Forms.Button helloButton;\n        private System.Windows.Forms.TableLayoutPanel table1;\n", StringComparison.Ordinal));
        Rewrite("LocalizedForm.resx", t => t.Replace("</root>", "  <data name=\"table1.RowCount\" type=\"System.Int32, mscorlib\">\n    <value>2</value>\n  </data>\n  <data name=\"table1.Location\" type=\"System.Drawing.Point, System.Drawing\">\n    <value>300, 10</value>\n  </data>\n</root>", StringComparison.Ordinal));
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            Assert.Equal("2", await ValueAsync(client, documentId, "table1", "RowCount"));
            await SetLanguageAsync(client, documentId, "it");
            (int code, string message) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "table1" }, name = "RowCount", value = 3 });
            Assert.Equal((RpcErrorCodes.InvalidParams, "Switch Language to (Default) to change the rows and columns of a table."), (code, message));
            Assert.Null(file.CultureText("it"));
            Assert.Equal("2", await ValueAsync(client, documentId, "table1", "RowCount"));

            // Its place is a language's, as any control's.
            await SetAsync(client, documentId, "table1", "Location", "300, 20");
            Assert.Equal(["table1.Location"], ResxNames(file.CultureText("it")!));
        }
    }

    /// <summary>R2: a renamed component keeps the .resx key its call names; its values are read and written under it, in any language.</summary>
    [Fact]
    public async Task AComponentWhoseKeyIsNotItsName_KeepsItsValues_AndARenameRenamesTheKey()
    {
        // A form renamed before the keys followed the name: the call's key is the older name.
        foreach (string name in new[] { "LocalizedForm.Designer.cs", "LocalizedForm.cs" })
        {
            File.WriteAllText(SamplePath(name), File.ReadAllText(SamplePath(name)).Replace("helloButton", "ciaoButton", StringComparison.Ordinal)
                .Replace("resources.ApplyResources(this.ciaoButton, \"ciaoButton\");", "resources.ApplyResources(this.ciaoButton, \"helloButton\");", StringComparison.Ordinal));
        }

        (TestClient client, int documentId, string root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string renamed = Text(documentId);
            Assert.Contains("resources.ApplyResources(this.ciaoButton, \"helloButton\");", renamed, StringComparison.Ordinal);
            Assert.Equal("Hello", await ValueAsync(client, documentId, "ciaoButton", "Text"));

            await SetAsync(client, documentId, "ciaoButton", "Text", "Hi");
            Assert.Equal(renamed, Text(documentId));
            Assert.Contains("<data name=\"helloButton.Text\">\n    <value>Hi</value>", file.ResxText!, StringComparison.Ordinal);
            Assert.DoesNotContain("ciaoButton", file.ResxText!, StringComparison.Ordinal);

            await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("Salve", await ValueAsync(client, documentId, "ciaoButton", "Text"));
            await SetAsync(client, documentId, "ciaoButton", "Text", "Ciao");
            Assert.Equal(renamed, Text(documentId));
            Assert.Contains("<data name=\"helloButton.Text\">\n    <value>Ciao</value>", file.CultureText("it")!, StringComparison.Ordinal);
            Assert.Equal("Ciao", await ValueAsync(client, documentId, "ciaoButton", "Text"));

            // A nudge too.
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "ciaoButton" } });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveDown" });
            Assert.Contains("<data name=\"helloButton.Location\"", file.CultureText("it")!, StringComparison.Ordinal);
            Assert.Equal(renamed, Text(documentId));

            // A rename brings the key, and the entries under it in every file, to the new name.
            await SetLanguageAsync(client, documentId, null);
            await SetAsync(client, documentId, "ciaoButton", "Name", "saluteButton");
            Assert.Contains("resources.ApplyResources(this.saluteButton, \"saluteButton\");", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("helloButton", file.ResxText!, StringComparison.Ordinal);
            Assert.DoesNotContain("helloButton", file.CultureText("it")!, StringComparison.Ordinal);
            Assert.Contains("<data name=\"saluteButton.Text\">\n    <value>Ciao</value>", file.CultureText("it")!, StringComparison.Ordinal);
            Assert.Equal("Hi", await ValueAsync(client, documentId, "saluteButton", "Text"));
        }

        // False writes the values back under the component's name now.
        File.Delete(SamplePath("LocalizedForm.it.resx"));
        (client, documentId, root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            await SetAsync(client, documentId, "ciaoButton", "Name", "saluteButton");
            await SetAsync(client, documentId, root, "Localizable", false);
            Assert.Contains("this.saluteButton.Text = \"Hello\";", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("resources", Text(documentId), StringComparison.Ordinal);
            Assert.Empty(ResxNames(FileOf(documentId).ResxText!));
        }
    }

    /// <summary>
    ///  the language a form is shown in is a view state, so a read-only document (a debug session) is shown
    ///  in another language all the same; its values are still not edited.
    /// </summary>
    [Fact]
    public async Task AReadOnlyDocument_IsShownInALanguage_AndStillNotEdited()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            await CallAsync(client, "document/setReadOnly", new { documentId, readOnly = true, reason = "Debugging." });
            JsonElement changed = await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("it", changed.GetProperty("language").GetString());
            Assert.Equal("Salve", await ValueAsync(client, documentId, "helloButton", "Text"));

            (int code, string message) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Ciao" });
            Assert.Equal(RpcErrorCodes.DocumentReadOnly, code);
            Assert.Equal("Debugging.", message);
            // A property of that name of another component is an edit as any other.
            (code, _) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Language", value = "it" });
            Assert.Equal(RpcErrorCodes.DocumentReadOnly, code);
            (code, _) = await RefusedAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Localizable", value = false });
            Assert.Equal(RpcErrorCodes.DocumentReadOnly, code);

            // Reset is the way back, also read-only.
            client.Notifications.RemoveAll(n => n.GetProperty("method").GetString() == "document/languageChanged");
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { root }, name = "Language" });
            Assert.False(Params(await client.WaitForNotificationAsync("document/languageChanged")).TryGetProperty("language", out JsonElement none) && none.ValueKind == JsonValueKind.String);
            Assert.Equal("Hello", await ValueAsync(client, documentId, "helloButton", "Text"));
            Assert.False(FileOf(documentId).IsDirty);
        }
    }

    /// <summary>
    ///  a Reset of a property the designer keeps instead of applying (Visible) removes the element a .resx
    ///  written by Visual Studio holds for it, in the file of the language shown: the call would apply it when the
    ///  form runs, and the Reset would have changed nothing.
    /// </summary>
    [Fact]
    public async Task AResetOfAKeptProperty_RemovesItsResxElement()
    {
        const string Element = "  <data name=\"helloButton.Visible\" type=\"System.Boolean, mscorlib\">\n    <value>False</value>\n  </data>\n";
        foreach (string name in new[] { "LocalizedForm.resx", "LocalizedForm.it.resx" })
        {
            string text = File.ReadAllText(SamplePath(name));
            string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            File.WriteAllText(SamplePath(name), text.Replace("</root>", Element.Replace("\n", newLine, StringComparison.Ordinal) + "</root>", StringComparison.Ordinal));
        }

        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string designer = Text(documentId);
            string neutral = file.ResxText!;
            Assert.Contains("helloButton.Visible", ResxNames(neutral));

            // In Italian: the Italian file's element goes, the neutral file's stays.
            await SetLanguageAsync(client, documentId, "it");
            string italian = file.CultureText("it")!;
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "helloButton" }, name = "Visible" });
            Assert.DoesNotContain("helloButton.Visible", ResxNames(file.CultureText("it")!));
            Assert.Equal(neutral, file.ResxText);
            Assert.Equal(designer, Text(documentId));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(italian, file.CultureText("it"));

            // In the default language: the neutral file's.
            await SetLanguageAsync(client, documentId, null);
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "helloButton" }, name = "Visible" });
            Assert.DoesNotContain("helloButton.Visible", ResxNames(file.ResxText!));
            Assert.Equal(neutral.Replace(Element.Replace("\n", neutral.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n", StringComparison.Ordinal), "", StringComparison.Ordinal), file.ResxText);
            Assert.Equal(italian, file.CultureText("it"));
            Assert.Equal(designer, Text(documentId));
            Assert.Equal("True", await ValueAsync(client, documentId, "helloButton", "Visible"));

            // A statement set afterwards is removed by the next Reset, with nothing left in the .resx to remove.
            await SetAsync(client, documentId, "helloButton", "Visible", false);
            Assert.Contains("this.helloButton.Visible = false;", Text(documentId), StringComparison.Ordinal);
            string resx = file.ResxText!;
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "helloButton" }, name = "Visible" });
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(resx, file.ResxText);
        }
    }

    /// <summary>
    ///  R3: a culture file changed outside is read again when its language is chosen (the designer had no change of
    ///  its own in it); a host's text of a culture file is taken before the language was ever shown; files that only
    ///  look like a culture's are no languages. A culture file an edit created goes from the disk with the save that
    ///  follows the edit's undo, as the neutral .resx does.
    /// </summary>
    [Fact]
    public async Task CultureFiles_AreReadAgain_TakenFromAHost_AndToldFromLookAlikes()
    {
        File.WriteAllText(SamplePath("LocalizedForm.old.resx"), File.ReadAllText(SamplePath("LocalizedForm.it.resx")));
        File.WriteAllText(SamplePath("LocalizedForm.bak.resx"), File.ReadAllText(SamplePath("LocalizedForm.it.resx")));
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            Assert.Equal(["it"], file.Languages);

            // Shown once, then changed on disk while another language is shown.
            await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("Salve", await ValueAsync(client, documentId, "helloButton", "Text"));
            await SetLanguageAsync(client, documentId, null);
            Rewrite("LocalizedForm.it.resx", t => t.Replace("Salve", "Esterno", StringComparison.Ordinal));
            await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("Esterno", await ValueAsync(client, documentId, "helloButton", "Text"));

            // An edit and a save after it: the file on disk is the one the designer read.
            await SetAsync(client, documentId, "greetingLabel", "Text", "Nome:");
            await CallAsync(client, "document/save", new { documentId });
            string saved = File.ReadAllText(SamplePath("LocalizedForm.it.resx"));
            Assert.Contains("<value>Esterno</value>", saved, StringComparison.Ordinal);
            Assert.Contains("<value>Nome:</value>", saved, StringComparison.Ordinal);

            // The language shown is chosen again after its file changed on disk: the surface is loaded again too.
            Rewrite("LocalizedForm.it.resx", t => t.Replace("Esterno", "Ancora", StringComparison.Ordinal));
            await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("Ancora", await ValueAsync(client, documentId, "helloButton", "Text"));
            Rewrite("LocalizedForm.it.resx", t => t.Replace("Ancora", "Esterno", StringComparison.Ordinal));
            await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("Esterno", await ValueAsync(client, documentId, "helloButton", "Text"));

            // A file the designer has a change of its own in is not read again: its text is kept, and the save says so.
            await SetAsync(client, documentId, "greetingLabel", "Text", "Il nome:");
            await SetLanguageAsync(client, documentId, null);
            Rewrite("LocalizedForm.it.resx", t => t.Replace("Esterno", "Di nuovo", StringComparison.Ordinal));
            await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("Esterno", await ValueAsync(client, documentId, "helloButton", "Text"));
            (_, string message) = await RefusedAsync(client, "document/save", new { documentId });
            Assert.Contains("LocalizedForm.it.resx changed on disk", message, StringComparison.Ordinal);
        }

        (client, documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);

            // A host's text of the French file, before French was ever shown; and of a file that is none of the form's.
            string french = File.ReadAllText(SamplePath("LocalizedForm.it.resx")).Replace("Di nuovo", "Bonjour", StringComparison.Ordinal);
            await CallAsync(client, "document/reload", new { documentId, path = file.CulturePath("fr"), text = french });
            Assert.Equal(french, file.CultureText("fr"));
            Assert.Contains("fr", file.Languages);
            await SetLanguageAsync(client, documentId, "fr");
            Assert.Equal("Bonjour", await ValueAsync(client, documentId, "helloButton", "Text"));
            // A file named as a culture's that is none (a host follows them by the name's shape): nothing is
            // taken from it and nothing is refused; a name of another shape is no file of the form.
            string[] languages = [.. file.Languages];
            await CallAsync(client, "document/reload", new { documentId, path = SamplePath("LocalizedForm.old.resx"), text = french });
            Assert.Equal(languages, file.Languages);
            Assert.Equal("Bonjour", await ValueAsync(client, documentId, "helloButton", "Text"));
            (int code, _) = await RefusedAsync(client, "document/reload", new { documentId, path = SamplePath("LocalizedForm.not_a_culture.resx"), text = french });
            Assert.Equal(RpcErrorCodes.InvalidParams, code);

            // Created by an edit, saved, undone, saved: the German file is gone again, as a neutral .resx would be.
            await SetLanguageAsync(client, documentId, "de");
            await SetAsync(client, documentId, "helloButton", "Text", "Hallo");
            await CallAsync(client, "document/save", new { documentId });
            Assert.True(File.Exists(SamplePath("LocalizedForm.de.resx")));
            await CallAsync(client, "undo", new { documentId });
            Assert.True(file.IsDirty);
            await CallAsync(client, "document/save", new { documentId });
            Assert.False(File.Exists(SamplePath("LocalizedForm.de.resx")));
            Assert.DoesNotContain("de", file.Languages);
        }
    }

    /// <summary>
    ///  R4: an image list's images are .resx entries a statement reads, not values the call applies: False leaves
    ///  them where they are, and the form is as it began.
    /// </summary>
    [Fact]
    public async Task Localizable_OffKeepsTheEntriesAStatementReads()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("ImageIndexForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string start = Text(documentId), resx = file.ResxText!;
            await SetAsync(client, documentId, root, "Localizable", true);
            Assert.NotEqual(start, Text(documentId));
            await SetAsync(client, documentId, root, "Localizable", false);
            Assert.Equal(start, Text(documentId));
            Assert.Equal(resx, file.ResxText);
            Assert.Contains("imageList1.Images0", Serialization.ResxData.AllNames(file.ResxText));
        }
    }

    /// <summary>
    ///  The second review: Localizable False leaves a .resx value a statement still reads. ResourcesForm
    ///  reads two texts and a padding with resources.GetString and GetObject: True then False gives the same file, the
    ///  same .resx and the same values.
    /// </summary>
    [Fact]
    public async Task Localizable_OffKeepsTheValuesStatementsRead()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("ResourcesForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string start = Text(documentId), resx = file.ResxText!;
            Assert.Equal("A message stored in the resources.", await ValueAsync(client, documentId, "messageLabel", "Text"));
            await SetAsync(client, documentId, root, "Localizable", true);
            Assert.Contains("this.messageLabel.Text = resources.GetString(\"messageLabel.Text\");", Text(documentId), StringComparison.Ordinal);
            await SetAsync(client, documentId, root, "Localizable", false);
            Assert.Equal(start, Text(documentId));
            Assert.Equal(resx, file.ResxText);
            Assert.Equal("A message stored in the resources.", await ValueAsync(client, documentId, "messageLabel", "Text"));
            Assert.Equal("Details, also from the resources.", await ValueAsync(client, documentId, "detailsLabel", "Text"));
            Assert.Equal("2, 2, 2, 2", await ValueAsync(client, documentId, "detailsLabel", "Padding"));
        }
    }

    /// <summary>
    ///  The same for an image: the picture box's call stands before the statement that reads its image from the
    ///  resources (a form that was Localizable when the image was chosen). False keeps the image in the .resx and in
    ///  the design; a statement with a value of its own after the call still drops the entry it hid.
    /// </summary>
    [Fact]
    public async Task Localizable_OffKeepsAnImageItsStatementReads()
    {
        Rewrite("ImageForm.Designer.cs", t => t
            .Replace("            this.pictureBox1.Image = ", "            resources.ApplyResources(this.pictureBox1, \"pictureBox1\");\n            this.pictureBox1.Image = ", StringComparison.Ordinal)
            .Replace("            this.Controls.Add(this.pictureBox1);", "            resources.ApplyResources(this, \"$this\");\n            this.Controls.Add(this.pictureBox1);", StringComparison.Ordinal));
        // A value the .resx holds and a later statement hides: the statement's own value wins, the entry goes.
        Rewrite("ImageForm.resx", t => t.Replace("</root>", "  <data name=\"pictureBox1.Size\" type=\"System.Drawing.Size, System.Drawing\">\n    <value>60, 40</value>\n  </data>\n</root>", StringComparison.Ordinal));
        (TestClient client, int documentId, string root) = await OpenAsync("ImageForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            Assert.Contains("this.pictureBox1.Size = new System.Drawing.Size(48, 32);", Text(documentId), StringComparison.Ordinal);
            Assert.Equal("48, 32", await ValueAsync(client, documentId, "pictureBox1", "Size"));
            string image = await ValueAsync(client, documentId, "pictureBox1", "Image");
            Assert.NotEqual("", image);
            Assert.NotEqual("(none)", image);
            byte[] bytes = Serialization.ResxData.GetBytes(file.ResxText, "pictureBox1.Image")!;
            Assert.Equal("True", (await RowAsync(client, documentId, root, "Localizable"))!.Value.GetProperty("valueText").GetString());

            await SetAsync(client, documentId, root, "Localizable", false);
            string off = Text(documentId);
            Assert.DoesNotContain("ApplyResources", off, StringComparison.Ordinal);
            Assert.Contains("this.pictureBox1.Image = ((System.Drawing.Image)(resources.GetObject(\"pictureBox1.Image\")));", off, StringComparison.Ordinal);
            Assert.Contains("System.ComponentModel.ComponentResourceManager resources = ", off, StringComparison.Ordinal);
            Assert.Equal(bytes, Serialization.ResxData.GetBytes(file.ResxText, "pictureBox1.Image"));
            Assert.Equal(image, await ValueAsync(client, documentId, "pictureBox1", "Image"));
            Assert.DoesNotContain("pictureBox1.Size", Serialization.ResxData.AllNames(file.ResxText));
            Assert.Contains("this.pictureBox1.Size = new System.Drawing.Size(48, 32);", off, StringComparison.Ordinal);
            Assert.Equal("48, 32", await ValueAsync(client, documentId, "pictureBox1", "Size"));
        }
    }

    /// <summary>
    ///  A Reset in a language takes the language's own value away also when that value is the property's default (an
    ///  empty text said over the neutral one), which has "no default to go back to".
    /// </summary>
    [Fact]
    public async Task AResetInALanguage_RemovesAnEmptyOverride()
    {
        Rewrite("LocalizedForm.it.resx", t => t.Replace("<value>Salve</value>", "<value></value>", StringComparison.Ordinal));
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            await SetLanguageAsync(client, documentId, "it");
            Assert.Equal("", await ValueAsync(client, documentId, "helloButton", "Text"));
            await CallAsync(client, "property/reset", new { documentId, componentIds = new[] { "helloButton" }, name = "Text" });
            Assert.DoesNotContain("helloButton.Text", ResxNames(file.CultureText("it")!));
            Assert.Equal("Hello", await ValueAsync(client, documentId, "helloButton", "Text"));
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal("", await ValueAsync(client, documentId, "helloButton", "Text"));
        }
    }

    /// <summary>R6: a drag into another parent and a Ctrl-drag copy are refused in a language; nothing changes and the design is whole.</summary>
    [Fact]
    public async Task InALanguage_ADragToAnotherParentAndACopyDrag_AreRefused()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("NestedContainersForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            await SetAsync(client, documentId, root, "Localizable", true);
            await SetLanguageAsync(client, documentId, "it");
            string designer = Text(documentId), resx = file.ResxText!;
            string location = await ValueAsync(client, documentId, "deepButton", "Location");

            JsonElement package = await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "deepButton" }, pointer = new { x = 0, y = 0 } });
            JsonElement group = package.GetProperty("dropTargets").EnumerateArray().Single(t => t.GetProperty("componentId").GetString() == "innerGroup").GetProperty("bounds");
            (int code, string message) = await RefusedAsync(client, "drag/commit", new
            {
                sessionId = package.GetProperty("sessionId").GetString(),
                targetParentId = "innerGroup",
                bounds = new[] { new { componentId = "deepButton", bounds = new { x = group.GetProperty("x").GetDouble() + 200, y = group.GetProperty("y").GetDouble() + 4, width = 100, height = 23 } } },
            });
            Assert.Equal((RpcErrorCodes.InvalidParams, StructureRefusal), (code, message));

            package = await CallAsync(client, "drag/begin", new { documentId, kind = "move", componentIds = new[] { "deepButton" }, pointer = new { x = 0, y = 0 } });
            double Own(string type) => package.GetProperty("snapLines").EnumerateArray()
                .Single(l => l.GetProperty("componentId").GetString() == "deepButton" && l.GetProperty("type").GetString() == type && !l.TryGetProperty("filter", out _)).GetProperty("offset").GetDouble();
            (code, message) = await RefusedAsync(client, "drag/commit", new
            {
                sessionId = package.GetProperty("sessionId").GetString(),
                copy = true,
                bounds = new[] { new { componentId = "deepButton", bounds = new { x = Own("left") + 4, y = Own("top") + 30, width = 100, height = 23 } } },
            });
            Assert.Equal((RpcErrorCodes.InvalidParams, StructureRefusal), (code, message));

            Assert.Equal(designer, Text(documentId));
            Assert.Equal(resx, file.ResxText);
            Assert.Null(file.CultureText("it"));
            Assert.Equal(location, await ValueAsync(client, documentId, "deepButton", "Location"));
            Assert.DoesNotContain("deepButton1", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  R6: a tab control, a split container and a menu strip added from the toolbox to a Localizable form are written
    ///  the localized way with what their designers add (the tab pages), load again, and each add is one undo of
    ///  both files. A form whose code applies resources and that has no .resx gets one.
    /// </summary>
    [Fact]
    public async Task AddComponent_Localizable_ContainersAndTheirChildren()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string designer = Text(documentId), neutral = file.ResxText!;
            foreach (string type in (string[])["TabControl", "SplitContainer", "MenuStrip", "TableLayoutPanel"])
            {
                await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms." + type, bounds = new { x = 20, y = 70, width = 0, height = 0 }, parentId = root });
            }

            string text = Text(documentId);
            foreach (string name in (string[])["tabControl1", "tabPage1", "tabPage2", "splitContainer1", "menuStrip1", "tableLayoutPanel1"])
            {
                Assert.Contains($"resources.ApplyResources(this.{name}, \"{name}\");", text, StringComparison.Ordinal);
            }

            string[] names = ResxNames(file.ResxText!);
            Assert.Contains("tabPage1.Text", names);
            Assert.Contains("tabControl1.Size", names);
            Assert.Contains("splitContainer1.Size", names);
            Assert.DoesNotContain("this.tabPage1.Text = ", text, StringComparison.Ordinal);

            // Loaded again from the two files, as written.
            Assert.Equal("tabPage1", await ValueAsync(client, documentId, "tabPage1", "Text"));
            Assert.Equal("200, 100", await ValueAsync(client, documentId, "tabControl1", "Size"));
            Assert.Equal("2", await ValueAsync(client, documentId, "tableLayoutPanel1", "ColumnCount"));

            // The new table's styles are statements: it is edited as any table (R1).
            string addRow = (await CallAsync(client, "action/list", new { documentId, componentId = "tableLayoutPanel1" })).GetProperty("items").EnumerateArray()
                .Single(i => i.GetProperty("displayName").GetString() == "Add Row").GetProperty("id").GetString()!;
            await CallAsync(client, "action/invoke", new { documentId, componentId = "tableLayoutPanel1", actionId = addRow });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(text, Text(documentId));

            // One undo each.
            for (int i = 0; i < 4; i++)
            {
                await CallAsync(client, "undo", new { documentId });
            }

            Assert.Equal(designer, Text(documentId));
            Assert.Equal(neutral, file.ResxText);
            Assert.False(file.CanUndo);
        }

        // The code applies resources and the .resx is missing: the add creates it.
        File.Delete(SamplePath("LocalizedForm.resx"));
        File.Delete(SamplePath("LocalizedForm.it.resx"));
        (client, documentId, root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            Assert.Null(FileOf(documentId).ResxText);
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = 20, y = 70, width = 0, height = 0 }, parentId = root });
            Assert.Contains("button1.Text", ResxNames(FileOf(documentId).ResxText!));
            Assert.Equal("button1", await ValueAsync(client, documentId, "button1", "Text"));
        }
    }

    /// <summary>
    ///  R6: culture files with a byte order mark and CRLF line endings keep both through an edit and a save, and a
    ///  culture file the designer creates is written as the neutral one is.
    /// </summary>
    [Fact]
    public async Task CultureFiles_KeepTheirByteOrderMarkAndLineEndings()
    {
        System.Text.UTF8Encoding bom = new(encoderShouldEmitUTF8Identifier: true);
        foreach (string name in (string[])["LocalizedForm.resx", "LocalizedForm.it.resx"])
        {
            File.WriteAllText(SamplePath(name), File.ReadAllText(SamplePath(name)).ReplaceLineEndings("\r\n"), bom);
        }

        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            await SetLanguageAsync(client, documentId, "it");
            await SetAsync(client, documentId, "helloButton", "Text", "Ciao");
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "greetingLabel" } });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveDown" });
            await SetLanguageAsync(client, documentId, "de");
            await SetAsync(client, documentId, "helloButton", "Text", "Hallo");
            await CallAsync(client, "document/save", new { documentId });
        }

        foreach (string name in (string[])["LocalizedForm.it.resx", "LocalizedForm.de.resx"])
        {
            byte[] bytes = File.ReadAllBytes(SamplePath(name));
            Assert.True(bytes is [0xEF, 0xBB, 0xBF, ..], name + " has no byte order mark");
            string text = File.ReadAllText(SamplePath(name));
            Assert.DoesNotContain("\n", text.Replace("\r\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.Contains("\r\n", text, StringComparison.Ordinal);
        }

        Assert.Contains("<value>Ciao</value>", File.ReadAllText(SamplePath("LocalizedForm.it.resx")), StringComparison.Ordinal);
        Assert.Contains("greetingLabel.Location", File.ReadAllText(SamplePath("LocalizedForm.it.resx")), StringComparison.Ordinal);
    }

    /// <summary>
    ///  R6: Localizable True then False gives the file it began as, byte for byte, for the corpus forms whose
    ///  statements are in the designer's order; the values the design shows do not change on the way.
    /// </summary>
    [Theory]
    [InlineData("AboutForm")]
    [InlineData("AddressControl")]
    [InlineData("BadgeForm")]
    [InlineData("BindingForm")]
    [InlineData("ColorsForm")]
    [InlineData("ContextMenuForm")]
    [InlineData("DataEntryForm")]
    [InlineData("EditorForm")]
    [InlineData("EventsForm")]
    [InlineData("HandEditedForm")]
    [InlineData("ImageForm")]
    [InlineData("ImageListForm")]
    [InlineData("InheritedForm")]
    [InlineData("InheritedListsBaseForm")]
    [InlineData("InheritedListsForm")]
    [InlineData("LayoutForm")]
    [InlineData("ListGroupsForm")]
    [InlineData("LocalsForm")]
    [InlineData("NestedContainersForm")]
    [InlineData("ScrollingForm")]
    [InlineData("ShadowedForm")]
    [InlineData("StatusForm")]
    [InlineData("StyledForm")]
    [InlineData("TimerForm")]
    public async Task Localizable_OnThenOff_IsTheSameFile(string form)
    {
        (TestClient client, int documentId, string root) = await OpenAsync(form);
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string start = Text(documentId);
            JsonElement before = await CallAsync(client, "outline/get", new { documentId });
            await SetAsync(client, documentId, root, "Localizable", true);
            Assert.Contains("resources.ApplyResources(", Text(documentId), StringComparison.Ordinal);
            Assert.Equal("True", (await RowAsync(client, documentId, root, "Localizable"))!.Value.GetProperty("valueText").GetString());
            Assert.Equal(before.GetRawText(), (await CallAsync(client, "outline/get", new { documentId })).GetRawText());
            await SetAsync(client, documentId, root, "Localizable", false);
            Assert.Equal(start, Text(documentId));
            Assert.Equal(before.GetRawText(), (await CallAsync(client, "outline/get", new { documentId })).GetRawText());
        }
    }

    /// <summary>A nudge in a Localizable form moves the control's Location in the .resx, not in the code.</summary>
    [Fact]
    public async Task ANudge_MovesTheLocationInTheResx()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            string designer = Text(documentId);
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "greetingLabel" } });
            await CallAsync(client, "command/invoke", new { documentId, commandId = "edit.moveDown" });
            Assert.Equal(designer, Text(documentId));
            await CallAsync(client, "document/save", new { documentId });
            string resx = File.ReadAllText(Path.Combine(_sample.Directory, "LocalizedForm.resx")).ReplaceLineEndings("\n");
            Assert.Contains("<data name=\"greetingLabel.Location\" type=\"System.Drawing.Point, System.Drawing\">\n    <value>12, 16</value>", resx, StringComparison.Ordinal);
        }
    }
}
