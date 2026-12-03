// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>what the designer says when a form cannot be loaded as written, by file and line.</summary>
[Collection(nameof(ProjectTests))]
public sealed class LoadProblemsTests : FormServerTests
{
    internal static string[] Codes(JsonElement diagnostics) => [.. diagnostics.EnumerateArray().Select(d => d.GetProperty("code").GetString()!)];

    [Fact]
    public async Task ASyntaxError_IsReportedAtItsLine_AndTheFormStillLoads()
    {
        string path = Path.Combine(_sample.Directory, "LoginForm.Designer.cs");
        string text = File.ReadAllText(path);
        const string Statement = "this.okButton.TabIndex = 5;";
        Assert.Contains(Statement, text, StringComparison.Ordinal);
        File.WriteAllText(path, text.Replace(Statement, "this.okButton.TabIndex = 5", StringComparison.Ordinal));
        int line = text[..text.IndexOf(Statement, StringComparison.Ordinal)].Count(c => c == '\n') + 1;

        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await using (client)
        {
            await client.RequestAsync(TestClient.InitializeJson);
            JsonElement opened = await CallAsync(client, "document/open", new { path = "LoginForm.cs" });
            // Once, at its line: the designer's own report (WFD4004) or, as the file changed since the first build and the
            // project is built again when the form opens, the build's (CS1002), which the designer's yields to.
            JsonElement syntax = opened.GetProperty("diagnostics").EnumerateArray().Single(d => d.GetProperty("code").GetString() is "WFD4004" or "CS1002");
            Assert.Equal("error", syntax.GetProperty("severity").GetString());
            Assert.Equal(line, syntax.GetProperty("line").GetInt32());
            Assert.EndsWith("LoginForm.Designer.cs", syntax.GetProperty("path").GetString(), StringComparison.Ordinal);
            Assert.Contains("; expected", syntax.GetProperty("message").GetString(), StringComparison.Ordinal);
        }
    }

    /// <summary>A problem's place, without an IDE: the project's own source files are shown, nothing outside them.</summary>
    [Fact]
    public async Task AProjectFile_IsReadForAProblemsPlace_AndNothingOutsideTheProject()
    {
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await using (client)
        {
            await client.RequestAsync(TestClient.InitializeJson);
            JsonElement file = await CallAsync(client, "project/readFile", new { path = "LoginForm.Designer.cs" });
            Assert.EndsWith("LoginForm.Designer.cs", file.GetProperty("path").GetString(), StringComparison.Ordinal);
            Assert.Equal(File.ReadAllText(Path.Combine(_sample.Directory, "LoginForm.Designer.cs")), file.GetProperty("text").GetString());

            // The same file by another path to it (a linked folder, as macOS's /var is /private/var).
            if (!OperatingSystem.IsWindows())
            {
                string link = Path.Combine(Path.GetTempPath(), "designer-link-" + Guid.NewGuid().ToString("N"));
                Directory.CreateSymbolicLink(link, _sample.Directory);
                try
                {
                    JsonElement linked = await CallAsync(client, "project/readFile", new { path = Path.Combine(link, "LoginForm.Designer.cs") });
                    Assert.Equal(file.GetProperty("text").GetString(), linked.GetProperty("text").GetString());
                }
                finally
                {
                    Directory.Delete(link);
                }
            }

            foreach (string path in new[] { "../../outside.cs", Path.Combine(Path.GetTempPath(), "x.cs"), "bin/Debug/Corpus.dll" })
            {
                JsonElement refused = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 7, method = "project/readFile", @params = new { path } }));
                Assert.True(refused.TryGetProperty("error", out _), path);
            }
        }
    }

    /// <summary>
    ///  a control whose constructor throws opens as a placeholder, with a warning at its line; it is
    ///  moved like any control, and its own statements (FailingControl.Level) are kept as written.
    /// </summary>
    [Fact]
    public async Task AControlWhoseConstructorThrows_OpensAsAPlaceholder_AndKeepsItsCode()
    {
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await using (client)
        {
            await client.RequestAsync(TestClient.InitializeJson);
            JsonElement opened = await CallAsync(client, "document/open", new { path = "FailingForm.cs" });
            int documentId = opened.GetProperty("documentId").GetInt32();
            JsonElement[] warnings = [.. opened.GetProperty("diagnostics").EnumerateArray().Where(d => d.GetProperty("code").GetString() == "WFD4001")];
            Assert.Contains(warnings, d => d.GetProperty("message").GetString()!.Contains("The license file was not found.", StringComparison.Ordinal)
                && d.GetProperty("severity").GetString() == "warning");

            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "licensedControl" }, name = "Location", value = "40, 30" });
            string written = Text(documentId);
            Assert.Contains("this.licensedControl.Location = new System.Drawing.Point(40, 30);", written, StringComparison.Ordinal);
            Assert.Contains("this.licensedControl.Level = 2;", written, StringComparison.Ordinal);
            Assert.Contains("this.licensedControl = new Corpus.Controls.FailingControl();", written, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AFormThatCannotBeLoaded_FailsWithItsReasonsByFileAndLine()
    {
        string path = Path.Combine(_sample.Directory, "LoginForm.Designer.cs");
        string text = File.ReadAllText(path);
        File.WriteAllText(path, text.Replace("private void InitializeComponent()", "private void InitializeComponents()", StringComparison.Ordinal));

        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await using (client)
        {
            await client.RequestAsync(TestClient.InitializeJson);
            JsonElement response = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 2, method = "document/open", @params = new { path = "LoginForm.cs" } }));
            JsonElement error = response.GetProperty("error");
            Assert.Equal("The designer could not load LoginForm.Designer.cs.", error.GetProperty("message").GetString());
            JsonElement reason = Assert.Single(error.GetProperty("data").GetProperty("diagnostics").EnumerateArray());
            Assert.Equal("WFD4005", reason.GetProperty("code").GetString());
            Assert.Equal("The file has no InitializeComponent method.", reason.GetProperty("message").GetString());
            Assert.EndsWith("LoginForm.Designer.cs", reason.GetProperty("path").GetString(), StringComparison.Ordinal);
        }
    }
}

