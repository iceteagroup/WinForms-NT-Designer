// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Core.Rendering;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  An open document: its root form shown on the design platform, and the pixels of its window. The root can be
///  replaced (project reload) while the document keeps its id, pixels and streamers.
/// </summary>
public sealed class DesignDocument : IDisposable
{
    /// <summary>
    ///  Whether the surface is a form another loop shows (<see cref="Attach"/>: a modal editor's dialog, whatever kind
    ///  of editor showed it): the page gives it a dialog's shape, with nothing of its own around it.
    /// </summary>
    public bool IsDialog { get; private init; }

    /// <summary>
    ///  The size and the window state of a dialog when whoever shows it was last told what moves it, or null
    ///  when it was not told yet: an input that changes either (the dialog's own maximize button) is told again.
    ///  UI thread.
    /// </summary>
    internal (Size Size, FormWindowState State)? ChromeTold { get; set; }

    /// <summary>A maximized dialog's bounds before it was maximized (it is given them back when restored). UI thread.</summary>
    internal Rectangle? RestoreBounds { get; set; }

    /// <summary>
    ///  The size of the design area that shows the document, in CSS pixels (<c>viewport/set</c>), or null before the
    ///  first: what a dialog of the document's page fills when it is maximized.
    /// </summary>
    internal Size? ViewSize { get; set; }

    private DesignDocument(int id, string path, Form form, DesignWindow window, SurfacePixels pixels)
    {
        Id = id;
        Path = path;
        Form = form;
        Window = window;
        Pixels = pixels;
        FrameOrigin = VisibleFrameOrigin(form);
    }

    public int Id { get; }

    public string Path { get; }

    /// <summary>The root form. Touch it on the UI thread only.</summary>
    public Form Form { get; private set; }

    public DesignWindow Window { get; private set; }

    public SurfacePixels Pixels { get; }

    /// <summary>
    ///  What the root came with and goes with: the design container of a document loaded from source (its non-visual
    ///  components), disposed after the root closes. Null for samples and previews.
    /// </summary>
    public IDisposable? Attachment { get; private set; }

    /// <summary>The form opened from source, or null for samples and previews.</summary>
    public DesignerFile? File { get; init; }

    /// <summary>
    ///  Runs a change of the form's text as its session's own edits run (one at a time, refused while read-only, then
    ///  reloaded and told to every view); null for a document with no <see cref="File"/>. For the MCP tools, whose
    ///  writes of source text are no request of the protocol.
    /// </summary>
    public Func<Func<DesignerFile, TextEdit?>, CancellationToken, Task>? Edit { get; set; }

    /// <summary>What loading the root reported (the last load).</summary>
    public IReadOnlyList<Diagnostic> LoadDiagnostics { get; set; } = [];

    /// <summary>Designers that failed and were replaced since the last load (fault isolation).</summary>
    public List<Diagnostic> DesignerFaults { get; } = [];

    /// <summary>
    ///  What the edit that runs has to tell besides its change (a rename that other classes may not follow):
    ///  sent with the edit's diagnostics and kept with <see cref="DesignerFaults"/> until the next load. Written by the
    ///  edit, under the edit gate.
    /// </summary>
    public List<Diagnostic> EditNotices { get; } = [];

    /// <summary>The selection, replaced as a whole: requests set it from their own threads, designers from the UI thread.</summary>
    private sealed record SelectionState(IReadOnlyList<string> Ids, string? Primary);

    private readonly Lock _selectionLock = new();
    private volatile SelectionState _selection = new([], null);

    /// <summary>The selected components' ids (names; the class name for the root), shared by every view of the document.</summary>
    public IReadOnlyList<string> Selection => _selection.Ids;

    /// <summary>The primary selection (the one alignment commands align to), one of <see cref="Selection"/>.</summary>
    public string? PrimarySelection => _selection.Primary;

    /// <summary>The selection and its primary, read together.</summary>
    internal (IReadOnlyList<string> Ids, string? Primary) SelectionNow => _selection is { } now ? (now.Ids, now.Primary) : default;

