// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Forms;

namespace WinFormsNT.Design;

/// <summary>
///  The designer of a control: how it is moved and resized on the surface and which lines it snaps by. The defaults
///  follow the control's own state: a docked control is not moved and resizes from its free edge only; a control that
///  sizes itself (AutoSize, unless it only grows) is not resized.
/// </summary>
public class ControlDesigner : ComponentDesigner
{
    /// <summary>The designed control.</summary>
    public Control Control => (Control)Component;

    /// <summary>Moving and resizing on the surface. The host also hides handles of edges the control cannot move.</summary>
    public virtual SelectionRules SelectionRules
    {
        get
        {
            Control control = Control;
            SelectionRules resize = control.AutoSize && !GrowsOnly(control) ? SelectionRules.None : SelectionRules.AllSizeable;
            return control.Dock switch
            {
                DockStyle.Fill => SelectionRules.None,
                DockStyle.Top => resize & SelectionRules.BottomSizeable,
                DockStyle.Bottom => resize & SelectionRules.TopSizeable,
                DockStyle.Left => resize & SelectionRules.RightSizeable,
                DockStyle.Right => resize & SelectionRules.LeftSizeable,
                _ => resize | SelectionRules.Moveable,
            };
        }
    }

    /// <summary>
    ///  The control's own snaplines beyond its edges (which the host adds, with its margins): for example the baseline of
    ///  its text. None by default.
    /// </summary>
    public virtual IReadOnlyList<SnapLine> SnapLines => [];

    /// <summary>The glyphs the designer paints itself over its control (none by default).</summary>
    public virtual IReadOnlyList<Adorner> Adorners => [];

    /// <summary>
    ///  The regions over the control that take the pointer or the keyboard (API level 2; none by default): grid lines
    ///  to drag, buttons to click, text typed in place. The host asks again after every change of the design or the
    ///  selection, shows the ones their <see cref="InputAdorner.Scope"/> allows, and runs the callback of the one the
    ///  user used inside a recorded change (one undo step). None are shown on a locked control, on a component
    ///  inherited read-only, or while the tab order is shown. For a click the control itself should get, use
    ///  <see cref="GetHitTest"/> instead.
    /// </summary>
    public virtual IReadOnlyList<InputAdorner> InputAdorners => [];

    /// <summary>
    ///  The places the control offers a component being dragged over it (API level 2; none by default). The page
    ///  shows the <see cref="DropSlot.Mark"/> of the first slot whose <see cref="DropSlot.Area"/> holds the pointer.
    ///  For controls dropped into a container the host places them itself: at the place the slot's
    ///  <see cref="DropSlot.Tag"/> names (a position in a flow layout panel, a table's cell), else by where they
    ///  were dropped, the slot only drawing the mark. For components the host does not place (a strip's items) the
    ///  drop calls <see cref="OnDrop"/>. Asked once when a drag begins, for one component dragged alone.
    /// </summary>
    /// <param name="dragged">The component being dragged; a new instance for a toolbox item.</param>
    /// <returns>The slots, in the designer's order.</returns>
    public virtual IReadOnlyList<DropSlot> GetDropSlots(IComponent dragged) => [];

    /// <summary>
    ///  A component the host does not place itself was dropped in <paramref name="slot"/> (API level 2): the designer
    ///  places it (moves a strip's item to that position). Called inside a recorded change, as an input adorner's
    ///  callback is. Does nothing by default.
    /// </summary>
    /// <param name="dragged">The component dropped.</param>
    /// <param name="slot">One of the slots <see cref="GetDropSlots"/> returned for it.</param>
    public virtual void OnDrop(IComponent dragged, DropSlot slot)
    {
    }

    /// <summary>Whether the control may be placed in a container whose designer is <paramref name="parent"/>.</summary>
    /// <param name="parent">The designer of the prospective parent.</param>
    /// <returns>True by default.</returns>
    public virtual bool CanBeParentedTo(ComponentDesigner parent) => true;

    /// <summary>
    ///  Whether a click at <paramref name="point"/> (in the control's client coordinates) goes to the control itself
    ///  rather than selecting it: a tab control's headers switch the page shown while designing. The designer delivers
    ///  the click to the control, then selects as usual. Beyond this, only <see cref="InputAdorners"/> take input on
    ///  the design surface.
    /// </summary>
    public virtual bool GetHitTest(System.Drawing.Point point) => false;

    /// <summary>Whether AutoSize only grows the control (<c>AutoSizeMode.GrowOnly</c>, buttons by default), so it can still be made larger by hand.</summary>
    /// <param name="control">The control.</param>
    /// <returns>True when its AutoSizeMode is GrowOnly.</returns>
    protected static bool GrowsOnly(Control control)
        => TypeDescriptor.GetProperties(control)["AutoSizeMode"]?.GetValue(control) is AutoSizeMode.GrowOnly;
}
