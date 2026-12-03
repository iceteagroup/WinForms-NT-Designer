// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using K4os.Compression.LZ4;
using WinFormsNT.Designer.Protocol.Frames;

namespace WinFormsNT.Designer.Server.Streaming;

/// <summary>When frames are LZ4-compressed (<c>--frame-compression</c>).</summary>
public enum FrameCompressionMode
{
    /// <summary>Compress frames whose pixels are at least <see cref="FrameCompressor.AutoThresholdBytes"/>.</summary>
    Auto,
    None,
    Lz4,
}

/// <summary>LZ4 block compression of frame payloads (K4os.Compression.LZ4, MIT).</summary>
public static class FrameCompressor
{
    /// <summary>
    ///  Below this many raw bytes per frame, compression costs more than sending: small frames (a caret, a button)
    ///  go uncompressed. Measured in Phase 2.
    /// </summary>
    public const int AutoThresholdBytes = 64 * 1024;

    public static FrameCompression Choose(FrameCompressionMode mode, long rawBytes) => mode switch
    {
        FrameCompressionMode.None => FrameCompression.None,
        FrameCompressionMode.Lz4 => FrameCompression.Lz4,
        _ => rawBytes >= AutoThresholdBytes ? FrameCompression.Lz4 : FrameCompression.None,
    };

    /// <summary>One LZ4 block (fast level).</summary>
    public static byte[] Compress(ReadOnlySpan<byte> pixels)
    {
        byte[] target = new byte[LZ4Codec.MaximumOutputSize(pixels.Length)];
        int length = LZ4Codec.Encode(pixels, target, LZ4Level.L00_FAST);
        return target.AsSpan(0, length).ToArray();
    }

    public static byte[] Decompress(ReadOnlySpan<byte> block, int pixelBytes)
    {
        byte[] target = new byte[pixelBytes];
        int length = LZ4Codec.Decode(block, target);
        if (length != pixelBytes)
        {
            throw new InvalidDataException($"The LZ4 block decompresses to {length} bytes, expected {pixelBytes}.");
        }

        return target;
    }
}
