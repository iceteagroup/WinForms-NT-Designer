// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The grid's dots: with Snap to Grid on, every container of the form (the root, a panel, a group
///  box, a tab page, a split container's panel; not a flow or table panel, which place their controls themselves)
///  shows a dot at each grid step of its display rectangle. They are painted by the container's own Paint, so they
///  are under its controls, as Visual Studio shows them; they are part of the frame, never of the source. UI thread.
/// </summary>
internal sealed class DesignGridDots
{
    private readonly HashSet<Control> _hooked = new(ReferenceEqualityComparer.Instance);
    private LoadedDesign? _design;
    private bool _shown;
    private int _size = 8;

    /// <summary>
    ///  Hooks the containers of <paramref name="design"/> not hooked yet and, when the grid's dots appear, go or change
    ///  size, repaints them. Called after every change of the selection or of the grid: cheap when nothing changed.
    /// </summary>
    public void Sync(LoadedDesign design, GridSettings grid)
    {
        if (!ReferenceEquals(design, _design))
        {
            // A reload: the old controls are gone with their design.
            foreach (Control old in _hooked)
            {
                old.Paint -= OnPaint;
            }

            _hooked.Clear();
            _design = design;
        }

        foreach (IComponent component in design.Container.Components)
        {
            if (component is Control control && ShowsDots(design, control) && _hooked.Add(control))
            {
                control.Paint += OnPaint;
                if (_shown)
                {
                    control.Invalidate();
                }
            }
        }

        int size = Math.Max(2, (int)Math.Round(grid.Size));
        if (grid.SnapToGrid != _shown || (grid.SnapToGrid && size != _size))
        {
            _shown = grid.SnapToGrid;
            _size = size;
            foreach (Control control in _hooked)
            {
                control.Invalidate();
            }
        }
    }

    /// <summary>Whether the control shows the dots: a container whose designer places its controls where they are dropped.</summary>
    internal static bool ShowsDots(LoadedDesign design, Control control)
        => control is not (TableLayoutPanel or FlowLayoutPanel) && DesignGeometry.IsContainer(design, control);

    /// <summary>The dots' color on <paramref name="back"/>: black on a light background, white on a dark one.</summary>
    internal static Color DotColor(Color back) => back.GetBrightness() < 0.5f ? Color.White : Color.Black;

    /// <summary>The dots' points in a display rectangle: every <paramref name="size"/> from its top-left corner, inside it.</summary>
    internal static IEnumerable<Point> Dots(Rectangle display, int size)
    {
        for (int y = display.Top; y < display.Bottom; y += size)
        {
            for (int x = display.Left; x < display.Right; x += size)
            {
                yield return new Point(x, y);
            }
        }
    }

    private void OnPaint(object? sender, PaintEventArgs e)
    {
        if (!_shown || sender is not Control control)
        {
            return;
        }

        Rectangle display = control.DisplayRectangle;
        Rectangle area = Rectangle.Intersect(display, e.ClipRectangle);
        if (area.IsEmpty)
        {
            return;
        }

        using SolidBrush brush = new(DotColor(control.BackColor));
        // Only the rows and columns of the dirty area: the grid stays anchored to the display rectangle's corner.
        int left = display.Left + ((area.Left - display.Left + _size - 1) / _size * _size);
        int top = display.Top + ((area.Top - display.Top + _size - 1) / _size * _size);
        for (int y = top; y < area.Bottom; y += _size)
        {
            for (int x = left; x < area.Right; x += _size)
            {
                e.Graphics.FillRectangle(brush, x, y, 1, 1);
            }
        }
    }
}
