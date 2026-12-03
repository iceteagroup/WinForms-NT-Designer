// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The designer's keyboard as in Visual Studio's: Ctrl+arrows move the selection to the next snap line in that
///  direction (with Snap to Grid, by a pixel), Ctrl+Shift+arrows move its right or bottom edge to the next snap line
///  (with Snap to Grid, by a pixel); Tab and Shift+Tab select the next and the previous control, Escape the parent of
///  the selected one. (The arrows and Shift+arrows are the nudges of DocumentHost.Drag: a pixel, a grid step with
///  Snap to Grid.) Shift+Escape goes back down the way Escape came up, or to the first child.
/// </summary>
public sealed partial class DocumentHost
{
    public const string SelectNextCommand = "edit.selectNext";
    public const string SelectPreviousCommand = "edit.selectPrevious";
    public const string SelectParentCommand = "edit.selectParent";
    public const string SelectChildCommand = "edit.selectChild";

    /// <summary>The snap-line moves: id, label, shortcut, direction, and whether the far edge moves (a resize).</summary>
    private static readonly IReadOnlyList<(CommandInfo Info, int Dx, int Dy, bool Resize)> s_snapMoves =
    [
        (new CommandInfo("edit.nudgeLeft", "Move to Next Snap Line Left", "edit") { Shortcut = "Ctrl+ArrowLeft" }, -1, 0, false),
        (new CommandInfo("edit.nudgeRight", "Move to Next Snap Line Right", "edit") { Shortcut = "Ctrl+ArrowRight" }, 1, 0, false),
        (new CommandInfo("edit.nudgeUp", "Move to Next Snap Line Up", "edit") { Shortcut = "Ctrl+ArrowUp" }, 0, -1, false),
        (new CommandInfo("edit.nudgeDown", "Move to Next Snap Line Down", "edit") { Shortcut = "Ctrl+ArrowDown" }, 0, 1, false),
        (new CommandInfo("edit.nudgeNarrower", "Size to Next Snap Line Left", "edit") { Shortcut = "Ctrl+Shift+ArrowLeft" }, -1, 0, true),
        (new CommandInfo("edit.nudgeWider", "Size to Next Snap Line Right", "edit") { Shortcut = "Ctrl+Shift+ArrowRight" }, 1, 0, true),
        (new CommandInfo("edit.nudgeShorter", "Size to Next Snap Line Up", "edit") { Shortcut = "Ctrl+Shift+ArrowUp" }, 0, -1, true),
        (new CommandInfo("edit.nudgeTaller", "Size to Next Snap Line Down", "edit") { Shortcut = "Ctrl+Shift+ArrowDown" }, 0, 1, true),
    ];

    private static readonly IReadOnlyList<CommandInfo> s_selectCommands =
    [
        new(SelectNextCommand, "Select Next Control", "edit") { Shortcut = "Tab" },
        new(SelectPreviousCommand, "Select Previous Control", "edit") { Shortcut = "Shift+Tab" },
        new(SelectParentCommand, "Select Parent", "edit") { Shortcut = "Escape" },
        new(SelectChildCommand, "Select Child", "edit") { Shortcut = "Shift+Escape" },
    ];

    private static IEnumerable<CommandInfo> KeyboardCommands => [.. s_snapMoves.Select(m => m.Info), .. s_selectCommands];

    private static IEnumerable<CommandState> KeyboardStates(int selected) =>
        [.. s_snapMoves.Select(m => new CommandState(m.Info.Id, selected > 0)), .. s_selectCommands.Select(c => new CommandState(c.Id, true))];