    /// <summary>
    ///  The selections Escape left, the last on top: Shift+Escape returns to them. Any
    ///  other change of the selection clears it. Guarded by <see cref="_selectionLock"/>.
    /// </summary>
    private readonly Stack<SelectionState> _escapeTrail = new();

    /// <summary>
    ///  Replaces the selection; the primary defaults to the first. Returns whether it changed. A change forgets the
    ///  selections Escape left.
    /// </summary>
    public bool SetSelection(IReadOnlyList<string> ids, string? primary = null) => Select(ids, primary, leave: false);

    /// <summary>Escape: selects <paramref name="parent"/> and remembers the selection left. Returns whether it changed.</summary>
    internal bool SelectParent(string parent) => Select([parent], null, leave: true);

    /// <summary>
    ///  Shift+Escape: selects again what the last Escape left, when every component of it still
    ///  <paramref name="exists"/>. False without a trail, or with one that is out of date (it is then forgotten): the
    ///  selection is unchanged.
    /// </summary>
    internal bool SelectLeft(Func<string, bool> exists)
    {
        lock (_selectionLock)
        {
            if (!_escapeTrail.TryPop(out SelectionState? left))
            {
                return false;
            }

            if (!left.Ids.All(exists))
            {
                _escapeTrail.Clear();
                return false;
            }

            _selection = left;
            return true;
        }
    }

    private bool Select(IReadOnlyList<string> ids, string? primary, bool leave)
    {
        string[] distinct = [.. ids.Distinct(StringComparer.Ordinal)];
        primary = primary is not null && distinct.Contains(primary, StringComparer.Ordinal) ? primary : distinct.FirstOrDefault();
        lock (_selectionLock)
        {
            if (distinct.SequenceEqual(_selection.Ids, StringComparer.Ordinal) && primary == _selection.Primary)
            {
                return false;
            }

            if (leave)
            {
                _escapeTrail.Push(_selection);
            }
            else
            {
                _escapeTrail.Clear();
            }

            _selection = new SelectionState(distinct, primary);
            return true;
        }
    }

    /// <summary>Whether controls whose Visible is false in the source are shown (the toolbar's Visibility).</summary>
    public bool ShowHidden { get; set; } = true;

    /// <summary>Whether the tab order is shown (View > Tab Order; Phase 8.1).</summary>
    public bool ShowTabOrder { get; set; }

    /// <summary>The next tab index a click gives, per container (by name), while the tab order is shown.</summary>
    public Dictionary<string, int> TabOrderNext { get; } = new(StringComparer.Ordinal);

    /// <summary>The grid of drags: its size, and whether moves and resizes snap to it (Snap to Grid; Phase 7.3).</summary>
    public GridSettings Grid { get; set; } = new(8, SnapToGrid: false);

    /// <summary>The grid's dots on the form's containers while Snap to Grid is on. UI thread.</summary>
    internal DesignGridDots GridDots { get; } = new();

    /// <summary>
    ///  Why the document cannot be edited now (<c>document/setReadOnly</c>: a debug session, a file the IDE may not
    ///  edit), or null when it can. While it is set every edit is refused; the host's own text is still taken.
    /// </summary>
    public string? ReadOnlyReason
    {
        get => Volatile.Read(ref _readOnlyReason);
        set => Volatile.Write(ref _readOnlyReason, value);
    }

    private string? _readOnlyReason;

    /// <summary>Whether an editor's dialog is open on the document: nothing else changes it until the dialog has ended.</summary>
    public bool DialogOpen
    {
        get => Volatile.Read(ref _dialogOpen);
        set => Volatile.Write(ref _dialogOpen, value);
    }

    private bool _dialogOpen;

    /// <summary>Whether the client was sent a glyph layer with adorners (an empty one clears it when they are gone).</summary>
    public bool HasAdornerLayer { get; set; }

    /// <summary>
    ///  Whether a glyph layer was kept from the page while it was hidden: the page gets the one of the moment
    ///  when it is shown again, and only then.
    /// </summary>
    public bool AdornerLayerStale { get; set; }

