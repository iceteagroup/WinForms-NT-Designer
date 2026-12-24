// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The user's project (<c>--project</c>): builds it, loads each build as a new collectible generation, reloads after
///  builds made by the IDE (output watcher; held while the IDE says it builds, <see cref="SetBuilding"/>), lets
///  the documents recreate their roots, then unloads the old generation
///. Builds and loads run one at a time (the project gate); a build can be cancelled
///  until its load begins and says where it is (<see cref="Progress"/>).
/// </summary>
public sealed class ProjectHost : IDisposable
{
    private static int s_hosts;
    private readonly ProjectBuilder _builder;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<(int Generation, WeakReference Context)> _retired = [];
    private readonly string _shadowRoot;
    private readonly List<Func<ProjectLoadContext, Task>> _reloadHandlers = [];
    private OutputWatcher? _watcher;
    private int _generation;
    private bool _disposed;

    public ProjectHost(string projectPath, ILogger logger, string configuration = "Debug", string? framework = null)
    {
        // The configuration and target framework the IDE works in.
        _builder = new ProjectBuilder(projectPath, configuration, framework);
        _logger = logger;
        string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(_builder.ProjectPath)))[..16];
        // One folder per host, also within a process (two servers on one project in the tests): a second host's
        // generation 1 copied over the first's loaded assemblies and was refused (access denied on Windows).
        _shadowRoot = Path.Combine(ShadowBase(), $"{key}-{Environment.ProcessId}-{Interlocked.Increment(ref s_hosts)}");
    }

    /// <summary>
    /// The folder of the shadow copies, private to the user: the assemblies loaded from it run in the designer,
    /// so no other local user may write there. Windows' temporary folder is already the user's own; on Linux and macOS
    /// the shared /tmp is not, so the user's cache folder is used (XDG_CACHE_HOME, ~/.cache, ~/Library/Caches), made
    /// readable and writable by the user alone.
    /// </summary>
    internal static string ShadowBase()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Path.GetTempPath(), "winforms-nt-designer", "shadow");
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string? xdg = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        string cache = OperatingSystem.IsMacOS() ? Path.Combine(home, "Library", "Caches")
            : !string.IsNullOrEmpty(xdg) && Path.IsPathRooted(xdg) ? xdg : Path.Combine(home, ".cache");
        string root = Path.Combine(cache, "winforms-nt-designer");
        const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(root, Private);
        // An existing folder keeps its mode on creation: made private again.
        File.SetUnixFileMode(root, Private);
        string shadow = Path.Combine(root, "shadow");
        Directory.CreateDirectory(shadow, Private);
        return shadow;
    }

    public string ProjectPath => _builder.ProjectPath;

    /// <summary>The generation in use, or null before the first successful build.</summary>
    public ProjectLoadContext? Current { get; private set; }

    /// <summary>Diagnostics of the last build or load.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; private set; } = [];

    /// <summary>The first build and load (started by <see cref="Start"/>).</summary>
    public Task Initialized { get; private set; } = Task.CompletedTask;

    /// <summary>
    ///  The winforms-nt package version the server runs: the project's, loaded from its restore when the server started
    ///  (ProjectPackages), as winforms-nt states it (its informational version without the commit).
    /// </summary>
    public static string ServerWinFormsNTVersion { get; } =
        typeof(System.Windows.Forms.Control).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    /// <summary>Registers a handler run after each load, before the old generation is unloaded (documents recreate their roots).</summary>
    public void OnReloaded(Func<ProjectLoadContext, Task> handler)
    {
        lock (_reloadHandlers)
        {
            _reloadHandlers.Add(handler);
        }
    }

    public void RemoveReloaded(Func<ProjectLoadContext, Task> handler)
    {
        lock (_reloadHandlers)
        {
            _reloadHandlers.Remove(handler);
        }
    }

    /// <summary>The least time between two progress reports that only name another project (four a second).</summary>
    public static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);

    private readonly object _progressLock = new();
    private long _lastProgressTicks;
    private Stopwatch? _progressWatch;

    /// <summary>
    ///  Where a build by the server is (project/build, the first build, a rebuild after source changes): raised on a
    ///  thread-pool thread, in order, for each change of phase, and at most four times a second for the projects MSBuild
    ///  names while building. A build ends with <see cref="BuildPhase.Done"/> or <see cref="BuildPhase.Cancelled"/>.
    ///  Names and times only, never a line of the build's output.
    /// </summary>
    public event Action<ProjectBuildProgressParams>? Progress;

    /// <summary>The last progress report of a build that is still running; null when none runs.</summary>
    public ProjectBuildProgressParams? CurrentProgress { get; private set; }

    /// <summary>
    ///  Tells <paramref name="handler"/> where the build that runs now is, if one does (a session that begins during a
    ///  build). Under the lock of the reports: the handler gets this report before the next one, never after it.
    /// </summary>
    public void ReplayProgress(Action<ProjectBuildProgressParams> handler)
    {
        lock (_progressLock)
        {
            if (CurrentProgress is { } current)
            {
                handler(current with { ElapsedMs = _progressWatch?.Elapsed.TotalMilliseconds ?? current.ElapsedMs });
            }
        }
    }

    private void Report(Stopwatch watch, BuildPhase phase, string? project = null, bool? succeeded = null)
    {
        lock (_progressLock)
        {
            ProjectBuildProgressParams? current = CurrentProgress;
            long now = Stopwatch.GetTimestamp();
            if (current is null && phase != BuildPhase.Evaluating)
            {
                // No build is being reported: a build begins with Evaluating. This is a line of output that came after
                // its build was cancelled or done, and must not start a report nobody ends.
                return;
            }

            if (current is not null && current.Phase == phase)
            {
                // The same phase: only another project's name, and not more often than the interval.
                if (project is null || project == current.Project || Stopwatch.GetElapsedTime(_lastProgressTicks, now) < ProgressInterval)
                {
                    return;
                }
            }
            else if (current is not null && phase < current.Phase)
            {
                // A late line of the build's output after the phase moved on.
                return;
            }

            ProjectBuildProgressParams report = new(phase, watch.Elapsed.TotalMilliseconds, project ?? (phase == BuildPhase.Building ? current?.Project : null), succeeded);
            _lastProgressTicks = now;
            _progressWatch = watch;
            CurrentProgress = phase is BuildPhase.Done or BuildPhase.Cancelled ? null : report;
            try
            {
                Progress?.Invoke(report);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "A build progress handler failed.");
            }
        }
    }

    private readonly object _holdLock = new();
    private readonly Dictionary<object, Timer?> _building = [];
    private readonly object _ownBuild = new();

    /// <summary>How long a session's "the IDE builds" lasts when its end is never told (the longest a build may take).</summary>
    public TimeSpan BuildStateTimeout { get; set; } = ProjectBuilder.BuildTimeout;

    /// <summary>How long the output folder must stay unchanged before a build made outside the designer is loaded.</summary>
    public TimeSpan OutputQuietPeriod { get; set; } = TimeSpan.FromMilliseconds(750);

    /// <summary>Whether a build is known to run (an IDE's, as its sessions say, or the designer's own): reloads wait for its end.</summary>
    public bool IsBuildRunning
    {
        get
        {
            lock (_holdLock)
            {
                return _building.Count > 0;
            }
        }
    }

    /// <summary>
    ///  <c>project/buildState</c>: <paramref name="owner"/> (a session) says the IDE's build began or ended.
    ///  While any owner says it builds, a change of the project's outputs is not loaded; when the last one ends, the
    ///  outputs are compared at once and loaded once if they changed. An owner's flag also ends after
    ///  <see cref="BuildStateTimeout"/> (the outputs are then compared after the quiet period: the build may still
    ///  run), and when the session ends (it says <c>false</c> then).
    /// </summary>
    public void SetBuilding(object owner, bool building) => SetBuilding(owner, building, atOnce: true, expired: null);

    /// <param name="atOnce">For an end: whether the build is known to be over (else the quiet period decides).</param>
    /// <param name="expired">The timer that ends its own flag: a flag set again meanwhile (another timer) stays.</param>
    private void SetBuilding(object owner, bool building, bool atOnce, Timer? expired)
    {
        lock (_holdLock)
        {
            if (expired is not null && !(_building.TryGetValue(owner, out Timer? current) && ReferenceEquals(current, expired)))
            {
                return;
            }

            if (_building.Remove(owner, out Timer? timer))
            {
                timer?.Dispose();
            }

            if (building && !_disposed)
            {
                if (owner == _ownBuild)
                {
                    // The designer's own build ends in BuildAsync, whatever happens: it needs no timer.
                    _building[owner] = null;
                }
                else
                {
                    Timer? expiry = null;
                    expiry = new Timer(_ =>
                    {
                        _logger.LogInformation("The IDE's build of {Project} was not said to end: no longer waited for.", ProjectPath);
                        SetBuilding(owner, false, atOnce: false, expired: expiry);
                    }, null, Timeout.Infinite, Timeout.Infinite);
                    _building[owner] = expiry;
                    expiry.Change(BuildStateTimeout, Timeout.InfiniteTimeSpan);
                }
            }

            ApplyHold(atOnce);
        }
    }

    /// <summary>Under the hold lock: the watcher keeps changes while a build runs, and looks again when none does.</summary>
    private void ApplyHold(bool atOnce = true)
    {
        if (_watcher is not { } watcher)
        {
            return;
        }

        if (_building.Count > 0)
        {
            watcher.Hold();
        }
        else
        {
            watcher.Release(atOnce);
        }
    }

    /// <summary>The project's source files (.cs, .vb, .resx, .csproj, .vbproj) and their times when the last build started.</summary>
    private Dictionary<string, DateTime> _lastBuildSources = [];

    private readonly object _ensureLock = new();
    private Task? _ensuring;

    /// <summary>
    ///  Waits for the first build, then builds again when the project's source files (.cs, .vb, .resx, .csproj, .vbproj) differ from
    ///  the last build's (one added, removed or changed): a form opened again after a fix in the IDE is not shown
    ///  with the old build's errors. The IDE's own builds are picked up by the output watcher. Cancelling
    ///  <paramref name="cancellationToken"/> ends the wait only: the build goes on (other documents wait for it too), and
    ///  callers that arrive while it runs share it.
    /// </summary>
    public async Task EnsureCurrentAsync(CancellationToken cancellationToken = default)
    {
        await Initialized.WaitAsync(cancellationToken).ConfigureAwait(false);
        Task build;
        lock (_ensureLock)
        {
            if (_ensuring is null || _ensuring.IsCompleted)
            {
                Dictionary<string, DateTime> sources = Sources();
                Dictionary<string, DateTime> last = _lastBuildSources;
                if (sources.Count == last.Count && sources.All(s => last.TryGetValue(s.Key, out DateTime time) && time == s.Value))
                {
                    return;
                }

                _logger.LogInformation("{Project} changed since its last build: building it again.", ProjectPath);
                Task<ProjectBuildResult> started = Task.Run(() => BuildAsync(CancellationToken.None), CancellationToken.None);

                // Every opener may have stopped waiting: the failure of a build nobody awaits is still said.
                _ = started.ContinueWith(
                    t => _logger.LogError("The build of {Project} after a source change failed to run: {Error}", ProjectPath, t.Exception?.InnerException?.GetType().Name),
                    CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                _ensuring = started;
            }

            build = _ensuring;
        }

        await build.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The project's source files and their last write times (outputs and tool folders left out).</summary>
    private Dictionary<string, DateTime> Sources()
    {
        Dictionary<string, DateTime> sources = new(StringComparer.OrdinalIgnoreCase);
        string[] skipped = ["bin", "obj", ".git", ".vs", ".idea", "node_modules"];
        Stack<string> folders = new([Path.GetDirectoryName(ProjectPath)!]);
        while (folders.Count > 0)
        {
            string current = folders.Pop();
            try
            {
                foreach (string file in Directory.EnumerateFiles(current))
                {
                    string extension = Path.GetExtension(file);
                    if (extension.ToLowerInvariant() is ".cs" or ".vb" or ".xaml" or ".resx" or ".csproj" or ".vbproj")
                    {
                        sources[file] = File.GetLastWriteTimeUtc(file);
                    }
                }

                foreach (string child in Directory.EnumerateDirectories(current))
                {
                    if (!skipped.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
                    {
                        folders.Push(child);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return sources;
    }

    /// <summary>Whether the first load used the project's existing build (it was newer than every source).</summary>
    public bool StartedFromExistingBuild { get; private set; }

    /// <summary>Starts the first build (or the load of a current one) in the background.</summary>
    public void Start() => Initialized = StartAsync();

    /// <summary>
    ///  The first load: the project's existing output when it is newer than every source file (the IDE built
    ///  it), without building; else a build. Opening a form is then fast after the IDE has built the project.
    /// </summary>
    private async Task StartAsync()
    {
        try
        {
            ProjectOutputs outputs = await _builder.EvaluateAsync().ConfigureAwait(false);
            Dictionary<string, DateTime> sources = Sources();
            if (File.Exists(outputs.TargetPath) && sources.Count > 0 && sources.Values.Max() <= File.GetLastWriteTimeUtc(outputs.TargetPath))
            {
                await _gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    _logger.LogInformation("{Project} is built ({Configuration}{Framework}): loading its output without building.", ProjectPath, outputs.Configuration, outputs.Framework is { } f ? ", " + f : "");
                    _lastBuildSources = sources;
                    Diagnostics = [];
                    Diagnostics = await LoadAsync(outputs).ConfigureAwait(false);
                    if (Current is not null)
                    {
                        StartedFromExistingBuild = true;
                        return;
                    }
                }
                finally
                {
                    _gate.Release();
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogInformation("The existing build of {Project} could not be used ({Error}): building it.", ProjectPath, ex.Message);
        }

        await BuildAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///  Builds the project and, when the build succeeds, loads it as a new generation. Builds and loads run one at a
    ///  time. Cancelling <paramref name="cancellationToken"/> ends the wait for another build, or the build itself with
    ///  the processes it started (<see cref="OperationCanceledException"/>; the generation loaded stays); once the load
    ///  has begun the call runs to its end.
    /// </summary>
    public async Task<ProjectBuildResult> BuildAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        Stopwatch watch = Stopwatch.StartNew();
        Dictionary<string, DateTime> previousSources = _lastBuildSources;

        // What this build writes is not a build made outside the designer: the watcher waits for its end.
        SetBuilding(_ownBuild, true);
        bool cancelled = false, over = false;
        try
        {
            _lastBuildSources = Sources();
            Report(watch, BuildPhase.Evaluating);
            _logger.LogInformation("Building {Project} ({Configuration}{Framework}).", ProjectPath, _builder.Configuration, await _builder.FrameworkAsync(cancellationToken).ConfigureAwait(false) is { } framework ? ", " + framework : "");
            BuildOutcome outcome = await _builder.BuildAsync(cancellationToken, (phase, project) =>
            {
                // A line of this build's output read after it ended is not the next build's progress.
                if (!Volatile.Read(ref over))
                {
                    Report(watch, phase, project);
                }
            }).ConfigureAwait(false);
            List<Diagnostic> diagnostics = [.. outcome.Diagnostics];
            // The build's own diagnostics first: the documents recreate their roots during the load and list them
            // (they listed the previous build's errors after a fixed build).
            Diagnostics = diagnostics;
            if (outcome.Succeeded && outcome.Outputs is { } outputs)
            {
                // The load records the outputs it loaded as seen (as they were before it began).
                Report(watch, BuildPhase.Loading);
                diagnostics.AddRange(await LoadAsync(outputs).ConfigureAwait(false));
            }
            else
            {
                // A failed build's outputs are dealt with too: they are not loaded as if the IDE had built them. A
                // cancelled build does not get here: what it wrote is looked at after it ended.
                _watcher?.Acknowledge();
            }

            Diagnostics = diagnostics;
            _logger.LogInformation("Build of {Project}: {Result} in {Ms:F0} ms, {Count} diagnostics.", ProjectPath, outcome.Succeeded ? "succeeded" : "failed", outcome.Duration.TotalMilliseconds, diagnostics.Count);
            Report(watch, BuildPhase.Done, succeeded: outcome.Succeeded);
            return new ProjectBuildResult(outcome.Succeeded, _generation, outcome.Duration.TotalMilliseconds, diagnostics);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The sources are not built: the next document opened builds them (EnsureCurrentAsync).
            cancelled = true;
            _lastBuildSources = previousSources;
            _logger.LogInformation("The build of {Project} was cancelled after {Ms:F0} ms.", ProjectPath, watch.Elapsed.TotalMilliseconds);
            Report(watch, BuildPhase.Cancelled);
            throw;
        }
        catch (Exception ex)
        {
            // What a build that cannot run reports (the timeout, no dotnet): the progress still ends.
            _logger.LogError("The build of {Project} failed to run: {Error}", ProjectPath, ex.GetType().Name);
            Report(watch, BuildPhase.Done, succeeded: false);
            throw;
        }
        finally
        {
            Volatile.Write(ref over, true);

            // A build that was stopped may still be writing as its processes end: its outputs are compared after the
            // quiet period, not at once.
            SetBuilding(_ownBuild, false, atOnce: !cancelled, expired: null);
            _gate.Release();
        }
    }

    /// <summary>Whether a retired generation's load context still exists (tests: the context must unload).</summary>
    public bool IsAlive(int generation)
    {
        lock (_retired)
        {
            return _retired.Any(r => r.Generation == generation && r.Context.IsAlive);
        }
    }

    /// <summary>Loads the outputs as a new generation, runs the reload handlers, then unloads the previous one.</summary>
    private async Task<List<Diagnostic>> LoadAsync(ProjectOutputs outputs)
    {
        List<Diagnostic> diagnostics = [];

        // Before anything is read: what a build writes while this load runs is then still a change to the watcher.
        OutputStamp? stamp = OutputStamp.Take(outputs.TargetPath);
        ProjectLoadContext context;
        try
        {
            context = ProjectLoadContext.Create(_generation + 1, outputs, _shadowRoot);
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "WFD3003", $"Could not load {outputs.TargetPath}: {ex.Message}") { Path = ProjectPath });
            LoadFailed(transient: ex is IOException);
            return diagnostics;
        }

        try
        {
            if (UserWinFormsNTVersion(outputs) is { } version && ServerWinFormsNTVersion.Length > 0 && version != ServerWinFormsNTVersion)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, "WFD3002",
                    $"The project now references winforms-nt {version}; the designer loaded winforms-nt {ServerWinFormsNTVersion} when it started. Restart the designer to use {version}.") { Path = ProjectPath });
            }
        }
        catch
        {
            // Nothing uses the new context yet: it is not left loaded.
            context.Unload();
            LoadFailed(transient: true);
            throw;
        }

        _loadRetries = 0;
        ProjectLoadContext? previous = Current;
        _generation = context.Generation;
        Current = context;
        Func<ProjectLoadContext, Task>[] handlers;
        lock (_reloadHandlers)
        {
            handlers = [.. _reloadHandlers];
        }

        foreach (Func<ProjectLoadContext, Task> handler in handlers)
        {
            try
            {
                await handler(context).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "A document failed to reload with generation {Generation}.", context.Generation);
            }
        }

        if (previous is not null)
        {
            Retire(previous);
        }

        lock (_holdLock)
        {
            if (_watcher is null && !_disposed)
            {
                _watcher = StartWatcher(outputs, stamp);
                ApplyHold();
            }
            else
            {
                _watcher?.Acknowledge(stamp);
            }
        }

        _logger.LogInformation("Loaded {Assembly} generation {Generation}.", outputs.AssemblyName, context.Generation);
        return diagnostics;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Retire(ProjectLoadContext context)
    {
        lock (_retired)
        {
            _retired.Add((context.Generation, new WeakReference(context)));
            _retired.RemoveAll(r => !r.Context.IsAlive);
        }

        context.Unload();
    }

    private OutputWatcher StartWatcher(ProjectOutputs outputs, OutputStamp? loaded)
    {
        // The outputs just loaded, as they were before the load, are the ones seen: what changed since is a build
        // made outside.
        OutputWatcher watcher = new(outputs.TargetPath, OutputQuietPeriod, outputs.DepsFile, loaded);
        watcher.Rebuilt += () => _ = ReloadAfterExternalBuildAsync();
        return watcher;
    }

    /// <summary>Most times in a row a load that failed is tried again without the outputs changing.</summary>
    public const int MaxLoadRetries = 5;

    private int _loadRetries;

    /// <summary>
    ///  The outputs could not be loaded: the watcher no longer counts them as seen, so they are loaded when they next
    ///  change, and, for a failure that may pass (a file still held, <paramref name="transient"/>), tried again after
    ///  the quiet period, a few times.
    /// </summary>
    private void LoadFailed(bool transient) => _watcher?.Invalidate(retry: transient && ++_loadRetries <= MaxLoadRetries);

    private async Task ReloadAfterExternalBuildAsync()
    {
        if (_disposed)
        {
            return;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _logger.LogInformation("{Project} was rebuilt outside the designer; reloading.", ProjectPath);
            ProjectOutputs outputs = await _builder.EvaluateAsync().ConfigureAwait(false);
            // The IDE's build succeeded (it wrote the outputs): the last build's errors no longer hold, also for the
            // documents that recreate their roots during the load.
            Diagnostics = [];
            Diagnostics = await LoadAsync(outputs).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Reloading {Project} after an external build failed.", ProjectPath);
            LoadFailed(transient: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    ///  The version of a deps.json library that is the winforms-nt package: IceTeaGroup.WinForms-NT, or WinFormsNT, its
    ///  id before it was published (a project not yet moved to the new one); null for any other library.
    /// </summary>
    private static string? PackageVersion(string library)
    {
        foreach (string prefix in (string[])["IceTeaGroup.WinForms-NT/", "WinFormsNT/"])
        {
            if (library.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return library[prefix.Length..];
            }
        }

        return null;
    }

    /// <summary>The winforms-nt package version in the project's deps.json, if any.</summary>
    private static string? UserWinFormsNTVersion(ProjectOutputs outputs)
    {
        if (outputs.DepsFile is not { } deps || !File.Exists(deps))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(deps));
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("libraries", out JsonElement libraries) && libraries.ValueKind == JsonValueKind.Object
                ? libraries.EnumerateObject().Select(l => l.Name).Select(PackageVersion).FirstOrDefault(v => v is not null)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Held by a build, or half written: the version is not known this time.
            return null;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_holdLock)
        {
            foreach (Timer? timer in _building.Values)
            {
                timer?.Dispose();
            }

            _building.Clear();
        }

        _watcher?.Dispose();
        Current?.Unload();
        try
        {
            Directory.Delete(_shadowRoot, recursive: true);
        }
        catch (IOException)
        {
            // Files of a context that is not collected yet stay until the process ends (Windows locks them).
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
