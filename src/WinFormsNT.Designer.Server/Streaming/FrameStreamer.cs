// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;
using System.Drawing;
using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.Core.Rendering;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Streaming;

/// <summary>
///  Streams one document's pixels to one client. Dirty rectangles accumulate in a
///  <see cref="RectSet"/>; a frame carries the part inside the viewport. At most <see cref="MaxInFlight"/> frames wait
///  for <c>frame/ack</c>; while they do, dirty regions keep merging, so a slow client gets fewer, larger updates.
///  Nothing is built or sent while the client's page is hidden (<see cref="PageVisibility"/>): what changed
///  meanwhile is not kept either, as the page gets all it shows in one full frame when it is shown again.
/// </summary>
public sealed class FrameStreamer : IDisposable
{
    public const int MaxInFlight = 2;

    private readonly object _lock = new();
    private readonly SurfacePixels _pixels;
    private readonly IRpcPeer _peer;
    private readonly ILogger _logger;
    private readonly FrameCompressionMode _compression;
    private readonly RectSet _dirty = new();
    private readonly Dictionary<uint, SentFrame> _inFlight = [];
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _stop = new();
    private readonly PageVisibility? _page;
    private readonly Task _pump;
    private Rectangle? _viewport;
    private bool _full = true;
    private uint _seq;

    /// <param name="page">Whether the page the frames go to is shown; null: it always is.</param>
    public FrameStreamer(uint documentId, SurfacePixels pixels, IRpcPeer peer, FrameCompressionMode compression, ILogger logger, PageVisibility? page = null)
    {
        DocumentId = documentId;
        _pixels = pixels;
        _peer = peer;
        _compression = compression;
        _logger = logger;
        _page = page;
        pixels.Changed += OnChanged;
        if (page is not null)
        {
            page.Shown += OnShown;
        }

        _pump = Task.Run(PumpAsync);
    }

    public uint DocumentId { get; }

    /// <summary>Frames sent and not yet acknowledged.</summary>
    public int InFlight
    {
        get
        {
            lock (_lock)
            {
                return _inFlight.Count;
            }
        }
    }

    /// <summary>Raised when a frame is acknowledged (for logs and tests).</summary>
    public event Action<FrameTiming>? Acknowledged;

    /// <summary>The visible part of the surface, in device pixels. The next frame repaints all of it.</summary>
    public void SetViewport(Rectangle viewport)
    {
        lock (_lock)
        {
            _viewport = viewport;
            _full = true;
        }

        Wake();
    }

    /// <summary><c>frame/ack</c>: frees a slot.</summary>
    public void Acknowledge(uint seq)
    {
        SentFrame? sent;
        lock (_lock)
        {
            if (!_inFlight.Remove(seq, out SentFrame found))
            {
                _logger.LogDebug("Ignored frame/ack {Seq}: not in flight.", seq);
                return;
            }

            sent = found;
        }

        FrameTiming timing = sent.Value.Timing with { RoundTripMs = Stopwatch.GetElapsedTime(sent.Value.Started).TotalMilliseconds };
        _logger.LogDebug(
            "Frame {Seq} of document {DocumentId}: {Rects} rects, {Width}x{Height}, full {Full}, {Compression}, {RawBytes} -> {Bytes} bytes; encode {EncodeMs:F2} ms, acknowledged after {RoundTripMs:F2} ms.",
            seq, DocumentId, timing.Rects, timing.Width, timing.Height, timing.Full, timing.Compression, timing.RawBytes, timing.Bytes, timing.EncodeMs, timing.RoundTripMs);
        Acknowledged?.Invoke(timing);
        Wake();
    }

    /// <summary>The page is shown again: it gets everything it shows, whatever changed while it was hidden.</summary>
    private void OnShown()
    {
        lock (_lock)
        {
            _full = true;
            _dirty.Clear();
        }

        Wake();
    }

    private void OnChanged(Rectangle dirty, bool resized)
    {
        lock (_lock)
        {
            if (_page is { Hidden: true })
            {
                // Nothing is kept for a hidden page: a full frame follows when it is shown.
                _full = true;
                _dirty.Clear();
                return;
            }

            if (resized)
            {
                _full = true;
                _dirty.Clear();
            }
            else
            {
                _dirty.Add(dirty);
            }
        }

        Wake();
    }

