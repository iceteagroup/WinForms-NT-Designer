// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Buffers.Binary;
using System.Text.Json;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.ProtocolGen;

namespace WinFormsNT.Designer.Protocol.Tests;

public class FrameTests
{
    private static readonly string s_frames = Path.Combine(Generator.FindRepoRoot(), "shared", "protocol-ts", "fixtures", "frames");

    [Fact]
    public void FixtureFrame_DecodesToItsDescription()
    {
        Frame frame = Frame.Decode(File.ReadAllBytes(Path.Combine(s_frames, "sample.bin")));
        using JsonDocument description = JsonDocument.Parse(File.ReadAllText(Path.Combine(s_frames, "sample.json")));
        JsonElement d = description.RootElement;

        Assert.Equal(d.GetProperty("flags").GetInt32(), (int)frame.Flags);
        Assert.Equal(d.GetProperty("documentId").GetUInt32(), frame.DocumentId);
        Assert.Equal(d.GetProperty("frameSeq").GetUInt32(), frame.FrameSeq);
        Assert.Equal(d.GetProperty("scale").GetSingle(), frame.Scale);
        Assert.Equal(d.GetProperty("viewportX").GetInt32(), frame.ViewportX);
        Assert.Equal(d.GetProperty("viewportY").GetInt32(), frame.ViewportY);
        Assert.Equal(d.GetProperty("viewportWidth").GetInt32(), frame.ViewportWidth);
        Assert.Equal(d.GetProperty("viewportHeight").GetInt32(), frame.ViewportHeight);
        Assert.Equal(d.GetProperty("compression").GetInt32(), (int)frame.Compression);
        JsonElement[] rects = [.. d.GetProperty("rects").EnumerateArray()];
        Assert.Equal(rects.Length, frame.Rects.Count);
        for (int i = 0; i < rects.Length; i++)
        {
            Assert.Equal(rects[i].GetProperty("x").GetInt32(), frame.Rects[i].X);
            Assert.Equal(rects[i].GetProperty("y").GetInt32(), frame.Rects[i].Y);
            Assert.Equal(rects[i].GetProperty("width").GetInt32(), frame.Rects[i].Width);
            Assert.Equal(rects[i].GetProperty("height").GetInt32(), frame.Rects[i].Height);
            Assert.Equal(rects[i].GetProperty("payloadHex").GetString(), Convert.ToHexStringLower(frame.Rects[i].Payload.Span));
        }
    }

    [Fact]
    public void FixtureFrame_ReencodesToTheSameBytes()
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(s_frames, "sample.bin"));

        Assert.Equal(bytes, Frame.Decode(bytes).Encode());
    }

    [Fact]
    public void Header_IsLittleEndianWithTheNtfrMagic()
    {
        byte[] bytes = Samples.Frame.Encode();

        Assert.Equal("NTFR"u8.ToArray(), bytes[..4]);
        Assert.Equal(FrameFormat.HeaderSize + (2 * FrameFormat.RectHeaderSize) + 16, bytes.Length);
        Assert.Equal(1920, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(28)));
    }

    [Fact]
    public void EmptyFrame_RoundTrips()
    {
        Frame frame = new(FrameFlags.None, 1, 2, 1f, 0, 0, 0, 0, FrameCompression.None, []);

        Frame decoded = Frame.Decode(frame.Encode());

        Assert.Empty(decoded.Rects);
        Assert.Equal(FrameFormat.HeaderSize, frame.Encode().Length);
    }

    public static TheoryData<string, int, byte[]> Corruptions() => new()
    {
        { "bad magic", 0, [0x58] },
        { "unsupported version", 4, [0x02, 0x00] },
        { "unknown compression", 38, [0x07] },
        { "negative width", 48, [0xFF, 0xFF, 0xFF, 0xFF] },
        { "payload longer than the data", 56, [0xFF, 0x00, 0x00, 0x00] },
        { "payload size not width*height*4", 56, [0x04, 0x00, 0x00, 0x00] },
    };

    [Theory]
    [MemberData(nameof(Corruptions))]
    public void CorruptFrames_AreRejected(string what, int offset, byte[] patch)
    {
        byte[] bytes = Samples.Frame.Encode();
        patch.CopyTo(bytes, offset);

        FormatException error = Assert.Throws<FormatException>(() => Frame.Decode(bytes));
        Assert.False(string.IsNullOrEmpty(error.Message), what);
    }

    [Fact]
    public void TruncatedAndPaddedFrames_AreRejected()
    {
        byte[] bytes = Samples.Frame.Encode();

        Assert.Throws<FormatException>(() => Frame.Decode(bytes.AsMemory(0, 39)));
        Assert.Throws<FormatException>(() => Frame.Decode(bytes.AsMemory(0, bytes.Length - 1)));
        Assert.Throws<FormatException>(() => Frame.Decode(bytes.Concat(new byte[] { 0 }).ToArray()));
    }

    [Fact]
    public void Encode_RejectsAWrongUncompressedPayloadSize()
    {
        Frame frame = new(FrameFlags.None, 1, 2, 1f, 0, 0, 0, 0, FrameCompression.None, [new FrameRect(0, 0, 2, 2, new byte[3])]);

        Assert.Throws<InvalidOperationException>(frame.Encode);
    }
}
