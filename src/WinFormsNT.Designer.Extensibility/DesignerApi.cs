// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Design;

/// <summary>
///  The level of this API, for a design assembly that wants to know what the designer it runs in offers. Level 1 is
///  the API before input adorners; level 2 adds <see cref="InputAdorner"/> and its kinds, <see cref="DropSlot"/>,
///  <see cref="ControlDesigner.GetDropSlots"/> and <see cref="ControlDesigner.OnDrop"/>, the property helpers of
///  <see cref="ComponentDesigner"/>, <see cref="NewComponentValues.AddChild"/> and
///  <see cref="NewComponentValues.AddItem"/>, <see cref="SnapLine.Priority"/> and
///  <see cref="DesignerActionList.AutoShow"/> (docs/EXTENDING.md, "Since API level 2"); level 3 adds
///  <see cref="IToolboxUser"/> ("Since API level 3"); level 4 adds <see cref="DesignerActionService"/> and
///  <see cref="DesignerActionUIService"/> ("Since API level 4").
/// </summary>
public static class DesignerApi
{
    /// <summary>
    ///  The API level of the designer the design assembly runs in: 4. A property, not a constant, so that a design
    ///  assembly reads the running designer's level and not the one it was compiled against.
    /// </summary>
    public static int Level => 4;
}