/// <summary>a project whose first build fails still opens its forms, without its own types, and says why.</summary>
[Collection(nameof(ProjectTests))]
public sealed class BrokenBuildTests : FormServerTests
{
    private protected override bool ExpectsBuild => false;

    private protected override SampleProject CreateSample()
    {
        SampleProject sample = SampleProject.Copy("Corpus");
        File.WriteAllText(Path.Combine(sample.Directory, "Broken.cs"), "namespace Corpus { internal class Broken { int x = ; } }\n");
        return sample;
    }

    [Fact]
    public async Task AFormOpens_WithoutTheProjectsTypes_AndReloadsWithThemOnceTheProjectBuilds()
    {
        (TestClient client, int documentId, string root) = await OpenAsync("LoginForm");
        await using (client)
        {
            // The form opened, with a warning and the build's error at its file and line.
            Assert.Equal("LoginForm", root);
            JsonElement[] diagnostics = [.. _server.Documents.Find(documentId)!.LoadDiagnostics.Select(d => JsonSerializer.SerializeToElement(d, Protocol.ProtocolJson.Options))];
            Assert.Contains(diagnostics, d => d.GetProperty("code").GetString() == "WFD3005");
            Assert.Contains(diagnostics, d => d.GetProperty("severity").GetString() == "error" && (d.GetProperty("path").GetString() ?? "").EndsWith("Broken.cs", StringComparison.Ordinal));

            // The toolbox still offers winforms-nt's controls, and a control can be added.
            JsonElement toolbox = await CallAsync(client, "toolbox/list", new { documentId });
            Assert.Contains(toolbox.GetProperty("categories").EnumerateArray().SelectMany(c => c.GetProperty("items").EnumerateArray()), i => i.GetProperty("id").GetString() == "System.Windows.Forms.Button");
            await CallAsync(client, "component/add", new { documentId, toolboxItemId = "System.Windows.Forms.Button", bounds = new { x = 20, y = 140, width = 0, height = 0 }, parentId = root });
            Assert.Contains("this.button1 = new System.Windows.Forms.Button();", Text(documentId), StringComparison.Ordinal);

            // The build is fixed: the form reloads against the project, and the warning is gone.
            File.Delete(Path.Combine(_sample.Directory, "Broken.cs"));
            JsonElement build = await CallAsync(client, "project/build", new { });
            Assert.True(build.GetProperty("succeeded").GetBoolean());
            // The reload's diagnostics (earlier updates, from the edit, still have the warning).
            for (DateTime end = DateTime.UtcNow.AddSeconds(60); ;)
            {
                JsonElement update = await client.WaitForNotificationAsync("diagnostics/update", end - DateTime.UtcNow);
                if (!LoadProblemsTests.Codes(update.GetProperty("params").GetProperty("diagnostics")).Contains("WFD3005"))
                {
                    break;
                }
            }

            Assert.Contains("this.button1 = new System.Windows.Forms.Button();", Text(documentId), StringComparison.Ordinal);

            // And the failed build's errors are gone (they were listed again by the reloaded form).
            Assert.DoesNotContain(_server.Documents.Find(documentId)!.LoadDiagnostics, d => (d.Path ?? "").EndsWith("Broken.cs", StringComparison.Ordinal));
        }
    }

