// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  renaming a component renames its uses in every file of the project that
///  declares a part of the form's class, as one undo step; a file that cannot be edited refuses the rename.
/// </summary>
public abstract class RenameTestBase : FormServerTests
{
    /// <summary>A part of LoginForm beside the form's files.</summary>
    private protected const string Validation = """
        namespace Corpus
        {
            partial class LoginForm
            {
                private void Validate()
                {
                    okButton.Enabled = userTextBox.Text.Length > 0;
                    this.okButton.Focus();
                }
            }

            internal sealed class LoginHelper
            {
                public object okButton;

                public void Clear() => okButton = null;
            }
        }

        """;

    /// <summary>A part of LoginForm in another folder of the project.</summary>
    private protected const string Keys = """
        namespace Corpus
        {
            partial class LoginForm
            {
                private bool CanSubmit => okButton.Enabled;
            }
        }

        """;

    /// <summary>A class of the form's name in another namespace: not a part of it.</summary>
    private protected const string Elsewhere = """
        namespace Corpus.Legacy
        {
            partial class LoginForm
            {
                private object okButton;

                private void Reset() => okButton = null;
            }
        }

        """;

    private protected string ValidationPath => Path.Combine(_sample.Directory, "LoginForm.Validation.cs");

    private protected string KeysPath => Path.Combine(_sample.Directory, "Parts", "LoginForm.Keys.cs");

    private protected string ElsewherePath => Path.Combine(_sample.Directory, "Parts", "Legacy.cs");

    /// <summary>Writes the class's other files into the project (after its build: the designer reads them as text).</summary>
    private protected void WriteParts()
    {
        Directory.CreateDirectory(Path.Combine(_sample.Directory, "Parts"));
        File.WriteAllText(ValidationPath, Validation);
        File.WriteAllText(KeysPath, Keys);
        File.WriteAllText(ElsewherePath, Elsewhere);
    }

    private protected Task<JsonElement> RenameAsync(TestClient client, int documentId, string from, string to)
        => CallAsync(client, "property/set", new { documentId, componentIds = new[] { from }, name = "Name", value = to });

    private protected static async Task<string> RefusedAsync(TestClient client, int documentId, string from, string to)
    {
        JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9000 + Random.Shared.Next(1000), method = "property/set", @params = new { documentId, componentIds = new[] { from }, name = "Name", value = to } }));
        Assert.True(response.TryGetProperty("error", out JsonElement error), "The rename was not refused.");
        Assert.Equal(-32602, error.GetProperty("code").GetInt32());
        return error.GetProperty("message").GetString()!;
    }

    /// <summary>The document/sourceChanged notifications received so far, by path (each path once), and removed from the client's list.</summary>
    private protected static Dictionary<string, JsonElement> SourceChanges(TestClient client)
    {
        Dictionary<string, JsonElement> changes = [];
        foreach (JsonElement notification in client.Notifications.Where(n => n.GetProperty("method").GetString() == "document/sourceChanged").ToArray())
        {
            client.Notifications.Remove(notification);
            changes.Add(Params(notification).GetProperty("path").GetString()!, Params(notification).GetProperty("edits"));
        }

        return changes;
    }

    private protected DesignerFile FileOf(int documentId) => _server.Documents.Find(documentId)!.File!;
}

/// <summary>Step 9 standalone: the server owns the text, undoes all the files and writes them on save.</summary>
[Collection(nameof(ProjectTests))]
public sealed class RenameTests : RenameTestBase
{
    [Fact]
    public async Task ARename_ReachesTheClasssOtherFiles_AndUndoRestoresThemAll()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            WriteParts();
            string designerPath = Path.Combine(_sample.Directory, "LoginForm.Designer.cs");
            string designer = Text(documentId);
            string? code = FileOf(documentId).CodeText;
            client.Notifications.Clear();

            await RenameAsync(client, documentId, "okButton", "signInButton");