    /// <summary>
    ///  The input adorners last sent to the client (<c>glyphs/update</c>), by the id they were sent with: an adorner
    ///  request names one of them, and an id that is not here is stale. UI thread.
    /// </summary>
    internal Dictionary<string, PublishedAdorner> InputAdorners { get; } = new(StringComparer.Ordinal);

    /// <summary>The design <see cref="InputAdorners"/> belong to: after a reload they are stale until sent again. UI thread.</summary>
    internal Serialization.LoadedDesign? InputAdornersDesign { get; set; }

    /// <summary>
    ///  The popup windows of the form that are streamed as surfaces of their own (a strip's open drop-downs;
    ///  step 10), an owner before what it owns. UI thread.
    /// </summary>
    internal List<PopupSurface> Popups { get; } = [];

    /// <summary>The popups as the client was last told (<c>surface/popups</c>). UI thread.</summary>
    internal IReadOnlyList<Protocol.Messages.SurfacePopup> PopupsSent { get; set; } = [];

    /// <summary>
    ///  The window of an editor surface that took the last press of the pointer, until its release: the editor's own
    ///  or one of its popups. UI thread.
    /// </summary>
    internal DesignWindow? PointerWindow { get; set; }

    /// <summary>
    ///  The press of the pointer was not given to the editor (it fell on a popup the client still showed and the
    ///  server no longer had): the moves and the release that follow it are not given either. UI thread.
    /// </summary>
    internal bool PointerSwallowed { get; set; }

    /// <summary>
    ///  For an editor surface: the part of the page that can show it and what it opens, in design units from the
    ///  window's corner (<c>viewport/set</c>'s <c>visibleArea</c>), or null when the page did not say. UI thread.
    /// </summary>
    internal Rectangle? VisibleArea { get; set; }

    /// <summary>The number of the last change of the popups (<see cref="PopupsSent"/>). UI thread.</summary>
    internal long PopupsVersion { get; set; }

    /// <summary>How many of the last changes of the popups are kept (<see cref="PopupsAt"/>).</summary>
    private const int PopupsRemembered = 64;

    private readonly List<(long Version, IReadOnlyList<Protocol.Messages.SurfacePopup> Popups)> _popupsHistory = [];

    /// <summary>Remembers the popups of the change just numbered (<see cref="PopupsVersion"/>). UI thread.</summary>
    internal void RememberPopups()
    {
        _popupsHistory.Add((PopupsVersion, PopupsSent));
        if (_popupsHistory.Count > PopupsRemembered)
        {
            _popupsHistory.RemoveAt(0);
        }
    }

    /// <summary>
    ///  The popups as they were after the change numbered <paramref name="version"/>: what a page that has
    ///  applied that <c>surface/popups</c> and none after it shows. None before the first change; for a number older
    ///  than what is kept, the oldest kept. UI thread.
    /// </summary>
    internal IReadOnlyList<Protocol.Messages.SurfacePopup> PopupsAt(long version)
    {
        if (version >= PopupsVersion)
        {
            return PopupsSent;
        }

        for (int i = _popupsHistory.Count - 1; i >= 0; i--)
        {
            if (_popupsHistory[i].Version <= version)
            {
                return _popupsHistory[i].Popups;
            }
        }

        return _popupsHistory.Count > 0 && _popupsHistory[0].Version > 1 ? _popupsHistory[0].Popups : [];
    }

    /// <summary>The number of the change of the popups the client was last told. Guarded by the host's announcing gate.</summary>
    internal long PopupsTold { get; set; }

    /// <summary>The project generation whose types the root uses, or 0 when it uses none.</summary>
    public int Generation { get; private set; }

    /// <summary>
    ///  Where the root's visible frame starts in the window: a sizable or fixed form has an invisible resize
    ///  margin outside its border on the left, right and bottom (none on top), as on Windows 10 and 11. The client shows
    ///  the visible frame at the same distance from the design area's corner on both axes, and its rulers count from it.
    /// </summary>
    public DesignPoint FrameOrigin { get; private set; } = new(0, 0);

