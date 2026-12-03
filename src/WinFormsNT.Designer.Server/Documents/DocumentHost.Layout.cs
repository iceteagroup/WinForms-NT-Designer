// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The layout commands (Phase 5.3): align, make same size,
///  spacing, center in the parent, align to grid, z-order. Each is one transaction over the selected controls that the
///  designer places (not the root, tab pages or docked controls), relative to the primary selection. Size to Grid
/// is over the selected controls that can be resized.
/// </summary>
public sealed partial class DocumentHost
{
    /// <param name="grid">The document's grid size (Align to Grid).</param>
    private delegate Dictionary<string, Rectangle> Arrange(IReadOnlyList<(string Id, Rectangle Bounds)> controls, Rectangle primary, Rectangle parentClient, double grid);

    /// <summary>The layout commands: id, label, the fewest controls it needs, and how it arranges their surface bounds.</summary>
    private static readonly IReadOnlyList<(CommandInfo Info, int Minimum, Arrange Arrange)> s_layout =
    [
        (Format("alignLefts", "Align Lefts"), 2, (cs, p, _, _) => Each(cs, r => r with { X = p.Left })),
        (Format("alignCenters", "Align Centers"), 2, (cs, p, _, _) => Each(cs, r => r with { X = p.Left + p.Width / 2 - r.Width / 2 })),
        (Format("alignRights", "Align Rights"), 2, (cs, p, _, _) => Each(cs, r => r with { X = p.Right - r.Width })),
        (Format("alignTops", "Align Tops"), 2, (cs, p, _, _) => Each(cs, r => r with { Y = p.Top })),
        (Format("alignMiddles", "Align Middles"), 2, (cs, p, _, _) => Each(cs, r => r with { Y = p.Top + p.Height / 2 - r.Height / 2 })),
        (Format("alignBottoms", "Align Bottoms"), 2, (cs, p, _, _) => Each(cs, r => r with { Y = p.Bottom - r.Height })),
        (Format("alignToGrid", "Align to Grid"), 1, (cs, _, client, grid) => Each(cs, r => r with { X = client.X + Snap(r.X - client.X, grid), Y = client.Y + Snap(r.Y - client.Y, grid) })),
        (Format("makeSameWidth", "Make Same Width"), 2, (cs, p, _, _) => Each(cs, r => r with { Width = p.Width })),
        (Format("makeSameHeight", "Make Same Height"), 2, (cs, p, _, _) => Each(cs, r => r with { Height = p.Height })),
        (Format("makeSameSize", "Make Same Size"), 2, (cs, p, _, _) => Each(cs, r => r with { Width = p.Width, Height = p.Height })),
        (Format("horizontalSpacingEqual", "Make Horizontal Spacing Equal"), 3, (cs, _, _, _) => Space(cs, horizontal: true, gap: null, step: 0)),
        (Format("horizontalSpacingIncrease", "Increase Horizontal Spacing"), 2, (cs, _, _, _) => Space(cs, horizontal: true, gap: null, step: (int)Grid.Size)),
        (Format("horizontalSpacingDecrease", "Decrease Horizontal Spacing"), 2, (cs, _, _, _) => Space(cs, horizontal: true, gap: null, step: -(int)Grid.Size)),
        (Format("horizontalSpacingRemove", "Remove Horizontal Spacing"), 2, (cs, _, _, _) => Space(cs, horizontal: true, gap: 0, step: 0)),
        (Format("verticalSpacingEqual", "Make Vertical Spacing Equal"), 3, (cs, _, _, _) => Space(cs, horizontal: false, gap: null, step: 0)),
        (Format("verticalSpacingIncrease", "Increase Vertical Spacing"), 2, (cs, _, _, _) => Space(cs, horizontal: false, gap: null, step: (int)Grid.Size)),
        (Format("verticalSpacingDecrease", "Decrease Vertical Spacing"), 2, (cs, _, _, _) => Space(cs, horizontal: false, gap: null, step: -(int)Grid.Size)),
        (Format("verticalSpacingRemove", "Remove Vertical Spacing"), 2, (cs, _, _, _) => Space(cs, horizontal: false, gap: 0, step: 0)),
        (Format("centerHorizontally", "Center Horizontally"), 1, (cs, _, client, _) => Center(cs, client, horizontal: true)),
        (Format("centerVertically", "Center Vertically"), 1, (cs, _, client, _) => Center(cs, client, horizontal: false)),
    ];

    public const string SizeToGridCommand = "format.sizeToGrid";

    private static readonly CommandInfo s_sizeToGrid = Format("sizeToGrid", "Size to Grid");
    private static readonly CommandInfo s_bringToFront = Format("bringToFront", "Bring to Front");
    private static readonly CommandInfo s_sendToBack = Format("sendToBack", "Send to Back");