    /// <summary>
    ///  a save while the last build failed builds the project again: the errors follow the fix (another error,
    ///  then none) without Try again or project/build, on the error page and after Ignore and Continue alike.
    /// </summary>
    [Fact]
    public async Task ASaveAfterAFix_BuildsAgain_AndTheErrorsFollowIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            static bool InBroken(JsonElement d) => (d.GetProperty("path").GetString() ?? "").EndsWith("Broken.cs", StringComparison.Ordinal);
            async Task<JsonElement> NextUpdate(Func<JsonElement, bool> wanted)
            {
                for (DateTime end = DateTime.UtcNow.AddSeconds(120); ;)
                {
                    JsonElement update = (await client.WaitForNotificationAsync("diagnostics/update", end - DateTime.UtcNow)).GetProperty("params").GetProperty("diagnostics");
                    if (wanted(update))
                    {
                        return update;
                    }
                }
            }

            // Still broken, on another line: the save builds again, and the error is the new one.
            File.WriteAllText(Path.Combine(_sample.Directory, "Broken.cs"), "namespace Corpus {\n internal class Broken {\n int x = ; } }\n");
            await CallAsync(client, "document/save", new { documentId });
            JsonElement moved = await NextUpdate(u => u.EnumerateArray().Any(d => InBroken(d) && d.GetProperty("line").GetInt32() == 3));
            Assert.Contains(moved.EnumerateArray(), d => d.GetProperty("severity").GetString() == "error" && InBroken(d));

            // Fixed: the next save builds it, the form reloads against the project, and the errors are gone.
            File.Delete(Path.Combine(_sample.Directory, "Broken.cs"));
            await CallAsync(client, "document/save", new { documentId });
            JsonElement fixedUpdate = await NextUpdate(u => !LoadProblemsTests.Codes(u).Contains("WFD3005") && !u.EnumerateArray().Any(InBroken));
            Assert.DoesNotContain(fixedUpdate.EnumerateArray(), d => d.GetProperty("severity").GetString() == "error");
        }
    }

    /// <summary>a fix made after the build (in the IDE, without building) is built when a form is opened again.</summary>
    [Fact]
    public async Task AFormOpenedAgainAfterAFix_IsNotShownWithTheOldBuildsErrors()
    {
        (TestClient first, _, _) = await OpenAsync("LoginForm");
        await using (first)
        {
        }

        File.Delete(Path.Combine(_sample.Directory, "Broken.cs"));
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await using (client)
        {
            await client.RequestAsync(TestClient.InitializeJson);
            JsonElement opened = await CallAsync(client, "document/open", new { path = "LoginForm.cs" });
            string[] codes = LoadProblemsTests.Codes(opened.GetProperty("diagnostics"));
            Assert.DoesNotContain("WFD3005", codes);
            Assert.DoesNotContain(opened.GetProperty("diagnostics").EnumerateArray(), d => (d.GetProperty("path").GetString() ?? "").EndsWith("Broken.cs", StringComparison.Ordinal));
        }
    }
}
