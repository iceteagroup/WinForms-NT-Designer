// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Design;

/// <summary>What the user can do with a selected control on the surface: move it, and from which edges resize it.</summary>
[Flags]
public enum SelectionRules
{
    /// <summary>Neither moved nor resized.</summary>
    None = 0,

    /// <summary>Resized from its top edge.</summary>
    TopSizeable = 1,

    /// <summary>Resized from its bottom edge.</summary>
    BottomSizeable = 2,

    /// <summary>Resized from its left edge.</summary>
    LeftSizeable = 4,

    /// <summary>Resized from its right edge.</summary>
    RightSizeable = 8,

    /// <summary>Resized from every edge and corner.</summary>
    AllSizeable = TopSizeable | BottomSizeable | LeftSizeable | RightSizeable,

    /// <summary>Moved by dragging.</summary>
    Moveable = 16,
}
