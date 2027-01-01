// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Custom snap lines: lines across the form's client area, added and removed on the rulers, kept in the form's
///  .resx as design-time metadata (<c>$this.SnapLines</c>: "V120;H48", client coordinates). Controls snap to them; a
///  line moved takes the controls on it along (or resizes those whose other edge is on another line).
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>The .resx metadata of the form's snap lines.</summary>
    internal const string GuidesKey = "$this.SnapLines";

    private void RegisterGuides(RpcSession session)
    {
        session.Handle<DocumentRef, GuideListResult>(RpcMethods.GuideList, ListGuidesAsync);
        session.Handle<GuideSetParams, object>(RpcMethods.GuideSet, (p, c) => EditAsync(p!.DocumentId, file => GuidesChange(file, "Snap Lines", p.Guides, _ => { }), c));
        session.Handle<GuideMoveParams, object>(RpcMethods.GuideMove, MoveGuideAsync);
    }

    /// <summary>The snap lines of a .resx's metadata ("V120;H48").</summary>
    internal static List<Guide> ReadGuides(string? resx)
    {
        List<Guide> guides = [];
        foreach (string part in (ResxMetadata.GetString(resx, GuidesKey) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Length > 1 && part[0] is 'V' or 'H' && double.TryParse(part[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out double position))
            {
                guides.Add(new Guide(part[0] == 'V' ? SnapLineOrientation.Vertical : SnapLineOrientation.Horizontal, position));
            }
        }

        return guides;
    }

    internal static string? WriteGuides(IEnumerable<Guide> guides)
    {
        string text = string.Join(';', guides
            .DistinctBy(g => (g.Orientation, Math.Round(g.Position)))
            .OrderBy(g => g.Orientation).ThenBy(g => g.Position)
            .Select(g => (g.Orientation == SnapLineOrientation.Vertical ? "V" : "H") + Math.Round(g.Position).ToString(CultureInfo.InvariantCulture)));
        return text.Length == 0 ? null : text;
    }

    private static TextEdit? GuidesChange(DesignerFile file, string description, IEnumerable<Guide> guides, Action<DesignerCodeEditor> code)
    {
        string? value = WriteGuides(guides);
        if (value == ResxMetadata.GetString(file.ResxText, GuidesKey) && description == "Snap Lines")
        {
            return null;
        }

        return file.Apply(description, code, resxChange: text => ResxMetadata.SetString(text, GuidesKey, value));
    }

    private async ValueTask<GuideListResult?> ListGuidesAsync(DocumentRef? parameters, CancellationToken cancellationToken)
    {
        (DesignDocument document, DesignerFile file) = Editable(parameters!.DocumentId);
        Point origin = await _ui.InvokeAsync(() => file.Design!.Root is Control root ? DesignSnapLines.ClientBounds(root, document.Form).Location : Point.Empty).ConfigureAwait(false);
        return new GuideListResult(new DesignPoint(origin.X, origin.Y), ReadGuides(file.ResxText));
    }

    /// <summary>A snap line moved: the line, and the controls on it, in one transaction.</summary>
    private async ValueTask<object?> MoveGuideAsync(GuideMoveParams? parameters, CancellationToken cancellationToken)
    {
        GuideMoveParams p = parameters!;
        (DesignDocument document, DesignerFile file) = Editable(p.DocumentId);
        List<Guide> guides = ReadGuides(file.ResxText);
        Guide? from = guides.FirstOrDefault(g => g.Orientation == p.From.Orientation && Math.Abs(g.Position - p.From.Position) < 0.5)
            ?? throw new RpcException(RpcErrorCodes.InvalidParams, "There is no such snap line.");
        double delta = Math.Round(p.To) - from.Position;
        bool vertical = from.Orientation == SnapLineOrientation.Vertical;
        HashSet<double> others = [.. guides.Where(g => g.Orientation == from.Orientation && g != from).Select(g => g.Position)];

        // The controls on the line (client coordinates of the root), and their new bounds in their parents.
        List<(string Id, Rectangle Bounds)> changes = await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            Dictionary<Control, (string Id, Rectangle Bounds)> moved = [];
            if (design.Root is not Control root || delta == 0)
            {
                return new List<(string Id, Rectangle Bounds)>();
            }

            Point origin = DesignSnapLines.ClientBounds(root, document.Form).Location;
            foreach (IComponent component in design.Container.Components)
            {
                if (component is not Control control || control == root || control.Dock != DockStyle.None || control.Parent is TableLayoutPanel or FlowLayoutPanel || DesignGeometry.Name(design, control) is not { } id || IsLocked(file, id))
                {
                    continue;
                }

                Rectangle surface = DesignGeometry.Bounds(control, document.Form);
                double near = vertical ? surface.Left - origin.X : surface.Top - origin.Y;
                double far = vertical ? surface.Right - origin.X : surface.Bottom - origin.Y;
                bool onNear = Math.Abs(near - from.Position) < 0.5;
                bool onFar = Math.Abs(far - from.Position) < 0.5;
                if (!onNear && !onFar)
                {
                    continue;
                }

                // The other edge on another line: the control is resized (that edge stays); else it moves.
                Rectangle bounds = control.Bounds;
                int d = (int)delta;
                bool resize = onNear ? others.Any(o => Math.Abs(o - far) < 0.5) : others.Any(o => Math.Abs(o - near) < 0.5);
                if (vertical)
                {
                    bounds = !resize ? bounds with { X = bounds.X + d } : onNear ? new Rectangle(bounds.X + d, bounds.Y, Math.Max(1, bounds.Width - d), bounds.Height) : bounds with { Width = Math.Max(1, bounds.Width + d) };
                }
                else
                {
                    bounds = !resize ? bounds with { Y = bounds.Y + d } : onNear ? new Rectangle(bounds.X, bounds.Y + d, bounds.Width, Math.Max(1, bounds.Height - d)) : bounds with { Height = Math.Max(1, bounds.Height + d) };
                }

                if (bounds != control.Bounds)
                {
                    moved.Add(control, (id, bounds));
                }
            }

            // A control inside one that moves goes along with it: it is not moved a second time.
            bool Carried(Control control)
            {
                for (Control? parent = control.Parent; parent is not null && parent != root; parent = parent.Parent)
                {
                    if (moved.TryGetValue(parent, out (string Id, Rectangle Bounds) change) && change.Bounds.Location != parent.Location)
                    {
                        return true;
                    }
                }

                return false;
            }

            return moved.Where(m => !Carried(m.Key)).Select(m => m.Value).ToList();
        }).ConfigureAwait(false);

        Dictionary<string, Rectangle> before = await _ui.InvokeAsync(() => changes.ToDictionary(c => c.Id, c => ((Control)file.Design!.Find(c.Id)!).Bounds)).ConfigureAwait(false);
        List<Guide> after = [.. guides.Select(g => g == from ? g with { Position = Math.Round(p.To) } : g)];
        return await EditAsync(p.DocumentId, f => GuidesChange(f, "Move Snap Line", after, editor =>
        {
            foreach ((string id, Rectangle bounds) in changes)
            {
                Rectangle old = before[id];
                if (bounds.Location != old.Location)
                {
                    WriteBound(editor, file.Design, id, "Location", bounds.Location);
                }

                if (bounds.Size != old.Size)
                {
                    WriteBound(editor, file.Design, id, "Size", bounds.Size);
                }
            }
        }), cancellationToken).ConfigureAwait(false);
    }
}
