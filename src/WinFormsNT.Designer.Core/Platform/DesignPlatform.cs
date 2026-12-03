// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Platform;
using System.Windows.Forms.Platform.Headless;

namespace WinFormsNT.Designer.Core.Platform;

/// <summary>
///  The winforms-nt platform of the designer process: winforms-nt's headless platform, with every window wrapped in a
///  <see cref="DesignWindow"/> that reports what winforms-nt presents (the surface and its dirty rectangle). Design
///  surfaces never get a screen window; their pixels are streamed to the client. It is a platform backend plugged in
///  through winforms-nt's public <see cref="IPlatform"/> interface: all behavior is the headless platform's.
/// </summary>
public sealed class DesignPlatform : IPlatform
{
    /// <summary>The virtual screen: large, so that no form is constrained by a screen size.</summary>
    public static readonly Size ScreenSize = new(16384, 16384);

    private static readonly object s_lock = new();
    private static DesignPlatform? s_current;
    private readonly List<DesignWindow> _windows = [];

    private DesignPlatform()
    {
        Headless = new HeadlessPlatform(ScreenSize);
    }

    /// <summary>The wrapped headless platform.</summary>
    public HeadlessPlatform Headless { get; }

    /// <summary>Raised on the UI thread when a window is created.</summary>
    public event Action<DesignWindow>? WindowCreated;

    /// <summary>
    ///  Raised on the UI thread when a popup window (a menu, a combo box's list) or a tooltip was shown, hidden or
    ///  disposed: what is open over a streamed surface changed, whoever caused it (a tooltip is shown and
    ///  hidden by its timers).
    /// </summary>
    public event Action<DesignWindow>? PopupVisibilityChanged;

    internal void OnVisibilityChanged(DesignWindow window)
    {
        // A popup, a dialog shown over a streamed editor dialog, or a tooltip: streamed over that window.
        if (window.IsOverlay || window.Options.Kind == PlatformWindowKind.Tooltip)
        {
            PopupVisibilityChanged?.Invoke(window);
        }
    }

    /// <summary>Installs the design platform for this process (once) and returns it.</summary>
    /// <exception cref="InvalidOperationException">Another winforms-nt platform was already installed.</exception>
    public static DesignPlatform Install()
    {
        lock (s_lock)
        {
            if (s_current is null)
            {
                DesignPlatform platform = new();
                Application.SetPlatform(platform);
                // A design surface never animates: forms and menus open at once (no theme animations), and the
                // animations of controls jump to their end, so an idle surface sends no frames.
                System.Windows.Forms.Animation.AnimationSettings.ThemeAnimationsEnabled = false;
                System.Windows.Forms.Animation.AnimationSettings.ReduceMotion = true;
                s_current = platform;
            }

            return s_current;
        }
    }

    public IReadOnlyList<DesignWindow> Windows
    {
        get
        {
            lock (_windows)
            {
                return [.. _windows];
            }
        }
    }

    public string Name => "Design";

    // ---- Native editor dialogs ----------------------------------------------------------------------------
    //
    // The design surface is always headless: its pixels are streamed to the client. An editor's dialog (the Font dialog,
    // the collection editors...) is a winforms-nt form that the editor shows itself; with native dialogs on, it gets a
    // real window of the operating system instead, from winforms-nt's own backend of that system (Win32 on Windows,
    // AppKit on macOS, X11 on Linux and FreeBSD), and so do the popups its controls open (a combo box's list). The
    // designer has no native code of its own: the backend is winforms-nt's, loaded by name as winforms-nt loads it.

    private IPlatform? _native;
    private bool _nativeTried;
    private int _nativeScope;
    // Weak: winforms-nt disposes a closed window without telling its sink, and a closed window must not be kept.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IPlatformWindow, object> _nativeWindows = [];

    /// <summary>
    ///  Whether editor dialogs open as windows of the operating system. Off by default (a dialog is streamed
    ///  as a surface): the server turns it on when the host says it runs on the user's desktop.
    /// </summary>
    public bool NativeDialogs { get; set; }

    /// <summary>
    ///  Whether a dialog an editor shows now gets a window of the system (native dialogs on, and a backend that starts).
    ///  UI thread: the backend is created on first use.
    /// </summary>
    public bool OpensNativeDialogs => NativeDialogs && EnsureNative() is not null;

    /// <summary>The native backend once created (on the first native dialog); null before, or where none starts.</summary>
    public IPlatform? Native => _native;

