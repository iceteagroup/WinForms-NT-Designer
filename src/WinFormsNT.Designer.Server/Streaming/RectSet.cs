// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;

namespace WinFormsNT.Designer.Server.Streaming;

/// <summary>
///  Dirty rectangles waiting to be sent. Contained rectangles are dropped, overlapping or touching ones merged; past
///  <see cref="MaxCount"/> the set collapses into its bounding box, so a slow client gets fewer, larger updates
///.
/// </summary>
public sealed class RectSet
{
    public const int MaxCount = 16;

    private readonly List<Rectangle> _rects = [];

    public bool IsEmpty => _rects.Count == 0;

    public IReadOnlyList<Rectangle> Rects => _rects;

    public void Add(Rectangle rect)
    {
        if (rect.IsEmpty)
        {
            return;
        }

        // Merge with every rectangle it overlaps or touches, repeatedly (a merge can reach further rectangles).
        bool merged;
        do
        {
            merged = false;
            for (int i = _rects.Count - 1; i >= 0; i--)
            {
                Rectangle other = _rects[i];
                if (other.Contains(rect))
                {
                    return;
                }

                if (rect.Contains(other) || Touches(rect, other))
                {
                    rect = Rectangle.Union(rect, other);
                    _rects.RemoveAt(i);
                    merged = true;
                }
            }
        }
        while (merged);

        _rects.Add(rect);
        if (_rects.Count > MaxCount)
        {
            Rectangle bounds = _rects[0];
            foreach (Rectangle r in _rects)
            {
                bounds = Rectangle.Union(bounds, r);
            }

            _rects.Clear();
            _rects.Add(bounds);
        }
    }

    public void Clear() => _rects.Clear();

    /// <summary>The rectangles clipped to <paramref name="clip"/>; empty ones are dropped.</summary>
    public List<Rectangle> Clip(Rectangle clip)
    {
        List<Rectangle> result = [];
        foreach (Rectangle r in _rects)
        {
            Rectangle c = Rectangle.Intersect(r, clip);
            if (!c.IsEmpty)
            {
                result.Add(c);
            }
        }

        return result;
    }

    private static bool Touches(Rectangle a, Rectangle b)
        => a.Left <= b.Right && b.Left <= a.Right && a.Top <= b.Bottom && b.Top <= a.Bottom;
}