    /// <summary>The visible frame's corner: the left non-client width less the one visible border pixel; no margin on top. UI thread.</summary>
    private static DesignPoint VisibleFrameOrigin(Form form)
    {
        if (form.FormBorderStyle == FormBorderStyle.None || form.WindowState == FormWindowState.Maximized)
        {
            return new DesignPoint(0, 0);
        }

        int left = form.PointToScreen(Point.Empty).X - form.Location.X;
        return new DesignPoint(Math.Max(0, left - 1), 0);
    }

    /// <summary>The root's bounds in design units (the window, chrome included).</summary>
    public DesignRect RootBounds => new(0, 0, Window.Bounds.Width, Window.Bounds.Height);

    /// <summary>Shows <paramref name="form"/> on the design platform and starts collecting its pixels. UI thread.</summary>
    public static DesignDocument Open(UiThread ui, int id, string path, Form form, Color background, int generation = 0, IDisposable? attachment = null, DesignerFile? file = null, bool interactive = false)
    {
        DesignWindow window = Show(ui, form, interactive);
        DesignDocument document = new(id, path, form, window, new SurfacePixels(window, background)) { Generation = generation, Attachment = attachment, File = file };
        Repaint(form);
        return document;
    }

    /// <summary>
    ///  A document of a form another loop already shows (a modal editor's dialog, Phase 7.3b): its pixels are collected
    ///  from <paramref name="window"/>; the dialog closes itself. UI thread.
    /// </summary>
    public static DesignDocument Attach(int id, string path, Form form, DesignWindow window, Color background)
    {
        // The dialog is shown over the page with nothing of the page's around it: its pixels keep their
        // transparency (the rounded corners of its own border), so what is behind it shows there.
        DesignDocument document = new(id, path, form, window, new SurfacePixels(window, background, opaque: false)) { IsDialog = true };
        Repaint(form);
        return document;
    }

    /// <summary>Replaces the root (same id, pixels and streamers); the old root is closed. UI thread.</summary>
    public void Replace(UiThread ui, Form form, int generation, IDisposable? attachment = null)
    {
        Form old = Form;
        IDisposable? oldAttachment = Attachment;
        DesignWindow window = Show(ui, form);
        window.SetScale(Window.Scale);
        Pixels.Attach(window);
        Form = form;
        Window = window;
        FrameOrigin = VisibleFrameOrigin(form);
        Generation = generation;
        Attachment = attachment;
        Repaint(form);
        Close(old);
        oldAttachment?.Dispose();
    }

    /// <summary>Shows the surface over another design-area color (a new client theme). UI thread.</summary>
    public void SetBackground(Color background)
    {
        Pixels.SetBackground(background);
        Repaint(Form);
    }

    /// <summary>Closes the form. UI thread.</summary>
    public void Dispose()
    {
        Pixels.Dispose();
        Close(Form);
        Attachment?.Dispose();
    }

    private static DesignWindow Show(UiThread ui, Form form, bool interactive = false)
    {
        DesignWindow? window = null;
        void OnCreated(DesignWindow created) => window ??= created;
        ui.Platform.WindowCreated += OnCreated;
        try
        {
            // Headless also inside the loop of an editor's dialog that is a window of the system (EditorScope): a form
            // opened or loaded again meanwhile is never one.
            using IDisposable streamed = ui.Platform.StreamedScope();
            form.Show();

            // Showing activates the form, which focuses its first control: a text box would then blink a caret (a
            // repaint, so a frame, twice a second). Nothing on the surface takes input while designed; the form keeps
            // its active look without a focused control.
            if (!interactive)
            {
                form.ActiveControl = null;
            }
        }
        finally
        {
            ui.Platform.WindowCreated -= OnCreated;
        }

        if (window is null)
        {
            form.Dispose();
            throw new InvalidOperationException("The form did not create a window.");
        }

        return window;
    }

    /// <summary>The first present after subscribing copies the whole surface.</summary>
    private static void Repaint(Form form)
    {
        form.Invalidate(invalidateChildren: true);
        UiThread.DoEvents();
    }

    private static void Close(Form form)
    {
        // A modal editor's dialog closes and is disposed by its own ShowDialog.
        if (form.IsDisposed)
        {
            return;
        }

        form.Close();
        form.Dispose();
        UiThread.DoEvents();
    }
}