            // One document/sourceChanged per changed file: the designer file and the two parts. The code-behind names no
            // use of the field (its handler keeps its name); the other class's file is not touched.
            // The parts come before the designer file: a host that cannot take a part refuses the change's first edit.
            Assert.Equal([ValidationPath, KeysPath, designerPath],
                client.Notifications.Where(n => n.GetProperty("method").GetString() == "document/sourceChanged").Select(n => Params(n).GetProperty("path").GetString()));
            Dictionary<string, JsonElement> changes = SourceChanges(client);
            Assert.Equal(new[] { designerPath, ValidationPath, KeysPath }.Order(), changes.Keys.Order());
            string validation = Validation
                .Replace("            okButton.Enabled", "            signInButton.Enabled", StringComparison.Ordinal)
                .Replace("this.okButton.Focus", "this.signInButton.Focus", StringComparison.Ordinal);
            string keys = Keys.Replace("=> okButton.Enabled", "=> signInButton.Enabled", StringComparison.Ordinal);
            Assert.Equal(validation, ApplyEdits(Validation, changes[ValidationPath]));
            Assert.Equal(keys, ApplyEdits(Keys, changes[KeysPath]));
            Assert.Equal(Text(documentId), ApplyEdits(designer, changes[designerPath]));
            Assert.DoesNotContain("okButton", Text(documentId).Replace("okButton_Click", "", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.Equal(validation, FileOf(documentId).ProjectText(ValidationPath));
            Assert.Equal(code, FileOf(documentId).CodeText);

            // Nothing is written before a save.
            Assert.Equal(Validation, File.ReadAllText(ValidationPath));

            // Undo is one step for all the files, redo too.
            await CallAsync(client, "undo", new { documentId });
            changes = SourceChanges(client);
            Assert.Equal(new[] { designerPath, ValidationPath, KeysPath }.Order(), changes.Keys.Order());
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(Validation, ApplyEdits(validation, changes[ValidationPath]));
            Assert.Equal(Validation, FileOf(documentId).ProjectText(ValidationPath));
            Assert.Equal(Keys, FileOf(documentId).ProjectText(KeysPath));
            JsonElement states = await CallAsync(client, "command/status", new { documentId });
            Assert.False(states.GetProperty("states").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean());

            await CallAsync(client, "redo", new { documentId });
            Assert.Equal(validation, FileOf(documentId).ProjectText(ValidationPath));
            Assert.Equal(keys, FileOf(documentId).ProjectText(KeysPath));

            // Save writes every file of the rename; the other class's file is as it was.
            await CallAsync(client, "document/save", new { documentId });
            Assert.Equal(validation, File.ReadAllText(ValidationPath));
            Assert.Equal(keys, File.ReadAllText(KeysPath));
            Assert.Equal(Text(documentId), File.ReadAllText(designerPath));
            Assert.Equal(Elsewhere, File.ReadAllText(ElsewherePath));
            Assert.False(FileOf(documentId).IsDirty);
        }
    }

    [Fact]
    public async Task AFileThatCannotBeEdited_RefusesTheRename_WithItsReason()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            WriteParts();
            string designer = Text(documentId);
            try
            {
                // A read-only file that uses the field: nothing is renamed anywhere.
                File.SetAttributes(KeysPath, FileAttributes.ReadOnly);
                Assert.Equal("okButton is not renamed: Parts/LoginForm.Keys.cs uses it (line 5) and is read-only.", await RefusedAsync(client, documentId, "okButton", "signInButton"));
                Assert.Equal(designer, Text(documentId));
                Assert.Equal(Validation, FileOf(documentId).ProjectText(ValidationPath));
                Assert.False(FileOf(documentId).IsDirty);

                // It does not use the other field: that rename is done, and the file is left alone.
                await RenameAsync(client, documentId, "cancelButton", "closeButton");
                Assert.Contains("this.closeButton", Text(documentId), StringComparison.Ordinal);
                await CallAsync(client, "undo", new { documentId });
            }
            finally
            {
                File.SetAttributes(KeysPath, FileAttributes.Normal);
            }

            // A file that is not UTF-8 (the designer would not write it back as it was).
            File.WriteAllBytes(KeysPath, [.. System.Text.Encoding.Latin1.GetBytes("// caf\u00e9\n" + Keys)]);
            Assert.Equal("okButton is not renamed: Parts/LoginForm.Keys.cs uses it (line 6) and is not UTF-8.", await RefusedAsync(client, documentId, "okButton", "signInButton"));
            Assert.Equal(designer, Text(documentId));

            // UTF-16, said as such.
            File.WriteAllText(KeysPath, Keys, System.Text.Encoding.Unicode);
            Assert.Equal("okButton is not renamed: Parts/LoginForm.Keys.cs uses it (line 5) and is UTF-16 (the designer edits UTF-8 files only).", await RefusedAsync(client, documentId, "okButton", "signInButton"));
            Assert.Equal(designer, Text(documentId));

