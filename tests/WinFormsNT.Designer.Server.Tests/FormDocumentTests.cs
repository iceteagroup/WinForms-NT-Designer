// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Hosting;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Forms of a project opened from their .Designer.cs files (Phase 4): they render, report what they could not apply,
///  and save only what the designer changed, with the file's encoding. The project is a user-style copy of
///  samples/Corpus.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class FormDocumentTests : IAsyncLifetime
{
    private const string Token = "form-document-token-0123456789abcdef012";
    private static readonly byte[] s_titleBlue = [0x00, 0x7A, 0xCC, 0xFF];
    private readonly SampleProject _sample = SampleProject.Copy("Corpus");
    private DesignerServer _server = null!;

    public async Task InitializeAsync()
    {
        _server = DesignerServer.Create(new ServerOptions { ClassicCode = true, ProjectPath = _sample.ProjectPath, LogLevel = ServerLogLevel.None }, SessionToken.Resolve(HostKind.VSCode, Token, out _)!);
        await _server.StartAsync();
        await _server.Project!.Initialized;
        Assert.True(_server.Project.Current is not null, "The corpus did not build: " + string.Join("; ", _server.Project.Diagnostics.Select(d => d.Message)));
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _sample.Dispose();
    }

    private static string Request(int id, string method, string parameters)
        => $$"""{"jsonrpc":"2.0","id":{{id}},"method":"{{method}}","params":{{parameters}}}""";

    private async Task<(TestClient Client, JsonElement Result)> OpenAsync(string path)
    {
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);
        JsonElement response = await client.RequestAsync(Request(2, "document/open", JsonSerializer.Serialize(new { path })));
        return (client, response);
    }

    private static int DocumentId(JsonElement response) => response.GetProperty("result").GetProperty("documentId").GetInt32();

    [Fact]
    public async Task AForm_OpensFromItsDesignerFile_AndRenders()
    {
        (TestClient client, JsonElement opened) = await OpenAsync("ColorsForm.cs");
        await using (client)
        {
            JsonElement result = opened.GetProperty("result");
            Assert.Empty(result.GetProperty("diagnostics").EnumerateArray());
            int documentId = result.GetProperty("documentId").GetInt32();
            await client.RequestAsync(Request(3, "viewport/set", $$"""{"documentId":{{documentId}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":600,"height":400}"""));

            // The title label: 360 x 40 pixels of its blue background.
            Assert.True(await ProjectTests.FullFramePixelsAsync(client, documentId, s_titleBlue) > 10000, "The form's title label is not on the surface.");
        }
    }

    [Fact]
    public async Task NoControlTakesFocus_AndAnIdleSurfaceSendsNoFrames()
    {
        (TestClient client, JsonElement opened) = await OpenAsync("LoginForm.cs");
        await using (client)
        {
            int documentId = DocumentId(opened);
            DesignDocument document = _server.Documents.Find(documentId)!;
            bool focused = await UiThread.Current.InvokeAsync(() => AllControls(document.Form).Any(c => c.Focused));
            Assert.False(focused, "A control on the design surface has the focus.");

            // After the first frames the surface goes quiet: no caret blinks (it would repaint twice a second).
            await client.RequestAsync(Request(3, "viewport/set", $$"""{"documentId":{{documentId}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":600,"height":400}"""));
            int frames = 0;
            while (true)
            {
                byte[] frame;
                try
                {
                    frame = await client.ReceiveFrameAsync(TimeSpan.FromSeconds(1.5));
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":{{{documentId}}},"seq":{{{Frame.Decode(frame).FrameSeq}}}}}""");
                Assert.True(++frames < 6, "The surface keeps sending frames while nothing changes.");
            }

            Assert.True(frames > 0);
        }
    }

    private static IEnumerable<Control> AllControls(Control parent)
        => parent.Controls.Cast<Control>().SelectMany(c => AllControls(c).Prepend(c));

    [Fact]
    public async Task AUserControl_IsDesignedInAFrameOfItsSize()
    {
        (TestClient client, JsonElement opened) = await OpenAsync(Path.Combine(_sample.Directory, "AddressControl.Designer.cs"));
        await using (client)
        {
            JsonElement bounds = opened.GetProperty("result").GetProperty("rootBounds");
            Assert.Equal(300, bounds.GetProperty("width").GetDouble());
            Assert.Equal(60, bounds.GetProperty("height").GetDouble());
        }
    }

    [Fact]
    public async Task UnappliedStatements_AreReported()
    {
        (TestClient client, JsonElement opened) = await OpenAsync("HandEditedForm.cs");
        await using (client)
        {
            JsonElement[] diagnostics = [.. opened.GetProperty("result").GetProperty("diagnostics").EnumerateArray()];
            Assert.Equal(2, diagnostics.Length);
            Assert.All(diagnostics, d => Assert.Equal("WFD4002", d.GetProperty("code").GetString()));
            Assert.All(diagnostics, d => Assert.EndsWith("HandEditedForm.Designer.cs", d.GetProperty("path").GetString()));
        }
    }

    [Theory]
    [InlineData("../outside.cs")]
    [InlineData("/etc/hostname")]
    [InlineData("Corpus.csproj")]
    public async Task FilesOutsideTheProject_OrNotCSharp_AreRefused(string path)
    {
        (TestClient client, JsonElement response) = await OpenAsync(path);
        await using (client)
        {
            Assert.Equal(RpcErrorCodes.InvalidParams, response.GetProperty("error").GetProperty("code").GetInt32());
        }
    }

    [Fact]
    public async Task AFileWithNothingToDesign_IsNotFound()
    {
        // A class without a base type and without InitializeComponent: nothing to design. A control without a
        // designer part (Badge.cs) opens, drawn as itself (DesignPartsTests).
        File.WriteAllText(Path.Combine(_sample.Directory, "Plain.cs"), "namespace Corpus { static class Plain { } }");
        (TestClient client, JsonElement response) = await OpenAsync("Plain.cs");
        await using (client)
        {
            Assert.Equal(RpcErrorCodes.NotFound, response.GetProperty("error").GetProperty("code").GetInt32());
        }
    }

    [Fact]
    public async Task Save_WithoutChanges_LeavesTheFileUntouched()
    {
        string path = Path.Combine(_sample.Directory, "LoginForm.Designer.cs");
        byte[] before = await File.ReadAllBytesAsync(path);
        DateTime written = File.GetLastWriteTimeUtc(path);
        (TestClient client, JsonElement opened) = await OpenAsync("LoginForm.cs");
        await using (client)
        {
            JsonElement saved = await client.RequestAsync(Request(3, "document/save", $$"""{"documentId":{{DocumentId(opened)}}}"""));
            Assert.False(saved.TryGetProperty("error", out _), saved.GetRawText());
            Assert.Equal(before, await File.ReadAllBytesAsync(path));
            Assert.Equal(written, File.GetLastWriteTimeUtc(path));
        }
    }

    [Fact]
    public async Task Save_WritesTheEdit_KeepingTheByteOrderMark()
    {
        // A file with a UTF-8 byte order mark (as Visual Studio writes them).
        string path = Path.Combine(_sample.Directory, "LoginForm.Designer.cs");
        string original = await File.ReadAllTextAsync(path);
        await File.WriteAllTextAsync(path, original, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        (TestClient client, JsonElement opened) = await OpenAsync("LoginForm.Designer.cs");
        await using (client)
        {
            int documentId = DocumentId(opened);

            // The edit through the property grid's request.
            DesignerFile file = _server.Documents.Find(documentId)!.File!;
            await client.RequestAsync(Request(3, "property/set", $$"""{"documentId":{{documentId}},"componentIds":["userLabel"],"name":"Text","value":"Login:"}"""));
            Assert.True((await client.WaitForNotificationAsync("document/dirtyChanged")).GetProperty("params").GetProperty("isDirty").GetBoolean());
            Assert.True(file.IsDirty);

            await client.RequestAsync(Request(4, "document/save", $$"""{"documentId":{{documentId}}}"""));
            JsonElement dirty = await client.WaitForNotificationAsync("document/dirtyChanged");

            Assert.False(dirty.GetProperty("params").GetProperty("isDirty").GetBoolean());
            byte[] bytes = await File.ReadAllBytesAsync(path);
            Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
            string expected = original.Replace("this.userLabel.Text = \"User name:\";", "this.userLabel.Text = \"Login:\";", StringComparison.Ordinal);
            Assert.Equal(expected, Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
            Assert.False(file.IsDirty);
        }
    }

    [Fact]
    public async Task Save_RefusesWhenTheFileChangedOnDisk()
    {
        string path = Path.Combine(_sample.Directory, "LoginForm.Designer.cs");
        (TestClient client, JsonElement opened) = await OpenAsync("LoginForm.cs");
        await using (client)
        {
            int documentId = DocumentId(opened);
            _server.Documents.Find(documentId)!.File!.Editor.SetProperty("userLabel", "Text", "\"Login:\"");
            string outside = (await File.ReadAllTextAsync(path)) + "// edited outside the designer\n";
            await File.WriteAllTextAsync(path, outside);

            JsonElement saved = await client.RequestAsync(Request(3, "document/save", $$"""{"documentId":{{documentId}}}"""));

            Assert.Equal(RpcErrorCodes.InvalidParams, saved.GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal(outside, await File.ReadAllTextAsync(path));
        }
    }

    [Fact]
    public async Task AFormWithTheProjectsControl_Opens()
    {
        (TestClient client, JsonElement opened) = await OpenAsync("BadgeForm.cs");
        await using (client)
        {
            Assert.Empty(opened.GetProperty("result").GetProperty("diagnostics").EnumerateArray());
            DesignDocument document = _server.Documents.Find(DocumentId(opened))!;
            string? type = await UiThread.Current.InvokeAsync(() => document.Form.Controls[0].GetType().FullName);
            Assert.Equal("Corpus.Controls.Badge", type);
        }
    }
}