    /// <summary>Why no native backend could be created (null while none was tried, or when one runs).</summary>
    public string? NativeUnavailableReason { get; private set; }

    /// <summary>Raised on the UI thread when a top-level window was created on the native backend (not its popups).</summary>
    public event Action<IPlatformWindow>? NativeWindowCreated;

    /// <summary>Whether <paramref name="window"/> is a window of the native backend.</summary>
    public bool IsNative(IPlatformWindow? window)
    {
        if (window is null)
        {
            return false;
        }

        return _nativeWindows.TryGetValue(window, out _);
    }

    /// <summary>
    ///  While the returned scope is open (an editor's <c>EditValue</c>), forms the editor shows get a native window when
    ///  <see cref="NativeDialogs"/> is on and a backend starts. UI thread.
    /// </summary>
    public IDisposable EditorScope()
    {
        _nativeScope++;
        return new Scope(() => _nativeScope--);
    }

    /// <summary>
    ///  Inside an <see cref="EditorScope"/>, windows the designer creates itself (a drop-down's frame, which is streamed
    ///  under its row of the grid) stay headless while the returned scope is open. UI thread.
    /// </summary>
    public IDisposable StreamedScope()
    {
        int saved = _nativeScope;
        _nativeScope = 0;
        return new Scope(() => _nativeScope = saved);
    }

    private sealed class Scope(Action end) : IDisposable
    {
        private Action? _end = end;

        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }

    private bool RoutesToNative(PlatformWindowOptions options)
    {
        // A popup or an owned window of a native window (a combo box's list in a native dialog) is native too.
        if (IsNative(options.Owner))
        {
            return true;
        }

        return NativeDialogs && _nativeScope > 0 && options.Kind is PlatformWindowKind.Normal or PlatformWindowKind.Owned;
    }

    /// <summary>
    ///  The native backend of this operating system, created once on the UI thread (it makes a hidden window of the
    ///  thread). The variable WINFORMS_NT_PLATFORM names another ("win32", "mac", "x11", "sdl"), as for winforms-nt.
    /// </summary>
    private IPlatform? EnsureNative()
    {
        if (_nativeTried)
        {
            return _native;
        }

        _nativeTried = true;
        string? requested = Environment.GetEnvironmentVariable("WINFORMS_NT_PLATFORM")?.Trim().ToLowerInvariant();
        (string Assembly, string Type)? backend = requested switch
        {
            "win32" => ("System.Windows.Forms.Win32", "System.Windows.Forms.Platform.Win32.Win32Platform"),
            "mac" => ("System.Windows.Forms.Mac", "System.Windows.Forms.Platform.Mac.MacPlatform"),
            "x11" => ("System.Windows.Forms.X11", "System.Windows.Forms.Platform.X11.X11Platform"),
            "sdl" => ("System.Windows.Forms.Sdl", "System.Windows.Forms.Platform.Sdl.SdlPlatform"),
            _ when OperatingSystem.IsWindows() => ("System.Windows.Forms.Win32", "System.Windows.Forms.Platform.Win32.Win32Platform"),
            _ when OperatingSystem.IsMacOS() => ("System.Windows.Forms.Mac", "System.Windows.Forms.Platform.Mac.MacPlatform"),
            _ when (OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD()) && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
                => ("System.Windows.Forms.X11", "System.Windows.Forms.Platform.X11.X11Platform"),
            _ => null,
        };

        if (backend is not { } b)
        {
            NativeUnavailableReason = "No native backend for this system (on Linux, DISPLAY is not set).";
            return null;
        }

        try
        {
            Type type = System.Reflection.Assembly.Load(new System.Reflection.AssemblyName(b.Assembly)).GetType(b.Type, throwOnError: true)!;
            _native = (IPlatform)Activator.CreateInstance(type)!;
            NativeUnavailableReason = null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            NativeUnavailableReason = $"{b.Assembly} did not start: {ex.GetBaseException().Message}";
        }

        return _native;
    }