            // Made editable again, the rename goes through.
            File.WriteAllText(KeysPath, Keys);
            await RenameAsync(client, documentId, "okButton", "signInButton");
            Assert.Contains("=> signInButton.Enabled", FileOf(documentId).ProjectText(KeysPath), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  Standalone, the designer writes the files: a part it changed and has not saved, changed on disk meanwhile, is a
    ///  conflict and refuses the next rename that needs it. One it has no unsaved change in is read again.
    /// </summary>
    [Fact]
    public async Task APartChangedOnDisk_IsReadAgain_OrRefusedWhileTheDesignersChangeIsUnsaved()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            WriteParts();
            await RenameAsync(client, documentId, "okButton", "signInButton");
            await CallAsync(client, "document/save", new { documentId });

            // Saved, then edited outside the designer: the next rename reads the file as it is now.
            string edited = File.ReadAllText(KeysPath).Replace("CanSubmit =>", "CanSubmit => true ||", StringComparison.Ordinal);
            File.WriteAllText(KeysPath, edited);
            await RenameAsync(client, documentId, "signInButton", "goButton");
            Assert.Equal(edited.Replace("signInButton", "goButton", StringComparison.Ordinal), FileOf(documentId).ProjectText(KeysPath));

            // Not saved, and the file changes on disk: refused, with the reason; nothing changes.
            string text = Text(documentId);
            File.WriteAllText(KeysPath, edited.Replace("true ||", "false ||", StringComparison.Ordinal));
            Assert.Equal("goButton is not renamed: Parts/LoginForm.Keys.cs uses it (line 5) and changed on disk since the designer changed it (save the form or open it again).",
                await RefusedAsync(client, documentId, "goButton", "sendButton"));
            Assert.Equal(text, Text(documentId));
        }
    }

    [Fact]
    public async Task AFieldThatIsNotPrivate_GivesANotice_UntilTheNextEdit()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            static JsonElement[] Notices(JsonElement update)
                => [.. Params(update).GetProperty("diagnostics").EnumerateArray().Where(d => d.GetProperty("code").GetString() == DocumentHost.RenameNoticeCode)];

            // A private field: no notice.
            client.Notifications.Clear();
            await RenameAsync(client, documentId, "cancelButton", "closeButton");
            Assert.Empty(Notices(await client.WaitForNotificationAsync("diagnostics/update")));

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Modifiers", value = "public" });
            client.Notifications.Clear();
            await RenameAsync(client, documentId, "okButton", "signInButton");
            JsonElement notice = Assert.Single(Notices(await client.WaitForNotificationAsync("diagnostics/update")));
            Assert.Equal("info", notice.GetProperty("severity").GetString());
            Assert.Equal("signInButton", notice.GetProperty("componentId").GetString());
            Assert.Equal("okButton was renamed to signInButton in the form's class. Its field is public: code of other classes that names it is not renamed. Use the IDE's Rename for those references, or fix what the next build reports.",
                notice.GetProperty("message").GetString());

            // The next edit's diagnostics no longer have it.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "signInButton" }, name = "Text", value = "Go" });
            Assert.Empty(Notices(await client.WaitForNotificationAsync("diagnostics/update")));
        }
    }

    /// <summary>
    ///  a request that is refused, or that needs no part, changes nothing of what the designer holds
    ///  of the parts. A part changed on disk would end the undo history when a rename takes its new text; a refused
    ///  rename and GenerateMember leave the history as it is.
    /// </summary>
    [Fact]
    public async Task ARefusedRename_AndGenerateMember_LeaveTheUndoHistory()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            WriteParts();
            await RenameAsync(client, documentId, "okButton", "signInButton");
            await CallAsync(client, "document/save", new { documentId });
            File.WriteAllText(KeysPath, File.ReadAllText(KeysPath).Replace("CanSubmit =>", "CanSubmit => true ||", StringComparison.Ordinal));

            async Task<bool> CanUndoAsync()
                => (await CallAsync(client, "command/status", new { documentId })).GetProperty("states").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean();

            // Refused for its name; refused by GenerateMember (the part uses the field); a rename the part is not needed for.
            await RefusedAsync(client, documentId, "signInButton", "cancelButton");
            await RefusedAsync(client, documentId, "signInButton", "1x");
            JsonElement refused = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9101, method = "property/set", @params = new { documentId, componentIds = new[] { "signInButton" }, name = "GenerateMember", value = false } }));
            Assert.Contains("LoginForm.Validation.cs line", refused.GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
            Assert.True(await CanUndoAsync());
            await RenameAsync(client, documentId, "cancelButton", "closeButton");
            await CallAsync(client, "undo", new { documentId });
            Assert.True(await CanUndoAsync());

            // The rename that edits the part takes its text on disk: the older steps are gone, this one is the only one.
            await RenameAsync(client, documentId, "signInButton", "goButton");
            Assert.Contains("true || goButton.Enabled", FileOf(documentId).ProjectText(KeysPath), StringComparison.Ordinal);
            await CallAsync(client, "undo", new { documentId });
            Assert.False(await CanUndoAsync());
        }
    }

    /// <summary>Standalone, nothing sends a file's text but the form's own: a reload of another file is refused.</summary>
    [Fact]
    public async Task AReloadOfAnotherFile_IsRefusedStandalone()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            WriteParts();
            JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9102, method = "document/reload", @params = new { documentId, path = KeysPath, text = Keys } }));
            Assert.Contains("is not a file of this form", response.GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
        }
    }

    /// <summary>GenerateMember finds a use in a part of the class in another folder, as the rename does.</summary>
    [Fact]
    public async Task GenerateMember_IsRefusedForAFieldAPartInAnotherFolderUses()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            Directory.CreateDirectory(Path.Combine(_sample.Directory, "Parts"));
            File.WriteAllText(KeysPath, Keys);
            File.WriteAllText(ElsewherePath, Elsewhere);
            JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9100, method = "property/set", @params = new { documentId, componentIds = new[] { "okButton" }, name = "GenerateMember", value = false } }));
            Assert.Equal("okButton is used by the form's code (Parts/LoginForm.Keys.cs line 5): it stays a field (GenerateMember True).", response.GetProperty("error").GetProperty("message").GetString());
        }
    }
}

