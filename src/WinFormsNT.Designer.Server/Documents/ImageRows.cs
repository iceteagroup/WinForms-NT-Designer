// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>The rows of the image dialogs' lists: the image's thumbnail, then its name.</summary>
internal static class ImageRows
{
    private const int Thumb = 16;

    /// <summary>Draws the rows of <paramref name="list"/> with the image <paramref name="imageAt"/> gives for each (null: none).</summary>
    public static void Show(ListBox list, Func<int, Image?> imageAt)
    {
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = Thumb + 6;
        list.DrawItem += (_, e) =>
        {
            e.DrawBackground();
            if (e.Index < 0 || e.Index >= list.Items.Count)
            {
                return;
            }

            // On the selected row the thumbnail keeps the list's own background, so that no image is lost in the highlight.
            Rectangle box = new(e.Bounds.X + 4, e.Bounds.Y + ((e.Bounds.Height - Thumb) / 2), Thumb, Thumb);
            if (imageAt(e.Index) is { } image)
            {
                if ((e.State & DrawItemState.Selected) != 0)
                {
                    e.Graphics.FillRectangle(SystemBrushes.Window, Rectangle.Inflate(box, 1, 1));
                }

                ImageIndexEditor.Fit(e.Graphics, image, box);
            }

            Rectangle text = new(box.Right + 6, e.Bounds.Y, e.Bounds.Right - box.Right - 6, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, list.Items[e.Index]?.ToString(), e.Font ?? list.Font, text, e.ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        };
    }
}