    private static CommandInfo Format(string id, string label) => new($"format.{id}", label, "format");

    private static IEnumerable<CommandInfo> LayoutCommands => [.. s_layout.Select(l => l.Info), s_sizeToGrid, s_bringToFront, s_sendToBack];

    /// <summary>The layout commands' states; all disabled when the selection holds a read-only inherited control, which cannot move or size.</summary>
    private static IEnumerable<CommandState> LayoutStates(int selected, bool readOnly = false) =>
    [
        .. s_layout.Select(l => new CommandState(l.Info.Id, !readOnly && selected >= l.Minimum)),
        new CommandState(s_sizeToGrid.Id, !readOnly && selected >= 1),
        new CommandState(s_bringToFront.Id, !readOnly && selected >= 1),
        new CommandState(s_sendToBack.Id, !readOnly && selected >= 1),
    ];

    /// <summary>Runs a layout command on the selection; false when <paramref name="commandId"/> is not one.</summary>
    private async ValueTask<bool> TryLayoutAsync(DesignDocument document, string commandId, CancellationToken cancellationToken)
    {
        DesignerFile file = document.File!;
        if (commandId == s_bringToFront.Id || commandId == s_sendToBack.Id)
        {
            // The selected controls keep their order among themselves: brought to the front from the back-most, sent to
            // the back from the front-most (Controls order is front first).
            bool front = commandId == s_bringToFront.Id;
            string[] ids = await _ui.InvokeAsync(() =>
            {
                LoadedDesign design = file.Design!;
                IEnumerable<(string Id, int Index)> controls = document.Selection
                    .Select(id => (id, design.Find(id)))
                    // Inherited controls keep the base's order.
                    .Where(x => x.Item2 is Control { Parent: not null and not (TableLayoutPanel or FlowLayoutPanel) } c && c != design.Root
                        && design.InheritanceOf(c) == System.ComponentModel.InheritanceLevel.NotInherited)
                    .Select(x => (x.id, ((Control)x.Item2!).Parent!.Controls.IndexOf((Control)x.Item2!)));
                return (front ? controls.OrderByDescending(c => c.Index) : controls.OrderBy(c => c.Index)).Select(c => c.Id).ToArray();
            }).ConfigureAwait(false);
            if (ids.Length > 0)
            {
                await EditAsync(document.Id, f => f.Apply(front ? "Bring to Front" : "Send to Back", editor =>
                {
                    foreach (string id in ids)
                    {
                        _ = front ? editor.BringToFront(id) : editor.SendToBack(id);
                    }
                }), cancellationToken).ConfigureAwait(false);
            }

            return true;
        }

        if (commandId == s_sizeToGrid.Id)
        {
            // Width and height to the nearest multiple of the document's grid, at least one cell, within the control's
            // MinimumSize and MaximumSize (the control would not take another size: nothing to write then); the
            // top-left corner stays. Only the sides the control can be resized along (a combo box keeps its height);
            // locked controls and the root are left alone.
            Dictionary<string, Rectangle> sized = await _ui.InvokeAsync(() =>
            {
                LoadedDesign design = file.Design!;
                double grid = document.Grid.Size;
                Dictionary<string, Rectangle> result = [];
                foreach (string id in document.Selection)
                {
                    if (IsLocked(file, id) || design.Find(id) is not Control control || control == design.Root)
                    {
                        continue;
                    }

                    IReadOnlyList<string> handles = DesignGeometry.Handles(design, control);
                    Rectangle r = DesignGeometry.Bounds(control, document.Form);
                    Rectangle to = r with
                    {
                        Width = handles.Any(h => h.Contains('e') || h.Contains('w')) ? Clamp(ToGrid(r.Width, grid), control.MinimumSize.Width, control.MaximumSize.Width) : r.Width,
                        Height = handles.Any(h => h.Contains('n') || h.Contains('s')) ? Clamp(ToGrid(r.Height, grid), control.MinimumSize.Height, control.MaximumSize.Height) : r.Height,
                    };
                    if (to != r)
                    {
                        result[id] = to;
                    }
                }

                return result;
            }).ConfigureAwait(false);
            if (sized.Count > 0)
            {
                await EditAsync(document.Id, f => PlaceChange(f, document, sized, null, s_sizeToGrid.Label), cancellationToken).ConfigureAwait(false);
            }

            return true;
        }

        if (s_layout.FirstOrDefault(l => l.Info.Id == commandId) is not { Info: not null } layout)
        {
            return false;
        }

        Dictionary<string, Rectangle> bounds = await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            List<(string, Rectangle)> controls = [];
            foreach (string id in document.Selection)
            {
                if (design.Find(id) is Control control && control != design.Root && DesignGeometry.CanMove(design, control) && control.Parent is not (TableLayoutPanel or FlowLayoutPanel))
                {
                    controls.Add((id, DesignGeometry.Bounds(control, document.Form)));
                }
            }

            if (controls.Count < layout.Minimum)
            {
                return [];
            }

            string primaryId = controls.Any(c => c.Item1 == document.PrimarySelection) ? document.PrimarySelection! : controls[0].Item1;
            Control primary = (Control)design.Find(primaryId)!;
            Rectangle client = DesignSnapLines.ClientBounds(primary.Parent!, document.Form);
            Dictionary<string, Rectangle> arranged = layout.Arrange(controls, controls.First(c => c.Item1 == primaryId).Item2, client, document.Grid.Size);
            return arranged.Where(kv => controls.First(c => c.Item1 == kv.Key).Item2 != kv.Value).ToDictionary();
        }).ConfigureAwait(false);

        if (bounds.Count > 0)
        {
            await EditAsync(document.Id, f => PlaceChange(f, document, bounds, null, layout.Info.Label), cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private static Dictionary<string, Rectangle> Each(IReadOnlyList<(string Id, Rectangle Bounds)> controls, Func<Rectangle, Rectangle> change)
        => controls.ToDictionary(c => c.Id, c => change(c.Bounds));

    /// <summary>A position on the grid: the nearest multiple of its size (a size that is not positive leaves it).</summary>
    internal static int Snap(int value, double grid) => grid > 0 ? (int)Math.Round(Math.Round(value / grid, MidpointRounding.AwayFromZero) * grid, MidpointRounding.AwayFromZero) : value;

    /// <summary>A length as a multiple of the grid's size: the nearest, at least one cell and at least a pixel.</summary>
    internal static int ToGrid(int length, double grid)
        => grid > 0 ? Math.Max(1, (int)Math.Round(Math.Max(1, Math.Round(length / grid, MidpointRounding.AwayFromZero)) * grid, MidpointRounding.AwayFromZero)) : length;

    /// <summary>A length within a control's MinimumSize and MaximumSize along one side (0 is no limit).</summary>
    private static int Clamp(int length, int minimum, int maximum)
        => Math.Max(minimum, maximum > 0 ? Math.Min(maximum, length) : length);

    /// <summary>
    ///  Spacing along one axis, in order of position, the first control staying: equal gaps over the same extent
    ///  (<paramref name="gap"/> and <paramref name="step"/> unset), gaps of <paramref name="gap"/>, or each gap
    ///  widened or narrowed by <paramref name="step"/> (a gap is never narrowed below zero).
    /// </summary>
    private static Dictionary<string, Rectangle> Space(IReadOnlyList<(string Id, Rectangle Bounds)> controls, bool horizontal, int? gap, int step)
    {
        int Start(Rectangle r) => horizontal ? r.Left : r.Top;
        int Length(Rectangle r) => horizontal ? r.Width : r.Height;
        Rectangle At(Rectangle r, int start) => horizontal ? r with { X = start } : r with { Y = start };

        List<(string Id, Rectangle Bounds)> sorted = [.. controls.OrderBy(c => Start(c.Bounds)).ThenBy(c => c.Id, StringComparer.Ordinal)];
        Dictionary<string, Rectangle> result = new() { [sorted[0].Id] = sorted[0].Bounds };
        int total = sorted.Sum(c => Length(c.Bounds));
        int extent = sorted.Max(c => Start(c.Bounds) + Length(c.Bounds)) - Start(sorted[0].Bounds);
        int equal = (extent - total) / (sorted.Count - 1);
        int position = Start(sorted[0].Bounds) + Length(sorted[0].Bounds);
        for (int i = 1; i < sorted.Count; i++)
        {
            int previousGap = Start(sorted[i].Bounds) - (Start(sorted[i - 1].Bounds) + Length(sorted[i - 1].Bounds));
            // Increase widens every gap; decrease narrows the gaps there are, never below zero; remove closes them.
            int g = gap ?? step switch
            {
                0 => equal,
                > 0 => previousGap + step,
                _ => previousGap > 0 ? Math.Max(0, previousGap + step) : previousGap,
            };
            result[sorted[i].Id] = At(sorted[i].Bounds, position + g);
            position += g + Length(sorted[i].Bounds);
        }

        return result;
    }

    /// <summary>Centers the selection's bounding box in the parent's client area along one axis.</summary>
    private static Dictionary<string, Rectangle> Center(IReadOnlyList<(string Id, Rectangle Bounds)> controls, Rectangle client, bool horizontal)
    {
        Rectangle box = controls.Select(c => c.Bounds).Aggregate(Rectangle.Union);
        int delta = horizontal ? client.X + (client.Width - box.Width) / 2 - box.X : client.Y + (client.Height - box.Height) / 2 - box.Y;
        return Each(controls, r => horizontal ? r with { X = r.X + delta } : r with { Y = r.Y + delta });
    }
}
