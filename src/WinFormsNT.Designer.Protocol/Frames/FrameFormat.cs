// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Protocol.Frames;

/// <summary>
///  The binary frame format (server to client, binary WebSocket messages), little-endian:
///  <code>
///  u32 magic 'NTFR'   u16 version   u16 flags
///  u32 documentId     u32 frameSeq  f32 scale (zoom * dpr)
///  i32 viewportX, viewportY, viewportW, viewportH (device px)
///  u16 rectCount      u8 compression   u8 reserved
///  repeat rectCount: i32 x, y, w, h   u32 payloadLength   payload
///  </code>
///  A payload is the rectangle's pixels, rows top to bottom without padding, 4 bytes per pixel in R, G, B, A order with
///  straight (not premultiplied) alpha: the layout of a canvas <c>ImageData</c>. With
///  <see cref="FrameCompression.Lz4"/> each payload is one LZ4 block that decompresses to exactly w * h * 4 bytes.
///  Rectangles are in device pixels of the surface; the viewport fields say which part of the surface the client
///  shows, so a rectangle is drawn at (x - viewportX, y - viewportY).
/// </summary>
public static class FrameFormat
{
    /// <summary>'N','T','F','R' read as a little-endian u32.</summary>
    public const uint Magic = 0x5246544E;

    public const ushort Version = 1;

    public const int HeaderSize = 40;

    public const int RectHeaderSize = 20;

    /// <summary>Bytes per pixel of the payload (RGBA8, straight alpha).</summary>
    public const int BytesPerPixel = 4;
}

/// <summary>Frame flags (u16).</summary>
[Flags]
public enum FrameFlags : ushort
{
    None = 0,

    /// <summary>The rectangles cover the whole viewport; the client discards what it has.</summary>
    FullFrame = 1 << 0,

    /// <summary>The bitmap of a drag preview (<c>DragPackage.Preview</c>), not part of the surface.</summary>
    DragPreview = 1 << 1,

    /// <summary>The server-rendered glyph layer (custom-painted glyphs), drawn above the surface.</summary>
    GlyphLayer = 1 << 2,
}

public enum FrameCompression : byte
{
    None = 0,
    Lz4 = 1,
}
