// ServerManager against the stand-in server: the start, its timeout, the restart
// and its races, the crash event. No Visual Studio is involved.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    [Collection("stand-in")]
    public sealed class ServerManagerTests : IDisposable
    {
        private readonly StandIn _standIn = new StandIn();

        public void Dispose() => _standIn.Dispose();

        private static Task GoneAsync(int processId)
            => StandIn.UntilAsync(() => !StandIn.Alive(processId), $"the stand-in {processId} ended");

        [Fact]
        public async Task AStart_GivesThePortTheTokenAndTheConfiguration()
        {
            string project = _standIn.Project("listen");
            ServerManager manager = _standIn.Manager(mcp: true);
            int changes = 0;
            manager.Changed += (_, _) => Interlocked.Increment(ref changes);

            RunningServer server = await manager.GetAsync(project, "Release");

            Assert.Equal(project, server.Project);
            Assert.Equal("Release", server.Configuration);
            Assert.True(server.Mcp);
            Assert.Matches("^[0-9a-f]{48}$", server.Token);
            // The port is the one the stand-in listens on.
            using (TcpClient client = new TcpClient())
            {
                await client.ConnectAsync("127.0.0.1", server.Port);
            }

            StandInStart start = Assert.Single(await _standIn.StartedAsync(project));
            Assert.Equal(server.Process.Id, start.ProcessId);
            // The token is in the environment only, never on the command line.
            Assert.Equal(server.Token, start.Token);
            Assert.DoesNotContain(start.Arguments, a => a.Contains(server.Token));
            Assert.Equal(
                new[] { StandIn.Executable, "--host", "vs", "--port", "0", "--project", project, "--configuration", "Release", "--parent-pid", Process.GetCurrentProcess().Id.ToString(), "--dialogs", "native", "--mcp" },
                start.Arguments);

            Assert.Same(server, Assert.Single(manager.Running()));
            Assert.Equal(new[] { new KeyValuePair<string, string>(project, "Release") }, StandIn.Configurations(manager));
            await StandIn.UntilAsync(() => Volatile.Read(ref changes) > 0, "Changed after the start");
            // The start is named in the log, and the server's later stdout and its stderr go there.
            await StandIn.UntilAsync(
                () => _standIn.Log.Contains("stand-in stdout line") && _standIn.Log.Contains("stand-in stderr line"), "the stand-in's lines in the log");
            Assert.Contains(_standIn.Log, line => line.Contains($"listens on 127.0.0.1:{server.Port} (MCP tools at /mcp)") && line.Contains("App.csproj (Release, "));
        }

        [Fact]
        public async Task AStartWithoutMcp_HasNoMcpArgument_AndDebugIsTheDefault()
        {
            string project = _standIn.Project("listen");
            RunningServer server = await _standIn.Manager().GetAsync(project);

            Assert.False(server.Mcp);
            Assert.Equal("Debug", server.Configuration);
            IReadOnlyList<string> arguments = Assert.Single(await _standIn.StartedAsync(project)).Arguments;
            Assert.DoesNotContain("--mcp", arguments);
            Assert.Equal("Debug", arguments[arguments.ToList().IndexOf("--configuration") + 1]);
        }

        [Fact]
        public async Task TwoCallers_ShareOneStart_AndARunningServerKeepsItsConfiguration()
        {
            string project = _standIn.Project("listen");
            ServerManager manager = _standIn.Manager();

            Task<RunningServer> first = manager.GetAsync(project, "Debug");
            Task<RunningServer> second = manager.GetAsync(project, "Debug");
            Assert.Same(first, second);
            RunningServer server = await first;

            // Also by another spelling of the path, and when asked for another configuration (Restart changes it).
            Assert.Same(server, await manager.GetAsync(project.ToUpperInvariant(), "Release"));
            Assert.Equal("Debug", server.Configuration);
            Assert.Single(await _standIn.StartedAsync(project));
            Assert.Single(manager.Running());
        }

        [Fact]
        public async Task AHungStart_EndsAtTheTimeout_AndLeavesNoProcess()
        {
            string project = _standIn.Project("hang");
            // Less than the minimum: the timeout is 5 seconds.
            ServerManager manager = _standIn.Manager(startTimeoutSeconds: 1);
            int exited = 0;
            manager.ServerExited += (_, _) => Interlocked.Increment(ref exited);
            Stopwatch elapsed = Stopwatch.StartNew();

            TimeoutException error = await Assert.ThrowsAsync<TimeoutException>(() => manager.GetAsync(project));

            Assert.InRange(elapsed.Elapsed.TotalSeconds, 4.5, 30);
            Assert.Contains("within 5 seconds", error.Message);
            await GoneAsync(Assert.Single(await _standIn.StartedAsync(project)).ProcessId);
            Assert.Empty(manager.Running());
            // A failed start is not a server to restart on a configuration change, and not a crash.
            Assert.Empty(StandIn.Configurations(manager));
            Assert.Equal(0, Volatile.Read(ref exited));
        }

        [Fact]
        public async Task ALineThatIsNotJson_FailsTheStart_AndLeavesNoProcess()
        {
            string project = _standIn.Project("garbage");
            ServerManager manager = _standIn.Manager();

            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.GetAsync(project));

            Assert.Equal("The designer server printed no port.", error.Message);
            await GoneAsync(Assert.Single(await _standIn.StartedAsync(project)).ProcessId);
            Assert.Empty(manager.Running());
        }

        [Fact]
        public async Task AnExitBeforeThePort_FailsTheStartWithTheExitCode_AndIsNotACrash()
        {
            string project = _standIn.Project("exit-early");
            ServerManager manager = _standIn.Manager();
            int exited = 0;
            manager.ServerExited += (_, _) => Interlocked.Increment(ref exited);

            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.GetAsync(project));

            Assert.Contains("exited (3) before it listened", error.Message);
            await StandIn.UntilAsync(() => _standIn.Log.Contains("the stand-in fails before it listens"), "the stand-in's stderr line in the log");
            Assert.Empty(manager.Running());
            await Task.Delay(300);
            Assert.Equal(0, Volatile.Read(ref exited));

            // The next use starts it again (a server that failed is restartable).
            await Assert.ThrowsAsync<InvalidOperationException>(() => manager.GetAsync(project));
            Assert.Equal(2, (await _standIn.StartedAsync(project, 2)).Count);
        }

        [Fact]
        public async Task AMissingServerOrDotNet_FailsTheStart_WithoutAProcess()
        {
            string project = _standIn.Project("listen");
            ServerManager noServer = new ServerManager(Path.Combine(Path.GetDirectoryName(project)!, "missing.dll"), _ => { }, () => false, null, () => StandIn.Executable);
            FileNotFoundException missing = await Assert.ThrowsAsync<FileNotFoundException>(() => noServer.GetAsync(project));
            Assert.Contains("missing.dll", missing.Message);

            ServerManager noDotNet = new ServerManager(StandIn.Executable, _ => { }, () => false, null, () => null);
            missing = await Assert.ThrowsAsync<FileNotFoundException>(() => noDotNet.GetAsync(project));
            Assert.Contains("https://dot.net", missing.Message);
            Assert.Empty(_standIn.Starts(project));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StopAllOrRestart_DuringAHungStart_EndsItAtOnce_AndLeavesNoProcess(bool restart)
        {
            string project = _standIn.Project("hang");
            ServerManager manager = _standIn.Manager(startTimeoutSeconds: 120);
            int exited = 0;
            manager.ServerExited += (_, _) => Interlocked.Increment(ref exited);
            Task<RunningServer> start = manager.GetAsync(project, "Release");
            int processId = Assert.Single(await _standIn.StartedAsync(project)).ProcessId;
            // a review: a server still starting has a configuration too (a configuration change restarts it).
            Assert.Equal(new[] { new KeyValuePair<string, string>(project, "Release") }, StandIn.Configurations(manager));
            Assert.Empty(manager.Running());

            Stopwatch elapsed = Stopwatch.StartNew();
            if (restart)
            {
                manager.Restart(project);
            }
            else
            {
                manager.StopAll();
            }

            // Long before the start timeout: the stop ends the read of the first line.
            await Assert.ThrowsAnyAsync<Exception>(() => start);
            Assert.InRange(elapsed.Elapsed.TotalSeconds, 0, 60);
            await GoneAsync(processId);
            Assert.Empty(StandIn.Configurations(manager));
            Assert.Empty(manager.Running());
            Assert.Equal(0, Volatile.Read(ref exited));

            // The next use is a new start.
            Task<RunningServer> next = manager.GetAsync(project, "Debug");
            Assert.NotSame(start, next);
            Assert.Equal(2, (await _standIn.StartedAsync(project, 2)).Count);
            Assert.Equal(new[] { new KeyValuePair<string, string>(project, "Debug") }, StandIn.Configurations(manager));
        }

        [Fact]
        public async Task ACrashAfterTheStart_RaisesServerExitedOnce_WithTheCode()
        {
            string project = _standIn.Project("crash");
            ServerManager manager = _standIn.Manager();
            List<(string Project, int? Code)> exits = new List<(string, int?)>();
            manager.ServerExited += (p, code) =>
            {
                lock (exits)
                {
                    exits.Add((p, code));
                }
            };
            RunningServer server = await manager.GetAsync(project);

            File.WriteAllText(Path.Combine(Path.GetDirectoryName(project)!, "crash.now"), "");

            await StandIn.UntilAsync(() => { lock (exits) { return exits.Count > 0; } }, "ServerExited");
            await Task.Delay(500);
            lock (exits)
            {
                Assert.Equal(new (string, int?)[] { (project, 7) }, exits);
            }

            Assert.Contains("The designer server for App.csproj exited unexpectedly (exit code 7).", _standIn.Log);
            Assert.Empty(manager.Running());
            Assert.Empty(StandIn.Configurations(manager));
            Assert.True(server.Process.HasExited);
        }

        [Fact]
        public async Task ARestartAfterAnExit_StartsANewServer()
        {
            string project = _standIn.Project("crash");
            ServerManager manager = _standIn.Manager();
            int exited = 0;
            manager.ServerExited += (_, _) => Interlocked.Increment(ref exited);
            RunningServer first = await manager.GetAsync(project);
            string trigger = Path.Combine(Path.GetDirectoryName(project)!, "crash.now");
            File.WriteAllText(trigger, "");
            await StandIn.UntilAsync(() => Volatile.Read(ref exited) == 1, "ServerExited");
            File.Delete(trigger);

            // What the designer's Restart does: the next use starts a new server.
            RunningServer second = await manager.GetAsync(project);

            Assert.NotSame(first, second);
            Assert.NotEqual(first.Process.Id, second.Process.Id);
            Assert.NotEqual(first.Token, second.Token);
            Assert.False(second.Process.HasExited);
            Assert.Same(second, Assert.Single(manager.Running()));
            Assert.Equal(2, _standIn.Starts(project).Count);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StopAllOrRestart_StopsARunningServer_WithoutServerExited(bool restart)
        {
            string project = _standIn.Project("listen");
            ServerManager manager = _standIn.Manager();
            int exited = 0;
            manager.ServerExited += (_, _) => Interlocked.Increment(ref exited);
            RunningServer server = await manager.GetAsync(project, "Debug");

            if (restart)
            {
                manager.Restart(project);
            }
            else
            {
                manager.StopAll();
            }

            await GoneAsync(server.Process.Id);
            Assert.Empty(manager.Running());
            Assert.Empty(StandIn.Configurations(manager));
            await Task.Delay(500);
            Assert.Equal(0, Volatile.Read(ref exited));

            // the restart's next start is in the new configuration.
            RunningServer next = await manager.GetAsync(project, "Release");
            Assert.Equal("Release", next.Configuration);
            Assert.NotEqual(server.Process.Id, next.Process.Id);
        }

        [Fact]
        public async Task AProcessTheServerStarted_IsStoppedWithIt()
        {
            string project = _standIn.Project("child");
            ServerManager manager = _standIn.Manager();
            RunningServer server = await manager.GetAsync(project);
            await StandIn.UntilAsync(() => _standIn.Children(project).Count == 1, "the stand-in's child process");
            int child = _standIn.Children(project)[0];
            Assert.True(StandIn.Alive(child));

            // a dotnet build the server runs would otherwise go on and hold the project's obj folder.
            manager.Restart(project);

            await GoneAsync(server.Process.Id);
            await GoneAsync(child);
        }

        [Fact]
        public async Task ParallelGetAndRestartCalls_LeaveOneLiveServer_AndNoOrphan()
        {
            string project = _standIn.Project("listen");
            ServerManager manager = _standIn.Manager();
            int exited = 0;
            manager.ServerExited += (_, _) => Interlocked.Increment(ref exited);
            TaskCompletionSource<bool> together = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            {
                Task[] calls = Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
                {
                    await together.Task;
                    for (int round = 0; round < 3; round++)
                    {
                        if ((i + round) % 2 == 0)
                        {
                            try
                            {
                                await manager.GetAsync(project, round % 2 == 0 ? "Debug" : "Release");
                            }
                            catch (Exception e) when (e is InvalidOperationException || e is TimeoutException)
                            {
                                // A start that a Restart stopped.
                            }
                        }
                        else
                        {
                            manager.Restart(project);
                        }
                    }
                })).ToArray();
                together.SetResult(true);
                await Task.WhenAll(calls);
            }

            RunningServer server = await manager.GetAsync(project);

            Assert.False(server.Process.HasExited);
            Assert.Same(server, Assert.Single(manager.Running()));
            // Every other stand-in that was started is gone: the recorded ones, and any that was stopped before it recorded.
            await StandIn.UntilAsync(
                () => _standIn.Starts(project).All(s => s.ProcessId == server.Process.Id || !StandIn.Alive(s.ProcessId))
                    && StandIn.Running().SequenceEqual(new[] { server.Process.Id }),
                "only the live server's process is left");
            // Every stop was a restart, not a crash.
            Assert.Equal(0, Volatile.Read(ref exited));

            manager.StopAll();
            await StandIn.UntilAsync(() => StandIn.Running().Count == 0, "no stand-in is left after StopAll");
        }

        [Fact]
        public void FindDotNet_LooksInDotNetRootThenThePathThenProgramFiles()
        {
            Dictionary<string, string?> variables = new Dictionary<string, string?>
            {
                ["DOTNET_ROOT"] = @"C:\root",
                ["PATH"] = "C:\\tools;\"C:\\quoted dotnet\";;  ;C:\\bad|\0path; C:\\spaced ",
                ["ProgramFiles"] = @"C:\Program Files",
            };
            string? Find(params string[] existing)
                => ServerManager.FindDotNet(name => variables.TryGetValue(name, out string? value) ? value : null, existing.Contains);

            Assert.Equal(@"C:\root\dotnet.exe", Find(@"C:\root\dotnet.exe", @"C:\tools\dotnet.exe", @"C:\Program Files\dotnet\dotnet.exe"));
            Assert.Equal(@"C:\tools\dotnet.exe", Find(@"C:\tools\dotnet.exe", @"C:\Program Files\dotnet\dotnet.exe"));
            // A quoted PATH entry, one with spaces around it, and one a path cannot be are handled.
            Assert.Equal(@"C:\quoted dotnet\dotnet.exe", Find(@"C:\quoted dotnet\dotnet.exe", @"C:\spaced\dotnet.exe"));
            Assert.Equal(@"C:\spaced\dotnet.exe", Find(@"C:\spaced\dotnet.exe"));
            Assert.Equal(@"C:\Program Files\dotnet\dotnet.exe", Find(@"C:\Program Files\dotnet\dotnet.exe"));
            Assert.Null(Find());

            // Nothing set at all.
            Assert.Null(ServerManager.FindDotNet(_ => null, _ => true));
        }
    }
}
