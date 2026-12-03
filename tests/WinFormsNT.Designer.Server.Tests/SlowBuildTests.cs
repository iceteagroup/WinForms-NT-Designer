// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  the designer stays usable during a build, and a build can be cancelled. The
///  project is a copy of samples/SlowBuild, whose build waits in a child process for as long as the test says.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class SlowBuildTests : FormServerTests
{
    private string PidFile => Path.Combine(_sample.Directory, "wait.pid");

    private protected override SampleProject CreateSample()
    {
        SampleProject sample = SampleProject.Copy("SlowBuild");

        // A second form, for a session that opens a document while another builds.
        foreach (string file in new[] { "SlowForm.cs", "SlowForm.Designer.cs" })
        {
            File.WriteAllText(Path.Combine(sample.Directory, file.Replace("SlowForm", "OtherForm", StringComparison.Ordinal)),
                File.ReadAllText(Path.Combine(sample.Directory, file)).Replace("SlowForm", "OtherForm", StringComparison.Ordinal));
        }

        SetWait(sample, 0);
        return sample;
    }

    /// <summary>How long the builds that start from now on wait, and where the waiting process writes its id.</summary>
    private static void SetWait(SampleProject sample, int seconds)
        => File.WriteAllText(Path.Combine(sample.Directory, "SlowBuild.local.props"), $"""
            <Project>
              <PropertyGroup>
                <SlowBuildSeconds>{seconds}</SlowBuildSeconds>
                <SlowBuildPidFile>{Path.Combine(sample.Directory, "wait.pid")}</SlowBuildPidFile>
              </PropertyGroup>
            </Project>
            """);

    private static string Build(int id) => $$"""{"jsonrpc":"2.0","id":{{id}},"method":"project/build"}""";

    /// <summary>The build reached its wait: the id of the waiting process.</summary>
    private async Task<int> WaitingProcessAsync()
    {
        for (DateTime end = DateTime.UtcNow.AddSeconds(120); DateTime.UtcNow < end; await Task.Delay(100))
        {
            try
            {
                if (File.Exists(PidFile) && int.TryParse(File.ReadAllText(PidFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid))
                {
                    return pid;
                }
            }
            catch (IOException)
            {
                // Still being written.
            }
        }

        throw new TimeoutException("The build did not reach its wait.");
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static string[] Phases(TestClient client)
        => [.. client.Notifications.Where(n => n.GetProperty("method").GetString() == "project/buildProgress").Select(n => Params(n).GetProperty("phase").GetString()!)];

    [Fact]
    public async Task ACancelledBuild_AnswersRequestCancelled_LeavesNoBuildProcess_AndTheNextBuildWorks()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SlowForm");
        await using (client)
        {
            int generation = _server.Project!.Current!.Generation;
            SetWait(_sample, 300);
            Stopwatch watch = Stopwatch.StartNew();
            await client.SendAsync(Build(100));
            int waiting = await WaitingProcessAsync();
            Assert.True(IsRunning(waiting), "The build's waiting process is not running.");

            await client.SendAsync("""{"jsonrpc":"2.0","method":"request/cancel","params":{"id":100}}""");
            JsonElement response = await client.WaitForResponseAsync(100);

            Assert.Equal(RpcErrorCodes.RequestCancelled, response.GetProperty("error").GetProperty("code").GetInt32());
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(200), "The build ran to its end instead of being cancelled.");

            // The build's processes are gone when the answer is: the one that waited was a grandchild of dotnet build.
            for (int i = 0; i < 50 && IsRunning(waiting); i++)
            {
                await Task.Delay(100);
            }

            Assert.False(IsRunning(waiting), "The cancelled build left its waiting process behind.");
            Assert.Equal("cancelled", Phases(client)[^1]);
            Assert.Null(_server.Project.CurrentProgress);
            Assert.Equal(generation, _server.Project.Current!.Generation);

            // Nothing of the cancelled build holds the project's files: it builds again, and the designer still answers.
            SetWait(_sample, 0);
            JsonElement build = await CallAsync(client, "project/build", new { });
            Assert.True(build.GetProperty("succeeded").GetBoolean(), build.GetRawText());
            Assert.Equal(generation + 1, build.GetProperty("generation").GetInt32());
            await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "okButton" } });
        }
    }

    [Fact]
    public async Task TheDesignerAnswersDuringABuild_AndTheProgressArrivesInOrderAndEndsWithDone()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SlowForm");
        await using (client)
        {
            client.Notifications.Clear();
            SetWait(_sample, 6);
            await client.SendAsync(Build(100));
            await WaitingProcessAsync();

            // Requests of the same connection are answered while its build runs, in their order.
            JsonElement properties = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "okButton" } });
            Assert.Contains(properties.GetProperty("properties").EnumerateArray(), p => p.GetProperty("name").GetString() == "Text");
            (double x, double y) = Center(Array.Find(await SelectAsync(client, documentId, "okButton"), g => g.GetProperty("kind").GetString() == "selectionBorder"));
            Assert.Equal("okButton", await HitAsync(client, documentId, x, y));
            Assert.False(client.HasResponse(100), "The build ended before the requests sent during it were answered.");
            Assert.NotNull(_server.Project!.CurrentProgress);

            JsonElement build = (await client.WaitForResponseAsync(100, TimeSpan.FromMinutes(3))).GetProperty("result");
            Assert.True(build.GetProperty("succeeded").GetBoolean(), build.GetRawText());
            await client.WaitForNotificationAsync("project/loaded");

            // Evaluating, building, loading, done: each phase once or more, never backwards, with times that grow.
            for (int i = 0; i < 50 && Phases(client).LastOrDefault() != "done"; i++)
            {
                await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "okButton" } });
            }

            JsonElement[] progress = [.. client.Notifications.Where(n => n.GetProperty("method").GetString() == "project/buildProgress").Select(Params)];
            string[] order = ["evaluating", "building", "loading", "done", "cancelled"];
            int[] phases = [.. progress.Select(p => Array.IndexOf(order, p.GetProperty("phase").GetString()))];
            Assert.Equal(phases.Order(), phases);
            Assert.Equal([0, 1, 2, 3], phases.Distinct());
            double[] elapsed = [.. progress.Select(p => p.GetProperty("elapsedMs").GetDouble())];
            Assert.Equal(elapsed.Order(), elapsed);
            Assert.True(progress[^1].GetProperty("succeeded").GetBoolean());
            Assert.All(progress[..^1], p => Assert.False(p.TryGetProperty("succeeded", out _)));

            // Only names: the project's, once MSBuild reported it built.
            Assert.All(progress, p => Assert.True(!p.TryGetProperty("project", out JsonElement name) || name.GetString() == "SlowBuild", p.GetRawText()));
            Assert.Null(_server.Project.CurrentProgress);
        }
    }

    [Fact]
    public async Task TwoSessions_OneOpeningADocumentWhileTheOtherBuilds_DoNotDeadlock()
    {
        (TestClient first, int firstDocument, _) = await OpenAsync("SlowForm");
        (TestClient second, int secondDocument, _) = await OpenAsync("SlowForm");
        await using (first)
        await using (second)
        {
            int generation = _server.Project!.Current!.Generation;
            SetWait(_sample, 4);
            await first.SendAsync(Build(100));
            await WaitingProcessAsync();

            // A source changed since the build began: the second session's open waits for a build of its own, which
            // waits for the first one. It holds its session's queue meanwhile; both loads then recreate the documents
            // of both sessions.
            SetWait(_sample, 0);
            string code = Path.Combine(_sample.Directory, "OtherForm.cs");
            File.WriteAllText(code, File.ReadAllText(code) + "\n// changed\n");
            await second.SendAsync("""{"jsonrpc":"2.0","id":200,"method":"document/open","params":{"path":"OtherForm.cs"}}""");
            await second.SendAsync($$$"""{"jsonrpc":"2.0","id":201,"method":"property/list","params":{"documentId":{{{secondDocument}}},"componentIds":["okButton"]}}""");

            // The first session goes on working during both builds.
            await CallAsync(first, "property/list", new { documentId = firstDocument, componentIds = new[] { "okButton" } });
            await CallAsync(first, "property/set", new { documentId = firstDocument, componentIds = new[] { "okButton" }, name = "Text", value = "Go" });

            JsonElement build = (await first.WaitForResponseAsync(100, TimeSpan.FromMinutes(3))).GetProperty("result");
            Assert.True(build.GetProperty("succeeded").GetBoolean(), build.GetRawText());
            JsonElement opened = await second.WaitForResponseAsync(200, TimeSpan.FromMinutes(3));
            Assert.Equal("OtherForm", opened.GetProperty("result").GetProperty("rootComponentId").GetString());
            Assert.True((await second.WaitForResponseAsync(201)).TryGetProperty("result", out _));

            // Two builds ran, and every document is on the last generation, the first session's with its edit.
            Assert.Equal(generation + 2, _server.Project.Current!.Generation);
            foreach (int id in new[] { firstDocument, secondDocument, opened.GetProperty("result").GetProperty("documentId").GetInt32() })
            {
                Assert.Equal(generation + 2, _server.Documents.Find(id)!.Generation);
            }

            Assert.Contains("this.okButton.Text = \"Go\";", Text(firstDocument), StringComparison.Ordinal);
            Assert.Equal("Go", ((System.Windows.Forms.Control)(await Find(_server.Documents.Find(firstDocument)!.File!, "okButton"))!).Text);
        }
    }

    [Fact]
    public async Task EditsDuringAReload_StayOrdered_AndLeaveTheDocumentConsistent()
    {
        (TestClient client, int documentId, _) = await OpenAsync("SlowForm");
        await using (client)
        {
            int generation = _server.Project!.Current!.Generation;
            string original = Text(documentId);
            client.Notifications.Clear();
            string last = "", previous = "";
            for (int round = 0; round < 3; round++)
            {
                // The build's load recreates the document while the edits of the same connection keep coming: they
                // are sent, one after the other, until the build has answered (so some run before the load, some
                // while it recreates the document, some after it), and a few more.
                await client.SendAsync(Build(1000 + round));
                int sent = 0;
                for (int after = 0; after < 5 && sent < 2000; sent++)
                {
                    (previous, last) = (last, $"r{round}e{sent}");
                    int id = 10_000 + (round * 2000) + sent;
                    await client.SendAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method = "property/set", @params = new { documentId, componentIds = new[] { "okButton" }, name = "Text", value = last } }));
                    JsonElement response = await client.WaitForResponseAsync(id, TimeSpan.FromMinutes(3));
                    Assert.True(response.TryGetProperty("result", out _), response.GetRawText());
                    if (client.HasResponse(1000 + round))
                    {
                        after++;
                    }
                }

                Assert.True(sent > 5, "The build answered before any edit was sent during it.");
                JsonElement build = (await client.WaitForResponseAsync(1000 + round, TimeSpan.FromMinutes(3))).GetProperty("result");
                Assert.True(build.GetProperty("succeeded").GetBoolean(), build.GetRawText());

                // The last edit is the one in the source and on the control, and the document is on the new generation.
                Assert.Equal(generation + round + 1, _server.Project.Current!.Generation);
                Assert.Equal(generation + round + 1, _server.Documents.Find(documentId)!.Generation);
                string text = Text(documentId);
                Assert.Contains($"this.okButton.Text = \"{last}\";", text, StringComparison.Ordinal);
                Assert.Single(text.Split('\n'), line => line.Contains("this.okButton.Text = ", StringComparison.Ordinal));
                Assert.Equal(last, ((System.Windows.Forms.Control)(await Find(_server.Documents.Find(documentId)!.File!, "okButton"))!).Text);
                JsonElement listed = await CallAsync(client, "property/list", new { documentId, componentIds = new[] { "okButton" } });
                Assert.Equal(last, listed.GetProperty("properties").EnumerateArray().First(p => p.GetProperty("name").GetString() == "Text").GetProperty("value").GetString());

                // The client was told in order: the source it keeps by applying each edit it was sent is the server's.
                string kept = original;
                foreach (JsonElement changed in client.Notifications.Where(n => n.GetProperty("method").GetString() == "document/sourceChanged"))
                {
                    kept = ApplyEdits(kept, Params(changed).GetProperty("edits"));
                }

                Assert.Equal(text, kept);
            }

            // The edits arrived in order: undoing one gives the edit before it.
            await CallAsync(client, "undo", new { documentId });
            Assert.Contains($"this.okButton.Text = \"{previous}\";", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  an open that began with one generation, and whose root is created after a load replaced it, is created
    ///  from the new one. The UI thread is held while the project is built, so the open's creation waits behind the load.
    /// </summary>
    [Fact]
    public async Task ADocumentOpenedDuringALoad_IsOnTheNewGeneration()
    {
        (TestClient client, _, _) = await OpenAsync("SlowForm");
        await using (client)
        {
            int generation = _server.Project!.Current!.Generation;
            using ManualResetEventSlim release = new();
            TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task holding = Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                held.SetResult();
                release.Wait(TimeSpan.FromMinutes(3));
            });
            await held.Task;
            try
            {
                // The open reads the project's generation and waits for the UI thread to create its root.
                await client.SendAsync("""{"jsonrpc":"2.0","id":400,"method":"document/open","params":{"path":"OtherForm.cs"}}""");
                await Task.Delay(1500);
                Assert.False(client.HasResponse(400));

                // Meanwhile another session, which has no document to recreate, builds: a new generation is loaded
                // and the one the open began with is retired.
                TestClient builder = await TestClient.ConnectAsync(_server.Port, Token);
                await using (builder)
                {
                    await builder.RequestAsync(TestClient.InitializeJson);
                    await builder.SendAsync(Build(401));
                    for (int i = 0; i < 1200 && _server.Project.Current!.Generation == generation; i++)
                    {
                        await Task.Delay(100);
                    }
                }

                Assert.Equal(generation + 1, _server.Project.Current!.Generation);
            }
            finally
            {
                release.Set();
                await holding;
            }

            JsonElement opened = await client.WaitForResponseAsync(400, TimeSpan.FromMinutes(3));
            int document = opened.GetProperty("result").GetProperty("documentId").GetInt32();
            Assert.Equal(_server.Project.Current!.Generation, _server.Documents.Find(document)!.Generation);
        }
    }

    [Fact]
    public async Task ACancelledOpen_EndsItsWaitOnly_AndTheBuildGoesOn()
    {
        (TestClient first, _, _) = await OpenAsync("SlowForm");
        await using (first)
        {
            int generation = _server.Project!.Current!.Generation;
            SetWait(_sample, 5);
            string code = Path.Combine(_sample.Directory, "OtherForm.cs");
            File.WriteAllText(code, File.ReadAllText(code) + "\n// changed\n");

            // The open builds the changed project and waits for it; cancelled, it answers at once.
            await first.SendAsync("""{"jsonrpc":"2.0","id":300,"method":"document/open","params":{"path":"OtherForm.cs"}}""");
            int waiting = await WaitingProcessAsync();
            await first.SendAsync("""{"jsonrpc":"2.0","method":"request/cancel","params":{"id":300}}""");
            JsonElement response = await first.WaitForResponseAsync(300);
            Assert.Equal(RpcErrorCodes.RequestCancelled, response.GetProperty("error").GetProperty("code").GetInt32());
            Assert.True(IsRunning(waiting), "Cancelling the open ended the build.");

            // The build goes on to its end, and the next open uses it.
            await first.WaitForNotificationAsync("project/loaded", TimeSpan.FromMinutes(3));
            Assert.Equal(generation + 1, _server.Project.Current!.Generation);
            JsonElement opened = await CallAsync(first, "document/open", new { path = "OtherForm.cs" });
            Assert.Equal("OtherForm", opened.GetProperty("rootComponentId").GetString());
            Assert.Equal(generation + 1, _server.Project.Current!.Generation);
        }
    }
}
