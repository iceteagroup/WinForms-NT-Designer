// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  a build made outside the designer that changes only a referenced project's
///  output reloads the designer, once, and after the build when the IDE says it builds (project/buildState). The
///  project is a copy of samples/ThirdPartyControl: App references the library Vendor.Gauges.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class OutputReloadTests : FormServerTests
{
    private protected override SampleProject CreateSample()
        => SampleProject.Copy("ThirdPartyControl", Path.Combine("App", "App.csproj"), typeof(WinFormsNT.Design.ComponentDesigner).Assembly.Location);

    private string AppOutput => _server.Project!.Current!.Outputs.TargetPath;

    /// <summary>
    ///  Changes the library's code only (the largest value the dial takes), not its public surface: a build of the
    ///  application then copies the library's new output and leaves the application's own output as it is.
    /// </summary>
    private void SetDialMaximum(int maximum)
    {
        string path = Path.Combine(_sample.Directory, "Vendor.Gauges", "Dial.cs");
        string source = File.ReadAllText(path);
        string changed = System.Text.RegularExpressions.Regex.Replace(source, @"Clamp\(value, 0, \d+\)", string.Create(CultureInfo.InvariantCulture, $"Clamp(value, 0, {maximum})"));
        Assert.NotEqual(source, changed);
        File.WriteAllText(path, changed);
    }

    /// <summary>A build as the IDE or a terminal runs it.</summary>
    private async Task BuildOutsideAsync()
    {
        CliResult build = await DotNetCli.RunAsync(["build", _sample.ProjectPath, "-nologo", "-v:q", "-tl:off"], Path.GetDirectoryName(_sample.ProjectPath)!, TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.True(build.ExitCode == 0, build.Output);
    }

    /// <summary>The value of dial1 in the document as loaded now (the form sets 25; the library clamps it).</summary>
    private async Task<int> DialValueAsync(int documentId)
    {
        object dial = (await Find(_server.Documents.Find(documentId)!.File!, "dial1"))!;
        return (int)dial.GetType().GetProperty("Value")!.GetValue(dial)!;
    }

    private static string BuildState(bool building) => "{\"jsonrpc\":\"2.0\",\"method\":\"project/buildState\",\"params\":{\"building\":" + (building ? "true" : "false") + "}}";

    private async Task WaitForBuildStateAsync(bool running)
    {
        for (int i = 0; i < 100 && _server.Project!.IsBuildRunning != running; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(running, _server.Project!.IsBuildRunning);
    }

    [Fact]
    public async Task ABuildThatChangesOnlyTheReferencedLibrary_ReloadsTheDesigner_Once()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            int generation = _server.Project!.Current!.Generation;
            Assert.Equal(25, await DialValueAsync(documentId));
            DateTime appWritten = File.GetLastWriteTimeUtc(AppOutput);

            SetDialMaximum(20);
            await BuildOutsideAsync();

            JsonElement loaded = await client.WaitForNotificationAsync("project/loaded");
            Assert.Equal(generation + 1, Params(loaded).GetProperty("generation").GetInt32());
            Assert.Equal(20, await DialValueAsync(documentId));

            // The case the main output's watcher missed: the application's own assembly was not written again.
            Assert.Equal(appWritten, File.GetLastWriteTimeUtc(AppOutput));

            // Once: nothing more is loaded for the same build (the connection is read meanwhile).
            Assert.False(await client.SeesNotificationAsync("project/loaded", TimeSpan.FromSeconds(3)), "The same build was loaded twice.");
            Assert.Equal(generation + 1, _server.Project.Current!.Generation);
        }
    }

    [Fact]
    public async Task WhileTheIdeSaysItBuilds_TheReloadIsHeld_AndTheBuildsEndReleasesItAtOnce()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            int generation = _server.Project!.Current!.Generation;

            // The build ends and several quiet periods pass: nothing is loaded while the IDE says it builds.
            await client.SendAsync(BuildState(true));
            await WaitForBuildStateAsync(true);
            SetDialMaximum(15);
            await BuildOutsideAsync();
            await Task.Delay(3000);
            Assert.Equal(generation, _server.Project.Current!.Generation);
            Assert.Equal(25, await DialValueAsync(documentId));

            // The end of the build loads it without another quiet period (the load itself takes its time).
            Stopwatch watch = Stopwatch.StartNew();
            await client.SendAsync(BuildState(false));
            JsonElement loaded = await client.WaitForNotificationAsync("project/loaded");
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"The reload took {watch.Elapsed}.");
            Assert.Equal(generation + 1, Params(loaded).GetProperty("generation").GetInt32());
            Assert.Equal(15, await DialValueAsync(documentId));
            Assert.False(_server.Project.IsBuildRunning);

            // Once, also when the end is said again.
            await client.SendAsync(BuildState(false));
            await Task.Delay(2500);
            Assert.Equal(generation + 1, _server.Project.Current!.Generation);

            // A build that changed nothing loads nothing at its end.
            await client.SendAsync(BuildState(true));
            await WaitForBuildStateAsync(true);
            await client.SendAsync(BuildState(false));
            await WaitForBuildStateAsync(false);
            await Task.Delay(1500);
            Assert.Equal(generation + 1, _server.Project.Current!.Generation);
        }
    }

    [Fact]
    public async Task ASessionThatEnds_OrNeverSaysTheEnd_ReleasesItsFlag()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            int generation = _server.Project!.Current!.Generation;

            // Another session (the IDE's page of another form) says the build began, and goes away.
            TestClient other = await TestClient.ConnectAsync(_server.Port, Token);
            await other.RequestAsync(TestClient.InitializeJson);
            await other.SendAsync(BuildState(true));
            await WaitForBuildStateAsync(true);
            SetDialMaximum(10);
            await BuildOutsideAsync();
            await Task.Delay(2000);
            Assert.Equal(generation, _server.Project.Current!.Generation);

            await other.DisposeAsync();
            JsonElement loaded = await client.WaitForNotificationAsync("project/loaded");
            Assert.Equal(generation + 1, Params(loaded).GetProperty("generation").GetInt32());
            Assert.Equal(10, await DialValueAsync(documentId));
            Assert.False(_server.Project.IsBuildRunning);

            // A flag whose end is never said ends by itself (after the longest a build may take; here a second).
            _server.Project.BuildStateTimeout = TimeSpan.FromSeconds(1);
            await client.SendAsync(BuildState(true));
            await WaitForBuildStateAsync(true);
            await WaitForBuildStateAsync(false);

            // Two sessions: the reload waits for both.
            _server.Project.BuildStateTimeout = ProjectBuilder.BuildTimeout;
            TestClient second = await TestClient.ConnectAsync(_server.Port, Token);
            await using (second)
            {
                await second.RequestAsync(TestClient.InitializeJson);
                await client.SendAsync(BuildState(true));
                await second.SendAsync(BuildState(true));
                await WaitForBuildStateAsync(true);
                await client.SendAsync(BuildState(false));
                await Task.Delay(500);
                Assert.True(_server.Project.IsBuildRunning);
                await second.SendAsync(BuildState(false));
                await WaitForBuildStateAsync(false);
            }
        }
    }

    [Fact]
    public async Task ABuildThatCannotBeLoadedYet_IsTriedAgain_UntilItsFilesCanBeRead()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Only Windows lets a file be held so that it cannot be read.
            return;
        }

        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            int generation = _server.Project!.Current!.Generation;
            string library = Path.Combine(Path.GetDirectoryName(AppOutput)!, "Vendor.Gauges.dll");

            // The build is made while the reload is held; then the library is held, as by a tool still at work on it
            // (the main output and deps.json can be read, so the watcher reports the build).
            await client.SendAsync(BuildState(true));
            await WaitForBuildStateAsync(true);
            SetDialMaximum(12);
            await BuildOutsideAsync();
            using (FileStream held = new(library, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                await client.SendAsync(BuildState(false));
                await WaitForBuildStateAsync(false);

                // The load fails (it cannot copy the library): nothing is loaded, and the designer keeps its build.
                Assert.False(await client.SeesNotificationAsync("project/loaded", TimeSpan.FromSeconds(4)), "A build whose library could not be read was loaded.");
                Assert.Equal(generation, _server.Project.Current!.Generation);
                Assert.Equal(25, await DialValueAsync(documentId));
            }

            // Once the file can be read, the same build is loaded, without the outputs changing again.
            JsonElement loaded = await client.WaitForNotificationAsync("project/loaded");
            Assert.Equal(generation + 1, Params(loaded).GetProperty("generation").GetInt32());
            Assert.Equal(12, await DialValueAsync(documentId));
        }
    }

    [Fact]
    public async Task TheDesignersOwnBuild_IsNotLoadedAgainAsABuildMadeOutside()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            int generation = _server.Project!.Current!.Generation;
            SetDialMaximum(5);

            JsonElement build = await CallAsync(client, "project/build", new { });

            Assert.True(build.GetProperty("succeeded").GetBoolean(), build.GetRawText());
            Assert.Equal(generation + 1, build.GetProperty("generation").GetInt32());
            Assert.Equal(5, await DialValueAsync(documentId));
            Assert.False(_server.Project.IsBuildRunning);

            // The outputs it wrote are its own: the watcher does not load them a second time.
            await Task.Delay(3000);
            Assert.Equal(generation + 1, _server.Project.Current!.Generation);
        }
    }
}