    /// <summary>Runs a keyboard command; false when the id is not one.</summary>
    private async ValueTask<bool> TryKeyboardAsync(DesignDocument document, string commandId, CancellationToken cancellationToken)
    {
        if (s_selectCommands.Any(c => c.Id == commandId))
        {
            DesignerFile file = document.File!;
            bool changed = await _ui.InvokeAsync(() =>
            {
                LoadedDesign design = file.Design!;
                if (commandId == SelectChildCommand)
                {
                    // Back to what the last Escape left; without a trail, the first designed child.
                    return document.SelectLeft(id => design.Find(id) is not null)
                        || FirstChild(design, document.PrimarySelection) is { } child && document.SetSelection([child]);
                }

                string? next = SelectionTarget(design, document.PrimarySelection, commandId);
                return next is not null && (commandId == SelectParentCommand ? document.SelectParent(next) : document.SetSelection([next]));
            }).ConfigureAwait(false);
            if (changed)
            {
                await NotifySelectionAsync(document, file).ConfigureAwait(false);
            }

            return true;
        }

        if (s_snapMoves.FirstOrDefault(m => m.Info.Id == commandId) is not { Info: not null } move)
        {
            return false;
        }

        DesignerFile f = document.File!;
        (Dictionary<string, Rectangle> bounds, string? primary) = await _ui.InvokeAsync(() => SnapMove(f, document, move.Dx, move.Dy, move.Resize)).ConfigureAwait(false);
        if (primary is not null)
        {
            await PlaceAndFlashAsync(document, bounds, primary, move.Info.Label, vertical: move.Dx != 0, move.Resize, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    ///  A keyboard move or resize (the arrows, with Shift, Ctrl or both), then the flash: when the primary of
    ///  the moved controls did move and its moved lines are now on lines it snaps to, the client is sent those lines
    ///  (<c>snapLines/flash</c>) and draws them for a moment. Nothing is sent for a move that meets none.
    /// </summary>
    /// <param name="primaryId">The one of <paramref name="bounds"/> whose lines are looked at: the one the move was measured by.</param>
    /// <param name="vertical">Whether the move was sideways: the vertical lines moved, and only they are looked at.</param>
    /// <param name="resize">Whether only the right or the bottom edge moved.</param>
    private async ValueTask PlaceAndFlashAsync(DesignDocument document, Dictionary<string, Rectangle> bounds, string primaryId, string label, bool vertical, bool resize, CancellationToken cancellationToken)
    {
        DesignerFile file = document.File!;
        Rectangle? Where() => file.Design?.Find(primaryId) is Control c ? DesignGeometry.Bounds(c, document.Form) : null;
        Rectangle? before = await _ui.InvokeAsync(Where).ConfigureAwait(false);
        await EditAsync(document.Id, f => PlaceChange(f, document, bounds, null, label), cancellationToken).ConfigureAwait(false);
        IReadOnlyList<SnapLine> met = await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            if (Where() is not { } now || now == before)
            {
                return [];
            }

            List<Control> moved = [.. bounds.Keys.Select(design.Find).OfType<Control>()];
            (IReadOnlyList<SnapLine> own, IReadOnlyList<SnapLine> targets) = SnapTargets(file, document, primaryId, (Control)design.Find(primaryId)!, moved);
            return LinesMet(own, targets, vertical, resize);
        }).ConfigureAwait(false);
        if (met.Count > 0)
        {
            await _session.NotifyAsync(RpcMethods.SnapLinesFlash, new SnapLinesFlashParams(document.Id, met), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///  The lines of <paramref name="primary"/> that snap, and the lines they may snap to (UI thread): as a drag has
    ///  them, the form's snap lines included; with Snap to Grid only the form's snap lines, as in a drag.
    /// </summary>
    private static (IReadOnlyList<SnapLine> Own, IReadOnlyList<SnapLine> Targets) SnapTargets(DesignerFile file, DesignDocument document, string primaryId, Control primary, IReadOnlyCollection<Control> moving)
    {
        LoadedDesign design = file.Design!;
        Form host = document.Form;
        IReadOnlyList<SnapLine> lines = DesignSnapLines.For(design, host, primary, moving);
        List<SnapLine> targets = document.Grid.SnapToGrid ? [] : [.. lines.Where(l => l.ComponentId != primaryId)];
        if (design.Root is Control root)
        {
            Point origin = DesignSnapLines.ClientBounds(root, host).Location;
            targets.AddRange(ReadGuides(file.ResxText).Select(g => new SnapLine("$guide", g.Orientation, g.Position + (g.Orientation == SnapLineOrientation.Vertical ? origin.X : origin.Y), g.Orientation == SnapLineOrientation.Vertical ? SnapLineType.Vertical : SnapLineType.Horizontal) { Filter = "guide", Priority = SnapLinePriority.High }));
        }

        return ([.. lines.Where(l => l.ComponentId == primaryId && l.Filter is null)], targets);
    }

    /// <summary>
    ///  The target lines the moved lines are on: of the moved orientation only (a nudge to the right is not said to
    ///  have met the top edge it was on all along), and for a resize only what the right or the bottom edge meets.
    /// </summary>
    internal static IReadOnlyList<SnapLine> LinesMet(IReadOnlyList<SnapLine> own, IReadOnlyList<SnapLine> targets, bool vertical, bool resize)
    {
        SnapLineOrientation orientation = vertical ? SnapLineOrientation.Vertical : SnapLineOrientation.Horizontal;
        SnapLine[] moved = [.. own.Where(l => l.Orientation == orientation && (!resize || l.Type == (vertical ? SnapLineType.Right : SnapLineType.Bottom)))];
        return [.. targets.Where(t => moved.Any(l => CanMeet(l, t) && Math.Abs(t.Offset - l.Offset) < 0.5)).Distinct()];
    }

    /// <summary>
    ///  The selection's new bounds for a snap-line move (UI thread): the distance to the nearest line ahead, or a pixel;
    ///  and the control the distance was measured by (the primary selection when it moves, else the first that does),
    ///  null when nothing moves. A control placed by a flow or table layout panel is not measured: a pixel, and the
    ///  panel decides.
    /// </summary>
    private (Dictionary<string, Rectangle> Bounds, string? Primary) SnapMove(DesignerFile file, DesignDocument document, int dx, int dy, bool resize)
    {
        LoadedDesign design = file.Design!;
        Form host = document.Form;
        (IReadOnlyList<string> selection, string? primarySelection) = document.SelectionNow;
        List<(string Id, Control Control)> selected = [];
        foreach (string id in selection)
        {
            if (!IsLocked(file, id) && design.Find(id) is Control c && c != design.Root && (resize ? DesignGeometry.Handles(design, c).Count > 0 : DesignGeometry.CanMove(design, c)))
            {
                selected.Add((id, c));
            }
        }

        Dictionary<string, Rectangle> result = [];
        if (selected.Count == 0)
        {
            return (result, null);
        }

        int distance = 1;
        (string primaryId, Control primary) = selected.FirstOrDefault(s => s.Id == primarySelection) is { Control: not null } p ? p : selected[0];
        if (!document.Grid.SnapToGrid && primary.Parent is not (TableLayoutPanel or FlowLayoutPanel))
        {
            (IReadOnlyList<SnapLine> ownLines, IReadOnlyList<SnapLine> targets) = SnapTargets(file, document, primaryId, primary, [.. selected.Select(s => s.Control)]);
            IEnumerable<SnapLine> own = ownLines;
            if (resize)
            {
                // A resize moves the right or the bottom edge.
                own = own.Where(l => l.Type == (dx != 0 ? SnapLineType.Right : SnapLineType.Bottom));
            }

            distance = NextLine([.. own], targets, dx, dy) ?? 1;
        }

        foreach ((string id, Control control) in selected)
        {
            Rectangle r = DesignGeometry.Bounds(control, host);
            result[id] = resize
                ? new Rectangle(r.X, r.Y, Math.Max(1, r.Width + dx * distance), Math.Max(1, r.Height + dy * distance))
                : new Rectangle(r.X + dx * distance, r.Y + dy * distance, r.Width, r.Height);
        }

        return (result, primaryId);
    }

    /// <summary>The distance (at least 1) to the nearest target line an own line meets in the direction (dx, dy); null without one.</summary>
    internal static int? NextLine(IReadOnlyList<SnapLine> own, IReadOnlyList<SnapLine> targets, int dx, int dy)
    {
        SnapLineOrientation orientation = dx != 0 ? SnapLineOrientation.Vertical : SnapLineOrientation.Horizontal;
        int sign = dx != 0 ? Math.Sign(dx) : Math.Sign(dy);
        double? best = null;
        foreach (SnapLine line in own.Where(l => l.Orientation == orientation))
        {
            foreach (SnapLine target in targets)
            {
                if (!CanMeet(line, target))
                {
                    continue;
                }

                double d = (target.Offset - line.Offset) * sign;
                if (d >= 1 && (best is null || d < best))
                {
                    best = d;
                }
            }
        }

        return best is null ? null : (int)Math.Round(best.Value);
    }

    /// <summary>Whether a line of the moved control snaps to a target (the web client's rule, snap.ts canMeet).</summary>
    internal static bool CanMeet(SnapLine own, SnapLine target)
    {
        if (own.Orientation != target.Orientation)
        {
            return false;
        }

        if (target.Filter == "guide")
        {
            return own.Type != SnapLineType.Baseline;
        }

        if (own.Type == SnapLineType.Baseline)
        {
            return target.Type == SnapLineType.Baseline;
        }

        string edge = own.Type.ToString().ToLowerInvariant();
        return target.Filter is null ? target.Type == own.Type : target.Filter == $"margin.{edge}" || target.Filter == $"padding.{edge}";
    }

    /// <summary>
    ///  The first designed child of the primary selection (UI thread): of its controls front to back, as the outline
    ///  lists them, the first that is shown (a tab control's page in view), else the first; a control that is not
    ///  designed itself is looked into. Null for a component without designed children.
    /// </summary>
    private static string? FirstChild(LoadedDesign design, string? primary)
    {
        IComponent? current = primary is null || primary == design.Code.ClassName ? design.Root : design.Find(primary);
        return current is Control control ? Walk(control) : null;

        string? Walk(Control parent)
        {
            foreach (Control child in parent.Controls.Cast<Control>().OrderBy(c => c.Visible ? 0 : 1))
            {
                if ((DesignGeometry.Name(design, child) ?? Walk(child)) is { } name)
                {
                    return name;
                }
            }

            return null;
        }
    }

    /// <summary>The component Tab, Shift+Tab or Escape selects (UI thread); null when the selection stays.</summary>
    private static string? SelectionTarget(LoadedDesign design, string? primary, string commandId)
    {
        string rootName = design.Code.ClassName;
        IComponent? current = primary is null || primary == rootName ? design.Root : design.Find(primary);
        if (commandId == SelectParentCommand)
        {
            if (current is Control { Parent: { } parent } control && control != design.Root)
            {
                for (Control? c = parent; c is not null; c = c.Parent)
                {
                    if (c == design.Root)
                    {
                        return rootName;
                    }

                    if (DesignGeometry.Name(design, c) is { } name)
                    {
                        return name;
                    }
                }
            }

            return current is not null && current != design.Root ? rootName : null;
        }

        // Tab order of the keyboard: the root, then its designed controls depth first (front to back, as the outline
        // lists them), then the components of the tray; it wraps around.
        List<string> order = [rootName];
        void Walk(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                if (DesignGeometry.Name(design, child) is { } name)
                {
                    order.Add(name);
                }

                Walk(child);
            }
        }

        if (design.Root is Control rootControl)
        {
            Walk(rootControl);
        }

        foreach (IComponent component in design.Container.Components)
        {
            if (DesignGeometry.InTray(component) && component != design.Root && DesignGeometry.Name(design, component) is { } name)
            {
                order.Add(name);
            }
        }

        int index = order.IndexOf(primary ?? rootName);
        int step = commandId == SelectNextCommand ? 1 : -1;
        return order[((index < 0 ? 0 : index) + step + order.Count) % order.Count];
    }
}
