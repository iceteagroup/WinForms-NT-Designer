// The start options and their restarts: what a server is started with, which
// servers a change of an option restarts, the log options on the command line, and the timing lines.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    [Collection("stand-in")]
    public sealed class StartOptionsTests : IDisposable
    {
        private readonly StandIn _standIn = new StandIn();

        public void Dispose() => _standIn.Dispose();

        private static KeyValuePair<string, StartOptions> Pair(string project, StartOptions options) => new KeyValuePair<string, StartOptions>(project, options);

        [Fact]
        public void Servers_RestartsThoseStartedWithAnotherOption_AndNoOther()
        {
            StartOptions started = new StartOptions("Debug", mcp: true, "information", @"C:\logs\d.App.log");
            KeyValuePair<string, StartOptions>[] servers = { Pair("A", started) };

            // Nothing changed (names, levels and paths compare without case): no restart.
            Assert.Empty(RestartPlan.Servers(servers, _ => new StartOptions("debug", mcp: true, "Information", @"c:\LOGS\d.app.log")));

            // Each option alone restarts the server, with the wanted options.
            foreach (StartOptions wanted in new[]
            {
                new StartOptions("Release", mcp: true, "information", @"C:\logs\d.App.log"),
                new StartOptions("Debug", mcp: false, "information", @"C:\logs\d.App.log"),
                new StartOptions("Debug", mcp: true, "debug", @"C:\logs\d.App.log"),
                new StartOptions("Debug", mcp: true, "information", @"C:\logs\other.App.log"),
                new StartOptions("Debug", mcp: true, "information", null),
            })
            {
                KeyValuePair<string, StartOptions> restart = Assert.Single(RestartPlan.Servers(servers, _ => wanted));
                Assert.Equal("A", restart.Key);
                Assert.Same(wanted, restart.Value);
            }
        }

        [Fact]
        public void Servers_RestartsOnlyTheServersAChangeConcerns()
        {
            // The configuration of B changed; the options are the same for both: A is left alone.
            StartOptions debug = new StartOptions("Debug", mcp: true);
            StartOptions release = new StartOptions("Release", mcp: true);
            KeyValuePair<string, StartOptions>[] servers = { Pair("A", debug), Pair("B", debug) };
            List<string> asked = new List<string>();

            List<KeyValuePair<string, StartOptions>> restarts = RestartPlan.Servers(servers, project =>
            {
                asked.Add(project);
                return project == "B" ? release : new StartOptions("Debug", mcp: true);
            }).ToList();

            Assert.Equal(new[] { Pair("B", release) }, restarts);
            Assert.Equal(new[] { "A", "B" }, asked);
        }

        [Fact]
        public void Reason_SaysWhatChanged()
        {
            StartOptions started = new StartOptions("Debug", mcp: true);
            Assert.Equal("The active configuration is now Release", RestartPlan.Reason(started, new StartOptions("Release", mcp: true)));
            Assert.Equal("The MCP tools are now not served", RestartPlan.Reason(started, new StartOptions("Debug", mcp: false)));
            Assert.Equal("The MCP tools are now served", RestartPlan.Reason(new StartOptions("Debug"), started));
            Assert.Equal("The log level is now trace", RestartPlan.Reason(started, new StartOptions("Debug", mcp: true, "Trace")));
            Assert.Equal(@"The log file is now C:\l\d.App.log", RestartPlan.Reason(started, new StartOptions("Debug", mcp: true, null, @"C:\l\d.App.log")));
            Assert.Equal("There is no log file now", RestartPlan.Reason(new StartOptions("Debug", mcp: true, null, @"C:\l\d.App.log"), started));
            Assert.Equal(
                "The active configuration is now Release, the log level is now debug",
                RestartPlan.Reason(started, new StartOptions("Release", mcp: true, "debug")));
        }

        [Fact]
        public void StartOptions_TakeTheServersLevels_AndTheDefaultForAnythingElse()
        {
            Assert.Equal("information", new StartOptions("Debug").LogLevel);
            Assert.Equal("warning", new StartOptions("Debug", logLevel: " Warning ").LogLevel);
            Assert.Equal("information", new StartOptions("Debug", logLevel: "verbose").LogLevel);
            Assert.Equal("information", new StartOptions("Debug", logLevel: "debug --mcp").LogLevel);
            Assert.Null(new StartOptions("Debug", logFile: "  ").LogFile);
            foreach (string level in new[] { "trace", "debug", "information", "warning", "error", "none" })
            {
                Assert.Equal(level, Messages.LogLevel(level.ToUpperInvariant()));
            }

            Assert.Null(Messages.LogLevel("info"));
            Assert.Null(Messages.LogLevel(null));
        }

        [Fact]
        public void Arguments_HaveTheLogLevelAndAQuotedLogFile()
        {
            // The default level and no file: the command line of before step 13, with native dialogs.
            Assert.Equal(
                @"""C:\x\server.dll"" --host vs --port 0 --project ""C:\My Apps\App.csproj"" --configuration ""Debug"" --parent-pid 42 --dialogs native",
                new StartOptions("Debug").Arguments(@"C:\x\server.dll", @"C:\My Apps\App.csproj", 42));
            Assert.Equal(
                @"""C:\x\server.dll"" --host vs --port 0 --project ""C:\My Apps\App.csproj"" --configuration ""Release"" --parent-pid 42 --dialogs native --mcp --log-level debug --log ""C:\My Logs\d.App.log""",
                new StartOptions("Release", mcp: true, "Debug", @"C:\My Logs\d.App.log").Arguments(@"C:\x\server.dll", @"C:\My Apps\App.csproj", 42));
            Assert.EndsWith(" --parent-pid 42 --dialogs native --log-level none", new StartOptions("Debug", logLevel: "none").Arguments("s", "p", 42));
            Assert.EndsWith(" --dialogs native --mcp --no-mcp-register", new StartOptions("Debug", mcp: true, register: false).Arguments("s", "p", 42));
            Assert.EndsWith(" --dialogs native", new StartOptions("Debug", mcp: false, register: false).Arguments("s", "p", 42));
        }

        [Fact]
        public async Task AStart_PassesTheLogOptions_AndTheLogFileIsOneArgument()
        {
            string project = _standIn.Project("listen");
            ServerManager manager = _standIn.Manager();
            string logFile = Path.Combine(Path.GetDirectoryName(project)!, "my logs", "designer.App.log");
            StartOptions options = new StartOptions("Release", mcp: false, "trace", logFile);

            RunningServer server = await manager.GetAsync(project, options);

            Assert.Same(options, server.Options);
            Assert.Equal("Release", server.Configuration);
            Assert.False(server.Mcp);
            IReadOnlyList<string> arguments = Assert.Single(await _standIn.StartedAsync(project)).Arguments;
            Assert.Equal(new[] { "--log-level", "trace", "--log", logFile }, arguments.Skip(arguments.Count - 4));
            Assert.Equal(new[] { new KeyValuePair<string, StartOptions>(project, options) }, manager.Started());
            // A second caller with other options shares the running server: only Restart changes what it runs with.
            Assert.Same(server, await manager.GetAsync(project, new StartOptions("Debug")));
        }

        [Fact]
        public async Task Started_ListsAServerStillStarting_AndNotOneThatFailed()
        {
            string starting = _standIn.Project("hang");
            string failed = _standIn.Project("exit-early");
            ServerManager manager = _standIn.Manager(startTimeoutSeconds: 120);
            StartOptions options = new StartOptions("Debug", logLevel: "debug");
            Task<RunningServer> hung = manager.GetAsync(starting, options);
            await Assert.ThrowsAsync<InvalidOperationException>(() => manager.GetAsync(failed, options));

            Assert.False(hung.IsCompleted);
            Assert.Equal(new[] { Pair(starting, options) }, manager.Started());
            // An option changed while it starts: the plan restarts it.
            StartOptions wanted = new StartOptions("Debug", logLevel: "trace");
            Assert.Equal(new[] { Pair(starting, wanted) }, RestartPlan.Servers(manager.Started(), _ => wanted));
        }

        [Fact]
        public async Task TheStartsTime_AndAnExpectedExit_AreLogged()
        {
            string project = _standIn.Project("listen");
            ServerManager manager = _standIn.Manager();
            RunningServer server = await manager.GetAsync(project);
            Assert.Contains(_standIn.Log, line => System.Text.RegularExpressions.Regex.IsMatch(line, @"^Designer server for App\.csproj: started in \d+ ms\.$"));

            manager.Restart(project);

            await StandIn.UntilAsync(
                () => _standIn.Log.Any(line => System.Text.RegularExpressions.Regex.IsMatch(line, @"^The designer server for App\.csproj ended after it was stopped \(exit code -?\d+\)\.$")),
                "the stopped server's exit in the log");
            Assert.DoesNotContain(_standIn.Log, line => line.Contains("exited unexpectedly"));
        }

        [Fact]
        public void LogFile_IsPerProject_AndExpandsVariables()
        {
            // The folder has to exist (the server does not create it): a folder of the tests.
            string logs = Path.GetDirectoryName(_standIn.Project("logs"))!;
            string hash = Messages.ProjectHash(@"C:\s\App\App.csproj");
            Assert.Matches("^[0-9a-f]{8}$", hash);
            Assert.Equal(Path.Combine(logs, $"designer.App-{hash}.log"), Messages.LogFile(Path.Combine(logs, "designer.log"), @"C:\s\App\App.csproj", out string? refused));
            Assert.Null(refused);
            // Forward slashes, a folder up and back, spaces around, no extension.
            Assert.Equal(
                Path.Combine(logs, $"designer.My.App-{Messages.ProjectHash(@"C:\s\My.App.csproj")}"),
                Messages.LogFile(" " + logs.Replace('\\', '/') + "/x/../designer ", @"C:\s\My.App.csproj", out refused));
            Assert.Null(refused);
            string temp = Environment.GetEnvironmentVariable("TEMP")!;
            Assert.Equal(Path.Combine(Path.GetFullPath(temp), $"designer.App-{hash}.log"), Messages.LogFile(@"%TEMP%\designer.log", @"C:\s\App\App.csproj", out refused));
            Assert.Null(refused);

            // Two projects of one name (in two folders) write two files; a path's case and form do not matter.
            Assert.NotEqual(hash, Messages.ProjectHash(@"C:\s\Other\App.csproj"));
            Assert.Equal(hash, Messages.ProjectHash(@"c:\S\x\..\app\APP.csproj"));
            Assert.NotEqual(
                Messages.LogFile(Path.Combine(logs, "designer.log"), @"C:\s\App\App.csproj", out _),
                Messages.LogFile(Path.Combine(logs, "designer.log"), @"C:\s\Other\App.csproj", out _));

            // No option: no file, and nothing to say.
            Assert.Null(Messages.LogFile(null, "App.csproj", out refused));
            Assert.Null(refused);
            Assert.Null(Messages.LogFile("   ", "App.csproj", out refused));
            Assert.Null(refused);
        }

        [Theory]
        [InlineData("C:\\logs\\a\"b.log", "a quote or a line break")]
        [InlineData("C:\\logs\\a.log\" --samples \"", "a quote or a line break")]
        [InlineData("C:\\logs\\a\nb.log", "a quote or a line break")]
        [InlineData("C:\\logs\\a\r\n--samples.log", "a quote or a line break")]
        [InlineData("C:\\logs\\a\tb.log", "a quote or a line break")]
        [InlineData("designer.log", "not a full path")]
        [InlineData("logs\\designer.log", "not a full path")]
        [InlineData("\\logs\\designer.log", "not a full path")]
        [InlineData("C:designer.log", "not a full path")]
        [InlineData("%NO_SUCH_VARIABLE_OF_THE_TESTS%\\designer.log", "not a full path")]
        [InlineData("C:\\logs\\", "names no file")]
        [InlineData("C:\\logs\\a*.log", "not a path")]
        [InlineData("C:\\logs\\a:b.log", "not a path")]
        public void LogFile_RefusesAPathTheCommandLineOrTheServerCannotTake(string option, string why)
        {
            Assert.Null(Messages.LogFile(option, @"C:\s\App.csproj", out string? refused));
            Assert.NotNull(refused);
            Assert.Contains(why, refused);
            // The line for the output pane is one line.
            Assert.DoesNotContain('\n', refused!);
            Assert.DoesNotContain('\r', refused!);
        }

        [Fact]
        public void LogFile_RefusesAPathWhoseFolderDoesNotExist()
        {
            // The server would end before it listens (it does not create the folder): the start would fail.
            string missing = Path.Combine(Path.GetDirectoryName(_standIn.Project("logs"))!, "no such folder", "designer.log");

            Assert.Null(Messages.LogFile(missing, @"C:\s\App.csproj", out string? refused));
            Assert.Contains("its folder does not exist", refused);

            Directory.CreateDirectory(Path.GetDirectoryName(missing)!);
            Assert.NotNull(Messages.LogFile(missing, @"C:\s\App.csproj", out refused));
            Assert.Null(refused);
        }

        [Fact]
        public async Task Restart_DoesNotWaitForTheServerToEnd_AndTheNextStartComesAfterIt()
        {
            // the restart is called on Visual Studio's UI thread, and ending a server with its
            // processes takes time. The old server is gone before the new one starts (it could hold the project's obj).
            string project = _standIn.Project("child");
            ServerManager manager = _standIn.Manager();
            RunningServer first = await manager.GetAsync(project);
            await StandIn.UntilAsync(() => _standIn.Children(project).Count == 1, "the stand-in's own process");
            int child = Assert.Single(_standIn.Children(project));
            int exited = 0;
            manager.ServerExited += (_, _) => System.Threading.Interlocked.Increment(ref exited);

            manager.Restart(project);
            Assert.Empty(manager.Started());
            RunningServer second = await manager.GetAsync(project, new StartOptions("Release"));

            Assert.NotSame(first, second);
            Assert.Equal("Release", second.Configuration);
            Assert.False(StandIn.Alive(first.Process.Id), "The server that was replaced still ran when the new one had started.");
            Assert.False(StandIn.Alive(child), "The replaced server's own process still ran when the new one had started.");
            Assert.Equal(0, System.Threading.Volatile.Read(ref exited));
        }

        [Fact]
        public void LogFile_RefusesAFolder()
        {
            Assert.Null(Messages.LogFile(Path.GetTempPath().TrimEnd('\\'), "App.csproj", out string? refused));
            Assert.Contains("names no file", refused);
        }

        [Fact]
        public void TheTimingLines()
        {
            Assert.Equal("Designer server for App.csproj: started in 412 ms.", Messages.StartTiming(@"C:\s\App\App.csproj", 412));
            Assert.Equal("Form1.cs: opened in 412 ms, first frame after 468 ms.", Messages.PageTiming(@"C:\s\App\Form1.cs", 412, 468));
            // With the page's connection, which its status line said; a version's characters only.
            Assert.Equal("Form1.cs: opened in 412 ms, first frame after 468 ms. Connected: protocol v19, server 0.1.300.", Messages.PageTiming(@"C:\s\App\Form1.cs", 412, 468, 19, "0.1.300"));
            Assert.Equal("Form1.cs: opened in 1 ms, first frame after 2 ms. Connected: protocol v19, server 1?x.", Messages.PageTiming("Form1.cs", 1, 2, 19, "1\nx"));
            Assert.Equal("The designer server for App.csproj exited unexpectedly (exit code 7).", Messages.ExitLine(@"C:\s\App\App.csproj", 7, expected: false));
            Assert.Equal("The designer server for App.csproj exited unexpectedly.", Messages.ExitLine(@"C:\s\App\App.csproj", null, expected: false));
            Assert.Equal("The designer server for App.csproj ended after it was stopped (exit code 1).", Messages.ExitLine(@"C:\s\App\App.csproj", 1, expected: true));
        }

        [Fact]
        public void SettingsChange_HasTheMembersThatChanged_OrIsNothing()
        {
            Assert.Null(Messages.SettingsChange(8, false, 8, false));
            Assert.Equal("{\"type\":\"settings\",\"gridSize\":16}", Messages.SettingsChange(8, false, 16, false));
            Assert.Equal("{\"type\":\"settings\",\"snapToGrid\":true}", Messages.SettingsChange(8, false, 8, true));
            Assert.Equal("{\"type\":\"settings\",\"gridSize\":4,\"snapToGrid\":false}", Messages.SettingsChange(8, true, 4, false));
            Assert.Equal("{\"type\":\"settings\",\"modernCode\":false}", Messages.SettingsChange(8, false, true, 8, false, false));
            // On ready: all of them.
            Assert.Equal("{\"type\":\"settings\",\"gridSize\":8,\"snapToGrid\":false}", Messages.Settings(8, false));
            Assert.Equal("{\"type\":\"settings\",\"gridSize\":8,\"snapToGrid\":false,\"modernCode\":true}", Messages.Settings(8, false, true));
        }
    }
}
