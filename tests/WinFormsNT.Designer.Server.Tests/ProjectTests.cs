// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Hosting;
using WinFormsNT.Designer.Server.Streaming;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 3 "Done when": a project's custom control renders; editing and rebuilding reloads it without restarting the
///  server; the old load context unloads. The project is a user-style copy of samples/CustomControls.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class ProjectTests : IAsyncLifetime
{
    private const string Token = "project-test-token-0123456789abcdef0123";
    private static readonly byte[] s_blue = [0x00, 0x7A, 0xCC, 0xFF];
    private static readonly byte[] s_green = [0x10, 0xA0, 0x30, 0xFF];
    private readonly SampleProject _sample = SampleProject.CopyCustomControls();
    private DesignerServer _server = null!;

    public async Task InitializeAsync()
    {
        _server = DesignerServer.Create(new ServerOptions { ClassicCode = true, Samples = true, ProjectPath = _sample.ProjectPath, LogLevel = ServerLogLevel.None }, SessionToken.Resolve(HostKind.VSCode, Token, out _)!);
        await _server.StartAsync();
        await _server.Project!.Initialized;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _sample.Dispose();
    }

    private static string Request(int id, string method, string? parameters = null)
        => parameters is null ? $$"""{"jsonrpc":"2.0","id":{{id}},"method":"{{method}}"}""" : $$"""{"jsonrpc":"2.0","id":{{id}},"method":"{{method}}","params":{{parameters}}}""";

    private async Task<(TestClient Client, int DocumentId)> OpenGaugeAsync()
    {
        TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);
        JsonElement opened = await client.RequestAsync(Request(2, "document/open", """{"path":"type:CustomControls.Gauge"}"""));
        int documentId = opened.GetProperty("result").GetProperty("documentId").GetInt32();
        await client.RequestAsync(Request(3, "viewport/set", $$"""{"documentId":{{documentId}},"zoom":1,"dpr":1,"scrollX":0,"scrollY":0,"width":600,"height":300}"""));
        return (client, documentId);
    }

    /// <summary>Waits for a full frame and counts its pixels of one color.</summary>
    internal static async Task<int> FullFramePixelsAsync(TestClient client, int documentId, byte[] rgba)
    {
        while (true)
        {
            Frame frame = Frame.Decode(await client.ReceiveFrameAsync(TimeSpan.FromSeconds(60)));
            await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":{{{documentId}}},"seq":{{{frame.FrameSeq}}}}}""");
            if (!frame.Flags.HasFlag(FrameFlags.FullFrame))
            {
                continue;
            }

            int count = 0;
            foreach (FrameRect rect in frame.Rects)
            {
                byte[] pixels = frame.Compression == FrameCompression.Lz4 ? FrameCompressor.Decompress(rect.Payload.Span, rect.Width * rect.Height * 4) : rect.Payload.ToArray();
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    if (pixels.AsSpan(i, 4).SequenceEqual(rgba))
                    {
                        count++;
                    }
                }
            }

            return count;
        }
    }

    [Fact]
    public async Task CustomControl_Renders_ThenRebuildingReloadsIt_AndTheOldGenerationUnloads()
    {
        (TestClient client, int documentId) = await OpenGaugeAsync();
        await using (client)
        {
            Assert.True(await FullFramePixelsAsync(client, documentId, s_blue) > 1000, "The gauge's blue fill is not on the surface.");
            int firstGeneration = _server.Project!.Current!.Generation;

            _sample.SetFillColor(0x10, 0xA0, 0x30);
            JsonElement build = (await client.RequestAsync(Request(4, "project/build"))).GetProperty("result");

            Assert.True(build.GetProperty("succeeded").GetBoolean(), build.GetRawText());
            Assert.Equal(firstGeneration + 1, build.GetProperty("generation").GetInt32());
            JsonElement loaded = await client.WaitForNotificationAsync("project/loaded");
            Assert.Equal(firstGeneration + 1, loaded.GetProperty("params").GetProperty("generation").GetInt32());
            Assert.Equal("CustomControls", loaded.GetProperty("params").GetProperty("assemblyName").GetString());
            Assert.True(await FullFramePixelsAsync(client, documentId, s_green) > 1000, "The rebuilt gauge's green fill is not on the surface.");

            for (int i = 0; i < 40 && _server.Project.IsAlive(firstGeneration); i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Task.Delay(50);
            }

            Assert.False(_server.Project.IsAlive(firstGeneration), "The previous generation's load context did not unload.");
        }
    }

    [Fact]
    public async Task ABuildOutsideTheDesigner_ReloadsTheProject()
    {
        (TestClient client, int documentId) = await OpenGaugeAsync();
        await using (client)
        {
            await FullFramePixelsAsync(client, documentId, s_blue);
            _sample.SetFillColor(0x10, 0xA0, 0x30);

            CliResult external = await DotNetCli.RunAsync(["build", _sample.ProjectPath, "-nologo", "-v:q", "-tl:off"], _sample.Directory, TimeSpan.FromMinutes(5), CancellationToken.None);

            Assert.Equal(0, external.ExitCode);
            await client.WaitForNotificationAsync("project/loaded");
            Assert.True(await FullFramePixelsAsync(client, documentId, s_green) > 1000);
        }
    }

    [Fact]
    public async Task ABrokenBuild_ReportsItsErrors_AndKeepsTheLoadedGeneration()
    {
        (TestClient client, int documentId) = await OpenGaugeAsync();
        await using (client)
        {
            int generation = _server.Project!.Current!.Generation;
            _sample.BreakBuild();

            JsonElement build = (await client.RequestAsync(Request(4, "project/build"))).GetProperty("result");

            Assert.False(build.GetProperty("succeeded").GetBoolean());
            Assert.Equal(generation, build.GetProperty("generation").GetInt32());
            JsonElement error = build.GetProperty("diagnostics").EnumerateArray().First(d => d.GetProperty("code").GetString() == "CS0103");
            Assert.EndsWith("Broken.cs", error.GetProperty("path").GetString(), StringComparison.Ordinal);
            Assert.Equal(generation, _server.Project.Current!.Generation);
            Assert.NotNull(_server.Documents.Find(documentId));
        }
    }

    [Theory]
    [InlineData("type:CustomControls.Nope", RpcErrorCodes.NotFound)]
    [InlineData("type:CustomControls.SettingsForm", RpcErrorCodes.InvalidParams)]
    [InlineData("type:CustomControls.GaugeStyle", RpcErrorCodes.InvalidParams)]
    public async Task TypeDocuments_ReportWhatCannotBePreviewed(string path, int code)
    {
        await using TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);

        JsonElement response = await client.RequestAsync(Request(2, "document/open", $$"""{"path":"{{path}}"}"""));

        Assert.Equal(code, response.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task CompositeControls_Preview()
    {
        await using TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
        await client.RequestAsync(TestClient.InitializeJson);

        JsonElement response = await client.RequestAsync(Request(2, "document/open", """{"path":"type:CustomControls.LabeledBox"}"""));

        Assert.True(response.GetProperty("result").GetProperty("rootBounds").GetProperty("width").GetDouble() > 240);
    }

    /// <summary>a server started on a project already built (by the IDE, or a server before it) loads that build.</summary>
    [Fact]
    public async Task ASecondServer_LoadsTheExistingBuild_WithoutBuilding()
    {
        Assert.False(_server.Project!.StartedFromExistingBuild);
        await using DesignerServer second = DesignerServer.Create(new ServerOptions { ClassicCode = true, ProjectPath = _sample.ProjectPath, LogLevel = ServerLogLevel.None }, SessionToken.Resolve(HostKind.VSCode, "second-token-0123456789", out _)!);
        await second.StartAsync();
        await second.Project!.Initialized;
        Assert.True(second.Project.StartedFromExistingBuild);
        Assert.NotNull(second.Project.Current);

        // A source changed after the build: the next server builds.
        string source = Directory.EnumerateFiles(_sample.Directory, "*.cs", SearchOption.AllDirectories).First(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(1));
        await using DesignerServer third = DesignerServer.Create(new ServerOptions { ClassicCode = true, ProjectPath = _sample.ProjectPath, LogLevel = ServerLogLevel.None }, SessionToken.Resolve(HostKind.VSCode, "third-token-0123456789ab", out _)!);
        await third.StartAsync();
        await third.Project!.Initialized;
        Assert.False(third.Project.StartedFromExistingBuild);
    }

    /// <summary>a server given the IDE's configuration builds and loads that configuration's output.</summary>
    [Fact]
    public async Task AServerGivenAConfiguration_LoadsThatBuild()
    {
        await using DesignerServer release = DesignerServer.Create(new ServerOptions { ClassicCode = true, ProjectPath = _sample.ProjectPath, Configuration = "Release", LogLevel = ServerLogLevel.None },
            SessionToken.Resolve(HostKind.VSCode, "release-token-0123456789ab", out _)!);
        await release.StartAsync();
        await release.Project!.Initialized;
        Assert.True(release.Project.Current is not null, string.Join(Environment.NewLine, release.Project.Diagnostics.Select(d => d.Message)));
        Assert.Equal("Release", release.Project.Current!.Outputs.Configuration);
        string separator = Path.DirectorySeparatorChar.ToString();
        Assert.Contains($"{separator}Release{separator}", release.Project.Current.Outputs.TargetPath, StringComparison.Ordinal);
        Assert.Contains($"{separator}Debug{separator}", _server.Project!.Current!.Outputs.TargetPath, StringComparison.Ordinal);
    }
}
