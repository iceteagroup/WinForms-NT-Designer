// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Threading.Channels;
using System.Windows.Forms;
using Microsoft.Extensions.Logging.Abstractions;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Core.Rendering;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Rpc;
using WinFormsNT.Designer.Server.Streaming;

namespace WinFormsNT.Designer.Server.Tests;

public class RectSetTests
{
    [Fact]
    public void ContainedRectangles_AreDropped_AndOverlappingOnesMerged()
    {
        RectSet set = new();
        set.Add(new Rectangle(0, 0, 10, 10));
        set.Add(new Rectangle(2, 2, 3, 3));
        set.Add(new Rectangle(8, 8, 10, 10));
        set.Add(new Rectangle(100, 100, 5, 5));

        Assert.Equal([new Rectangle(100, 100, 5, 5), new Rectangle(0, 0, 18, 18)], set.Rects.OrderByDescending(r => r.X));
    }

    [Fact]
    public void TouchingRectangles_AreMerged_TransitivelyAcrossTheSet()
    {
        RectSet set = new();
        set.Add(new Rectangle(0, 0, 10, 10));
        set.Add(new Rectangle(20, 0, 10, 10));
        set.Add(new Rectangle(10, 0, 10, 10));

        Assert.Equal([new Rectangle(0, 0, 30, 10)], set.Rects);
    }

    [Fact]
    public void TooManyRectangles_CollapseIntoTheirBounds()
    {
        RectSet set = new();
        for (int i = 0; i <= RectSet.MaxCount; i++)
        {
            set.Add(new Rectangle(i * 20, i * 20, 5, 5));
        }

        Assert.Equal([new Rectangle(0, 0, (RectSet.MaxCount * 20) + 5, (RectSet.MaxCount * 20) + 5)], set.Rects);
    }

    [Fact]
    public void Clip_KeepsTheVisibleParts()
    {
        RectSet set = new();
        set.Add(new Rectangle(0, 0, 10, 10));
        set.Add(new Rectangle(50, 50, 10, 10));
        set.Add(Rectangle.Empty);

        Assert.Equal([new Rectangle(5, 5, 5, 5)], set.Clip(new Rectangle(5, 5, 20, 20)));
    }
}

public class FrameCompressorTests
{
    [Fact]
    public void Lz4_RoundTrips_AndShrinksFlatPixels()
    {
        byte[] pixels = new byte[256 * 256 * 4];
        Array.Fill(pixels, (byte)0xF0);
        pixels[1000] = 1;

        byte[] block = FrameCompressor.Compress(pixels);

        Assert.True(block.Length < pixels.Length / 50, $"{block.Length} bytes");
        Assert.Equal(pixels, FrameCompressor.Decompress(block, pixels.Length));
        Assert.Throws<InvalidDataException>(() => FrameCompressor.Decompress(block, pixels.Length + 4));
    }

    [Theory]
    [InlineData(FrameCompressionMode.Auto, FrameCompressor.AutoThresholdBytes - 1, FrameCompression.None)]
    [InlineData(FrameCompressionMode.Auto, FrameCompressor.AutoThresholdBytes, FrameCompression.Lz4)]
    [InlineData(FrameCompressionMode.None, 1_000_000, FrameCompression.None)]
    [InlineData(FrameCompressionMode.Lz4, 16, FrameCompression.Lz4)]
    public void Choose_FollowsTheMode(FrameCompressionMode mode, long rawBytes, FrameCompression expected)
    {
        Assert.Equal(expected, FrameCompressor.Choose(mode, rawBytes));
    }
}

/// <summary>The frame streamer with a real design surface and a recording peer.</summary>
public sealed class FrameStreamerTests : IDisposable
{
    private static readonly UiThread s_ui = UiThread.Current;
    private readonly RecordingPeer _peer = new();
    private readonly DesignDocument _document;
    private readonly FrameStreamer _streamer;

    public FrameStreamerTests()
    {
        _document = s_ui.InvokeAsync(() => DesignDocument.Open(s_ui, 9000 + Random.Shared.Next(1000), "sample:basic", SampleSurfaces.Create("basic")!, Color.White)).GetAwaiter().GetResult();
        _streamer = new FrameStreamer(42, _document.Pixels, _peer, FrameCompressionMode.Auto, NullLogger.Instance);
    }

    public void Dispose()
    {
        _streamer.Dispose();
        s_ui.Invoke(_document.Dispose);
    }

    private Task Invalidate(Rectangle area) => s_ui.InvokeAsync(() =>
    {
        _document.Form.Invalidate(area, invalidateChildren: true);
        UiThread.DoEvents();
    });

