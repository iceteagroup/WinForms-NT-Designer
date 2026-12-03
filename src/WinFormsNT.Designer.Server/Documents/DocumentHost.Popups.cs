// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms.Platform;
using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Core.Rendering;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Server.Rpc;
using WinFormsNT.Designer.Server.Streaming;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  A popup window of a designed form or of an editor surface (a streamed dialog's open list), streamed as a
///  surface of its own (<c>surface/popups</c>): the window, its pixels (transparent where the window is: a menu's
///  rounded corners show what is under them), the id its frames carry, and the stream to the session that shows its
///  document once the client was told of it.
/// </summary>
internal sealed class PopupSurface(int id, DesignWindow window, SurfacePixels pixels) : IDisposable
{
    public int Id => id;

    public DesignWindow Window { get; private set; } = window;

    /// <summary>The window's bounds when the host last looked (a window that is gone no longer says them).</summary>
    public Rectangle Bounds { get; set; } = window.Bounds;

    /// <summary>
    ///  The surface goes on with another window: after a reload the new design shows the same menu at the same place,
    ///  and the client keeps its canvas and its stream (no blink). The next frame replaces every pixel. UI thread.
    /// </summary>
    public void Rebind(DesignWindow next)
    {
        Window = next;
        pixels.Attach(next);
        pixels.TakeSurface();
    }

    public SurfacePixels Pixels => pixels;

    /// <summary>The stream of its frames: started after the client was told of the surface (it ignores frames of an id it does not know).</summary>
    public FrameStreamer? Streamer { get; set; }

    /// <summary>The popup is gone: no stream is started for it any more.</summary>
    public bool Ended { get; private set; }

    public void Dispose()
    {
        Ended = true;
        Streamer?.Dispose();
        pixels.Dispose();
    }
}

/// <summary>
///  Popup surfaces: a window a designed component shows while designing (a strip's
///  drop-down, opened by its designer for the selection) is a popup window of the design platform owned by the
///  form's window, or by another popup of it. The host finds such windows each time it tells the client about the
///  selection, streams each with an id of its own, and announces their places on the surface (<c>surface/popups</c>).
///  A popup takes no input: the client's presses go to <c>selection/hitTest</c>, which looks into the open
///  drop-downs first (<see cref="DesignGeometry.HitTest"/>). What is open is view state: nothing is written.
///  <para>
///  An editor surface (a streamed dialog, a drop-down editor) has popups the same way: the list of a combo
///  box, a date picker's calendar, a menu. They are found after each input the editor takes, announced with the
///  editor's id and streamed to whoever shows the editor. These do take input: a pointer event of the editor goes to
///  the popup under it (<see cref="PointerTarget"/>), and winforms-nt closes them as it does at run time (an item
///  chosen, Escape, a press elsewhere).
///  </para>
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>
    ///  Most device pixels of one popup (8 million, 32 MB a bitmap): a long menu at 800% on a dense screen is rendered
    ///  at a smaller scale and stretched by the client, as the form's size is limited at a zoom.
    /// </summary>
    internal const long MaxPopupPixels = 8_000_000;

    /// <summary>The scale a popup of <paramref name="size"/> (design units) is rendered at when its form is at <paramref name="scale"/>: that scale, or less where its bitmap would pass the limits.</summary>
    internal static float PopupScale(Size size, float scale)
    {
        double side = Math.Max(1, Math.Max(size.Width, size.Height) * (double)scale);
        double pixels = Math.Max(1, (double)size.Width * size.Height * scale * scale);
        double limit = Math.Min(MaxSurfaceSide / side, Math.Sqrt(MaxPopupPixels / pixels));
        return limit >= 1 ? scale : (float)(scale * limit);
    }

    /// <summary>A popup's stream sends the whole surface: its viewport is larger than any.</summary>
    private static readonly Rectangle s_wholeSurface = new(0, 0, MaxSurfaceSide, MaxSurfaceSide);

    /// <summary>The popup surfaces streamed to this session, by the id of their frames (guarded by <c>_open</c>).</summary>
    private readonly Dictionary<int, PopupSurface> _popups = [];

    /// <summary>The session that shows an editor this session holds, when it is another one (a tool window's; guarded by <c>_open</c>).</summary>
    private readonly Dictionary<int, RpcSession> _viewers = [];

    /// <summary>
    ///  What <see cref="SyncPopups"/> found changed: the popups to announce, the new ones to stream, the ones that are
    ///  gone, and the change's number among its document's (a later change's list replaces an earlier one's).
    /// </summary>
    private sealed record PopupChange(IReadOnlyList<SurfacePopup> Announced, IReadOnlyList<PopupSurface> Added, IReadOnlyList<PopupSurface> Removed, long Version = 0);

    /// <summary>Changes of the popups are announced one at a time, so that the client is never left with an older list than the last.</summary>
    private readonly SemaphoreSlim _popupsGate = new(1, 1);

    /// <summary>A look at the editors' popups is queued on the UI thread (a popup window was shown or hidden). UI thread.</summary>
    private bool _popupsLookQueued;

    /// <summary>Inputs of editor surfaces being run on the UI thread: each looks at the popups itself when it has run. UI thread.</summary>
    private int _editorInputs;

    /// <summary>
    ///  A look at the editors' popups was due while an input ran and was left to it. The input looks at its own
    ///  editor only, so the look is made up for when no input runs any more (another editor of this session, shown
    ///  in a tool window, may have lost a list to the same press). UI thread.
    /// </summary>
    private bool _popupsLookSkipped;

    /// <summary>An input of an editor surface no longer runs (it returned, or a loop inside it took over): a look that was left to it is made now. UI thread.</summary>
    private void EditorInputEnded()
    {
        if (--_editorInputs == 0 && _popupsLookSkipped)
        {
            _popupsLookSkipped = false;
            QueuePopupsLook();
        }
    }

    /// <summary>
    ///  The visible popup windows of a document's form, an owner before what it owns (a menu before its sub-menu): the
    ///  platform's windows of kind popup whose chain of owners, popups all, ends at the form's window. With
    ///  <paramref name="tooltips"/>, the tooltips that hang from the form's window or from one of those popups too
    ///  (an editor surface's): they are shown, and take no input.
    /// </summary>
    internal static List<DesignWindow> PopupWindows(IReadOnlyList<DesignWindow> windows, DesignWindow root, bool tooltips = false)
    {
        static int Depth(DesignWindow window, DesignWindow root)
        {
            int depth = 0;
            for (IPlatformWindow? owner = window.Options.Owner; owner is not null && depth < 32; owner = (owner as DesignWindow)?.Options.Owner)
            {
                depth++;
                if (ReferenceEquals(owner, root))
                {
                    return depth;
                }

                // Only popups and dialogs hang from the root's window here: a popup of a dialog the form owns (an
                // editor's) is the dialog's.
                if (owner is not DesignWindow { Options.Kind: PlatformWindowKind.Popup or PlatformWindowKind.Owned })
                {
                    break;
                }
            }

            return -1;
        }

        // A dialog shown over the root (the Open dialog of an editor's Import...) is streamed as its popups are.
        return [.. windows.Where(w => (w.IsOverlay || (tooltips && w.Options.Kind == PlatformWindowKind.Tooltip)) && w.Visible)
            .Select(w => (Window: w, Depth: Depth(w, root))).Where(w => w.Depth > 0).OrderBy(w => w.Depth).Select(w => w.Window)];
    }

    /// <summary>
    ///  Brings a document's popup surfaces up to the popup windows its form has now, rendered at the form's scale;
    ///  null when nothing changed (the same windows at the same places). UI thread.
    /// </summary>
    /// <param name="tooltips">An editor surface: the tooltips of its controls are surfaces too.</param>
    private PopupChange? SyncPopups(DesignDocument document, bool tooltips = false)
    {
        List<DesignWindow> open = PopupWindows(_ui.Platform.Windows, document.Window, tooltips);
        if (open.Count == 0 && document.Popups.Count == 0)
        {
            return null;
        }

        List<PopupSurface> removed = [.. document.Popups.Where(p => !open.Contains(p.Window))];
        List<PopupSurface> added = [];
        List<PopupSurface> now = [];
        float scale = document.Window.Scale;
        foreach (DesignWindow window in open)
        {
            // Rendered at the form's scale (or the largest its size allows). Nothing is pumped here: a window just
            // shown or scaled is presented when the UI thread is next idle, and its stream sends that frame then;
            // running the message loop inside this notification would let other requests' work in between.
            float wanted = PopupScale(window.Bounds.Size, scale);
            if (window.Scale != wanted)
            {
                window.SetScale(wanted);
            }

            PopupSurface? popup = document.Popups.Find(p => p.Window == window);
            if (popup is null && removed.Find(r => r.Bounds == window.Bounds) is { } previous)
            {
                // The window of a popup that is gone, at the same place (the design was loaded again): the same surface.
                removed.Remove(previous);
                previous.Rebind(window);
                popup = previous;
            }

            if (popup is null)
            {
                popup = new PopupSurface(_registry.NextId(), window, new SurfacePixels(window, document.Pixels.Background, opaque: false));

                // A window that was presented before its pixels were followed (it was shown in the designer's call).
                popup.Pixels.TakeSurface();
                added.Add(popup);
            }

            popup.Bounds = window.Bounds;
            now.Add(popup);
        }

        document.Popups.Clear();
        document.Popups.AddRange(now);
        Point origin = document.Form.Location;
        List<SurfacePopup> announced = [.. now.Select(p => new SurfacePopup(p.Id, new DesignRect(p.Window.Bounds.X - origin.X, p.Window.Bounds.Y - origin.Y, p.Window.Bounds.Width, p.Window.Bounds.Height))
        {
            Tooltip = p.Window.Options.Kind == PlatformWindowKind.Tooltip ? true : null,
        })];
        if (added.Count == 0 && removed.Count == 0 && announced.SequenceEqual(document.PopupsSent))
        {
            return null;
        }

        document.PopupsSent = announced;
        PopupChange change = new(announced, added, removed, ++document.PopupsVersion);
        document.RememberPopups();
        return change;
    }

    /// <summary>
    ///  A popup window of the platform was shown, hidden or disposed. winforms-nt's popups are the process's:
    ///  a list of one editor is closed by a press in another editor or another session's, by code or by a timer, and
    ///  no input of its own editor says so. The editors this session holds are looked at when the UI thread next takes
    ///  its messages, unless an input of an editor is running, which looks itself when it has run. UI thread.
    /// </summary>
    private void OnPopupVisibilityChanged(DesignWindow window) => QueuePopupsLook();

    private void QueuePopupsLook()
    {
        if (_popupsLookQueued)
        {
            return;
        }

        _popupsLookQueued = true;
        _ui.Post(() =>
        {
            _popupsLookQueued = false;
            if (_editorInputs > 0)
            {
                // Left to the input that runs; made up for when it has ended (EditorInputEnded).
                _popupsLookSkipped = true;
                return;
            }

            DesignDocument[] editors;
            lock (_open)
            {
                editors = [.. _editors.Keys.Select(id => _open.TryGetValue(id, out var entry) ? entry.Document : null).OfType<DesignDocument>()];
            }

            foreach (DesignDocument editor in editors)
            {
                // Those that are gone are still on the client's screen until it has applied this change: a press says
                // which change the page had applied (PointerInputParams.PopupsVersion).
                if (SyncEditorPopups(editor) is { } change)
                {
                    _ = AnnounceQuietlyAsync(editor, change);
                }
            }
        });
    }

    /// <summary>Announces a change nobody waits for; a failure (the session ended meanwhile) is logged.</summary>
    private async Task AnnounceQuietlyAsync(DesignDocument document, PopupChange change)
    {
        try
        {
            await AnnouncePopupsAsync(document, change).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug(ex, "The popups of document {DocumentId} could not be announced.", document.Id);
        }
    }

    /// <summary>
    ///  Tells the client of a document's popups, ends the streams of those that are gone and starts the new ones' (after
    ///  the client knows their ids). An editor shown in another session (a tool window's) has its popups there.
    /// </summary>
    private async Task AnnouncePopupsAsync(DesignDocument document, PopupChange change)
    {
        // The gate is held while the notification is sent: the order in which two changes reach the client is the
        // point of it, and only the send itself settles that order. A client that does not read holds up this
        // session's later popup announcements, as it holds up everything else sent to it; nothing else waits here
        // (not the UI thread, not another session's host).
        await _popupsGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await AnnounceInTurnAsync(document, change).ConfigureAwait(false);
        }
        finally
        {
            _popupsGate.Release();
        }
    }

    private async Task AnnounceInTurnAsync(DesignDocument document, PopupChange change)
    {
        EndPopups(change.Removed);
        RpcSession target;
        lock (_open)
        {
            target = _viewers.GetValueOrDefault(document.Id, _session);
        }

        // Read once: the session may end at any moment.
        IRpcPeer? peer = target.Peer;
        bool told = peer is not null;
        if (told && change.Version > document.PopupsTold)
        {
            // A change found later and announced earlier has told the client more already: its list stands.
            document.PopupsTold = change.Version;
            try
            {
                await target.NotifyAsync(RpcMethods.SurfacePopups, new SurfacePopupsParams(document.Id, change.Announced) { Version = (int)change.Version }, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogDebug(ex, "The session that shows document {DocumentId} did not take its popups.", document.Id);
                told = false;
            }
        }

        if (!told)
        {
            // The session that showed the document is gone: nothing of its popups is streamed or kept, so that a
            // session that shows it later starts from none.
            EndPopups(change.Added);
            await ClosePopupsAsync(document).ConfigureAwait(false);
            return;
        }

        foreach (PopupSurface popup in change.Added)
        {
            // Gone already (a later change of the selection closed it while this one was being announced), or its
            // document was closed meanwhile (an editor ended by the click that was being handled). Disposed outside
            // the lock.
            bool gone;
            lock (_open)
            {
                gone = popup.Ended || !_open.ContainsKey(document.Id);
                if (!gone)
                {
                    FrameStreamer streamer = new((uint)popup.Id, popup.Pixels, peer!, _options.FrameCompression, _logger, target.Page);
                    streamer.Acknowledged += t => FrameAcknowledged?.Invoke(t);
                    popup.Streamer = streamer;
                    _popups[popup.Id] = popup;
                    if (target != _session)
                    {
                        // Its frames are acknowledged by the session that shows it.
                        _registry.AddEditorView(popup.Id, _session, target, streamer.Acknowledge);
                    }

                    streamer.SetViewport(s_wholeSurface);
                }
            }

            if (gone)
            {
                popup.Dispose();
            }
        }
    }

    /// <summary>
    ///  Makes the screen's working area the part of its page that can show <paramref name="editor"/>: what
    ///  the editor opens from here on (the list of a combo box, a calendar, a menu, a tooltip) is placed by
    ///  winforms-nt as on a screen of that size, so a list with no room below opens upwards, as at run time near the
    ///  screen's lower edge. Called when the page says the area and before each input of the editor; it stays until
    ///  another editor takes input or this one closes (a tooltip is placed by a timer, after the input). An editor
    ///  whose page said no area leaves the screen unlimited. UI thread.
    /// </summary>
    private void UseVisibleArea(DesignDocument editor)
    {
        Rectangle? area = editor.VisibleArea is { } visible
            ? new Rectangle(editor.Window.Bounds.X + visible.X, editor.Window.Bounds.Y + visible.Y, visible.Width, visible.Height)
            : null;
        _ui.Platform.SetWorkingArea(editor, area);
    }

    /// <summary>
    ///  The window a pointer event of an editor surface is for, and the point in it. <paramref name="at"/> is
    ///  in the editor's window. A press goes to the popup under it, the one opened last first (a sub-menu before its
    ///  menu), else to the editor's window; the moves and the release that follow go where the press went, as a
    ///  pressed window keeps the mouse (a list's scroll bar dragged beyond its edge; a combo box pressed, its list
    ///  opened, the button released over an item). A press outside every popup reaches the editor's window, where
    ///  winforms-nt closes the popups, as it does for a press elsewhere at run time. UI thread.
    /// </summary>
    internal (DesignWindow Window, Point At) PointerTarget(DesignDocument editor, Point at, PointerEventKind kind)
    {
        DesignWindow root = editor.Window;
        Point screen = new(root.Bounds.X + at.X, root.Bounds.Y + at.Y);
        DesignWindow? pressed = editor.PointerWindow;
        if (kind == PointerEventKind.Up)
        {
            editor.PointerWindow = null;
        }

        DesignWindow target;
        if (kind is PointerEventKind.Move or PointerEventKind.Up && pressed is not null && (pressed == root || pressed.Visible))
        {
            target = pressed;
        }
        else
        {
            target = PopupWindows(_ui.Platform.Windows, root).LastOrDefault(w => w.Bounds.Contains(screen)) ?? root;
            if (kind == PointerEventKind.Down)
            {
                editor.PointerWindow = target;
            }
        }

        return (target, new Point(screen.X - target.Bounds.X, screen.Y - target.Bounds.Y));
    }

    /// <summary>Ends the streams of popups (their windows are their form's: it closes them).</summary>
    private void EndPopups(IEnumerable<PopupSurface> popups)
    {
        foreach (PopupSurface popup in popups)
        {
            lock (_open)
            {
                _popups.Remove(popup.Id);
            }

            popup.Dispose();

            _registry.RemoveEditorView(popup.Id);
        }
    }

    /// <summary>A document closes: its popups' streams end with it. The list is taken on the UI thread.</summary>
    private async Task ClosePopupsAsync(DesignDocument document)
    {
        PopupSurface[] popups = await _ui.InvokeAsync(() =>
        {
            PopupSurface[] all = [.. document.Popups];
            document.Popups.Clear();
            document.PopupsSent = [];
            return all;
        }).ConfigureAwait(false);
        EndPopups(popups);
    }

    /// <summary><c>frame/ack</c> for a popup's frame; false when the id is not a popup's.</summary>
    private bool AcknowledgePopup(int surfaceId, uint seq)
    {
        PopupSurface? popup;
        lock (_open)
        {
            _popups.TryGetValue(surfaceId, out popup);
        }

        popup?.Streamer?.Acknowledge(seq);
        return popup is not null;
    }
}
