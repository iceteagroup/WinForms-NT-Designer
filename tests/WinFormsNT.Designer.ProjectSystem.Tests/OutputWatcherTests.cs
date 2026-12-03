// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.ProjectSystem.Tests;

/// <summary>
///  the watcher of a project's output folder. A folder of stand-in files: what is watched is names, times and
///  sizes, so no build is needed.
/// </summary>
public sealed class OutputWatcherTests : IDisposable
{
    private static readonly TimeSpan s_quiet = TimeSpan.FromMilliseconds(300);
    private readonly string _folder = Directory.CreateTempSubdirectory("designer-outputs-").FullName;
    private readonly string _target;
    private readonly string _deps;
    private readonly string _library;
    private int _rebuilt;

    public OutputWatcherTests()
    {
        _target = Path.Combine(_folder, "App.dll");
        _deps = Path.Combine(_folder, "App.deps.json");
        _library = Path.Combine(_folder, "Library.dll");
        File.WriteAllText(_target, "app 1");
        File.WriteAllText(_deps, "{}");
        File.WriteAllText(_library, "library 1");
        File.WriteAllText(Path.Combine(_folder, "App.pdb"), "symbols 1");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private OutputWatcher Watch(TimeSpan? quiet = null)
    {
        OutputWatcher watcher = new(_target, quiet ?? s_quiet, _deps);
        watcher.Rebuilt += () => Interlocked.Increment(ref _rebuilt);
        return watcher;
    }

    private int Rebuilt => Volatile.Read(ref _rebuilt);

    private async Task WaitForAsync(int count)
    {
        for (int i = 0; i < 100 && Rebuilt < count; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(count, Rebuilt);
    }

    /// <summary>Several quiet periods pass and nothing more is reported.</summary>
    private async Task StaysAtAsync(int count)
    {
        await Task.Delay(s_quiet * 4);
        Assert.Equal(count, Rebuilt);
    }

    [Fact]
    public async Task AReferencedAssembly_ThatChangesAlone_IsReported()
    {
        using OutputWatcher watcher = Watch();

        // The main output is not rewritten when only the code of a referenced project changed.
        File.WriteAllText(_library, "library 2, longer");

        await WaitForAsync(1);
        await StaysAtAsync(1);
    }

    [Fact]
    public async Task DepsJson_ANewAssembly_ARemovedOne_AndASatelliteAssembly_AreReported()
    {
        using OutputWatcher watcher = Watch();

        File.WriteAllText(_deps, """{"libraries":{"New.Package/1.0.0":{}}}""");
        await WaitForAsync(1);

        File.WriteAllText(Path.Combine(_folder, "New.Package.dll"), "package");
        await WaitForAsync(2);

        File.Delete(_library);
        await WaitForAsync(3);

        Directory.CreateDirectory(Path.Combine(_folder, "de"));
        File.WriteAllText(Path.Combine(_folder, "de", "App.resources.dll"), "resources");
        await WaitForAsync(4);

        File.WriteAllText(Path.Combine(_folder, "App.runtimeconfig.json"), "{}");
        await WaitForAsync(5);
        await StaysAtAsync(5);
    }

    [Fact]
    public async Task OtherFiles_AndAChangeBackToWhatWasSeen_AreNotReported()
    {
        using OutputWatcher watcher = Watch();
        DateTime written = File.GetLastWriteTimeUtc(_library);

        File.WriteAllText(Path.Combine(_folder, "App.pdb"), "symbols 2, longer");
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "notes");
        File.WriteAllText(Path.Combine(_folder, "App.xml"), "<doc/>");

        // Written again with the same content and time (an incremental build's copy that changed nothing).
        File.WriteAllText(_library, "library 1");
        File.SetLastWriteTimeUtc(_library, written);

        await StaysAtAsync(0);
    }

    [Fact]
    public async Task ABurstOfWrites_GivesOneEvent()
    {
        // A quiet period long beside the pauses between the writes, also on a machine that is busy.
        TimeSpan quiet = TimeSpan.FromSeconds(2);
        using OutputWatcher watcher = Watch(quiet);

        // A build writes its outputs one after another, each within the quiet period of the one before.
        for (int i = 2; i < 12; i++)
        {
            File.WriteAllText(i % 2 == 0 ? _library : _target, $"build {i} {new string('x', i)}");
            File.WriteAllText(_deps, "{ " + new string(' ', i) + "}");
            await Task.Delay(100);
            Assert.Equal(0, Rebuilt);
        }

        await WaitForAsync(1);
        await Task.Delay(quiet * 2);
        Assert.Equal(1, Rebuilt);
    }

    [Fact]
    public async Task AMainOutputOrDepsFileHeldOpen_DelaysTheEvent_UntilItCanBeRead()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Only Windows keeps a reader out of a file a writer holds; elsewhere the quiet period alone decides.
            return;
        }

