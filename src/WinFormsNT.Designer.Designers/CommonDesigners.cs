// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Design.Designers;

/// <summary>
///  Text boxes: a single-line box's height follows its font (AutoSize applies to the height only, and not to a multiline
///  box), so it resizes sideways only; the baseline is below the border and the edit's one-pixel margin.
/// </summary>
public class TextBoxDesigner : ControlDesigner
{
    /// <inheritdoc/>
    public override SelectionRules SelectionRules
    {
        get
        {
            TextBoxBase box = (TextBoxBase)Control;
            SelectionRules rules = DockRules(Control);
            return box.Multiline || !box.AutoSize ? rules : rules & (SelectionRules.Moveable | SelectionRules.LeftSizeable | SelectionRules.RightSizeable);
        }
    }

    /// <inheritdoc/>
    public override IReadOnlyList<SnapLine> SnapLines
    {
        get
        {
            TextBoxBase box = (TextBoxBase)Control;
            BorderStyle border = box is TextBox t ? t.BorderStyle : box.BorderStyle;
            return [TextLayout.Baseline(Control, TextLayout.BorderTop(border) + 1)];
        }
    }

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => Control switch
    {
        TextBox box => [new TextBoxActions(box)],
        MaskedTextBox masked => [new MaskedTextBoxActions(masked)],
        RichTextBox => [new DockActions(Control)],
        _ => [],
    };

    /// <summary>The rules a control gets from its dock alone (every edge when not docked).</summary>
    internal static SelectionRules DockRules(Control control) => control.Dock switch
    {
        DockStyle.Fill => SelectionRules.None,
        DockStyle.Top => SelectionRules.BottomSizeable,
        DockStyle.Bottom => SelectionRules.TopSizeable,
        DockStyle.Left => SelectionRules.RightSizeable,
        DockStyle.Right => SelectionRules.LeftSizeable,
        _ => SelectionRules.AllSizeable | SelectionRules.Moveable,
    };
}

/// <summary>Controls whose height follows their font (combo boxes, up-downs, date pickers): resized sideways only, text centered.</summary>
public class FixedHeightDesigner : ControlDesigner
{
    /// <inheritdoc/>
    public override SelectionRules SelectionRules
        => Control is ComboBox { DropDownStyle: ComboBoxStyle.Simple }
            ? base.SelectionRules
            : TextBoxDesigner.DockRules(Control) & (SelectionRules.Moveable | SelectionRules.LeftSizeable | SelectionRules.RightSizeable);

    /// <inheritdoc/>
    public override IReadOnlyList<SnapLine> SnapLines => [TextLayout.Baseline(Control, TextLayout.Centered(Control))];
}

/// <summary>Labels: the baseline from padding, border and alignment; a new label sizes itself and shows its name.</summary>
public class LabelDesigner : ControlDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<SnapLine> SnapLines
    {
        get
        {
            Label label = (Label)Control;
            int top = label.Padding.Top + TextLayout.BorderTop(label.BorderStyle) + TextLayout.Aligned(label.TextAlign, label.ClientSize.Height - label.Padding.Vertical, label.Font.Height);
            return [TextLayout.Baseline(label, top)];
        }
    }

    /// <inheritdoc/>
    public override void InitializeNewComponent(NewComponentValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        values.Set(nameof(Label.AutoSize), true);
        values.Set(nameof(Label.Text), values.Name);
    }
}

/// <summary>
///  Buttons, check boxes and radio buttons: the baseline from padding and alignment; a new one shows its name and uses
///  visual styles, and check boxes and radio buttons size themselves.
/// </summary>
public class ButtonBaseDesigner : ControlDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<SnapLine> SnapLines
    {
        get
        {
            ButtonBase button = (ButtonBase)Control;
            int top = button.Padding.Top + TextLayout.Aligned(button.TextAlign, button.ClientSize.Height - button.Padding.Vertical, button.Font.Height);
            return [TextLayout.Baseline(button, top)];
        }
    }

    /// <inheritdoc/>
    public override void InitializeNewComponent(NewComponentValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (Control is CheckBox or RadioButton)
        {
            values.Set(nameof(ButtonBase.AutoSize), true);
        }

        values.Set(nameof(ButtonBase.Text), values.Name);
        values.Set(nameof(ButtonBase.UseVisualStyleBackColor), true);
    }
}