    private IPlatformWindow CreateNativeWindow(IPlatform native, PlatformWindowOptions options, IPlatformWindowSink sink)
    {
        bool topLevel = !IsNative(options.Owner);
        // A dialog shown over the designed form names that form's (headless) window as its owner: a window of another
        // platform, which the native backend cannot own a window by. It is shown without one (the IDE's window
        // as owner is a later step).
        PlatformWindowOptions nativeOptions = topLevel
            ? new()
            {
                Kind = options.Kind == PlatformWindowKind.Owned ? PlatformWindowKind.Normal : options.Kind,
                Bounds = options.Bounds,
                Title = options.Title,
                Owner = null,
                // macOS and Linux: kept above the IDE. An IDE there blocks its own window, and on X11 makes it
                // the dialog's owner, but macOS has no owner across processes; Windows' IDEs own it.
                TopMost = options.TopMost || !OperatingSystem.IsWindows(),
                ShowInTaskbar = options.ShowInTaskbar,
                Resizable = options.Resizable,
                MinimumSize = options.MinimumSize,
                MaximumSize = options.MaximumSize,
                Transparent = options.Transparent,
            }
            : options;

        IPlatformWindow window = native.CreateWindow(nativeOptions, new NativeSink(this, sink));
        _nativeWindows.AddOrUpdate(window, this);
        if (topLevel)
        {
            NativeWindowCreated?.Invoke(window);
        }

        return window;
    }

    /// <summary>
    ///  The sink of a native window: winforms-nt's own, unchanged. It exists so that the platform's queries (the
    ///  modifier keys, the mouse buttons, the cursor) answer from the native backend while a native window has input.
    /// </summary>
    private sealed class NativeSink(DesignPlatform platform, IPlatformWindowSink inner) : IPlatformWindowSink
    {
        private T Input<T>(Func<T> handle)
        {
            platform._nativeInput++;
            try
            {
                return handle();
            }
            finally
            {
                platform._nativeInput--;
            }
        }

        private void Input(Action handle) => Input(() =>
        {
            handle();
            return true;
        });

        public void OnMouseMove(Point location) => Input(() => inner.OnMouseMove(location));

        public void OnMouseDown(Point location, MouseButtons button, int clicks) => Input(() => inner.OnMouseDown(location, button, clicks));

        public void OnMouseUp(Point location, MouseButtons button) => Input(() => inner.OnMouseUp(location, button));

        public void OnMouseWheel(Point location, int deltaX, int deltaY) => Input(() => inner.OnMouseWheel(location, deltaX, deltaY));

        public void OnMouseLeave() => Input(inner.OnMouseLeave);

        public void OnKeyDown(Keys keyData, bool repeat) => Input(() => inner.OnKeyDown(keyData, repeat));

        public void OnKeyUp(Keys keyData) => Input(() => inner.OnKeyUp(keyData));

        public void OnTextInput(string text) => Input(() => inner.OnTextInput(text));

        public void OnTextComposition(string text, int cursor, int selectionLength) => Input(() => inner.OnTextComposition(text, cursor, selectionLength));

        public void OnBoundsChanged(Rectangle bounds) => inner.OnBoundsChanged(bounds);

        public void OnWindowStateChanged(FormWindowState state) => inner.OnWindowStateChanged(state);

        public void OnActivated(bool active) => inner.OnActivated(active);

        public bool OnCloseRequested() => Input(inner.OnCloseRequested);

        public void OnExposed() => inner.OnExposed();

        public void OnScaleChanged(float scale) => inner.OnScaleChanged(scale);

        public PlatformHitTest HitTest(Point location) => inner.HitTest(location);

        public void OnFilesDropped(Point location, string[] files) => Input(() => inner.OnFilesDropped(location, files));
    }

    // The depth of native input being handled (UI thread): the platform's queries answer from the native backend.
    private int _nativeInput;

    // Whether the queries of input state and screens are the native backend's: while a native window's input is
    // handled, and while an editor that may show a native dialog runs (its placement asks for the screens).
    private bool AnswersNatively => _native is not null && (_nativeInput > 0 || (NativeDialogs && _nativeScope > 0) || HasVisibleNativeWindow());

