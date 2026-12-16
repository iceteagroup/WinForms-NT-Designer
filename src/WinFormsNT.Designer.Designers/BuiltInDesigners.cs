// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Forms;

namespace WinFormsNT.Design.Designers;

/// <summary>
///  The built-in designers by component type: the designer of the nearest base type listed, a
///  <see cref="DocumentDesigner"/> for the root, <see cref="ControlDesigner"/> for other controls and
///  <see cref="ComponentDesigner"/> for other components.
/// </summary>
public static class BuiltInDesigners
{
    private static readonly (Type Component, Type Designer)[] s_designers =
    [
        (typeof(TextBoxBase), typeof(TextBoxDesigner)),
        (typeof(ComboBox), typeof(ComboBoxDesigner)),
        (typeof(ListBox), typeof(ListBoxDesigner)),
        (typeof(PictureBox), typeof(PictureBoxDesigner)),
        (typeof(FlowLayoutPanel), typeof(FlowLayoutPanelDesigner)),
        (typeof(ImageList), typeof(ImageListDesigner)),
        (typeof(ListView), typeof(ListViewDesigner)),
        (typeof(TreeView), typeof(TreeViewDesigner)),
        (typeof(DataGridView), typeof(DataGridViewDesigner)),
        (typeof(UpDownBase), typeof(FixedHeightDesigner)),
        (typeof(DateTimePicker), typeof(FixedHeightDesigner)),
        (typeof(Label), typeof(LabelDesigner)),
        (typeof(ButtonBase), typeof(ButtonBaseDesigner)),
        (typeof(GroupBox), typeof(GroupBoxDesigner)),
        (typeof(TabPage), typeof(TabPageDesigner)),
        (typeof(SplitterPanel), typeof(SplitterPanelDesigner)),
        (typeof(ToolStrip), typeof(ToolStripDesigner)),
        (typeof(TableLayoutPanel), typeof(TableLayoutPanelDesigner)),
        (typeof(Panel), typeof(PanelDesigner)),
        (typeof(TabControl), typeof(TabControlDesigner)),
        (typeof(SplitContainer), typeof(SplitContainerDesigner)),
        (typeof(DataRepeater), typeof(DataRepeaterDesigner)),
        (typeof(DataRepeaterItem), typeof(DataRepeaterItemDesigner)),
        (typeof(UserControl), typeof(PanelDesigner)),
    ];

    /// <summary>The built-in designer type for a component of <paramref name="componentType"/>.</summary>
    /// <param name="componentType">The component's type.</param>
    /// <param name="isRoot">Whether the component is the root of the design.</param>
    /// <returns>A type deriving from <see cref="ComponentDesigner"/>, with a public parameterless constructor.</returns>
    public static Type DesignerType(Type componentType, bool isRoot)
    {
        ArgumentNullException.ThrowIfNull(componentType);
        if (isRoot)
        {
            return typeof(DocumentDesigner);
        }

        for (Type? type = componentType; type is not null; type = type.BaseType)
        {
            foreach ((Type component, Type designer) in s_designers)
            {
                if (component == type)
                {
                    return designer;
                }
            }
        }

        return typeof(Control).IsAssignableFrom(componentType) ? typeof(ControlDesigner) : typeof(ComponentDesigner);
    }

    /// <summary>Creates and initializes the built-in designer of <paramref name="component"/>.</summary>
    /// <param name="component">The component.</param>
    /// <param name="isRoot">Whether the component is the root of the design.</param>
    /// <returns>The initialized designer.</returns>
    public static ComponentDesigner Create(IComponent component, bool isRoot)
    {
        ArgumentNullException.ThrowIfNull(component);
        ComponentDesigner designer = (ComponentDesigner)Activator.CreateInstance(DesignerType(component.GetType(), isRoot))!;
        designer.Initialize(component);
        return designer;
    }
}
