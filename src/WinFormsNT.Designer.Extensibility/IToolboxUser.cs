// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Design;

/// <summary>
///  A root designer that decides in code which toolbox items its design takes, as Visual Studio's
///  <c>System.Drawing.Design.IToolboxUser</c>: the toolbox asks it for an item when the item and the designer share a
///  <see cref="System.ComponentModel.ToolboxItemFilterAttribute"/> filter string of type
///  <see cref="System.ComponentModel.ToolboxItemFilterType.Custom"/> (on either side). Since API level 3.
/// </summary>
public interface IToolboxUser
{
    /// <summary>Whether the design takes a component of <paramref name="toolType"/> from the toolbox.</summary>
    /// <param name="toolType">The type the toolbox item creates.</param>
    /// <returns>True to offer the item; false to leave it out of the toolbox.</returns>
    bool GetToolSupported(Type toolType);
}
