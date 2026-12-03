// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;

namespace WinFormsNT.Design;

/// <summary>
///  A place a control offers a dragged component (a table's cell, a position in a flow, a gap between a strip's items;
///  API level 2), returned by <see cref="ControlDesigner.GetDropSlots"/>. While the pointer is in <see cref="Area"/>
///  the designer's page draws <see cref="Mark"/> (a bar or a box). Both are relative to the control's top-left corner,
///  in design units. Areas may overlap: the first slot of the list whose area holds the pointer is the one.
/// </summary>
/// <param name="Area">Where the pointer selects this slot.</param>
/// <param name="Mark">What is drawn while it does: a rectangle at most 4 units thin is a bar, a larger one a box.</param>
/// <param name="Tag">
///  The designer's own data for <see cref="ControlDesigner.OnDrop"/>; not sent to the page. For a control dropped
///  into a layout panel, which the host places itself, the tag may name the place: on a
///  <see cref="System.Windows.Forms.FlowLayoutPanel"/> an <see cref="int"/> is the index among its designed
///  controls, counted without the dragged one (the order of their <c>Controls.Add</c> statements), and on a
///  <see cref="System.Windows.Forms.TableLayoutPanel"/> a
///  <see cref="System.Windows.Forms.TableLayoutPanelCellPosition"/> is the cell. On any other container, and with
///  any other tag or none, the slot only draws its mark and the control is placed by where it was dropped.
/// </param>
public sealed record DropSlot(Rectangle Area, Rectangle Mark, object? Tag = null);
