// The designer servers (Phase 12): one per project, started on first use with --host vs and stopped with Visual
// Studio (--parent-pid). The session token is ours (passed in the environment); the port is in the first stdout line.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace WinFormsNT.Designer.VisualStudio
{
    /// <summary>
    ///  What a server is started with: the configuration, whether it serves
    ///  the MCP tools, and its log options. A server keeps them for its life, so a change of any of them is a restart
    ///  (<see cref="RestartPlan"/> compares these with the wanted ones).
    /// </summary>
    internal sealed class StartOptions : IEquatable<StartOptions>
    {
        /// <summary>The server's own default level: it is not passed.</summary>
        public const string DefaultLogLevel = "information";

        /// <param name="logLevel">One of the server's levels (<see cref="Messages.LogLevel"/>); anything else is the default.</param>
        /// <param name="logFile">A path <see cref="Messages.LogFile"/> accepted, or null for no log file.</param>
        /// <param name="register">With <paramref name="mcp"/>: the server adds the MCP launcher to the agents' user configs.</param>
        public StartOptions(string configuration, bool mcp = false, string? logLevel = null, string? logFile = null, bool register = true)
        {
            Configuration = configuration;
            Mcp = mcp;
            Register = register;
            LogLevel = Messages.LogLevel(logLevel) ?? DefaultLogLevel;
            LogFile = string.IsNullOrWhiteSpace(logFile) ? null : logFile;
        }

        public string Configuration { get; }

        public bool Mcp { get; }

        /// <summary>
        ///  The server writes the MCP launcher (winforms-nt-designer-mcp) into the user config of every agent found,
        ///  Visual Studio's %USERPROFILE%\.mcp.json among them; off passes <c>--no-mcp-register</c>. Not part of a
        ///  server's identity: a change applies to the next server started.
        /// </summary>
        public bool Register { get; }

        /// <summary>trace, debug, information, warning, error or none (the server's <c>--log-level</c>).</summary>
        public string LogLevel { get; }

        /// <summary>The file the server writes its log to (<c>--log</c>), or null.</summary>
        public string? LogFile { get; }

        /// <summary>
        ///  The server's command line after the executable. The level is passed when it is not the server's default and
        ///  the file when there is one; the token is never here (it is in the environment). Visual Studio starts the server
        ///  on this machine, so editor dialogs open as windows of the system (<c>--dialogs native</c>).
        /// </summary>
        public string Arguments(string serverDll, string project, int parentProcessId)
            => $"\"{serverDll}\" --host vs --port 0 --project \"{project}\" --configuration \"{Configuration}\" --parent-pid {parentProcessId} --dialogs native"
                + (Mcp ? " --mcp" + (Register ? "" : " --no-mcp-register") : "")
                + (LogLevel != DefaultLogLevel ? " --log-level " + LogLevel : "")
                + (LogFile != null ? $" --log \"{LogFile}\"" : "");

        public bool Equals(StartOptions? other)
            => other != null && string.Equals(Configuration, other.Configuration, StringComparison.OrdinalIgnoreCase) && Mcp == other.Mcp
                && LogLevel == other.LogLevel && string.Equals(LogFile, other.LogFile, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object? obj) => Equals(obj as StartOptions);

        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Configuration) ^ (Mcp ? 1 : 0) ^ LogLevel.GetHashCode();

        public override string ToString() => $"{Configuration}{(Mcp ? ", MCP" : "")}, log level {LogLevel}{(LogFile != null ? ", log file " + LogFile : "")}";
    }

    internal sealed class RunningServer
    {
        public RunningServer(string project, int port, string token, Process process, bool mcp = false, string configuration = "Debug", StartOptions? options = null)
        {
            Options = options ?? new StartOptions(configuration, mcp);
            Mcp = Options.Mcp;
            Project = project;
            Port = port;
            Token = token;
            Process = process;
            Configuration = Options.Configuration;
        }

        public string Project { get; }

        /// <summary>What the server was started with (step 13).</summary>
        public StartOptions Options { get; }

        /// <summary>The configuration the server builds the project in: the project's active one when it started.</summary>
        public string Configuration { get; }
        public int Port { get; }
        public string Token { get; }
        public Process Process { get; }

        /// <summary>Started with --mcp (the option "Serve the MCP tools" was on).</summary>
        public bool Mcp { get; }
    }

    internal sealed class ServerManager : IDisposable
    {
        public const string TokenVariable = "WINFORMS_NT_DESIGNER_TOKEN";

        /// <summary>
        ///  A project's server: the start (awaited by the designers), its process as soon as it exists, and, once the start
        ///  completed, the server. Reading the server never waits on the start (VSTHRD002). StopAll stops a server at any
        ///  point: one still starting (also one that hangs before it prints its port) or one whose start completes later.
        /// </summary>
        private sealed class Entry
        {
            private volatile RunningServer? _server;
            private Process? _process;
            private bool _stopped;

            public Task<RunningServer> Start { get; set; } = null!;

            /// <summary>What it was started with (the configuration of D-145, and the options of step 13).</summary>
            public StartOptions Options { get; set; } = new StartOptions("Debug");

            /// <summary>The server, set when the start completed; null while it starts or when it failed.</summary>
            public RunningServer? Server => _server;

            public bool Live => _server is RunningServer server && !server.Process.HasExited;

            public bool Restartable => Start.IsFaulted || Start.IsCanceled || (_server is RunningServer server && server.Process.HasExited);

            /// <summary>StopAll stopped it (its exit is expected).</summary>
            public bool Stopped
            {
                get
                {
                    lock (this)
                    {
                        return _stopped;
                    }
                }
            }

            /// <summary>The server's process started (it has not printed its port yet): it is killed if StopAll came first.</summary>
            public void Attach(Process process)
            {
                lock (this)
                {
                    _process = process;
                    if (!_stopped)
                    {
                        return;
                    }
                }

                Kill(process);
            }

            /// <summary>The start completed: the server is kept, or killed when StopAll came first.</summary>
            public void Started(RunningServer server)
            {
                lock (this)
                {
                    _server = server;
                    if (!_stopped)
                    {
                        return;
                    }
                }

                Kill(server.Process);
            }

            /// <summary>
            ///  Its exit is expected from now on; returns the process to kill, when it has one already (one that comes
            ///  later is killed by <see cref="Attach"/> or <see cref="Started"/>).
            /// </summary>
            public Process? MarkStopped()
            {
                lock (this)
                {
                    _stopped = true;
                    return _server?.Process ?? _process;
                }
            }

            public void Stop()
            {
                if (MarkStopped() is Process process)
                {
                    Kill(process);
                }
            }
        }

        /// <summary>
        ///  Kills a server process if it still runs (it may exit at any moment), with the processes it started (a
        ///  <c>dotnet build</c> it runs would otherwise go on and hold the project's obj folder).
        /// </summary>
        private static void Kill(Process process)
        {
            try
            {
                if (process.HasExited)
                {
                    return;
                }

                try
                {
                    using (Process? tree = Process.Start(new ProcessStartInfo("taskkill", $"/T /F /PID {process.Id}") { UseShellExecute = false, CreateNoWindow = true }))
                    {
                        tree?.WaitForExit(5000);
                    }
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }

                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }

        private readonly Dictionary<string, Entry> _servers = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The stop of each project's server that <see cref="Restart"/> replaced: the next start waits for it.</summary>
        private readonly Dictionary<string, Task> _stopping = new Dictionary<string, Task>(StringComparer.OrdinalIgnoreCase);
        private readonly string _serverDll;
        private readonly Action<string> _log;
        private readonly Func<bool> _mcp;
        private readonly Func<int> _startTimeoutSeconds;
        private readonly Func<string?> _findDotNet;

        /// <param name="findDotNet">
        ///  The executable the servers are started with, or null when there is none; <see cref="FindDotNet"/> on this
        ///  machine by default (the tests start a stand-in server in its place).
        /// </param>
        public ServerManager(string serverDll, Action<string> log, Func<bool> mcp, Func<int>? startTimeoutSeconds = null, Func<string?>? findDotNet = null)
        {
            _serverDll = serverDll;
            _log = log;
            _mcp = mcp;
            _startTimeoutSeconds = startTimeoutSeconds ?? (() => 60);
            _findDotNet = findDotNet ?? (() => FindDotNet(Environment.GetEnvironmentVariable, File.Exists));
        }

        /// <summary>A server started or exited (on a background thread).</summary>
        public event EventHandler? Changed;

        /// <summary>
        ///  A server that had started exited without being stopped (it crashed, or was killed): its project and exit code,
        ///  on a background thread. Its designers show it and offer to restart.
        /// </summary>
        public event Action<string, int?>? ServerExited;

        /// <summary>The servers that listen now.</summary>
        public IReadOnlyList<RunningServer> Running()
        {
            lock (_servers)
            {
                List<RunningServer> running = new List<RunningServer>();
                foreach (Entry entry in _servers.Values)
                {
                    if (entry.Live)
                    {
                        running.Add(entry.Server!);
                    }
                }

                return running;
            }
        }

        /// <summary>
        ///  The server of a project, started on first use (again when it exited) in <paramref name="configuration"/> (///  a running server keeps the configuration it started in: <see cref="Restart"/> changes it).
        /// </summary>
        public Task<RunningServer> GetAsync(string project, string configuration = "Debug")
            => GetAsync(project, () => new StartOptions(configuration, _mcp()));

        /// <summary>
        ///  The server of a project, started on first use (again when it exited) with <paramref name="options"/> (step
        ///  13); a running server keeps what it started with: <see cref="Restart"/> changes it.
        /// </summary>
        public Task<RunningServer> GetAsync(string project, StartOptions options) => GetAsync(project, () => options);

        private Task<RunningServer> GetAsync(string project, Func<StartOptions> options)
        {
            lock (_servers)
            {
                if (!_servers.TryGetValue(project, out Entry? entry) || entry.Restartable)
                {
                    Entry created = new Entry { Options = options() };
                    Func<Task<RunningServer>> start = async () =>
                    {
                        RunningServer started = await StartAsync(project, created);
                        created.Started(started);
                        return started;
                    };
                    // After the server Restart replaced is gone, with its processes: a build of it would hold obj.
                    created.Start = _stopping.TryGetValue(project, out Task? stopping) && !stopping.IsCompleted
                        ? stopping.ContinueWith(_ => start(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap()
                        : Task.Run(start);
                    _servers[project] = created;
                    // After the start completes: Running() includes the new server.
                    created.Start.ContinueWith(_ => Changed?.Invoke(this, EventArgs.Empty), TaskScheduler.Default);
                    entry = created;
                }

                return entry.Start;
            }
        }

        /// <summary>
        ///  What each project's server was started with, running or still starting (step 13: a change of a start option
        ///  restarts both, as a configuration change does).
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, StartOptions>> Started()
        {
            lock (_servers)
            {
                List<KeyValuePair<string, StartOptions>> started = new List<KeyValuePair<string, StartOptions>>();
                foreach (KeyValuePair<string, Entry> server in _servers)
                {
                    if (!server.Value.Restartable)
                    {
                        started.Add(new KeyValuePair<string, StartOptions>(server.Key, server.Value.Options));
                    }
                }

                return started;
            }
        }

        /// <summary>
        ///  Stops a project's server as expected (no <see cref="ServerExited"/>), so the next <see cref="GetAsync"/> starts a
        ///  new one: the active configuration or a start option (step 13) changed. It does not wait for the
        ///  server to end (the caller is Visual Studio's UI thread, and ending a server with its processes takes up to
        ///  seconds): the server is killed in the background, and the project's next start begins after that.
        /// </summary>
        public void Restart(string project)
        {
            lock (_servers)
            {
                if (_servers.TryGetValue(project, out Entry? entry))
                {
                    _servers.Remove(project);
                    if (entry.MarkStopped() is Process process)
                    {
                        Task before = _stopping.TryGetValue(project, out Task? stopping) ? stopping : Task.CompletedTask;
                        _stopping[project] = before.ContinueWith(_ => Kill(process), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                    }
                }
            }
        }

        /// <summary>
        ///  The dotnet executable the servers run on: <c>DOTNET_ROOT</c>'s, then the first on the PATH, then the
        ///  default installation folder's (Visual Studio started from a shortcut may lack the PATH a terminal has); null
        ///  when there is none.
        /// </summary>
        public static string? FindDotNet(Func<string, string?> environment, Func<string, bool> exists)
        {
            List<string?> folders = new List<string?> { environment("DOTNET_ROOT") };
            folders.AddRange((environment("PATH") ?? "").Split(Path.PathSeparator));
            folders.Add(environment("ProgramFiles") is string programFiles ? Path.Combine(programFiles, "dotnet") : null);
            foreach (string? folder in folders)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(folder) && Path.Combine(folder!.Trim().Trim('"'), "dotnet.exe") is string candidate && exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch (ArgumentException)
                {
                    // A PATH entry with characters a path cannot have.
                }
            }

            return null;
        }

        private async Task<RunningServer> StartAsync(string project, Entry entry)
        {
            StartOptions options = entry.Options;
            string configuration = options.Configuration;
            if (!File.Exists(_serverDll))
            {
                throw new FileNotFoundException($"The designer server was not found at {_serverDll}.");
            }

            byte[] bytes = new byte[24];
            using (RandomNumberGenerator random = RandomNumberGenerator.Create())
            {
                random.GetBytes(bytes);
            }

            bool mcp = options.Mcp;
            string token = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            string dotnet = _findDotNet()
                ?? throw new FileNotFoundException("dotnet was not found (DOTNET_ROOT, the PATH, %ProgramFiles%\\dotnet). The designer needs the .NET 10 SDK: install it from https://dot.net and restart Visual Studio.");
            ProcessStartInfo start = new ProcessStartInfo(dotnet)
            {
                Arguments = options.Arguments(_serverDll, project, Process.GetCurrentProcess().Id),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(project),
            };
            start.EnvironmentVariables[TokenVariable] = token;
            // The start's time (step 13): from the process's start to its port line.
            Stopwatch watch = Stopwatch.StartNew();
            Process process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start.");
            try
            {
                // From here StopAll can stop it, also while it starts (a hung server ends the ReadLine below).
                entry.Attach(process);
                process.EnableRaisingEvents = true;
                process.Exited += (_, _) =>
                {
                    Changed?.Invoke(this, EventArgs.Empty);
                    if (entry.Server is null)
                    {
                        // It never started: the start's own error says what happened.
                        return;
                    }

                    int? code = null;
                    try
                    {
                        code = process.ExitCode;
                    }
                    catch (InvalidOperationException)
                    {
                    }

                    // Every exit of a started server is logged with its code (step 13).
                    bool stopped = entry.Stopped;
                    _log(Messages.ExitLine(project, code, expected: stopped));
                    // Started, then gone without StopAll: the designers of the project are told.
                    if (!stopped)
                    {
                        ServerExited?.Invoke(project, code);
                    }
                };
                // The server's log goes to the output pane (it never logs file contents at default levels).
                process.ErrorDataReceived += (_, e) =>
                {
                    if (e.Data != null)
                    {
                        _log(e.Data);
                    }
                };
                process.BeginErrorReadLine();

                // The server prints its port as soon as it listens, before it builds the project; one that does not
                // within the timeout is stopped, which also ends the read.
                int timeout = Math.Max(5, _startTimeoutSeconds());
                Task<string?> read = process.StandardOutput.ReadLineAsync();
                if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(timeout))) != read)
                {
                    throw new TimeoutException($"The designer server did not start listening within {timeout} seconds and was stopped (Tools > Options > WinForms NT Designer > Server start timeout).");
                }

                string? first = await read;
                if (first == null)
                {
                    process.WaitForExit(5000);
                    throw new InvalidOperationException($"The designer server exited ({(process.HasExited ? process.ExitCode.ToString() : "?")}) before it listened. See the WinForms NT Designer output pane.");
                }

                int port = Messages.Port(first);
                if (port <= 0)
                {
                    throw new InvalidOperationException("The designer server printed no port.");
                }

                // The rest of its stdout goes to the output pane for as long as it runs.
                _ = Task.Run(() =>
                {
                    string? line;
                    while ((line = process.StandardOutput.ReadLine()) != null)
                    {
                        _log(line);
                    }
                });
                _log($"Designer server for {Path.GetFileName(project)} ({configuration}, {dotnet}) listens on 127.0.0.1:{port}{(mcp ? " (MCP tools at /mcp)" : "")}.");
                _log(Messages.StartTiming(project, watch.ElapsedMilliseconds));
                return new RunningServer(project, port, token, process, mcp, configuration, options);
            }
            catch
            {
                // A server that did not start as expected is not used: it is stopped rather than left running unseen.
                Kill(process);
                process.Dispose();
                throw;
            }
        }

        public void Dispose() => StopAll();

        /// <summary>Stops every server (the solution closed, or Visual Studio exits), also those still starting.</summary>
        public void StopAll()
        {
            lock (_servers)
            {
                foreach (Entry entry in _servers.Values)
                {
                    entry.Stop();
                }

                _servers.Clear();
            }
        }
    }
}