    private bool HasVisibleNativeWindow()
    {
        foreach ((IPlatformWindow window, object _) in _nativeWindows)
        {
            if (window.Visible)
            {
                return true;
            }
        }

        return false;
    }

    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowSink sink)
    {
        if (RoutesToNative(options) && EnsureNative() is { } native)
        {
            return CreateNativeWindow(native, options, sink);
        }

        DesignWindow window = new(this, (HeadlessWindow)Headless.CreateWindow(options, sink), options, sink);
        lock (_windows)
        {
            _windows.Add(window);
        }

        WindowCreated?.Invoke(window);
        return window;
    }

    internal void Remove(DesignWindow window)
    {
        lock (_windows)
        {
            _windows.Remove(window);
        }
    }

    /// <summary>The longest wait on the native backend before the headless queue is looked at again.</summary>
    private static readonly TimeSpan NativeWaitSlice = TimeSpan.FromMilliseconds(50);

    /// <summary>
    ///  Runs the events of the thread. Without a native backend: the headless platform's, as always. With one:
    ///  the headless queue is drained, the native backend waits for its messages (the OS's input, its timers, a
    ///  <see cref="Wakeup"/>) and dispatches them, and the headless queue is drained again. Work posted to the UI thread
    ///  wakes both (<see cref="Wakeup"/>); the wait is cut into slices so that an event queued on the headless platform
    ///  without a wake-up still runs soon.
    /// </summary>
    public void ProcessEvents(TimeSpan? timeout)
    {
        if (_native is not { } native)
        {
            Headless.ProcessEvents(timeout);
            return;
        }

        Headless.ProcessEvents(TimeSpan.Zero);
        native.ProcessEvents(timeout is { } t && t < NativeWaitSlice ? t : NativeWaitSlice);
        Headless.ProcessEvents(TimeSpan.Zero);
    }

    public void Wakeup()
    {
        Headless.Wakeup();
        _native?.Wakeup();
    }

    /// <summary>
    ///  The part of the screen an editor surface's page can show, in screen coordinates, and the surface it
    ///  is of; null when nothing limits the screen. While it is set the screen reports it as its working area, so
    ///  winforms-nt places what the editor opens (a combo box's list, a calendar, a menu, a tooltip) as on a screen
    ///  of that size: with no room below, upwards. The screen's bounds stay. UI thread.
    /// </summary>
    public Rectangle? WorkingArea { get; private set; }

    /// <summary>What <see cref="WorkingArea"/> is of (an editor's document), or null.</summary>
    public object? WorkingAreaOwner { get; private set; }

    /// <summary>Sets or clears (<paramref name="area"/> null) the working area for <paramref name="owner"/>. UI thread.</summary>
    public void SetWorkingArea(object? owner, Rectangle? area)
    {
        WorkingArea = area is { Width: > 0, Height: > 0 } ? area : null;
        WorkingAreaOwner = WorkingArea is null ? null : owner;
    }

    /// <summary>
    ///  The screens: the large virtual screen of the design surface (so that no designed form is constrained by a
    ///  screen), or the real ones while a native dialog is placed or used, so that it opens on a real screen.
    ///  On the virtual screen, the working area of a streamed editor's page while one is set (<see cref="WorkingArea"/>).
    /// </summary>
    public IReadOnlyList<PlatformScreen> GetScreens()
    {
        if (AnswersNatively)
        {
            return _native!.GetScreens();
        }

        IReadOnlyList<PlatformScreen> screens = Headless.GetScreens();
        return WorkingArea is { } area && screens.Count > 0 ? [screens[0] with { WorkingArea = area }, .. screens.Skip(1)] : screens;
    }

    public Point GetCursorPosition() => AnswersNatively ? _native!.GetCursorPosition() : Headless.GetCursorPosition();

    public MouseButtons GetMouseButtons() => AnswersNatively ? _native!.GetMouseButtons() : Headless.GetMouseButtons();

    /// <summary>
    ///  The modifier keys held with the pointer event being run on an editor surface: the headless platform
    ///  knows only the keys of its own key events, and a Ctrl or Shift click must be one to the control clicked.
    ///  Set and cleared around the event, on the UI thread.
    /// </summary>
    public Keys HeldModifiers { get; set; }

    public Keys GetModifierKeys() => (AnswersNatively ? _native!.GetModifierKeys() : Headless.GetModifierKeys()) | HeldModifiers;

    public bool IsKeyLocked(Keys key) => AnswersNatively ? _native!.IsKeyLocked(key) : Headless.IsKeyLocked(key);

    public IPlatformClipboard Clipboard => Headless.Clipboard;

    public PlatformMetrics Metrics => Headless.Metrics;

    public void Beep()
    {
    }

    public void Dispose()
    {
        _native?.Dispose();
        Headless.Dispose();
    }
}

/// <summary>Called on the UI thread when winforms-nt presents a window: <paramref name="dirty"/> is in device pixels.</summary>
public delegate void PresentedHandler(DesignWindow window, Bitmap surface, Rectangle dirty);

/// <summary>A headless window that reports its presents (see <see cref="DesignPlatform"/>).</summary>
public sealed class DesignWindow : IPlatformWindow
{
    private readonly DesignPlatform _platform;

    private readonly IPlatformWindowSink _sink;

