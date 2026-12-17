// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Runtime.ExceptionServices;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Core.Platform;

/// <summary>
///  The one winforms-nt UI thread of the designer process. It installs the <see cref="DesignPlatform"/> and runs the
///  winforms-nt message loop; all control code runs here, through <see cref="InvokeAsync{T}"/>.
/// </summary>
public sealed class UiThread : IDisposable
{
    private static readonly object s_lock = new();
    private static UiThread? s_current;

    private readonly Thread _thread;
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private SynchronizationContext? _context;
    private ApplicationContext? _application;

    private UiThread()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "winforms-nt UI" };
        _thread.Start();
        _started.Task.GetAwaiter().GetResult();
    }

    /// <summary>The calling thread as the UI thread (<see cref="RunOnCurrentThread"/>).</summary>
    private UiThread(Thread current)
    {
        _thread = current;
    }

    /// <summary>
    ///  Makes the calling thread the process's UI thread and runs its message loop there while <paramref name="work"/>
    ///  runs on the thread pool; returns <paramref name="work"/>'s result once it is done (on macOS AppKit's
    ///  windows, the editor dialogs of the system, can only be made on the process's main thread). Only before
    ///  <see cref="Current"/> was used.
    /// </summary>
    public static int RunOnCurrentThread(Func<Task<int>> work)
    {
        UiThread ui;
        lock (s_lock)
        {
            if (s_current is not null)
            {
                throw new InvalidOperationException("The UI thread of this process already runs.");
            }

            s_current = ui = new UiThread(Thread.CurrentThread);
        }

        // The work starts once the platform is installed, and ends the message loop when it is done.
        Task<int> done = ui._started.Task.ContinueWith(started =>
        {
            started.GetAwaiter().GetResult();
            return Task.Run(work);
        }, TaskScheduler.Default).Unwrap();
        _ = done.ContinueWith(_ => ui.Dispose(), TaskScheduler.Default);
        ui.Run();
        return done.GetAwaiter().GetResult();
    }

    /// <summary>The UI thread of this process, started on first use.</summary>
    public static UiThread Current
    {
        get
        {
            lock (s_lock)
            {
                return s_current ??= new UiThread();
            }
        }
    }

    public DesignPlatform Platform { get; private set; } = null!;

    public bool IsCurrentThread => Thread.CurrentThread == _thread;

    /// <summary>
    ///  An exception escaped user code running on the UI thread (a custom control's painting or event handler). The UI
    ///  thread keeps running; the server reports it.
    /// </summary>
    public event Action<Exception>? UnhandledException;

    /// <summary>Runs <paramref name="func"/> on the UI thread.</summary>
    public Task<T> InvokeAsync<T>(Func<T> func)
    {
        if (IsCurrentThread)
        {
            try
            {
                return Task.FromResult(func());
            }
            catch (Exception ex)
            {
                return Task.FromException<T>(ex);
            }
        }

        TaskCompletionSource<T> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _context!.Post(_ =>
        {
            try
            {
                result.SetResult(func());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        }, null);
        return result.Task;
    }

    /// <summary>
    ///  Queues <paramref name="action"/> for the UI thread, also when called on it: it runs when the thread next
    ///  takes its messages, not inside the caller.
    /// </summary>
    public void Post(Action action) => _context!.Post(_ => action(), null);

    public Task InvokeAsync(Action action) => InvokeAsync<bool>(() =>
    {
        action();
        return true;
    });

    /// <summary>Runs <paramref name="action"/> on the UI thread and waits (for tests and shutdown).</summary>
    public void Invoke(Action action)
    {
        try
        {
            InvokeAsync(action).GetAwaiter().GetResult();
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException!).Throw();
        }
    }

    /// <summary>Processes pending winforms-nt work (layout, painting) now; call on the UI thread.</summary>
    public static void DoEvents()
    {
        for (int i = 0; i < 3; i++)
        {
            Application.DoEvents();
        }
    }

    private void Run()
    {
        try
        {
            Platform = DesignPlatform.Install();

            // Text is drawn and measured as a .NET app does (ApplicationConfiguration.Initialize): UseCompatibleTextRendering
            // is false by default, as the property says, and the grid shows it as such.
            Application.SetCompatibleTextRenderingDefault(false);

            // User code (custom controls) must never end the designer's message loop.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => UnhandledException?.Invoke(e.Exception);
            _context = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(_context);
            _application = new ApplicationContext();
        }
        catch (Exception ex)
        {
            _started.SetException(ex);
            return;
        }

        _started.SetResult();
        Application.Run(_application);
    }

    public void Dispose()
    {
        // The process keeps one UI thread for its lifetime; disposing only ends the message loop.
        if (_application is { } application)
        {
            _context?.Post(_ => application.ExitThread(), null);
        }
    }
}
