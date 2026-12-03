// The tests' side of the stand-in server (FakeServer): a temporary folder with one project per behavior, a
// ServerManager that starts FakeServer.exe in place of dotnet, and what the stand-ins recorded.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    /// <summary>One start of the stand-in, as it recorded it.</summary>
    internal sealed class StandInStart
    {
        public StandInStart(int processId, string token, IReadOnlyList<string> arguments)
        {
            ProcessId = processId;
            Token = token;
            Arguments = arguments;
        }

        public int ProcessId { get; }

        /// <summary>The token it found in its environment.</summary>
        public string Token { get; }

        public IReadOnlyList<string> Arguments { get; }
    }

    internal sealed class StandIn : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "winforms-nt-vs-tests-" + Guid.NewGuid().ToString("N"));
        private readonly List<ServerManager> _managers = new List<ServerManager>();

        /// <summary>FakeServer.exe, beside the tests (not in a shadow copy of them).</summary>
        public static string Executable { get; } = Path.Combine(Path.GetDirectoryName(new Uri(typeof(StandIn).Assembly.CodeBase).LocalPath)!, "FakeServer.exe");

        /// <summary>What the managers logged.</summary>
        public ConcurrentQueue<string> Log { get; } = new ConcurrentQueue<string>();

        /// <summary>
        ///  A project file whose stand-in server behaves as <paramref name="mode"/> says (the folder's name; see
        ///  FakeServer/Program.cs).
        /// </summary>
        public string Project(string mode)
        {
            string folder = Path.Combine(_root, mode);
            Directory.CreateDirectory(folder);
            string project = Path.Combine(folder, "App.csproj");
            File.WriteAllText(project, "<Project />");
            return project;
        }

        /// <summary>A manager that starts the stand-in; every one is stopped with this object.</summary>
        public ServerManager Manager(bool mcp = false, int startTimeoutSeconds = 60)
        {
            Assert(File.Exists(Executable), $"The stand-in server was not built: {Executable}");
            // The "server dll" is only an argument for the stand-in: any file that exists.
            ServerManager manager = new ServerManager(Executable, Log.Enqueue, () => mcp, () => startTimeoutSeconds, () => Executable);
            lock (_managers)
            {
                _managers.Add(manager);
            }

            return manager;
        }

        /// <summary>The configuration of each project's server, running or still starting, from what it was started with.</summary>
        public static IReadOnlyList<KeyValuePair<string, string>> Configurations(ServerManager manager)
            => manager.Started().Select(server => new KeyValuePair<string, string>(server.Key, server.Value.Configuration)).ToList();

        /// <summary>The starts the project's stand-ins recorded, oldest first.</summary>
        public IReadOnlyList<StandInStart> Starts(string project)
        {
            List<(DateTime Written, StandInStart Start)> starts = new List<(DateTime, StandInStart)>();
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(project)!, "start-*.txt"))
            {
                string[] lines = File.ReadAllText(file).Split('\n');
                int processId = int.Parse(Path.GetFileNameWithoutExtension(file).Substring("start-".Length));
                starts.Add((File.GetLastWriteTimeUtc(file), new StandInStart(processId, lines[0], lines.Skip(1).ToList())));
            }

            return starts.OrderBy(s => s.Written).Select(s => s.Start).ToList();
        }

        /// <summary>The processes the "child" stand-ins of the project started.</summary>
        public IReadOnlyList<int> Children(string project)
            => Directory.GetFiles(Path.GetDirectoryName(project)!, "child-*.txt")
                .Select(file => int.Parse(Path.GetFileNameWithoutExtension(file).Substring("child-".Length)))
                .ToList();

        /// <summary>Waits until the project's stand-in has started <paramref name="count"/> times, and returns the starts.</summary>
        public async Task<IReadOnlyList<StandInStart>> StartedAsync(string project, int count = 1)
        {
            await UntilAsync(() => Starts(project).Count >= count, $"{count} start(s) of the stand-in in {Path.GetDirectoryName(project)}");
            return Starts(project);
        }

        /// <summary>Whether a stand-in with this process id runs (the id of a process that ended may be another program's by now).</summary>
        public static bool Alive(int processId)
        {
            try
            {
                using (Process process = Process.GetProcessById(processId))
                {
                    return !process.HasExited && string.Equals(process.ProcessName, "FakeServer", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }

        /// <summary>The stand-ins running now that are this build's FakeServer.exe (another checkout's tests may run theirs).</summary>
        public static IReadOnlyList<int> Running()
        {
            List<int> running = new List<int>();
            foreach (Process process in Process.GetProcessesByName("FakeServer"))
            {
                using (process)
                {
                    try
                    {
                        if (!process.HasExited && string.Equals(process.MainModule?.FileName, Executable, StringComparison.OrdinalIgnoreCase))
                        {
                            running.Add(process.Id);
                        }
                    }
                    catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception)
                    {
                        // It ended meanwhile.
                    }
                }
            }

            return running;
        }

        /// <summary>Waits for a condition (process tests are timing-sensitive: the limit is generous), or fails.</summary>
        public static async Task UntilAsync(Func<bool> condition, string what, int seconds = 30)
        {
            Stopwatch waited = Stopwatch.StartNew();
            while (!condition())
            {
                Assert(waited.Elapsed < TimeSpan.FromSeconds(seconds), $"Not within {seconds} seconds: {what}.");
                await Task.Delay(25);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new Xunit.Sdk.XunitException(message);
            }
        }

        public void Dispose()
        {
            lock (_managers)
            {
                foreach (ServerManager manager in _managers)
                {
                    manager.StopAll();
                }
            }

            // The stand-ins' folders are their working directories: removable once they ended.
            for (int attempt = 0; attempt < 40; attempt++)
            {
                try
                {
                    if (Directory.Exists(_root))
                    {
                        Directory.Delete(_root, recursive: true);
                    }

                    return;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Thread.Sleep(50);
                }
            }
        }
    }
}