    [Fact]
    public async Task NoFrame_BeforeAViewportIsSet()
    {
        await Invalidate(new Rectangle(0, 0, 50, 50));

        Assert.Null(await _peer.NextAsync(TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public async Task FirstFrame_IsAFullFrameOfTheVisibleSurface_WithItsExactPixels()
    {
        Size size = _document.Pixels.Size;
        _streamer.SetViewport(new Rectangle(0, 0, size.Width + 100, size.Height + 50));

        Frame frame = (await _peer.NextAsync())!;

        Assert.Equal(FrameFlags.FullFrame, frame.Flags);
        Assert.Equal(42u, frame.DocumentId);
        Assert.Equal(1u, frame.FrameSeq);
        Assert.Equal(new[] { new Rectangle(Point.Empty, size) }, frame.Rects.Select(r => new Rectangle(r.X, r.Y, r.Width, r.Height)));
        AssertPixels(frame, frame.Rects[0]);
    }

    [Fact]
    public async Task Viewport_CropsRectangles_InSurfaceCoordinates()
    {
        _streamer.SetViewport(new Rectangle(100, 50, 200, 120));

        Frame frame = (await _peer.NextAsync())!;

        Assert.Equal((100, 50, 200, 120), (frame.ViewportX, frame.ViewportY, frame.ViewportWidth, frame.ViewportHeight));
        FrameRect rect = Assert.Single(frame.Rects);
        Assert.Equal((100, 50, 200, 120), (rect.X, rect.Y, rect.Width, rect.Height));
        AssertPixels(frame, rect);
    }

    [Fact]
    public async Task AtMostTwoFramesWaitForAcks_AndDirtyRegionsMergeMeanwhile()
    {
        Size size = _document.Pixels.Size;
        _streamer.SetViewport(new Rectangle(Point.Empty, size));
        Frame first = (await _peer.NextAsync())!;
        await Invalidate(new Rectangle(10, 10, 20, 20));
        Frame second = (await _peer.NextAsync())!;

        // Two in flight: further changes wait.
        await Invalidate(new Rectangle(200, 200, 20, 20));
        await Invalidate(new Rectangle(300, 100, 20, 20));
        Assert.Null(await _peer.NextAsync(TimeSpan.FromMilliseconds(300)));
        Assert.Equal(FrameStreamer.MaxInFlight, _streamer.InFlight);

        _streamer.Acknowledge(first.FrameSeq);
        Frame third = (await _peer.NextAsync())!;

        Assert.Equal(FrameFlags.None, second.Flags);
        Assert.Equal(3u, third.FrameSeq);
        Assert.InRange(third.Rects.Count, 1, 2);
        foreach (FrameRect rect in third.Rects)
        {
            AssertPixels(third, rect);
        }

        _streamer.Acknowledge(999);
        Assert.Equal(2, _streamer.InFlight);
    }

    /// <summary>
    ///  nothing is built for a page that is hidden, whatever changes; when it is shown again it gets all it
    ///  shows in one full frame, with the pixels as they are by then.
    /// </summary>
    [Fact]
    public async Task AHiddenPage_GetsNoFrames_AndAFullOneWhenItIsShownAgain()
    {
        PageVisibility page = new();
        using FrameStreamer streamer = new(43, _document.Pixels, _peer, FrameCompressionMode.Auto, NullLogger.Instance, page);
        Size size = _document.Pixels.Size;
        streamer.SetViewport(new Rectangle(Point.Empty, size));
        Frame first = (await _peer.NextAsync())!;
        streamer.Acknowledge(first.FrameSeq);

        Assert.True(page.Set(hidden: true));
        await Invalidate(new Rectangle(10, 10, 20, 20));
        await Invalidate(new Rectangle(200, 200, 20, 20));
        Assert.Null(await _peer.NextAsync(TimeSpan.FromMilliseconds(400)));
        Assert.Equal(0, streamer.InFlight);

        // A viewport set meanwhile (an editor that opens in the hidden page) sends nothing either.
        streamer.SetViewport(new Rectangle(Point.Empty, size));
        Assert.Null(await _peer.NextAsync(TimeSpan.FromMilliseconds(300)));

        Assert.True(page.Set(hidden: false));
        Frame shown = (await _peer.NextAsync())!;
        Assert.Equal(FrameFlags.FullFrame, shown.Flags);
        Assert.Equal(new[] { new Rectangle(Point.Empty, size) }, shown.Rects.Select(r => new Rectangle(r.X, r.Y, r.Width, r.Height)));
        AssertPixels(shown, shown.Rects[0]);

        // One full frame, not one more for each change that was not sent.
        streamer.Acknowledge(shown.FrameSeq);
        Assert.Null(await _peer.NextAsync(TimeSpan.FromMilliseconds(300)));
        Assert.False(page.Set(hidden: false));
    }

    [Fact]
    public async Task Acknowledged_ReportsTimings()
    {
        List<FrameTiming> timings = [];
        _streamer.Acknowledged += timings.Add;
        _streamer.SetViewport(new Rectangle(0, 0, 800, 600));
        Frame frame = (await _peer.NextAsync())!;

        _streamer.Acknowledge(frame.FrameSeq);

        FrameTiming timing = Assert.Single(timings);
        Assert.True(timing.Full);
        Assert.Equal(frame.Compression, timing.Compression);
        Assert.True(timing.RoundTripMs >= timing.EncodeMs);
    }

    private void AssertPixels(Frame frame, FrameRect rect)
    {
        byte[] expected = new byte[rect.Width * rect.Height * 4];
        _document.Pixels.CopyTo(new Rectangle(rect.X, rect.Y, rect.Width, rect.Height), expected);
        byte[] actual = frame.Compression == FrameCompression.Lz4 ? FrameCompressor.Decompress(rect.Payload.Span, expected.Length) : rect.Payload.ToArray();
        Assert.Equal(expected, actual);
    }

    private sealed class RecordingPeer : IRpcPeer
    {
        private readonly Channel<byte[]> _frames = Channel.CreateUnbounded<byte[]>();

        public Task SendTextAsync(string text, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SendBinaryAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) => _frames.Writer.WriteAsync(data.ToArray(), cancellationToken).AsTask();

        public async Task<Frame?> NextAsync(TimeSpan? timeout = null)
        {
            using CancellationTokenSource cancel = new(timeout ?? TimeSpan.FromSeconds(10));
            try
            {
                return Frame.Decode(await _frames.Reader.ReadAsync(cancel.Token));
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }
    }
}