    private async Task PumpAsync()
    {
        CancellationToken token = _stop.Token;
        try
        {
            while (true)
            {
                await _wake.WaitAsync(token).ConfigureAwait(false);
                while (!token.IsCancellationRequested && TryBuildFrame(out Frame? frame))
                {
                    await _peer.SendBinaryAsync(frame!.Encode(), token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // A send failure means the connection is gone; the session closes the streamer.
            _logger.LogDebug("Frame streaming of document {DocumentId} stopped: {Error}", DocumentId, ex.Message);
        }
    }

    /// <summary>Takes the pending work and builds the next frame, if a slot is free and there is something to send.</summary>
    private bool TryBuildFrame(out Frame? frame)
    {
        frame = null;
        long started = Stopwatch.GetTimestamp();
        Rectangle viewport;
        bool full;
        List<Rectangle> rects;
        lock (_lock)
        {
            Size size = _pixels.Size;
            if (_page is { Hidden: true })
            {
                return false;
            }

            if (_viewport is not { } v || _inFlight.Count >= MaxInFlight || size.IsEmpty || (!_full && _dirty.IsEmpty))
            {
                return false;
            }

            viewport = v;
            full = _full;
            Rectangle visible = Rectangle.Intersect(viewport, new Rectangle(Point.Empty, size));
            rects = full ? (visible.IsEmpty ? [] : [visible]) : _dirty.Clip(visible);
            _full = false;
            _dirty.Clear();
            if (rects.Count == 0 && !full)
            {
                return false;
            }
        }

        long rawBytes = rects.Sum(r => (long)r.Width * r.Height * FrameFormat.BytesPerPixel);
        FrameCompression compression = FrameCompressor.Choose(_compression, rawBytes);
        List<FrameRect> payloads = new(rects.Count);
        long bytes = 0;
        foreach (Rectangle r in rects)
        {
            byte[] pixels = new byte[r.Width * r.Height * FrameFormat.BytesPerPixel];
            try
            {
                _pixels.CopyTo(r, pixels);
            }
            catch (ArgumentOutOfRangeException)
            {
                // The surface shrank since the rectangles were taken: the resize already asked for a full frame.
                return false;
            }

            byte[] payload = compression == FrameCompression.Lz4 ? FrameCompressor.Compress(pixels) : pixels;
            bytes += payload.Length;
            payloads.Add(new FrameRect(r.X, r.Y, r.Width, r.Height, payload));
        }

        lock (_lock)
        {
            uint seq = ++_seq;
            frame = new Frame(full ? FrameFlags.FullFrame : FrameFlags.None, DocumentId, seq, _pixels.Scale,
                viewport.X, viewport.Y, viewport.Width, viewport.Height, compression, payloads);
            Rectangle union = rects.Count == 0 ? Rectangle.Empty : rects.Aggregate(Rectangle.Union);
            FrameTiming timing = new(seq, rects.Count, union.Width, union.Height, full, compression, rawBytes, bytes,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds, 0);
            _inFlight[seq] = new SentFrame(started, timing);
        }

        return true;
    }

    /// <summary>Wakes the pump; nothing once the streamer is disposed (a change of the pixels that was on its way).</summary>
    private void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private int _disposed;

    /// <summary>
    ///  Stops the streamer without waiting for its pump: the pump may be in the middle of a write, which only
    ///  the connection ends, and whoever disposes may hold a lock or be the UI thread. The pump builds no frame after
    ///  this and begins no write; what it holds is released when it has ended.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _pixels.Changed -= OnChanged;
        if (_page is not null)
        {
            _page.Shown -= OnShown;
        }

        _stop.Cancel();
        _ = _pump.ContinueWith(_ =>
        {
            _stop.Dispose();
            _wake.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private readonly record struct SentFrame(long Started, FrameTiming Timing);
}

/// <summary>The cost of one frame: <see cref="EncodeMs"/> to build it, <see cref="RoundTripMs"/> until the client
/// acknowledged it (sent, decoded and painted).</summary>
public readonly record struct FrameTiming(
    uint Seq,
    int Rects,
    int Width,
    int Height,
    bool Full,
    FrameCompression Compression,
    long RawBytes,
    long Bytes,
    double EncodeMs,
    double RoundTripMs);
