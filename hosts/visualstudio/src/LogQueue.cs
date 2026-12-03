// The output pane's lines, without Visual Studio (the tests compile this file with
// no Visual Studio reference). Only the UI thread writes: the pane is a COM object of the UI thread, so a call from
// another thread waits for the UI thread, and Visual Studio hung when the UI thread was waiting for that thread.
using System;
using System.Collections.Concurrent;
using System.Threading;

namespace WinFormsNT.Designer.VisualStudio
{
    /// <summary>
    ///  Lines written in order by the UI thread only: at once when the UI thread logs, else queued and written by one
    ///  flush posted to the UI thread (a caller on another thread never waits for it).
    /// </summary>
    internal sealed class LogQueue
    {
        private readonly ConcurrentQueue<string> _lines = new ConcurrentQueue<string>();
        private readonly Func<bool> _onUIThread;
        private readonly Action<Action> _postToUIThread;
        private readonly Action<string> _write;
        private int _scheduled;

        /// <param name="onUIThread">Whether the caller is on the UI thread.</param>
        /// <param name="postToUIThread">Runs an action on the UI thread later, without waiting for it.</param>
        /// <param name="write">Writes one line; called on the UI thread only.</param>
        public LogQueue(Func<bool> onUIThread, Action<Action> postToUIThread, Action<string> write)
        {
            _onUIThread = onUIThread;
            _postToUIThread = postToUIThread;
            _write = write;
        }

        /// <summary>Writes a line, from any thread.</summary>
        public void Log(string line)
        {
            _lines.Enqueue(line);
            if (_onUIThread())
            {
                Flush();
            }
            else if (Interlocked.Exchange(ref _scheduled, 1) == 0)
            {
                _postToUIThread(Flush);
            }
        }

        /// <summary>Writes the queued lines (on the UI thread).</summary>
        public void Flush()
        {
            // Reset first: a line queued while the queue drains schedules another flush.
            Interlocked.Exchange(ref _scheduled, 0);
            while (_lines.TryDequeue(out string? line))
            {
                _write(line);
            }
        }
    }
}
