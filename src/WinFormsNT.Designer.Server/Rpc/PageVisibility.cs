// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Server.Rpc;

/// <summary>
///  Whether a session's page is shown to anybody. A page says that it is hidden (the IDE minimised, the
///  workstation locked, the screen off) with a <c>viewport/set</c> of no size, and that it is shown again with one
///  that has a size. While it is hidden no frame is built for it and none is sent (<see cref="Streaming.FrameStreamer"/>,
///  the adorner layer): only requests, answers and notifications flow, which are small. And the connection does not
///  count a write that is not taken against its deadline (<see cref="RpcConnection.WriteDeadline"/>): a browser
///  throttles or suspends a hidden page, and that is no dead client.
/// </summary>
public sealed class PageVisibility
{
    private readonly object _lock = new();
    private bool _hidden;
    private int _changes;
    private long _shownAt = System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>Whether the page said that it is hidden, and has not said since that it is shown.</summary>
    public bool Hidden
    {
        get
        {
            lock (_lock)
            {
                return _hidden;
            }
        }
    }

    /// <summary>
    ///  How often the page's word changed: what measures a time the page was shown for (a write's deadline) reads it
    ///  before and after, and counts anew when it differs.
    /// </summary>
    public int Changes
    {
        get
        {
            lock (_lock)
            {
                return _changes;
            }
        }
    }

    /// <summary>When the page was last shown (a <see cref="System.Diagnostics.Stopwatch"/> timestamp; its start for a page never hidden).</summary>
    public long ShownAt
    {
        get
        {
            lock (_lock)
            {
                return _shownAt;
            }
        }
    }

    /// <summary>Raised when a hidden page is shown again: what streams to it sends all it shows anew.</summary>
    public event Action? Shown;

    /// <summary>The page's word; true when it changed what was known.</summary>
    public bool Set(bool hidden)
    {
        lock (_lock)
        {
            if (_hidden == hidden)
            {
                return false;
            }

            _hidden = hidden;
            _changes++;
            if (!hidden)
            {
                _shownAt = System.Diagnostics.Stopwatch.GetTimestamp();
            }
        }

        if (!hidden)
        {
            Shown?.Invoke();
        }

        return true;
    }
}
