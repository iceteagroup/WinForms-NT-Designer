// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Windows.Forms;

namespace WinFormsNT.Design;

/// <summary>
///  The designer of a control that holds other controls on the surface (a panel, a group box, a tab page): controls
///  can be dropped into it, and snap to its padding.
/// </summary>
public class ParentControlDesigner : ControlDesigner
{
    /// <summary>
    ///  The padding children snap to, inside the client area, before their own margins (the control's Padding by
    ///  default).
    /// </summary>
    public virtual Padding DesignPadding => Control.Padding;

    /// <summary>Whether <paramref name="control"/> may be dropped into this container (any control but a form, by default).</summary>
    /// <param name="control">The control being dropped.</param>
    /// <returns>Whether the drop is allowed.</returns>
    public virtual bool CanParent(Control control) => control is not Form && control != Control;

    /// <summary>
    ///  A click on the scroll bars of a scrolling container (AutoScroll, scroll bars shown) goes to the container, so
    ///  it scrolls while designing as it does in Visual Studio; the scroll position is not part of the design.
    /// </summary>
    /// <param name="point">The point, in the control's client coordinates.</param>
    /// <returns>Whether the point is on a scroll bar shown.</returns>
    public override bool GetHitTest(System.Drawing.Point point) => Control is ScrollableControl { AutoScroll: true } scrollable && OnScrollBar(scrollable, point);

    /// <summary>Whether a point (client coordinates) is on a scroll bar the control shows: right of or below the client area.</summary>
    /// <param name="scrollable">The scrolling control.</param>
    /// <param name="point">The point, in its client coordinates.</param>
    /// <returns>Whether the point is on a shown scroll bar.</returns>
    public static bool OnScrollBar(ScrollableControl scrollable, System.Drawing.Point point)
    {
        System.Drawing.Size client = scrollable.ClientSize;
        bool vertical = scrollable.VerticalScroll.Visible && point.X >= client.Width && point.Y >= 0 && point.Y < client.Height;
        bool horizontal = scrollable.HorizontalScroll.Visible && point.Y >= client.Height && point.X >= 0 && point.X < client.Width;
        return vertical || horizontal;
    }
}

/// <summary>
///  The designer of the root of a design (the form or user control being designed): it sits at the surface's origin,
///  resizes from its right and bottom edges, and its children keep Visual Studio's distance from its edges.
/// </summary>
public class DocumentDesigner : ParentControlDesigner
{
    /// <summary>The padding a root without padding of its own gets.</summary>
    public const int DefaultPadding = 9;

    /// <inheritdoc/>
    public override SelectionRules SelectionRules => SelectionRules.RightSizeable | SelectionRules.BottomSizeable;

    /// <inheritdoc/>
    public override Padding DesignPadding => Control.Padding == Padding.Empty ? new Padding(DefaultPadding) : Control.Padding;
}
