// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using WinFormsNT.Designer.Core.Platform;

namespace WinFormsNT.Designer.Core.Rendering;

/// <summary>
///  The pixels of one design window, kept as RGBA8 (the frame payload layout) and updated on every present.
///  Pixels are composited over an opaque <see cref="Background"/>, the design area behind the form, so every pixel
///  sent to the client is opaque (window chrome has transparent rounded corners). Readers on other threads copy
///  rectangles out under the lock; <see cref="Changed"/> tells them what changed (device pixels).
/// </summary>
public sealed class SurfacePixels : IDisposable
{
    private readonly object _lock = new();
    private DesignWindow _window;
    private byte[] _rgba = [];
    private readonly bool _opaque;

    /// <param name="window">The window whose presents are followed.</param>
    /// <param name="background">The color behind the window.</param>
    /// <param name="opaque">
    ///  False keeps the window's transparency (straight alpha) instead of compositing it over
    ///  <paramref name="background"/>: a popup shown over another surface lets that surface show through.
    /// </param>
    public SurfacePixels(DesignWindow window, Color background, bool opaque = true)
    {
        _window = window;
        _opaque = opaque;
        Background = Color.FromArgb(255, background);
        window.Presented += OnPresented;
    }

    /// <summary>
    ///  Takes the window's surface as it is now: for a window that was presented before this object followed it
    ///  (nothing may present it again soon). Nothing happens when it has none yet. UI thread.
    /// </summary>
    public void TakeSurface()
    {
        if (_window.Inner.Surface is { } surface)
        {
            OnPresented(_window, surface, new Rectangle(Point.Empty, surface.Size));
        }
    }

    /// <summary>The opaque color behind the window.</summary>
    public Color Background { get; private set; }

    /// <summary>
    ///  Changes the color behind the window (the client's theme changed): the next present replaces every pixel,
    ///  composited over the new color. UI thread.
    /// </summary>
    public void SetBackground(Color background)
    {
        lock (_lock)
        {
            Background = Color.FromArgb(255, background);
            Size = Size.Empty;
        }
    }

    /// <summary>The size in device pixels.</summary>
    public Size Size { get; private set; }

    /// <summary>Device pixels per design unit of the last present.</summary>
    public float Scale { get; private set; } = 1;

    /// <summary>
    ///  Raised on the UI thread after pixels changed: the rectangle in device pixels, and whether the size or scale
    ///  changed (every pixel is new then).
    /// </summary>
    public event Action<Rectangle, bool>? Changed;

    /// <summary>Copies <paramref name="area"/> (inside <see cref="Size"/>) into <paramref name="target"/>, rows packed.</summary>
    public void CopyTo(Rectangle area, Span<byte> target)
    {
        int rowBytes = area.Width * 4;
        if (target.Length < rowBytes * area.Height)
        {
            throw new ArgumentException("The target is too small.", nameof(target));
        }

        lock (_lock)
        {
            if (!new Rectangle(Point.Empty, Size).Contains(area))
            {
                throw new ArgumentOutOfRangeException(nameof(area), $"{area} is outside the {Size} surface.");
            }

            int stride = Size.Width * 4;
            for (int y = 0; y < area.Height; y++)
            {
                _rgba.AsSpan(((area.Y + y) * stride) + (area.X * 4), rowBytes).CopyTo(target.Slice(y * rowBytes, rowBytes));
            }
        }
    }

    private void OnPresented(DesignWindow window, Bitmap surface, Rectangle dirty)
    {
        bool resized;
        lock (_lock)
        {
            resized = surface.Width != Size.Width || surface.Height != Size.Height || window.Scale != Scale;
            if (resized)
            {
                Size = surface.Size;
                Scale = window.Scale;
                _rgba = new byte[Size.Width * Size.Height * 4];
                dirty = new Rectangle(Point.Empty, Size);
            }

            dirty.Intersect(new Rectangle(Point.Empty, Size));
            if (dirty.IsEmpty)
            {
                return;
            }

            CopyFromBitmap(surface, dirty);
        }

        Changed?.Invoke(dirty, resized);
    }

    /// <summary>Copies a rectangle of a 32bpp ARGB bitmap (memory order B, G, R, A) and swaps it to R, G, B, A.</summary>
    private void CopyFromBitmap(Bitmap surface, Rectangle area)
    {
        BitmapData data = surface.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int rowBytes = area.Width * 4;
            int stride = Size.Width * 4;
            for (int y = 0; y < area.Height; y++)
            {
                Span<byte> row = _rgba.AsSpan(((area.Y + y) * stride) + (area.X * 4), rowBytes);
                Marshal.Copy(data.Scan0 + (y * data.Stride), _rgba, ((area.Y + y) * stride) + (area.X * 4), rowBytes);
                SwapRedBlue(row);
                if (_opaque)
                {
                    CompositeOver(row, Background);
                }
            }
        }
        finally
        {
            surface.UnlockBits(data);
        }
    }

    /// <summary>B, G, R, A to R, G, B, A in place.</summary>
    public static void SwapRedBlue(Span<byte> pixels)
    {
        Span<uint> words = MemoryMarshal.Cast<byte, uint>(pixels);
        for (int i = 0; i < words.Length; i++)
        {
            uint p = BitConverter.IsLittleEndian ? words[i] : BinaryPrimitives.ReverseEndianness(words[i]);
            p = (p & 0xFF00FF00u) | ((p >> 16) & 0xFFu) | ((p & 0xFFu) << 16);
            words[i] = BitConverter.IsLittleEndian ? p : BinaryPrimitives.ReverseEndianness(p);
        }
    }

    /// <summary>
    ///  Composites straight-alpha RGBA pixels over an opaque color, in place: c = (c * a + bg * (255 - a) + 127) / 255,
    ///  alpha 255. Opaque pixels are unchanged.
    /// </summary>
    public static void CompositeOver(Span<byte> rgba, Color background)
    {
        for (int i = 0; i < rgba.Length; i += 4)
        {
            int a = rgba[i + 3];
            if (a == 255)
            {
                continue;
            }

            int inverse = 255 - a;
            rgba[i] = (byte)(((rgba[i] * a) + (background.R * inverse) + 127) / 255);
            rgba[i + 1] = (byte)(((rgba[i + 1] * a) + (background.G * inverse) + 127) / 255);
            rgba[i + 2] = (byte)(((rgba[i + 2] * a) + (background.B * inverse) + 127) / 255);
            rgba[i + 3] = 255;
        }
    }

    /// <summary>
    ///  Follows another window (the document's root was recreated, for example after a project reload): the next
    ///  present of <paramref name="window"/> replaces every pixel. UI thread.
    /// </summary>
    public void Attach(DesignWindow window)
    {
        _window.Presented -= OnPresented;
        lock (_lock)
        {
            Size = Size.Empty;
        }

        _window = window;
        window.Presented += OnPresented;
    }

    public void Dispose() => _window.Presented -= OnPresented;
}