/// <summary>Panels (and the layout panels), tab controls and user controls placed on a form: containers.</summary>
public class PanelDesigner : ParentControlDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new DockActions(Control)];
}

/// <summary>
///  Split containers: a smart tag that turns the splitter. The split container takes no children itself; its panels do
///  (they are its parts), so it is not a container.
/// </summary>
public class SplitContainerDesigner : ControlDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new SplitContainerActions((SplitContainer)Control), new DockActions(Control)];

    /// <summary>
    ///  The splitter, dragged across its panels (always offered): the drop sets <c>SplitterDistance</c>. Each panel
    ///  keeps its minimum size. None while the splitter is fixed or a panel is collapsed.
    /// </summary>
    public override IReadOnlyList<InputAdorner> InputAdorners
    {
        get
        {
            SplitContainer split = (SplitContainer)Control;
            Rectangle splitter = split.SplitterRectangle;
            if (split.IsSplitterFixed || split.Panel1Collapsed || split.Panel2Collapsed || splitter.Width <= 0 || splitter.Height <= 0)
            {
                return [];
            }

            // How far the splitter can go into each panel, and which way the first panel lies (a vertical splitter of a
            // right-to-left container has it on the right: the distance then grows to the left).
            bool vertical = split.Orientation == Orientation.Vertical;
            int into1 = Math.Max(0, (vertical ? split.Panel1.Width : split.Panel1.Height) - split.Panel1MinSize);
            int into2 = Math.Max(0, (vertical ? split.Panel2.Width : split.Panel2.Height) - split.Panel2MinSize);
            bool mirrored = vertical && split.Panel1.Left > split.Panel2.Left;
            if (into1 == 0 && into2 == 0)
            {
                return [];
            }

            Point origin = ClientOrigin(split);
            splitter.Offset(origin);
            return
            [
                new DragAdorner("splitter", splitter, vertical ? DragAxis.Horizontal : DragAxis.Vertical, delta => MoveSplitter(vertical ? delta.X : delta.Y, mirrored))
                {
                    Scope = AdornerScope.Always,
                    Cursor = vertical ? AdornerCursor.SizeHorizontal : AdornerCursor.SizeVertical,
                    Minimum = mirrored ? -into2 : -into1,
                    Maximum = mirrored ? into1 : into2,
                },
            ];
        }
    }

    /// <summary>Moves the splitter by a distance along its axis, in whole steps of <c>SplitterIncrement</c>.</summary>
    private void MoveSplitter(int delta, bool mirrored)
    {
        SplitContainer split = (SplitContainer)Control;
        int step = Math.Max(1, split.SplitterIncrement);
        delta -= delta % step;
        if (delta != 0)
        {
            SetProperty(nameof(SplitContainer.SplitterDistance), split.SplitterDistance + (mirrored ? -delta : delta));
        }
    }

    /// <summary>Where a control's client area starts, from the control's top-left corner (inside its border).</summary>
    internal static Point ClientOrigin(Control control)
    {
        if (control.Parent is not { } parent)
        {
            return Point.Empty;
        }

        Point client = control.PointToScreen(Point.Empty);
        Point corner = parent.PointToScreen(control.Location);
        return new Point(client.X - corner.X, client.Y - corner.Y);
    }
}

/// <summary>A text box's smart tag: Multiline.</summary>
public sealed class TextBoxActions(TextBox textBox) : DesignerActionList(textBox)
{
    /// <summary>Whether the text box shows several lines.</summary>
    public bool Multiline
    {
        get => (bool)GetProperty(nameof(TextBox.Multiline))!;
        set => SetProperty(nameof(TextBox.Multiline), value);
    }

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems() => [new DesignerActionPropertyItem(nameof(Multiline), "MultiLine")];
}

