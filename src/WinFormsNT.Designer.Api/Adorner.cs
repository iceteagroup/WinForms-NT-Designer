// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;

namespace WinFormsNT.Design;

/// <summary>
///  A glyph a designer paints itself (a badge, a guide, a hint over its control): painted by the designer server into
///  the glyph layer above the surface and streamed with it. Standard glyphs (selection, handles) are the client's.
/// </summary>
public abstract class Adorner
{
    /// <summary>Where the adorner is, relative to its control's top-left corner, in design units.</summary>
    public abstract Rectangle Bounds { get; }

    /// <summary>Paints the adorner; the graphics' origin is the adorner's top-left corner.</summary>
    /// <param name="graphics">Where to paint, clipped to <see cref="Bounds"/>' size.</param>
    public abstract void Paint(Graphics graphics);
}