/// <summary>Step 9 for an IDE host: the host has the text and applies one document/sourceChanged per file.</summary>
[Collection(nameof(ProjectTests))]
public sealed class RenameHostTests : RenameTestBase
{
    private protected override HostKind Host => HostKind.VSCode;

    /// <summary>
    ///  (B1): the host's save of the form says nothing of a part the host did not save. Rename, save
    ///  the form, rename again, the part untouched on disk all along: the second rename is computed from the text the
    ///  first one left in the IDE's buffer, not from the file.
    /// </summary>
    [Fact]
    public async Task AfterTheFormsSave_APartNotSavedYet_KeepsTheDesignersText()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            WriteParts();
            client.Notifications.Clear();
            await RenameAsync(client, documentId, "okButton", "signInButton");
            Dictionary<string, JsonElement> changes = SourceChanges(client);
            string keys = ApplyEdits(Keys, changes[KeysPath]);
            string validation = ApplyEdits(Validation, changes[ValidationPath]);

            await CallAsync(client, "document/save", new { documentId });
            Assert.Equal(Keys, File.ReadAllText(KeysPath));

            await RenameAsync(client, documentId, "signInButton", "goButton");
            changes = SourceChanges(client);
            Assert.Equal(keys.Replace("signInButton", "goButton", StringComparison.Ordinal), ApplyEdits(keys, changes[KeysPath]));
            Assert.Equal(validation.Replace("signInButton", "goButton", StringComparison.Ordinal), ApplyEdits(validation, changes[ValidationPath]));

            // Both renames are still the designer's to undo.
            await CallAsync(client, "undo", new { documentId });
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(Keys, FileOf(documentId).ProjectText(KeysPath));
        }
    }

    /// <summary>
    ///  (B2, R2, R5): the host sends the text of a part it has open and not saved (on ready, and when
    ///  it sets the designer back after a change it refused); the designer holds it from then on and the rename is
    ///  computed from it. A part's text changes nothing of the design: nothing is reloaded.
    /// </summary>
    [Fact]
    public async Task APartsTextFromTheHost_IsWhatTheRenameEdits()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            WriteParts();
            string typed = Keys.Replace("    partial class LoginForm\n", "    // Typed, not saved.\n    partial class LoginForm\n", StringComparison.Ordinal);
            Assert.NotEqual(Keys, typed);
            client.Notifications.Clear();
            await CallAsync(client, "document/reload", new { documentId, path = KeysPath, text = typed });
            Assert.False(await client.SeesNotificationAsync("diagnostics/update", TimeSpan.FromMilliseconds(400)));
            Assert.DoesNotContain(client.Notifications, n => n.GetProperty("method").GetString() is "outline/changed" or "selection/changed");

            await RenameAsync(client, documentId, "okButton", "signInButton");
            Dictionary<string, JsonElement> changes = SourceChanges(client);
            Assert.Equal(typed.Replace("okButton", "signInButton", StringComparison.Ordinal), ApplyEdits(typed, changes[KeysPath]));

            // The host refused the change and sets the designer back: the part's text again, then the designer file's.
            await CallAsync(client, "document/reload", new { documentId, path = KeysPath, text = typed + "// more\n" });
            Assert.Equal(typed + "// more\n", FileOf(documentId).ProjectText(KeysPath));

            // A file outside the project's folder, and one that is no C# file, are not taken.
            foreach (string other in new[] { Path.Combine(Path.GetTempPath(), "Outside.cs"), Path.Combine(_sample.Directory, "Corpus.csproj") })
            {
                JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9103, method = "document/reload", @params = new { documentId, path = other, text = "x" } }));
                Assert.Contains("is not a file of this form", response.GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    ///  The IDE saved a part with the designer's rename and the user's later typing (the designer is told of neither:
    ///  the host follows the form's own files only). The next rename is computed from the file as it is now, and the
    ///  designer's undo history ends there: its steps hold the file's older text.
    /// </summary>
    [Fact]
    public async Task APartTheIdeSavedSinceTheLastRename_IsTakenAsItIs()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            WriteParts();
            client.Notifications.Clear();
            await RenameAsync(client, documentId, "okButton", "signInButton");
            Dictionary<string, JsonElement> changes = SourceChanges(client);

            // The host applies the edits to its documents and saves the parts, one with a line typed since. The form
            // itself is not saved: the designer still counts its change of the parts as unsaved.
            string keys = ApplyEdits(Keys, changes[KeysPath]);
            string typed = keys.Replace("    partial class LoginForm\n", "    // Enter submits.\n    partial class LoginForm\n", StringComparison.Ordinal);
            Assert.NotEqual(keys, typed);
            File.WriteAllText(KeysPath, typed);
            File.WriteAllText(ValidationPath, ApplyEdits(Validation, changes[ValidationPath]));

            await RenameAsync(client, documentId, "signInButton", "goButton");
            changes = SourceChanges(client);
            Assert.Equal(typed.Replace("signInButton", "goButton", StringComparison.Ordinal), ApplyEdits(typed, changes[KeysPath]));
            Assert.Contains("goButton.Enabled = userTextBox", ApplyEdits(File.ReadAllText(ValidationPath), changes[ValidationPath]), StringComparison.Ordinal);

            // One step is left to undo: the second rename. The first one's texts are no longer the files'.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(typed, FileOf(documentId).ProjectText(KeysPath));
            JsonElement states = await CallAsync(client, "command/status", new { documentId });
            Assert.False(states.GetProperty("states").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean());
        }
    }
}

