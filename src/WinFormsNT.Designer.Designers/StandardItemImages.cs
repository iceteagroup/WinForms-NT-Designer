// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Drawing.Drawing2D;

namespace WinFormsNT.Design.Designers;

/// <summary>
///  The 16 x 16 images of the standard items (Insert Standard Items): New, Open, Save, Print, Print Preview, Cut, Copy,
///  Paste and Help, drawn here (the designer's own drawings), on a transparent background.
/// </summary>
internal static class StandardItemImages
{
    private static readonly Color s_ink = Color.FromArgb(64, 64, 64);
    private static readonly Color s_paper = Color.White;
    private static readonly Color s_blue = Color.FromArgb(0, 114, 198);
    private static readonly Color s_folder = Color.FromArgb(232, 180, 64);

    /// <summary>The image of a standard item by its name in the menus' and the tool strip's lists ("&amp;New", "C&amp;ut"), or null.</summary>
    public static Bitmap? For(string text) => text.Replace("&", "", StringComparison.Ordinal) switch
    {
        "New" => Draw(New),
        "Open" => Draw(Open),
        "Save" => Draw(Save),
        "Print" => Draw(Print),
        "Print Preview" => Draw(Preview),
        "Cut" => Draw(Cut),
        "Copy" => Draw(Copy),
        "Paste" => Draw(Paste),
        "Help" => Draw(Help),
        _ => null,
    };

    private static Bitmap Draw(Action<Graphics> draw)
    {
        Bitmap bitmap = new(16, 16, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        draw(g);
        return bitmap;
    }

    private static void Page(Graphics g, float x, float y, float w, float h)
    {
        PointF[] outline = [new(x, y), new(x + w - 4, y), new(x + w, y + 4), new(x + w, y + h), new(x, y + h)];
        using SolidBrush paper = new(s_paper);
        using Pen ink = new(s_ink);
        g.FillPolygon(paper, outline);
        g.DrawPolygon(ink, outline);
        g.DrawLines(ink, [new PointF(x + w - 4, y), new PointF(x + w - 4, y + 4), new PointF(x + w, y + 4)]);
    }

    private static void New(Graphics g)
    {
        Page(g, 2.5f, 0.5f, 10, 14);
        using SolidBrush star = new(Color.FromArgb(240, 190, 30));
        g.FillEllipse(star, 9, 9, 6, 6);
    }

    private static void Open(Graphics g)
    {
        using SolidBrush folder = new(s_folder);
        using Pen ink = new(s_ink);
        g.FillRectangle(folder, 1, 4, 13, 10);
        g.DrawRectangle(ink, 0.5f, 3.5f, 13, 10);
        PointF[] flap = [new(3, 7.5f), new(15.5f, 7.5f), new(13, 13.5f), new(0.5f, 13.5f)];
        using SolidBrush front = new(Color.FromArgb(248, 210, 110));
        g.FillPolygon(front, flap);
        g.DrawPolygon(ink, flap);
        g.DrawLine(ink, 0.5f, 3.5f, 4.5f, 2.5f);
    }

    private static void Save(Graphics g)
    {
        using SolidBrush body = new(s_blue);
        using SolidBrush label = new(s_paper);
        using SolidBrush shutter = new(Color.FromArgb(200, 210, 220));
        using Pen ink = new(s_ink);
        g.FillRectangle(body, 1, 1, 14, 14);
        g.FillRectangle(label, 3, 2, 10, 6);
        g.FillRectangle(shutter, 4, 10, 8, 5);
        g.DrawRectangle(ink, 0.5f, 0.5f, 14, 14);
    }

    private static void Print(Graphics g)
    {
        using Pen ink = new(s_ink);
        using SolidBrush body = new(Color.FromArgb(160, 160, 160));
        Page(g, 4.5f, 0.5f, 7, 6);
        g.FillRectangle(body, 1, 6, 14, 6);
        g.DrawRectangle(ink, 0.5f, 5.5f, 14, 6);
        using SolidBrush paper = new(s_paper);
        g.FillRectangle(paper, 4, 10, 8, 5);
        g.DrawRectangle(ink, 3.5f, 9.5f, 8, 5);
    }

    private static void Preview(Graphics g)
    {
        Page(g, 1.5f, 0.5f, 10, 13);
        using Pen lens = new(s_blue, 1.5f);
        g.DrawEllipse(lens, 7, 7, 5, 5);
        g.DrawLine(lens, 11.5f, 11.5f, 15, 15);
    }

    private static void Cut(Graphics g)
    {
        using Pen blade = new(s_ink, 1.2f);
        g.DrawLine(blade, 4, 1, 10, 10);
        g.DrawLine(blade, 11, 1, 5, 10);
        using Pen handle = new(s_blue, 1.5f);
        g.DrawEllipse(handle, 1.5f, 10, 4, 4);
        g.DrawEllipse(handle, 9.5f, 10, 4, 4);
    }

    private static void Copy(Graphics g)
    {
        Page(g, 0.5f, 0.5f, 9, 11);
        Page(g, 5.5f, 4.5f, 9, 11);
    }

    private static void Paste(Graphics g)
    {
        using SolidBrush board = new(Color.FromArgb(176, 124, 72));
        using Pen ink = new(s_ink);
        g.FillRectangle(board, 1, 2, 10, 13);
        g.DrawRectangle(ink, 0.5f, 1.5f, 10, 13);
        using SolidBrush clip = new(Color.FromArgb(200, 200, 200));
        g.FillRectangle(clip, 3, 0, 6, 3);
        g.DrawRectangle(ink, 3.5f, 0.5f, 5, 2);
        Page(g, 6.5f, 5.5f, 9, 10);
    }

    private static void Help(Graphics g)
    {
        using SolidBrush circle = new(s_blue);
        g.FillEllipse(circle, 0.5f, 0.5f, 15, 15);
        using Font font = new(FontFamily.GenericSansSerif, 9, FontStyle.Bold, GraphicsUnit.Pixel);
        using SolidBrush mark = new(Color.White);
        using StringFormat center = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("?", font, mark, new RectangleF(0, 0, 16, 16), center);
    }
}