    internal DesignWindow(DesignPlatform platform, HeadlessWindow inner, PlatformWindowOptions options, IPlatformWindowSink sink)
    {
        _platform = platform;
        Inner = inner;
        Options = options;
        _sink = sink;
    }

    /// <summary>
    ///  Which part of the window a point of its surface is in, as winforms-nt answers a platform that moves and resizes
    ///  its windows (the caption of a form that draws its own, its border): the headless platform never asks. UI thread.
    /// </summary>
    public PlatformHitTest HitTest(Point location) => _sink.HitTest(location);

    /// <summary>
    ///  Gives the window other bounds and tells winforms-nt, as a window manager does that resized it (a window
    ///  maximized or restored: the headless platform keeps the state it is given and changes no bounds). UI thread.
    /// </summary>
    public void Resize(Rectangle bounds)
    {
        Inner.Bounds = bounds;
        _sink.OnBoundsChanged(bounds);
    }

    public HeadlessWindow Inner { get; }

    public PlatformWindowOptions Options { get; }

    /// <summary>
    ///  An editor's dialog streamed as a surface (set when it is attached): a dialog it shows (the Open dialog of an
    ///  image editor's Import...) is streamed over it, as its popups are.
    /// </summary>
    public bool HostsDialogs { get; set; }

    /// <summary>
    ///  Streamed over the window it hangs from: a popup, or a dialog owned by a streamed editor dialog (or by such a
    ///  dialog). A dialog owned by a designed form is not (it is an editor's own surface).
    /// </summary>
    public bool IsOverlay => Options.Kind == PlatformWindowKind.Popup
        || (Options.Kind == PlatformWindowKind.Owned && Options.Owner is DesignWindow owner && (owner.HostsDialogs || (owner.Options.Kind == PlatformWindowKind.Owned && owner.IsOverlay)));

    /// <summary>Raised on the UI thread after each present.</summary>
    public event PresentedHandler? Presented;

    public Rectangle Bounds
    {
        get => Inner.Bounds;
        set => Inner.Bounds = value;
    }

    public float Scale => Inner.Scale;

    /// <summary>Renders the window at <paramref name="scale"/> device pixels per design unit (layout is unchanged).</summary>
    public void SetScale(float scale)
    {
        if (scale != Inner.Scale)
        {
            Inner.SetScale(scale);
        }
    }

    public string Title
    {
        get => Inner.Title;
        set => Inner.Title = value;
    }

    public bool Visible => Inner.Visible;

    public FormWindowState WindowState
    {
        get => Inner.WindowState;
        set => Inner.WindowState = value;
    }

    public bool TopMost
    {
        get => Inner.TopMost;
        set => Inner.TopMost = value;
    }

    public double Opacity
    {
        get => Inner.Opacity;
        set => Inner.Opacity = value;
    }

    public Size MinimumSize
    {
        get => Inner.MinimumSize;
        set => Inner.MinimumSize = value;
    }

    public Size MaximumSize
    {
        get => Inner.MaximumSize;
        set => Inner.MaximumSize = value;
    }

    public void Show(bool activate)
    {
        bool shown = Inner.Visible;
        Inner.Show(activate);
        if (!shown)
        {
            _platform.OnVisibilityChanged(this);
        }
    }

    public void Hide()
    {
        bool shown = Inner.Visible;
        Inner.Hide();
        if (shown)
        {
            _platform.OnVisibilityChanged(this);
        }
    }

    public void Activate() => Inner.Activate();

    public void Present(Bitmap surface, Rectangle dirty)
    {
        Inner.Present(surface, dirty);
        Presented?.Invoke(this, surface, dirty);
    }

    public void SetIcon(Bitmap? icon) => Inner.SetIcon(icon);

    public void SetCursor(PlatformCursorShape shape, Bitmap? custom = null, Point hotSpot = default) => Inner.SetCursor(shape, custom, hotSpot);

    public void SetMouseCapture(bool capture) => Inner.SetMouseCapture(capture);

    public void StartTextInput(Rectangle caret) => Inner.StartTextInput(caret);

    public void StopTextInput() => Inner.StopTextInput();

    public void SetTextEditing(bool editing, Rectangle caret) => Inner.SetTextEditing(editing, caret);

    public void SetTextInputOptions(PlatformTextInputOptions options) => ((IPlatformWindow)Inner).SetTextInputOptions(options);

    public void Dispose()
    {
        bool shown = Inner.Visible;
        _platform.Remove(this);
        Inner.Dispose();
        if (shown)
        {
            _platform.OnVisibilityChanged(this);
        }
    }
}
