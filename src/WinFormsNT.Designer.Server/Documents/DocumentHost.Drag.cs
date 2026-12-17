// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using ControlDesigner = WinFormsNT.Design.ControlDesigner;
using DropSlot = WinFormsNT.Design.DropSlot;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Drag sessions (Phase 5.2): <c>drag/begin</c> returns what the client needs to run a move or resize locally
///  (snaplines, grid, drop targets, constraints); <c>drag/commit</c> applies the result as one transaction (locations,
///  sizes, a new parent; with <c>copy</c>, copies at the drop instead: Ctrl-drag, protocol 19; with <c>slot</c>, at
///  the place of a slot the target's designer offered). A component that is not a
///  control (a strip's item) is dragged alone, over the slots the control it belongs to offers it, and its drop is
///  that control's designer's (<c>ControlDesigner.OnDrop</c>). Also the rubber band
///  (<c>selection/selectRect</c>) and the keyboard nudge commands.
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>
    ///  The grid: Visual Studio's default size; snaplines rather than the grid by default. Snap to Grid
    ///  (<see cref="SnapToGridCommand"/>) is a document's option (Phase 7.3).
    /// </summary>
    public static readonly GridSettings Grid = new(8, SnapToGrid: false);

    public const string SnapToGridCommand = "view.snapToGrid";

    private static readonly CommandInfo s_snapToGrid = new(SnapToGridCommand, "Snap to Grid", "view");

    /// <summary>Nudge commands: the arrow keys move the selection by a pixel, Shift+arrows resize it (by a grid step with Snap to Grid).</summary>
    private static readonly IReadOnlyList<(CommandInfo Info, Point Move, Size Resize)> s_nudges =
    [
        (new CommandInfo("edit.moveLeft", "Move Left", "edit") { Shortcut = "ArrowLeft" }, new Point(-1, 0), Size.Empty),
        (new CommandInfo("edit.moveRight", "Move Right", "edit") { Shortcut = "ArrowRight" }, new Point(1, 0), Size.Empty),
        (new CommandInfo("edit.moveUp", "Move Up", "edit") { Shortcut = "ArrowUp" }, new Point(0, -1), Size.Empty),
        (new CommandInfo("edit.moveDown", "Move Down", "edit") { Shortcut = "ArrowDown" }, new Point(0, 1), Size.Empty),
        (new CommandInfo("edit.sizeNarrower", "Make Narrower", "edit") { Shortcut = "Shift+ArrowLeft" }, Point.Empty, new Size(-1, 0)),
        (new CommandInfo("edit.sizeWider", "Make Wider", "edit") { Shortcut = "Shift+ArrowRight" }, Point.Empty, new Size(1, 0)),
        (new CommandInfo("edit.sizeShorter", "Make Shorter", "edit") { Shortcut = "Shift+ArrowUp" }, Point.Empty, new Size(0, -1)),
        (new CommandInfo("edit.sizeTaller", "Make Taller", "edit") { Shortcut = "Shift+ArrowDown" }, Point.Empty, new Size(0, 1)),
    ];

    private readonly ConcurrentDictionary<string, DragSession> _drags = new(StringComparer.Ordinal);

    private void RegisterDrag(RpcSession session)
    {
        session.Handle<DragBeginParams, DragPackage>(RpcMethods.DragBegin, BeginDragAsync);
        session.Handle<DragCommitParams, object>(RpcMethods.DragCommit, CommitDragAsync);
        session.Handle<DragSessionRef, object>(RpcMethods.DragCancel, (p, _) =>
        {
            if (_drags.TryRemove(p!.SessionId, out DragSession? cancelled) && cancelled.Hidden.Count > 0)
            {
                _ui.Post(() => ShowHidden(cancelled));
            }

            return ValueTask.FromResult<object?>(null);
        });
        session.Handle<SelectionSelectRectParams, object>(RpcMethods.SelectionSelectRect, SelectRectAsync);
    }

    private async ValueTask<DragPackage?> BeginDragAsync(DragBeginParams? parameters, CancellationToken cancellationToken)
    {
        DragBeginParams p = parameters!;
        (DesignDocument document, DesignerFile file) = Editable(p.DocumentId);
        RefuseLocked(file, p.ComponentIds);
        if (p.Kind == DragKind.Create)
        {
            return await BeginCreateAsync(document, file, p).ConfigureAwait(false);
        }

        if (p.ComponentIds.Count == 0 || p.Kind == DragKind.Resize && (p.ComponentIds.Count != 1 || p.Handle is null))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "A move drags one or more components; a resize drags one component by one handle.");
        }

        DragPackage package = await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            Form host = document.Form;
            // A component that is not a control (a strip's item), dragged alone: the control it belongs to offers
            // it its places, and takes the drop.
            if (p.Kind == DragKind.Move && p.ComponentIds is [string only] && design.Find(only) is { } part and not Control)
            {
                return BeginPartDrag(document, file, design, only, part);
            }

            List<Control> controls = [];
            foreach (string id in p.ComponentIds)
            {
                Control control = design.Find(id) as Control ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} is not a control on the surface.");
                bool isRoot = control == design.Root;
                if (p.Kind == DragKind.Move && (isRoot || !DesignGeometry.CanMove(design, control)))
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} cannot be moved (the root, a tab page, a docked control or one placed by its layout panel).");
                }

                if (p.Kind == DragKind.Resize && !DesignGeometry.Handles(design, control).Contains(p.Handle))
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} cannot be resized from {p.Handle}.");
                }

                controls.Add(control);
            }

            Control primary = controls[0];
            HashSet<Control> moving = [.. controls];
            Dictionary<string, IReadOnlyList<DropSlot>> slots = new(StringComparer.Ordinal);
            // Only a control dragged alone gets a place of its own in a layout panel: only it is shown slots.
            List<DropTarget> targets = p.Kind == DragKind.Move ? DropTargets(design, host, moving, controls.Count == 1 ? primary : null, slots) : [];
            string sessionId = Guid.NewGuid().ToString("N");
            // A move's controls are not painted where they were while the drag lasts: the client draws their pictures
            // where they go, so they are not seen twice. An empty region hides them (and what they hold) without
            // a layout: their places, and their layout panels' slots, stay as they are.
            List<(Control, Region)> hidden = p.Kind == DragKind.Move ? [.. controls.Where(c => c.Region is null).Select(c => (c, new Region(Rectangle.Empty)))] : [];
            foreach ((Control control, Region empty) in hidden)
            {
                control.Region = empty;
            }

            _drags[sessionId] = new DragSession(sessionId, document.Id, p.Kind, [.. p.ComponentIds], new WeakReference<LoadedDesign>(design), slots) { Hidden = hidden };
            IReadOnlyList<SnapLine> lines = DesignSnapLines.For(design, host, primary, moving);
            return new DragPackage(sessionId, lines, document.Grid, targets, new DragConstraints(new DesignSize(1, 1), Locked: false, DesignGeometry.Handles(design, primary)));
        }).ConfigureAwait(false);
        return package;
    }

    /// <summary>
    ///  <c>drag/begin</c> for one component that is not a control. The control it belongs to (a strip, for an
    ///  item at any depth of its menus) is asked for the slots it offers the component; the drop targets are that
    ///  control and, for a strip, each of its open drop-downs (named by the item that opens it), each with the slots
    ///  that lie in it, and nothing else on the form: such a component is dropped nowhere but in a slot. No snap lines
    ///  and no grid: its place is the slot's. Refused, with the reason: a component of the base class (its place is the
    ///  base's code's), one that belongs to no designed control, one whose control is locked, any while a language
    ///  other than the default is shown (its place is the structure), and one that is offered no place at all.
    ///  UI thread.
    /// </summary>
    private DragPackage BeginPartDrag(DesignDocument document, DesignerFile file, LoadedDesign design, string id, IComponent part)
    {
        Form host = document.Form;
        Control? owner = null;
        for (IComponent? c = OwnerOf(part); c is not null && owner is null; c = OwnerOf(c))
        {
            owner = c is Control { Visible: true } control and not ToolStripDropDown { OwnerItem: not null } && DesignGeometry.Name(design, control) is not null ? control : null;
        }

        if (owner is null || DesignGeometry.Name(design, owner) is not { } ownerId)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} is not a control on the surface.");
        }

        if (design.InheritanceOf(part) != InheritanceLevel.NotInherited)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} is inherited from the base class and cannot be put in another place here; change it in the base class.");
        }

        // Its place among the other items is the structure, which is the default language's.
        if (file.Language is not null)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, DesignerFile.StructureRefusal);
        }

        RefuseLocked(file, [ownerId]);
        IReadOnlyList<DropSlot> offered = SlotsOf(design, owner, ownerId, part);
        // The designer that answered: the built-in one, when a vendor's failed and was replaced.
        ControlDesigner designer = ComponentDesigners.OfControl(design, owner);
        if (offered.Count == 0)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} cannot be dragged: {ownerId} offers it no place.");
        }

        // The control, then its open drop-downs in the order they opened (one on top of the other comes later).
        Rectangle bounds = DesignGeometry.Bounds(owner, host);
        List<(string Id, Rectangle Bounds, List<DropSlot> Slots)> levels = [(ownerId, bounds, [])];
        if (owner is ToolStrip)
        {
            foreach (ToolStripDropDown dropDown in DesignGeometry.OpenDropDowns(design, host))
            {
                if (dropDown.OwnerItem is { } opener && IsWithin(opener, owner) && DesignGeometry.Name(design, opener) is { } openerId && !levels.Exists(l => l.Id == openerId))
                {
                    levels.Add((openerId, DesignGeometry.DropDownBounds(dropDown, host), []));
                }
            }
        }

        // A slot is one of the level its area lies in: the one on top, where two overlap. The designer's order is kept.
        Rectangle OnSurface(Rectangle r) => new(bounds.X + r.X, bounds.Y + r.Y, r.Width, r.Height);
        foreach (DropSlot slot in offered)
        {
            Rectangle area = OnSurface(slot.Area);
            Point centre = new(area.X + (area.Width / 2), area.Y + (area.Height / 2));
            int level = levels.FindLastIndex(l => l.Bounds.Contains(centre));
            if (level >= 0)
            {
                levels[level].Slots.Add(slot);
            }
        }

        Dictionary<string, IReadOnlyList<DropSlot>> slots = levels.ToDictionary(l => l.Id, l => (IReadOnlyList<DropSlot>)l.Slots, StringComparer.Ordinal);
        DesignRect Of(Rectangle r) => Rect(OnSurface(r));
        List<DropTarget> targets = [.. levels.Select(l => new DropTarget(l.Id, Rect(l.Bounds), AcceptsChildren: true)
        {
            Slots = l.Slots.Count == 0 ? null : [.. l.Slots.Select((slot, index) => new DropSlotInfo(index, Of(slot.Area), Of(slot.Mark)))],
        })];
        string sessionId = Guid.NewGuid().ToString("N");
        _drags[sessionId] = new DragSession(sessionId, document.Id, DragKind.Move, [id], new WeakReference<LoadedDesign>(design), slots)
        {
            Part = new PartDrag(ownerId, new WeakReference<ControlDesigner>(designer)),
        };
        return new DragPackage(sessionId, [], document.Grid with { SnapToGrid = false }, targets, new DragConstraints(new DesignSize(1, 1), Locked: false, []));
    }

    /// <summary>
    ///  <c>drag/commit</c> of a component that is not a control. Dropped in a slot, the designer that offered
    ///  it places the component (<see cref="ControlDesigner.OnDrop"/>) inside one recorded change, as an input
    ///  adorner's callback runs: one undo step, and nothing written when the designer changed nothing. Dropped
    ///  anywhere else, nothing happens; on one of the drag's targets that offered it no place, the reason is
    ///  reported. A design loaded again since the drag began has other slots: nothing is done.
    /// </summary>
    private async ValueTask<object?> CommitPartDragAsync(DragSession session, PartDrag part, DragCommitParams p, DropSlot? slot, CancellationToken cancellationToken)
    {
        (DesignDocument document, DesignerFile file) = Editable(session.DocumentId);
        string id = session.Components[0];
        if (slot is null)
        {
            if (p.TargetParentId is { } target && session.Slots.TryGetValue(target, out IReadOnlyList<DropSlot>? none) && none.Count == 0)
            {
                string kind = await _ui.InvokeAsync(() => file.Design?.Find(id)?.GetType().Name ?? "component").ConfigureAwait(false);
                await ReportAsync(session.DocumentId, [new Diagnostic(DiagnosticSeverity.Info, DesignUi.Code, $"{id} was not moved: a {kind} cannot be put in {target}.") { ComponentId = id }]).ConfigureAwait(false);
            }

            return null;
        }

        if (!(session.Design.TryGetTarget(out LoadedDesign? began) && ReferenceEquals(file.Design, began)))
        {
            _logger.LogDebug("The design of document {DocumentId} was loaded again during a drag: its slot is not used.", session.DocumentId);
            return null;
        }

        DesignerRun run = new();
        try
        {
            await EditAsync(session.DocumentId, f => DesignerChange(f, "Move", run, design =>
            {
                IComponent dragged = design.Find(id) ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"No component named {id}.");
                Control owner = design.Find(part.OwnerId) as Control ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{part.OwnerId} is not a control.");
                return (owner, designer =>
                {
                    // Only the designer that offered the slot knows its tag (the fault isolation calls again with
                    // the built-in one once a vendor's has failed: that one offered nothing).
                    if (!part.Designer.TryGetTarget(out ControlDesigner? offeredBy) || !ReferenceEquals(designer, offeredBy))
                    {
                        return false;
                    }

                    offeredBy.OnDrop(dragged, slot);
                    return true;
                });
            }, stylesMustBeWritten: true), cancellationToken, diverged: () => run.Diverged).ConfigureAwait(false);
        }
        finally
        {
            await ReportAsync(session.DocumentId, run.Messages).ConfigureAwait(false);
        }

        if (run.Completed && !run.Written)
        {
            await NotifySelectionAsync(document, file).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>
    ///  <c>drag/begin</c> with <c>create</c>: where a toolbox item dragged over the
    ///  surface may be dropped, and the slots the targets' designers offer it, so the page draws the mark. There is no
    ///  session (the id is empty) and nothing to commit: the item is placed with <c>component/add</c>, which puts it
    ///  where the mark was (the slot under a point is the place <c>component/add</c> gives that point).
    /// </summary>
    private async ValueTask<DragPackage?> BeginCreateAsync(DesignDocument document, DesignerFile file, DragBeginParams p)
    {
        ProjectLoadContext? context = _project?.Current;
        Type type = p.ToolboxItemId is { } item && new TypeResolver(context?.DesignAssemblies() ?? []).Resolve(item) is { } t && IsToolboxType(t)
            ? t
            : throw new RpcException(RpcErrorCodes.NotFound, $"No toolbox item {p.ToolboxItemId}.");
        await RefuseNotTakenAsync(file, type, null).ConfigureAwait(false);
        return await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            List<DropTarget> targets = [];
            DesignSize? itemSize = null;
            if (typeof(Control).IsAssignableFrom(type))
            {
                // The designers are asked with an instance of the item, as the add creates one for its designer.
                Control? sample = null;
                try
                {
                    sample = (Control)Activator.CreateInstance(type)!;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _logger.LogWarning(ex, "The toolbox item {Type} could not be created to ask for its drop slots.", type.FullName);
                }

                using (sample)
                {
                    targets = DropTargets(design, document.Form, [], sample, new Dictionary<string, IReadOnlyList<DropSlot>>(StringComparer.Ordinal));
                    // A container that places the item where it is dropped: the lines its outline snaps to.
                    Padding margin = sample?.Margin ?? new Padding(3);
                    targets = [.. targets.Select(t => t.Slots is null && design.Find(t.ComponentId) is Control container
                        ? t with { SnapLines = DesignSnapLines.ForNew(design, document.Form, container, margin) }
                        : t)];
                    itemSize = sample is null ? null : new DesignSize(sample.Width, sample.Height);
                }
            }

            return new DragPackage(string.Empty, [], document.Grid, targets, new DragConstraints(new DesignSize(1, 1), Locked: false, [])) { ItemSize = itemSize };
        }).ConfigureAwait(false);
    }

    /// <summary>
    ///  Where dragged controls may be dropped: the root and the designed containers outside <paramref name="moving"/>.
    ///  With <paramref name="dragged"/> (one component dragged alone) each target also gets the slots its designer
    ///  offers it (<see cref="ControlDesigner.GetDropSlots"/>), kept in <paramref name="slots"/> by the target's id
    ///  for the commit. On the UI thread.
    ///  <para>
    ///   The order is part of the contract: a target that is on top of another comes after it. A parent comes
    ///   before what is inside it, and siblings come back to front. The page drops into the smallest target under the
    ///   pointer and, of targets of the same size (a table that fills its form, pages stacked on each other), into the
    ///   last one: the one the user sees.
    ///  </para>
    /// </summary>
    private List<DropTarget> DropTargets(LoadedDesign design, Form host, HashSet<Control> moving, IComponent? dragged, Dictionary<string, IReadOnlyList<DropSlot>> slots)
    {
        List<DropTarget> targets = [];
        void Add(Control control, string id)
        {
            DropTarget target = new(id, Rect(DesignSnapLines.ClientBounds(control, host)), AcceptsChildren: true);
            if (dragged is not null && SlotsOf(design, control, id, dragged) is { Count: > 0 } offered)
            {
                // A slot is relative to its control's top-left corner; its index is its place in the designer's list.
                Point corner = DesignGeometry.Bounds(control, host).Location;
                DesignRect OnSurface(Rectangle r) => new(corner.X + r.X, corner.Y + r.Y, r.Width, r.Height);
                slots[id] = offered;
                target = target with { Slots = [.. offered.Select((slot, index) => new DropSlotInfo(index, OnSurface(slot.Area), OnSurface(slot.Mark)))] };
            }

            targets.Add(target);
        }

        void Collect(Control parent)
        {
            // Controls is front to back: read from its end, the one in front is listed last.
            foreach (Control child in parent.Controls.Cast<Control>().Reverse())
            {
                if (!child.Visible || moving.Contains(child))
                {
                    continue;
                }

                if (DesignGeometry.IsContainer(design, child) && DesignGeometry.Name(design, child) is { } id)
                {
                    Add(child, id);
                }

                Collect(child);
            }
        }

        Control root = (Control)design.Root;
        Add(root, design.Code.ClassName);
        Collect(root);
        return targets;
    }

    /// <summary>
    ///  The slots a target's designer offers <paramref name="dragged"/>. A vendor's designer that throws, or returns a
    ///  list with a null in it, is replaced by the built-in one, which answers instead (WFD6001); a built-in designer
    ///  that throws is logged and the target shows no mark. At most <see cref="MaxSlots"/> are taken from one target
    ///  (they are sent with every drag); the rest are left out and logged.
    /// </summary>
    /// <summary>How many slots one drop target may offer a drag.</summary>
    internal const int MaxSlots = 1000;

    private IReadOnlyList<DropSlot> SlotsOf(LoadedDesign design, Control target, string id, IComponent dragged)
    {
        try
        {
            return ComponentDesigners.Call<ControlDesigner, IReadOnlyList<DropSlot>>(design, target, designer =>
            {
                DropSlot[] offered = [.. designer.GetDropSlots(dragged)];
                if (offered.Any(slot => slot is null))
                {
                    throw new InvalidOperationException("A drop slot is null.");
                }

                if (offered.Length > MaxSlots)
                {
                    _logger.LogWarning("{Component} offers {Count} drop slots: only the first {Max} are used.", id, offered.Length, MaxSlots);
                    offered = offered[..MaxSlots];
                }

                return offered;
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "The drop slots of {Component} could not be read.", id);
            return [];
        }
    }

    private async ValueTask<object?> CommitDragAsync(DragCommitParams? parameters, CancellationToken cancellationToken)
    {
        DragCommitParams p = parameters!;
        if (p.Copy == true && _drags.TryGetValue(p.SessionId, out DragSession? copying) && copying.Kind != DragKind.Move)
        {
            // Only a move can copy. The drag session is kept.
            throw new RpcException(RpcErrorCodes.InvalidParams, "Only a move can copy: a resize is committed without copy.");
        }

        if (p.Copy == true && _drags.TryGetValue(p.SessionId, out DragSession? ofPart) && ofPart.Part is not null)
        {
            // A component that is not a control is put in another place by a drag; the clipboard copies it.
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{ofPart.Components[0]} is moved by a drag, not copied.");
        }

        // The slot the control was dropped in: one of those drag/begin sent for
        // its target. A commit that names a slot the drag does not have is refused, and the drag session is kept.
        SlotPlace? slot = null;
        DropSlot? dropped = null;
        if (p.Slot is { } named && _drags.TryGetValue(p.SessionId, out DragSession? open))
        {
            if (open.Kind != DragKind.Move || p.Bounds.Count != 1)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, "Only one component moved alone is dropped in a slot.");
            }

            if (p.TargetParentId is { } other && other != named.TargetId)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"The slot is one of {named.TargetId}, the drop's target is {other}.");
            }

            if (!open.Slots.TryGetValue(named.TargetId, out IReadOnlyList<DropSlot>? offered) || named.Index < 0 || named.Index >= offered.Count)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{named.TargetId} offered this drag no slot {named.Index}.");
            }

            dropped = offered[named.Index];
            slot = open.Part is null ? SlotPlace.Of(dropped) : null;
        }

        if (!_drags.TryRemove(p.SessionId, out DragSession? session))
        {
            throw new RpcException(RpcErrorCodes.NotFound, $"No drag session {p.SessionId}.");
        }

        // The dragged controls are painted again, before the drop places them (or copies them).
        await _ui.InvokeAsync(() => ShowHidden(session)).ConfigureAwait(false);

        if (p.Bounds.Any(b => !session.Components.Contains(b.ComponentId)))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "A drag commits only the components it began with.");
        }

        if (session.Part is { } part)
        {
            return await CommitPartDragAsync(session, part, p, dropped, cancellationToken).ConfigureAwait(false);
        }

        (DesignDocument document, DesignerFile file) = Editable(session.DocumentId);
        if (slot is not null && !(session.Design.TryGetTarget(out LoadedDesign? began) && ReferenceEquals(file.Design, began)))
        {
            // The slots were those of a design that was loaded again since (a change from elsewhere during the drag):
            // the places they name may be others now. The drop is not lost: it is placed by its bounds, as a commit
            // without a slot is.
            _logger.LogDebug("The design of document {DocumentId} was loaded again during a drag: its slot is not used.", session.DocumentId);
            slot = null;
        }

        string? target = session.Kind == DragKind.Move ? p.TargetParentId ?? p.Slot?.TargetId : null;
        Dictionary<string, Rectangle> bounds = p.Bounds.ToDictionary(b => b.ComponentId, b => Rectangle.Round(new RectangleF((float)b.Bounds.X, (float)b.Bounds.Y, (float)b.Bounds.Width, (float)b.Bounds.Height)));
        if (p.Copy == true)
        {
            // Ctrl-drag: the dragged components stay, copies go where they were dropped (DocumentHost.Toolbox.cs).
            return await CopyDropAsync(document, bounds, target, slot, cancellationToken).ConfigureAwait(false);
        }

        return await EditAsync(session.DocumentId, f => PlaceChange(f, document, bounds, target, session.Kind == DragKind.Move ? "Move" : "Resize", slot), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Selects the root's designed children that the rectangle touches.</summary>
    private async ValueTask<object?> SelectRectAsync(SelectionSelectRectParams? parameters, CancellationToken cancellationToken)
    {
        SelectionSelectRectParams p = parameters!;
        (DesignDocument document, DesignerFile file) = Editable(p.DocumentId);
        Rectangle band = Rectangle.Round(new RectangleF((float)p.Rect.X, (float)p.Rect.Y, (float)p.Rect.Width, (float)p.Rect.Height));
        string[] hit = await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            // A band inside a container selects its children; else the root's.
            Control parent = p.ContainerId is { } containerId && design.Find(containerId) is Control container ? container : (Control)design.Root;
            return DesignedChildren(design, parent)
                .Where(c => c.Visible && DesignGeometry.Bounds(c, document.Form).IntersectsWith(band))
                .Select(c => DesignGeometry.Name(design, c))
                .OfType<string>()
                .Reverse() // back to front: the order they were added in
                .ToArray();
        }).ConfigureAwait(false);

        string root = file.Editor.Code.ClassName;
        IReadOnlyList<string> selection = p.Toggle
            ? [.. document.Selection.Where(id => id != root && !hit.Contains(id)), .. hit.Where(id => !document.Selection.Contains(id))]
            : hit;
        document.SetSelection(selection.Count > 0 ? selection : [root]);
        await NotifySelectionAsync(document, file).ConfigureAwait(false);
        return null;
    }

    /// <summary>A control's designed children, through the undesigned parts between (a split container's panels), front first.</summary>
    private static IEnumerable<Control> DesignedChildren(LoadedDesign design, Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (DesignGeometry.Name(design, child) is not null)
            {
                yield return child;
            }
            else
            {
                foreach (Control inner in DesignedChildren(design, child))
                {
                    yield return inner;
                }
            }
        }
    }

    /// <summary>Runs a nudge command on the selection (controls that can be moved or resized); false when it is not one.</summary>
    private async ValueTask<bool> TryNudgeAsync(DesignDocument document, string commandId, CancellationToken cancellationToken)
    {
        if (s_nudges.FirstOrDefault(n => n.Info.Id == commandId) is not { Info: not null } nudge)
        {
            return false;
        }

        DesignerFile file = document.File!;
        (IReadOnlyList<string> selection, string? primary) = document.SelectionNow;
        Dictionary<string, Rectangle> bounds = await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            Dictionary<string, Rectangle> result = [];
            foreach (string id in selection)
            {
                if (IsLocked(file, id) || design.Find(id) is not Control control || control == design.Root || !(nudge.Move.IsEmpty ? DesignGeometry.Handles(design, control).Count > 0 : DesignGeometry.CanMove(design, control)))
                {
                    continue;
                }

                Rectangle r = DesignGeometry.Bounds(control, document.Form);
                // With Snap to Grid the arrows step by the grid, as in Visual Studio (Ctrl+arrows then move by a pixel).
                int step = document.Grid.SnapToGrid ? (int)document.Grid.Size : 1;
                result[id] = new Rectangle(r.X + nudge.Move.X * step, r.Y + nudge.Move.Y * step, Math.Max(1, r.Width + nudge.Resize.Width * step), Math.Max(1, r.Height + nudge.Resize.Height * step));
            }

            return result;
        }).ConfigureAwait(false);

        if (bounds.Count > 0)
        {
            // The primary of the moved controls: the selection's when it moves, else the first of them in the selection's order.
            string moved = primary is not null && bounds.ContainsKey(primary) ? primary : selection.First(bounds.ContainsKey);
            await PlaceAndFlashAsync(document, bounds, moved, nudge.Info.Label, vertical: nudge.Move.X != 0 || nudge.Resize.Width != 0, resize: nudge.Move.IsEmpty, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    ///  Places components at new surface bounds, in one transaction: a new parent (<paramref name="targetParent"/>),
    ///  then Location (relative to the parent's client area) and Size where they changed; the root's ClientSize.
    /// </summary>
    private TextEdit? PlaceChange(DesignerFile file, DesignDocument document, IReadOnlyDictionary<string, Rectangle> bounds, string? targetParent, string description, SlotPlace? slot = null)
    {
        List<(string Id, string? NewParent, Point? Location, Size? Size, bool IsRoot, LayoutPlace? Place)> changes = _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            Form host = document.Form;
            Control? newParent = targetParent is null ? null : design.Find(targetParent) as Control
                ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{targetParent} is not a control.");
            if (newParent is not null && newParent != design.Root && !DesignGeometry.IsContainer(design, newParent))
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{targetParent} does not accept children.");
            }

            List<(string, string?, Point?, Size?, bool, LayoutPlace?)> list = [];
            foreach ((string id, Rectangle r) in bounds)
            {
                Control control = design.Find(id) as Control ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} is not a control.");
                if (control == design.Root)
                {
                    Size chrome = host.Size - host.ClientSize;
                    Size clientSize = new(Math.Max(1, r.Width - chrome.Width), Math.Max(1, r.Height - chrome.Height));
                    list.Add((id, null, null, clientSize == host.ClientSize ? null : clientSize, true, null));
                    continue;
                }

                Control parent = control.Parent!;
                string? reparent = null;
                if (newParent is not null && newParent != parent)
                {
                    if (design.InheritanceOf(control) != System.ComponentModel.InheritanceLevel.NotInherited)
                    {
                        throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} is inherited from the base class and cannot be moved into another container here; change it in the base class.");
                    }

                    for (Control? c = newParent; c is not null; c = c.Parent)
                    {
                        if (c == control)
                        {
                            throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} cannot be dropped into itself.");
                        }
                    }

                    parent = newParent;
                    reparent = newParent == design.Root ? design.Code.ClassName : targetParent;
                }

                Rectangle client = DesignSnapLines.ClientBounds(parent, host);
                Point location = new(r.X - client.X, r.Y - client.Y);
                bool placedByLayout = parent is TableLayoutPanel or FlowLayoutPanel;
                Point? newLocation = placedByLayout || (reparent is null && location == control.Location) ? null : location;
                Size? newSize = r.Size == control.Size ? null : r.Size;
                // A layout panel places the control where it is dropped (Phase 8.1): a table's cell, a flow's position.
                // Dropped in a slot, the slot says where; else the center of the dropped bounds does.
                LayoutPlace? place = parent switch
                {
                    TableLayoutPanel table when bounds.Count == 1 => TablePlace(design, table, control, slot?.Cell is { } cell ? CellOf(table, cell, id) : CellAt(table, host, Center(r)), targetParent ?? DesignGeometry.Name(design, table)!),
                    FlowLayoutPanel flow when bounds.Count == 1 => new LayoutPlace(targetParent ?? DesignGeometry.Name(design, flow)!, slot?.Index ?? FlowIndexAt(design, flow, host, Center(r), control), null, null),
                    _ => null,
                };
                list.Add((id, place is null ? reparent : null, newLocation, newSize, false, place));
            }

            return list;
        }).GetAwaiter().GetResult();

        // A Localizable form keeps the bounds of its localized components in the .resx, as the grid does.
        List<DesignerFile.LocalizedValue> resx = [];
        bool InResx(string id, string property, object value)
        {
            // Not when a statement sets the bound (it would win over the .resx): then the statement is edited.
            if (ResxKeyOf(file, id, property) is not { } key)
            {
                return false;
            }

            string text = System.ComponentModel.TypeDescriptor.GetConverter(value).ConvertToInvariantString(value)!;
            resx.Add(new DesignerFile.LocalizedValue($"{key}.{property}", ResxData.TypeName(value.GetType()), text));
            return true;
        }

        return file.Apply(description, editor =>
        {
            foreach ((string id, string? newParent, Point? location, Size? size, bool isRoot, LayoutPlace? place) in changes)
            {
                place?.Apply(editor, id);
                if (isRoot)
                {
                    if (size is { } client && !InResx(id, "ClientSize", client))
                    {
                        editor.SetProperty(id, "ClientSize", CodeValueWriter.Write(client));
                    }

                    continue;
                }

                if (newParent is not null)
                {
                    editor.SetParent(id, newParent == editor.Code.ClassName ? null : newParent);
                }

                if (location is { } l && !InResx(id, "Location", l))
                {
                    WriteBound(editor, file.Design, id, "Location", l);
                }

                if (size is { } s && !InResx(id, "Size", s))
                {
                    WriteBound(editor, file.Design, id, "Size", s);
                }
            }
        }, localizedChange: resx);
    }

    private static DesignRect Rect(Rectangle r) => new(r.X, r.Y, r.Width, r.Height);

    /// <summary>
    ///  A drag between <c>drag/begin</c> and its commit: what is dragged, the design it began in (not kept alive by
    ///  the drag: a design loaded again since makes the slots stale), and the slots each drop target's designer
    ///  offered (by the target's id; a slot's index is its place in the list). A drag that is neither committed nor
    ///  cancelled ends with its document or its connection (<see cref="EndDrags"/>).
    /// </summary>
    private sealed record DragSession(string Id, int DocumentId, DragKind Kind, IReadOnlyList<string> Components, WeakReference<LoadedDesign> Design, IReadOnlyDictionary<string, IReadOnlyList<DropSlot>> Slots)
    {
        /// <summary>For the drag of a component that is not a control: who takes its drop. Null for controls.</summary>
        public PartDrag? Part { get; init; }

        /// <summary>The moved controls hidden while the drag lasts (an empty region); shown again when it ends.</summary>
        public IReadOnlyList<(Control Control, Region Region)> Hidden { get; init; } = [];
    }

    /// <summary>Paints again the controls a drag hid (their empty region goes). UI thread.</summary>
    private static void ShowHidden(DragSession drag)
    {
        foreach ((Control control, Region empty) in drag.Hidden)
        {
            // Not a region set since (it is not the drag's to take away).
            if (!control.IsDisposed && ReferenceEquals(control.Region, empty))
            {
                control.Region = null;
            }
        }
    }

    /// <summary>The drag of a component that is not a control: the control it belongs to, and that control's designer, which offered the slots.</summary>
    private sealed record PartDrag(string OwnerId, WeakReference<ControlDesigner> Designer);

    /// <summary>Forgets the open drags of a document that is closed, or all of them (null: the connection ended).</summary>
    private void EndDrags(int? documentId)
    {
        foreach (DragSession drag in _drags.Values)
        {
            if ((documentId is null || drag.DocumentId == documentId) && _drags.TryRemove(drag.Id, out _) && drag.Hidden.Count > 0)
            {
                _ui.Post(() => ShowHidden(drag));
            }
        }
    }
}