/// <summary>
///  a rename renames the component's entries in the neutral .resx and in every culture's file, with the key of
///  its ApplyResources call, as one undo step; a file that holds its entries and cannot be edited refuses it.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class RenameResxTests : RenameTestBase
{
    private string SamplePath(string name) => Path.Combine(_sample.Directory, name);

    private static string[] Names(string? resx) => [.. Serialization.ResxData.AllNames(resx)];

    /// <summary>A French file with a text, the usual "&gt;&gt;" entries of the button, and a value of another component.</summary>
    private string WriteFrench()
    {
        string french = File.ReadAllText(SamplePath("LocalizedForm.it.resx"))
            .Replace("<value>Salve</value>", "<value>Bonjour</value>", StringComparison.Ordinal)
            .Replace("</root>", "  <data name=\"&gt;&gt;helloButton.Name\" xml:space=\"preserve\">\n    <value>helloButton</value>\n  </data>\n  <data name=\"&gt;&gt;helloButton.Parent\" xml:space=\"preserve\">\n    <value>$this</value>\n  </data>\n</root>", StringComparison.Ordinal);
        File.WriteAllText(SamplePath("LocalizedForm.fr.resx"), french);
        return french;
    }

    [Fact]
    public async Task ARename_RenamesTheEntries_InTheNeutralFileAndEveryLanguage_AsOneUndoStep()
    {
        string french = WriteFrench();
        string italian = File.ReadAllText(SamplePath("LocalizedForm.it.resx"));
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string designer = Text(documentId);
            // Locked is design-time metadata of the .resx under the component's name: it follows too.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Locked", value = true });
            string neutral = file.ResxText!;
            Assert.Contains("<metadata name=\"helloButton.Locked\"", neutral, StringComparison.Ordinal);

            client.Notifications.Clear();
            await RenameAsync(client, documentId, "helloButton", "ciaoButton");
            Assert.Contains("resources.ApplyResources(this.ciaoButton, \"ciaoButton\");", Text(documentId), StringComparison.Ordinal);
            Assert.DoesNotContain("helloButton", Text(documentId), StringComparison.Ordinal);

            // Each file is the file it was with the name replaced, and nothing else.
            Assert.Equal(neutral.Replace("helloButton", "ciaoButton", StringComparison.Ordinal), file.ResxText);
            Assert.Equal(italian.Replace("helloButton", "ciaoButton", StringComparison.Ordinal), file.CultureText("it"));
            Assert.Equal(french.Replace("helloButton", "ciaoButton", StringComparison.Ordinal), file.CultureText("fr"));
            Assert.Contains("ciaoButton.Text", Names(file.ResxText));
            Assert.Contains(">>ciaoButton.Name", Names(file.CultureText("fr")));
            Assert.Contains("greetingLabel.Text", Names(file.CultureText("it")));

            // Each file's change reaches the host as its own document/sourceChanged.
            Dictionary<string, JsonElement> changes = SourceChanges(client);
            Assert.Equal(file.CultureText("it"), ApplyEdits(italian, changes[SamplePath("LocalizedForm.it.resx")]));
            Assert.Equal(file.CultureText("fr"), ApplyEdits(french, changes[SamplePath("LocalizedForm.fr.resx")]));
            Assert.Equal(file.ResxText, ApplyEdits(neutral, changes[file.ResxPath]));

            // The renamed component keeps its values and its lock, in every language.
            JsonElement[] properties = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "ciaoButton" } })).GetProperty("properties").EnumerateArray()];
            Assert.Equal("Hello", properties.Single(p => p.GetProperty("name").GetString() == "Text").GetProperty("valueText").GetString());
            Assert.Equal("True", properties.Single(p => p.GetProperty("name").GetString() == "Locked").GetProperty("valueText").GetString());
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "LocalizedForm" }, name = "Language", value = "it" });
            properties = [.. (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "ciaoButton" } })).GetProperty("properties").EnumerateArray()];
            Assert.Equal("Salve", properties.Single(p => p.GetProperty("name").GetString() == "Text").GetProperty("valueText").GetString());
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "LocalizedForm" }, name = "Language", value = "(Default)" });

            // One undo step for all the files; redo makes them all again.
            await CallAsync(client, "undo", new { documentId });
            Assert.Equal(designer, Text(documentId));
            Assert.Equal(neutral, file.ResxText);
            Assert.Equal(italian, file.CultureText("it"));
            Assert.Equal(french, file.CultureText("fr"));
            await CallAsync(client, "redo", new { documentId });
            Assert.Equal(french.Replace("helloButton", "ciaoButton", StringComparison.Ordinal), file.CultureText("fr"));

            // A save writes every file.
            await CallAsync(client, "document/save", new { documentId });
            Assert.Equal(file.CultureText("it"), File.ReadAllText(SamplePath("LocalizedForm.it.resx")));
            Assert.Equal(file.CultureText("fr"), File.ReadAllText(SamplePath("LocalizedForm.fr.resx")));
            Assert.Equal(file.ResxText, File.ReadAllText(file.ResxPath));
        }
    }

    /// <summary>A container's rename also renames the Parent its children's "&gt;&gt;" entries name; a key that differs from the name (a form renamed before D-442) follows.</summary>
    [Fact]
    public void RenameComponent_RenamesKeysMetadataAndTheValuesThatNameIt()
    {
        string resx = """
            <root>
              <!-- <data name="panel1.Text"><value>kept</value></data> -->
              <data name="panel1.Text" xml:space="preserve">
                <value>Panel &amp; more</value>
                <comment>kept</comment>
              </data>
              <data name="oldKey.Size" type="System.Drawing.Size, System.Drawing">
                <value>10, 20</value>
              </data>
              <data name="&gt;&gt;panel1.Name" xml:space="preserve">
                <value>panel1</value>
              </data>
              <data name="&gt;&gt;button1.Parent" xml:space="preserve">
                <value>panel1</value>
              </data>
              <data name="panel10.Text" xml:space="preserve">
                <value>panel1</value>
              </data>
              <metadata name="panel1.Locked" type="System.Boolean, mscorlib">
                <value>True</value>
              </metadata>
            </root>
            """;
        string renamed = Serialization.ResxData.RenameComponent(resx, ["panel1", "oldKey"], "panel1", "body");
        Assert.Equal("""
            <root>
              <!-- <data name="panel1.Text"><value>kept</value></data> -->
              <data name="body.Text" xml:space="preserve">
                <value>Panel &amp; more</value>
                <comment>kept</comment>
              </data>
              <data name="body.Size" type="System.Drawing.Size, System.Drawing">
                <value>10, 20</value>
              </data>
              <data name="&gt;&gt;body.Name" xml:space="preserve">
                <value>body</value>
              </data>
              <data name="&gt;&gt;button1.Parent" xml:space="preserve">
                <value>body</value>
              </data>
              <data name="panel10.Text" xml:space="preserve">
                <value>panel1</value>
              </data>
              <metadata name="body.Locked" type="System.Boolean, mscorlib">
                <value>True</value>
              </metadata>
            </root>
            """, renamed);
        Assert.Equal(["body.Text", "body.Size", ">>body.Name", ">>button1.Parent", "panel10.Text"], Names(renamed));

        // Nothing of the component: the same text. Entries under the new name already, or one the designer does not edit: the reason.
        Assert.Same(resx, Serialization.ResxData.RenameComponent(resx, ["other"], "other", "body"));
        Assert.Null(Serialization.ResxData.RenameProblem(resx, ["other"], "body"));
        Assert.Null(Serialization.ResxData.RenameProblem(resx, ["panel1"], "body"));
        Assert.Equal("already has entries named panel10", Serialization.ResxData.RenameProblem(resx, ["panel1"], "panel10"));
        Assert.StartsWith("holds panel1.Text in a form the designer does not edit", Serialization.ResxData.RenameProblem(resx.Replace("<value>Panel &amp; more</value>", "<value><![CDATA[Panel]]></value>", StringComparison.Ordinal), ["panel1"], "body"), StringComparison.Ordinal);
    }

    /// <summary>A value a statement reads from the resources (an image of a form that is not Localizable) is renamed with its entry.</summary>
    [Fact]
    public async Task ARename_RenamesTheEntriesItsStatementsRead()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string neutral = file.ResxText!;
            await RenameAsync(client, documentId, "pictureBox1", "logoBox");
            Assert.Contains("this.logoBox.Image = ((System.Drawing.Image)(resources.GetObject(\"logoBox.Image\")));", Text(documentId), StringComparison.Ordinal);
            Assert.Equal(neutral.Replace("pictureBox1.Image", "logoBox.Image", StringComparison.Ordinal), file.ResxText);
            object? image = await Core.Platform.UiThread.Current.InvokeAsync<object?>(() => System.ComponentModel.TypeDescriptor.GetProperties(file.Design!.Find("logoBox")!)["Image"]!.GetValue(file.Design!.Find("logoBox")));
            Assert.NotNull(image);
        }
    }

    [Fact]
    public async Task AResxFileThatCannotBeEdited_RefusesTheRename_WithItsReason()
    {
        string french = WriteFrench();
        string frenchPath = SamplePath("LocalizedForm.fr.resx");
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            string designer = Text(documentId);
            string neutral = file.ResxText!;

            async Task RefusedAsync(string expected, string from = "helloButton", string to = "ciaoButton")
            {
                Assert.Equal(expected, await RenameTestBase.RefusedAsync(client, documentId, from, to));
                Assert.Equal(designer, Text(documentId));
                Assert.Equal(neutral, file.ResxText);
                Assert.Equal(File.ReadAllText(SamplePath("LocalizedForm.it.resx")), file.CultureText("it"));
                JsonElement states = await CallAsync(client, "command/status", new { documentId });
                Assert.False(states.GetProperty("states").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "edit.undo").GetProperty("enabled").GetBoolean());
                Assert.NotNull(await Find(file, from));
            }

            // Read-only on disk.
            File.SetAttributes(frenchPath, File.GetAttributes(frenchPath) | FileAttributes.ReadOnly);
            try
            {
                await RefusedAsync("helloButton is not renamed: LocalizedForm.fr.resx holds its values and is read-only.");
                // A component the file says nothing of is renamed all the same.
                await RenameAsync(client, documentId, "nameTextBox", "whoTextBox");
                await CallAsync(client, "undo", new { documentId });
            }
            finally
            {
                File.SetAttributes(frenchPath, File.GetAttributes(frenchPath) & ~FileAttributes.ReadOnly);
            }

            // An element in a form the designer does not edit.
            File.WriteAllText(frenchPath, french.Replace("<value>Bonjour</value>", "<value><![CDATA[Bonjour]]></value>", StringComparison.Ordinal));
            await RefusedAsync("helloButton is not renamed: LocalizedForm.fr.resx holds helloButton.Text in a form the designer does not edit (a CDATA section, an empty value element or markup inside the value).");

            // Entries under the new name already.
            File.WriteAllText(frenchPath, french);
            File.WriteAllText(frenchPath, french.Replace("greetingLabel.Text", "ciaoButton.Text", StringComparison.Ordinal));
            await RefusedAsync("helloButton is not renamed: LocalizedForm.fr.resx already has entries named ciaoButton.");

            // Changed outside while the designer's own change of it is not saved.
            File.WriteAllText(frenchPath, french);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "LocalizedForm" }, name = "Language", value = "fr" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Salut" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "LocalizedForm" }, name = "Language", value = "(Default)" });
            File.WriteAllText(frenchPath, french.Replace("Bonjour", "Allo", StringComparison.Ordinal));
            Assert.Equal("helloButton is not renamed: LocalizedForm.fr.resx holds its values and changed on disk since the designer changed it (save the form or open it again).",
                await RenameTestBase.RefusedAsync(client, documentId, "helloButton", "ciaoButton"));
            Assert.Equal(designer, Text(documentId));
        }
    }

    /// <summary>A culture file changed outside, in which the designer has no change of its own, is renamed as it is now.</summary>
    [Fact]
    public async Task ACultureFileChangedOutside_IsRenamedAsItIsNow()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "LocalizedForm" }, name = "Language", value = "it" });
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "LocalizedForm" }, name = "Language", value = "(Default)" });
            string outside = File.ReadAllText(SamplePath("LocalizedForm.it.resx")).Replace("Salve", "Buongiorno", StringComparison.Ordinal);
            File.WriteAllText(SamplePath("LocalizedForm.it.resx"), outside);

            await RenameAsync(client, documentId, "helloButton", "ciaoButton");
            Assert.Equal(outside.Replace("helloButton", "ciaoButton", StringComparison.Ordinal), file.CultureText("it"));
            await CallAsync(client, "document/save", new { documentId });
            Assert.Equal(file.CultureText("it"), File.ReadAllText(SamplePath("LocalizedForm.it.resx")));
        }
    }
}

