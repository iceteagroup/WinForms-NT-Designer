// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Buffers.Binary;

namespace WinFormsNT.Designer.Protocol.Frames;

/// <summary>A rectangle of a frame, in device pixels, with its (possibly compressed) RGBA8 payload.</summary>
public sealed record FrameRect(int X, int Y, int Width, int Height, ReadOnlyMemory<byte> Payload);

/// <summary>A frame (<see cref="FrameFormat"/>).</summary>
public sealed record Frame(
    FrameFlags Flags,
    uint DocumentId,
    uint FrameSeq,
    float Scale,
    int ViewportX,
    int ViewportY,
    int ViewportWidth,
    int ViewportHeight,
    FrameCompression Compression,
    IReadOnlyList<FrameRect> Rects)
{
    /// <summary>The encoded size in bytes.</summary>
    public int EncodedLength => FrameFormat.HeaderSize + Rects.Sum(r => FrameFormat.RectHeaderSize + r.Payload.Length);

    /// <summary>Encodes the frame. Uncompressed payloads must be exactly width * height * 4 bytes.</summary>
    public byte[] Encode()
    {
        if (Rects.Count > ushort.MaxValue)
        {
            throw new InvalidOperationException($"A frame has at most {ushort.MaxValue} rectangles.");
        }

        byte[] buffer = new byte[EncodedLength];
        Span<byte> span = buffer;
        BinaryPrimitives.WriteUInt32LittleEndian(span[0..], FrameFormat.Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], FrameFormat.Version);
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], (ushort)Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], DocumentId);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], FrameSeq);
        BinaryPrimitives.WriteSingleLittleEndian(span[16..], Scale);
        BinaryPrimitives.WriteInt32LittleEndian(span[20..], ViewportX);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], ViewportY);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], ViewportWidth);
        BinaryPrimitives.WriteInt32LittleEndian(span[32..], ViewportHeight);
        BinaryPrimitives.WriteUInt16LittleEndian(span[36..], (ushort)Rects.Count);
        span[38] = (byte)Compression;
        span[39] = 0;

        int offset = FrameFormat.HeaderSize;
        foreach (FrameRect rect in Rects)
        {
            if (rect.Width < 0 || rect.Height < 0)
            {
                throw new InvalidOperationException("Rectangle sizes cannot be negative.");
            }

            if (Compression == FrameCompression.None && rect.Payload.Length != (long)rect.Width * rect.Height * FrameFormat.BytesPerPixel)
            {
                throw new InvalidOperationException($"An uncompressed {rect.Width}x{rect.Height} rectangle needs {rect.Width * rect.Height * FrameFormat.BytesPerPixel} bytes, not {rect.Payload.Length}.");
            }

            BinaryPrimitives.WriteInt32LittleEndian(span[offset..], rect.X);
            BinaryPrimitives.WriteInt32LittleEndian(span[(offset + 4)..], rect.Y);
            BinaryPrimitives.WriteInt32LittleEndian(span[(offset + 8)..], rect.Width);
            BinaryPrimitives.WriteInt32LittleEndian(span[(offset + 12)..], rect.Height);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(offset + 16)..], (uint)rect.Payload.Length);
            rect.Payload.Span.CopyTo(span[(offset + FrameFormat.RectHeaderSize)..]);
            offset += FrameFormat.RectHeaderSize + rect.Payload.Length;
        }

        return buffer;
    }

    /// <summary>Decodes a frame. Payloads reference <paramref name="data"/> (no copy).</summary>
    /// <exception cref="FormatException">The data is not a valid frame of this version.</exception>
    public static Frame Decode(ReadOnlyMemory<byte> data)
    {
        ReadOnlySpan<byte> span = data.Span;
        if (span.Length < FrameFormat.HeaderSize)
        {
            throw new FormatException($"A frame has at least {FrameFormat.HeaderSize} bytes, this one {span.Length}.");
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(span) != FrameFormat.Magic)
        {
            throw new FormatException("Not a frame: bad magic.");
        }

        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(span[4..]);
        if (version != FrameFormat.Version)
        {
            throw new FormatException($"Frame version {version} is not supported (expected {FrameFormat.Version}).");
        }

        byte compression = span[38];
        if (compression > (byte)FrameCompression.Lz4)
        {
            throw new FormatException($"Unknown frame compression {compression}.");
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(span[36..]);
        List<FrameRect> rects = new(count);
        int offset = FrameFormat.HeaderSize;
        for (int i = 0; i < count; i++)
        {
            if (span.Length - offset < FrameFormat.RectHeaderSize)
            {
                throw new FormatException($"Frame truncated in the header of rectangle {i}.");
            }

            int width = BinaryPrimitives.ReadInt32LittleEndian(span[(offset + 8)..]);
            int height = BinaryPrimitives.ReadInt32LittleEndian(span[(offset + 12)..]);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(span[(offset + 16)..]);
            if (width < 0 || height < 0)
            {
                throw new FormatException($"Rectangle {i} has a negative size.");
            }

            if (length > (uint)(span.Length - offset - FrameFormat.RectHeaderSize))
            {
                throw new FormatException($"Frame truncated in the payload of rectangle {i}.");
            }

            if (compression == (byte)FrameCompression.None && length != (long)width * height * FrameFormat.BytesPerPixel)
            {
                throw new FormatException($"Rectangle {i} is {width}x{height} but has {length} payload bytes.");
            }

            rects.Add(new FrameRect(
                BinaryPrimitives.ReadInt32LittleEndian(span[offset..]),
                BinaryPrimitives.ReadInt32LittleEndian(span[(offset + 4)..]),
                width,
                height,
                data.Slice(offset + FrameFormat.RectHeaderSize, (int)length)));
            offset += FrameFormat.RectHeaderSize + (int)length;
        }

        if (offset != span.Length)
        {
            throw new FormatException($"{span.Length - offset} bytes after the last rectangle.");
        }

        return new Frame(
            (FrameFlags)BinaryPrimitives.ReadUInt16LittleEndian(span[6..]),
            BinaryPrimitives.ReadUInt32LittleEndian(span[8..]),
            BinaryPrimitives.ReadUInt32LittleEndian(span[12..]),
            BinaryPrimitives.ReadSingleLittleEndian(span[16..]),
            BinaryPrimitives.ReadInt32LittleEndian(span[20..]),
            BinaryPrimitives.ReadInt32LittleEndian(span[24..]),
            BinaryPrimitives.ReadInt32LittleEndian(span[28..]),
            BinaryPrimitives.ReadInt32LittleEndian(span[32..]),
            (FrameCompression)compression,
            rects);
    }
}