        using OutputWatcher watcher = Watch();
        using (FileStream writing = new(_target, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            File.WriteAllText(_library, "library 2, longer");
            await StaysAtAsync(0);
            writing.Write("app 2, longer"u8);
        }

        await WaitForAsync(1);

        using (FileStream writing = new(_deps, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            File.WriteAllText(_library, "library 3, longer still");
            await StaysAtAsync(1);
        }

        await WaitForAsync(2);
        await StaysAtAsync(2);
    }

    [Fact]
    public async Task WhileABuildIsHeld_NothingIsReported_AndItsEndReportsAtOnce_Once()
    {
        // A quiet period no test waits for: what Release reports does not wait for it.
        using OutputWatcher watcher = new(_target, TimeSpan.FromSeconds(30), _deps);
        watcher.Rebuilt += () => Interlocked.Increment(ref _rebuilt);
        watcher.Hold();
        Assert.True(watcher.IsHeld);

        File.WriteAllText(_library, "library 2, longer");
        File.WriteAllText(_target, "app 2, longer");
        await Task.Delay(500);
        Assert.Equal(0, Rebuilt);

        watcher.Release();
        Assert.False(watcher.IsHeld);
        await WaitForAsync(1);

        // A second end, and a build that changed nothing, report nothing.
        watcher.Release();
        watcher.Hold();
        watcher.Release();
        await Task.Delay(500);
        Assert.Equal(1, Rebuilt);
    }

    [Fact]
    public async Task AnAcknowledgedChange_IsNotReported_AlsoAfterAHold()
    {
        using OutputWatcher watcher = Watch();
        watcher.Hold();
        File.WriteAllText(_library, "library 2, longer");

        // The designer's own build: it loaded these outputs itself.
        watcher.Acknowledge();
        watcher.Release();

        await StaysAtAsync(0);
    }

    [Fact]
    public async Task AStampTakenBeforeALoad_LeavesWhatWasWrittenDuringIt_AsAChange()
    {
        using OutputWatcher watcher = Watch();

        // The designer takes the stamp, loads, and acknowledges that stamp; a build wrote the library meanwhile.
        OutputStamp loaded = OutputStamp.Take(_target)!;
        File.WriteAllText(_library, "library 2, written during the load");
        watcher.Acknowledge(loaded);

        await WaitForAsync(1);
        await StaysAtAsync(1);
    }

    [Fact]
    public async Task OutputsThatCouldNotBeLoaded_AreReportedAgain_AtOnceOrWhenTheyNextChange()
    {
        using OutputWatcher watcher = Watch();
        File.WriteAllText(_library, "library 2, longer");
        await WaitForAsync(1);

        // A failure that may pass: the same outputs are reported again after the quiet period.
        watcher.Invalidate(retry: true);
        await WaitForAsync(2);
        await StaysAtAsync(2);

        // One that will not: they are reported when the folder next changes, whatever changes.
        watcher.Invalidate(retry: false);
        await StaysAtAsync(2);
        File.WriteAllText(_deps, """{"changed":true}""");
        await WaitForAsync(3);
    }

    [Fact]
    public async Task ABuildWhoseEndIsNotCertain_IsReleasedAfterTheQuietPeriod()
    {
        TimeSpan quiet = TimeSpan.FromSeconds(1.5);
        using OutputWatcher watcher = Watch(quiet);
        watcher.Hold();
        File.WriteAllText(_library, "library 2, longer");

        watcher.Release(atOnce: false);
        await Task.Delay(quiet / 3);
        Assert.Equal(0, Rebuilt);
        await WaitForAsync(1);
    }

    [Fact]
    public async Task ADeletedOutputFolder_IsWatchedAgain_WhenItIsBack()
    {
        string folder = Path.Combine(_folder, "bin");
        string target = Path.Combine(folder, "App.dll");
        Directory.CreateDirectory(folder);
        File.WriteAllText(target, "app 1");
        using OutputWatcher watcher = new(target, s_quiet);
        watcher.Rebuilt += () => Interlocked.Increment(ref _rebuilt);

        // A clean: the folder goes, and with it what the watcher watched.
        Directory.Delete(folder, recursive: true);
        await StaysAtAsync(0);
        for (int i = 0; i < 100 && Directory.Exists(folder); i++)
        {
            await Task.Delay(50);
        }

        // A build: the folder and its outputs are back, and reported once.
        for (int i = 0; ; i++)
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(target, "app 2, built again");
                break;
            }
            catch (Exception ex) when (i < 100 && ex is IOException or UnauthorizedAccessException)
            {
                // Windows: the deleted folder is there until the watcher let go of it.
                await Task.Delay(50);
            }
        }

        await WaitForAsync(1);

        // And the folder is watched again: a later change is reported too.
        await StaysAtAsync(1);
        File.WriteAllText(Path.Combine(folder, "Library.dll"), "library");
        await WaitForAsync(2);
        await StaysAtAsync(2);
    }

    [Fact]
    public async Task ACleanedFolder_IsNotReported_UntilTheMainOutputIsBack()
    {
        using OutputWatcher watcher = Watch();

        File.Delete(_target);
        File.Delete(_library);
        await StaysAtAsync(0);

        File.WriteAllText(_library, "library 2");
        File.WriteAllText(_target, "app 2");
        await WaitForAsync(1);
        await StaysAtAsync(1);
    }
}
