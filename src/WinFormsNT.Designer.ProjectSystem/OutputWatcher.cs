// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.ProjectSystem;

/// <summary>
///  What a project's output folder held at one moment: the name, time and size of each watched file
///  (<see cref="OutputWatcher.Watched"/>), in the folder and its language folders.
/// </summary>
public sealed class OutputStamp
{
    private readonly Dictionary<string, (DateTime Written, long Length)> _files;

    private OutputStamp(Dictionary<string, (DateTime Written, long Length)> files) => _files = files;

    /// <summary>A stamp no folder with outputs equals: whatever is there counts as changed.</summary>
    public static OutputStamp None { get; } = new(new Dictionary<string, (DateTime, long)>(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    ///  The stamp of the folder of <paramref name="targetPath"/> (the project's main output) now; null when the folder
    ///  cannot be read whole (it is missing, or being replaced): a part of it would compare as a change that is none.
    /// </summary>
    public static OutputStamp? Take(string targetPath)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(targetPath))!;
        Dictionary<string, (DateTime, long)> files = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (FileInfo file in new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                if (OutputWatcher.Watched.Any(end => file.Name.EndsWith(end, StringComparison.OrdinalIgnoreCase)))
                {
                    files[Path.GetRelativePath(directory, file.FullName)] = (file.LastWriteTimeUtc, file.Length);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return new OutputStamp(files);
    }

    public bool SameAs(OutputStamp other)
        => _files.Count == other._files.Count && _files.All(entry => other._files.TryGetValue(entry.Key, out (DateTime Written, long Length) value) && value == entry.Value);
}

/// <summary>
///  Watches the project's output folder and reports, once things settle, that it was rebuilt (by the IDE or a
///  terminal): the designer then reloads without a build of its own. What counts is every assembly in the folder, not
///  only the main output (a referenced project's output is copied there, and the main output is not rewritten when
///  only the reference's code changed), and the <c>deps.json</c> and <c>runtimeconfig.json</c> files (a new package
///  reference changes <c>deps.json</c>): their names, times and sizes are compared with those last seen.
///  Before it reports, the main output and <c>deps.json</c> must open for reading: a file a build holds for itself
///  means another wait. While a build is known to run (<see cref="Hold"/>), nothing is reported;
///  <see cref="Release"/> looks again. A folder that is deleted (a clean) is looked for again every quiet period.
/// </summary>
public sealed class OutputWatcher : IDisposable
{
    /// <summary>The files of the output folder that count (by the end of their names).</summary>
    public static IReadOnlyList<string> Watched { get; } = [".dll", ".exe", ".deps.json", ".runtimeconfig.json"];

    private readonly Timer _settle;
    private readonly TimeSpan _quiet;
    private readonly string _directory;
    private readonly string? _depsFile;
    private FileSystemWatcher? _watcher;

    // The folders that appear (a new language's satellite folder): on Linux the watcher watches a new folder only once it
    // has seen it, so a file written into it at once raises nothing; the folder's own event looks at the stamp instead.
    private FileSystemWatcher? _folders;
    private OutputStamp _seen;
    private bool _held;
    private bool _disposed;

    /// <param name="targetPath">The project's main output.</param>
    /// <param name="quiet">How long the folder must stay unchanged before a change is reported.</param>
    /// <param name="depsFile">The project's <c>deps.json</c>, if it has one.</param>
    /// <param name="seen">The outputs already dealt with (taken before they were loaded); null: those there now.</param>
    public OutputWatcher(string targetPath, TimeSpan quiet, string? depsFile = null, OutputStamp? seen = null)
    {
        TargetPath = Path.GetFullPath(targetPath);
        _directory = Path.GetDirectoryName(TargetPath)!;
        _depsFile = depsFile is null ? null : Path.GetFullPath(depsFile);
        _quiet = quiet;
        _seen = seen ?? OutputStamp.Take(TargetPath) ?? OutputStamp.None;
        _settle = new Timer(_ => Settled(), null, Timeout.Infinite, Timeout.Infinite);
        lock (_settle)
        {
            Watch();

            // What changed between the stamp and the first event the watcher can raise is found here (also a folder
            // that is not there yet).
            Schedule(_quiet);
        }
    }

    public string TargetPath { get; }

    /// <summary>Raised on a thread-pool thread when the outputs changed, have been quiet for a while and can be read.</summary>
    public event Action? Rebuilt;

    /// <summary>
    ///  Records outputs as dealt with, so they do not trigger a reload: <paramref name="stamp"/>, taken before the
    ///  designer loaded them (what a build writes during the load is then still a change), or those there now.
    /// </summary>
    public void Acknowledge(OutputStamp? stamp = null)
    {
        stamp ??= OutputStamp.Take(TargetPath);
        lock (_settle)
        {
            if (stamp is not null)
            {
                _seen = stamp;
            }

            // Nothing is lost when the stamp could not be taken, or is older than the folder: it is compared again.
            Schedule(_quiet);
        }
    }

    /// <summary>
    ///  The outputs last reported could not be loaded: they count as not seen. With <paramref name="retry"/> they are
    ///  looked at again after a quiet period (a file that was still held); else when the folder next changes.
    /// </summary>
    public void Invalidate(bool retry)
    {
        lock (_settle)
        {
            _seen = OutputStamp.None;
            if (retry)
            {
                Schedule(_quiet);
            }
        }
    }

    /// <summary>A build runs (the IDE said so, or it is the designer's own): changes are kept until <see cref="Release"/>.</summary>
    public void Hold()
    {
        lock (_settle)
        {
            _held = true;
        }
    }

    /// <summary>
    ///  The build ended: the outputs are compared and reported once if they changed. <paramref name="atOnce"/>: without
    ///  the quiet period (the build is over, as its host said); else after it (a build that was stopped, or whose end
    ///  was never said, may still be writing).
    /// </summary>
    public void Release(bool atOnce = true)
    {
        lock (_settle)
        {
            if (!_held)
            {
                return;
            }

            _held = false;
            Schedule(atOnce ? TimeSpan.Zero : _quiet);
        }
    }

    /// <summary>Whether a build is known to run (<see cref="Hold"/>).</summary>
    public bool IsHeld
    {
        get
        {
            lock (_settle)
            {
                return _held;
            }
        }
    }

    /// <summary>Under the lock: starts watching the folder, if it is there.</summary>
    private void Watch()
    {
        if (_watcher is not null || _disposed || !Directory.Exists(_directory))
        {
            return;
        }

        FileSystemWatcher watcher;
        try
        {
            watcher = new FileSystemWatcher(_directory)
            {
                // Satellite assemblies are in a folder per language.
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
            };
            foreach (string end in Watched)
            {
                watcher.Filters.Add("*" + end);
            }

            watcher.Changed += (_, _) => Restart();
            watcher.Created += (_, _) => Restart();
            watcher.Deleted += (_, _) => Restart();
            watcher.Renamed += (_, _) => Restart();

            // Events were lost (a burst larger than the buffer), or the folder is gone: this watcher is replaced, and
            // the stamp says what changed meanwhile.
            watcher.Error += (sender, _) => Broken((FileSystemWatcher)sender);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // The folder went away meanwhile: looked for again after the quiet period.
            return;
        }

        FileSystemWatcher? folders = null;
        try
        {
            folders = new FileSystemWatcher(_directory) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.DirectoryName };
            folders.Created += (_, _) => Restart();
            folders.Renamed += (_, _) => Restart();
            folders.Error += (_, _) => Broken(watcher);
            folders.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            folders?.Dispose();
            watcher.Dispose();
            return;
        }

        _watcher = watcher;
        _folders = folders;
    }

    private void Broken(FileSystemWatcher watcher)
    {
        FileSystemWatcher? folders = null;
        lock (_settle)
        {
            if (_watcher == watcher)
            {
                _watcher = null;
                folders = _folders;
                _folders = null;
                Schedule(_quiet);
            }
        }

        // Outside the lock, and not on the watcher's own thread: Dispose waits for its callbacks.
        _ = Task.Run(() =>
        {
            watcher.Dispose();
            folders?.Dispose();
        });
    }

    private void Restart()
    {
        lock (_settle)
        {
            Schedule(_quiet);
        }
    }

    private void Schedule(TimeSpan due)
    {
        if (!_disposed)
        {
            try
            {
                _settle.Change(due, Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private void Settled()
    {
        FileSystemWatcher? gone = null;
        FileSystemWatcher? goneFolders = null;
        try
        {
            lock (_settle)
            {
                if (_disposed)
                {
                    return;
                }

                if (!Directory.Exists(_directory))
                {
                    // Cleaned: a watcher of a folder that is gone raises nothing more. Looked for until it is back.
                    gone = _watcher;
                    goneFolders = _folders;
                    _watcher = null;
                    _folders = null;
                    Schedule(_quiet);
                    return;
                }

                if (_watcher is null)
                {
                    Watch();
                    if (_watcher is null)
                    {
                        Schedule(_quiet);
                        return;
                    }
                }

                if (_held)
                {
                    // Kept: the end of the build looks again.
                    return;
                }

                if (OutputStamp.Take(TargetPath) is not { } now)
                {
                    // The folder is being replaced: a part of it is not compared.
                    Schedule(_quiet);
                    return;
                }

                if (now.SameAs(_seen))
                {
                    return;
                }

                if (!File.Exists(TargetPath))
                {
                    // A build that is replacing it: there is nothing to load until it is written again (an event).
                    return;
                }

                if (!CanRead(TargetPath) || (_depsFile is not null && File.Exists(_depsFile) && !CanRead(_depsFile)))
                {
                    // A build holds the file: look again after another quiet period.
                    Schedule(_quiet);
                    return;
                }

                _seen = now;
            }
        }
        finally
        {
            gone?.Dispose();
            goneFolders?.Dispose();
        }

        Rebuilt?.Invoke();
    }

    /// <summary>
    ///  Whether the file opens for reading now. A writer that holds the file for itself alone (a copy in progress, on
    ///  Windows) keeps a reader out; a writer that shares it does not, and neither does any writer elsewhere: there
    ///  the quiet period alone says the build is over.
    /// </summary>
    private static bool CanRead(string path)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // Not a build in progress: waiting would not help, and the load says what is wrong with the file.
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        FileSystemWatcher? watcher;
        FileSystemWatcher? folders;
        lock (_settle)
        {
            _disposed = true;
            watcher = _watcher;
            folders = _folders;
            _watcher = null;
            _folders = null;
        }

        watcher?.Dispose();
        folders?.Dispose();
        _settle.Dispose();
    }
}