/// <summary>A split container's smart tag: turn the splitter.</summary>
public sealed class SplitContainerActions(SplitContainer split) : DesignerActionList(split)
{
    /// <summary>Turns the splitter (vertical to horizontal and back).</summary>
    public void ToggleOrientation()
        => SetProperty(nameof(SplitContainer.Orientation), (Orientation)GetProperty(nameof(SplitContainer.Orientation))! == Orientation.Vertical ? Orientation.Horizontal : Orientation.Vertical);

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
        => [new DesignerActionMethodItem(nameof(ToggleOrientation), (Orientation)GetProperty(nameof(SplitContainer.Orientation))! == Orientation.Vertical ? "Horizontal splitter orientation" : "Vertical splitter orientation")];
}

/// <summary>Group boxes: containers; a new one shows its name.</summary>
public class GroupBoxDesigner : ParentControlDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new DockActions(Control)];

    /// <inheritdoc/>
    public override void InitializeNewComponent(NewComponentValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        values.Set(nameof(GroupBox.Text), values.Name);
    }
}

/// <summary>Tab controls: a click on a tab's header shows that page while designing (the source keeps its SelectedIndex).</summary>
public class TabControlDesigner : ParentControlDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new TabControlActions((TabControl)Control), new DockActions(Control)];

    /// <inheritdoc/>
    /// <remarks>A new tab control has two pages, each titled with its name, as the smart tag's Add Tab makes them.</remarks>
    public override void InitializeNewComponent(NewComponentValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        for (int i = 0; i < 2; i++)
        {
            NewComponentValues page = values.AddChild(typeof(TabPage), nameof(TabControl.TabPages));
            page.Set(nameof(TabPage.Padding), new Padding(3));
            page.Set(nameof(TabPage.Text), page.Name);
            page.Set(nameof(TabPage.UseVisualStyleBackColor), true);
        }

        values.Set(nameof(TabControl.SelectedIndex), 0);
    }

    /// <inheritdoc/>
    public override bool GetHitTest(System.Drawing.Point point)
    {
        TabControl tabs = (TabControl)Control;
        for (int i = 0; i < tabs.TabCount; i++)
        {
            if (tabs.GetTabRect(i).Contains(point))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>A tab control's smart tag: Add Tab and Remove Tab (the page shown), with the designer host.</summary>
public sealed class TabControlActions(TabControl tabs) : DesignerActionList(tabs)
{
    /// <inheritdoc/>
    /// <remarks>A new tab control shows its smart tag: adding and removing pages is what it needs first.</remarks>
    public override bool AutoShow => true;

    /// <summary>Adds a page after the others, named and titled as Visual Studio does (<c>tabPage3</c>), and shows it.</summary>
    public void AddTab()
    {
        IDesignerHost host = (IDesignerHost)(GetService(typeof(IDesignerHost)) ?? throw new InvalidOperationException("The design has no designer host."));
        TabPage page = (TabPage)host.CreateComponent(typeof(TabPage));
        page.Text = page.Name;
        page.Padding = new Padding(3);
        page.UseVisualStyleBackColor = true;
        page.TabIndex = tabs.TabCount;
        tabs.TabPages.Add(page);
        tabs.SelectedTab = page;
    }

    /// <summary>Removes the page shown, with its controls.</summary>
    public void RemoveTab()
    {
        if (tabs.SelectedTab is not { } page)
        {
            return;
        }

        IDesignerHost host = (IDesignerHost)(GetService(typeof(IDesignerHost)) ?? throw new InvalidOperationException("The design has no designer host."));
        host.DestroyComponent(page);
    }

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
        => tabs.TabCount > 0
            ? [new DesignerActionMethodItem(nameof(AddTab), "Add Tab"), new DesignerActionMethodItem(nameof(RemoveTab), "Remove Tab")]
            : [new DesignerActionMethodItem(nameof(AddTab), "Add Tab")];
}

/// <summary>A split container's panels: containers placed by their split container, so neither moved nor resized.</summary>
public class SplitterPanelDesigner : ParentControlDesigner
{
    /// <inheritdoc/>
    public override SelectionRules SelectionRules => SelectionRules.None;
}

/// <summary>Tab pages: containers placed by their tab control, so neither moved nor resized.</summary>
public class TabPageDesigner : ParentControlDesigner
{
    /// <inheritdoc/>
    public override SelectionRules SelectionRules => SelectionRules.None;
}