/// <summary>D-442 for an IDE host: the culture files' edits go to the host, computed from the text the host has.</summary>
[Collection(nameof(ProjectTests))]
public sealed class RenameResxHostTests : RenameTestBase
{
    private protected override HostKind Host => HostKind.VSCode;

    /// <summary>
    ///  the hosts follow a form's culture files as they follow its .resx. What the user types in one reaches
    ///  the designer as document/reload and is shown at once when its language is the one shown; the host's save
    ///  counts for it too.
    /// </summary>
    [Fact]
    public async Task WhatIsTypedInACultureFile_IsShownAtOnce()
    {
        string path = Path.Combine(_sample.Directory, "LocalizedForm.it.resx");
        string saved = File.ReadAllText(path);
        (TestClient client, int documentId, string root) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            async Task<string> TextAsync()
                => (await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "helloButton" } })).GetProperty("properties").EnumerateArray()
                    .Single(p => p.GetProperty("name").GetString() == "Text").GetProperty("valueText").GetString()!;

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Language", value = "it" });
            Assert.Equal("Salve", await TextAsync());

            // Typed in the IDE's editor of the Italian file, not saved: the surface follows.
            client.Notifications.Clear();
            string typed = saved.Replace("Salve", "Buongiorno", StringComparison.Ordinal);
            await CallAsync(client, "document/reload", new { documentId, path, text = typed });
            Assert.Equal("Buongiorno", await TextAsync());
            Assert.Equal(typed, file.CultureText("it"));
            // It is the host's text: nothing is sent back, and the designer has nothing of its own to save.
            Assert.Empty(SourceChanges(client));
            Assert.False(file.IsDirty);
            Assert.Equal(saved, File.ReadAllText(path));

            // The designer's next change of the file is an edit of that text.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "helloButton" }, name = "Text", value = "Buonasera" });
            Assert.Equal(typed.Replace("Buongiorno", "Buonasera", StringComparison.Ordinal), ApplyEdits(typed, SourceChanges(client)[path]));
            Assert.True(file.IsDirty);
            await CallAsync(client, "document/save", new { documentId });
            Assert.False(file.IsDirty);

            // Typed while the default language is shown: kept for when Italian is shown again.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Language", value = "(Default)" });
            await CallAsync(client, "document/reload", new { documentId, path, text = saved.Replace("Salve", "Ciao", StringComparison.Ordinal) });
            Assert.Equal("Hello", await TextAsync());
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { root }, name = "Language", value = "it" });
            Assert.Equal("Ciao", await TextAsync());
        }
    }

    [Fact]
    public async Task ACultureFilesTextFromTheHost_IsWhatTheRenameEdits()
    {
        string path = Path.Combine(_sample.Directory, "LocalizedForm.it.resx");
        string saved = File.ReadAllText(path);
        (TestClient client, int documentId, _) = await OpenAsync("LocalizedForm");
        await using (client)
        {
            DesignerFile file = FileOf(documentId);
            // Typed in the IDE and not saved: the host sends it, before the language was ever shown.
            string typed = saved.Replace("Salve", "Buongiorno", StringComparison.Ordinal);
            await CallAsync(client, "document/reload", new { documentId, path, text = typed });
            client.Notifications.Clear();
            await RenameAsync(client, documentId, "helloButton", "ciaoButton");
            Dictionary<string, JsonElement> changes = SourceChanges(client);
            Assert.Equal(typed.Replace("helloButton", "ciaoButton", StringComparison.Ordinal), ApplyEdits(typed, changes[path]));
            Assert.Equal(saved, File.ReadAllText(path));

            // The IDE saves it with more typed since (the host sends that too): the next rename is of that text.
            string more = ApplyEdits(typed, changes[path]).Replace("Buongiorno", "Buonasera", StringComparison.Ordinal);
            await CallAsync(client, "document/reload", new { documentId, path, text = more });
            File.WriteAllText(path, more);
            client.Notifications.Clear();
            await RenameAsync(client, documentId, "ciaoButton", "saluteButton");
            Assert.Equal(more.Replace("ciaoButton", "saluteButton", StringComparison.Ordinal), ApplyEdits(more, SourceChanges(client)[path]));

            // A file of the same shape that is no culture's (the host tells them apart by the name's shape only) is
            // not the form's: nothing changes, and nothing is refused.
            await CallAsync(client, "document/reload", new { documentId, path = Path.Combine(_sample.Directory, "LocalizedForm.old.resx"), text = "<root />" });
            Assert.Equal(["it"], file.Languages);
        }
    }
}
