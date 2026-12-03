// LogQueue: the output pane is written on the UI thread only, and a line from another thread never waits for
// it. The "UI thread" here is a list of posted actions the test runs when it chooses.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public sealed class LogQueueTests
    {
        /// <summary>A UI thread that is busy until the test runs what was posted to it.</summary>
        private sealed class FakeUIThread
        {
            private readonly List<Action> _posted = new List<Action>();
            private readonly ThreadLocal<bool> _on = new ThreadLocal<bool>();

            public List<string> Written { get; } = new List<string>();

            /// <summary>How many flushes were posted in all.</summary>
            public int Posts { get; private set; }

            /// <summary>A write that was not on the UI thread (the bug of D-147).</summary>
            public int WritesOffThread { get; private set; }

            public Action<string>? OnWrite { get; set; }

            public LogQueue Queue() => new LogQueue(
                () => _on.Value,
                action =>
                {
                    lock (_posted)
                    {
                        _posted.Add(action);
                        Posts++;
                    }
                },
                line =>
                {
                    if (!_on.Value)
                    {
                        WritesOffThread++;
                    }

                    Written.Add(line);
                    OnWrite?.Invoke(line);
                });

            /// <summary>Runs an action as the UI thread.</summary>
            public void Run(Action action)
            {
                _on.Value = true;
                try
                {
                    action();
                }
                finally
                {
                    _on.Value = false;
                }
            }

            /// <summary>The UI thread becomes free: it runs what was posted, also what is posted meanwhile.</summary>
            public void Pump()
            {
                while (true)
                {
                    Action next;
                    lock (_posted)
                    {
                        if (_posted.Count == 0)
                        {
                            return;
                        }

                        next = _posted[0];
                        _posted.RemoveAt(0);
                    }

                    Run(next);
                }
            }
        }

        [Fact]
        public async Task ALineFromABackgroundThread_ReturnsWhileTheUIThreadIsBlocked()
        {
            FakeUIThread ui = new FakeUIThread();
            LogQueue log = ui.Queue();

            // The deadlock of D-147: the UI thread waits (it pumps nothing) for a thread that logs. The log must return.
            Task background = Task.Run(() => log.Log("from the project system"));
            Assert.Same(background, await Task.WhenAny(background, Task.Delay(TimeSpan.FromSeconds(10))));
            await background;

            Assert.Empty(ui.Written);
            Assert.Equal(1, ui.Posts);

            // The UI thread is free again: the line is written, by it.
            ui.Pump();
            Assert.Equal(new[] { "from the project system" }, ui.Written);
            Assert.Equal(0, ui.WritesOffThread);
        }

        [Fact]
        public void ALineOnTheUIThread_IsWrittenAtOnce_AfterTheLinesQueuedBeforeIt()
        {
            FakeUIThread ui = new FakeUIThread();
            LogQueue log = ui.Queue();

            ui.Run(() => log.Log("first"));
            Assert.Equal(new[] { "first" }, ui.Written);
            Assert.Equal(0, ui.Posts);

            log.Log("queued");
            Assert.Equal(new[] { "first" }, ui.Written);
            ui.Run(() => log.Log("at once"));
            Assert.Equal(new[] { "first", "queued", "at once" }, ui.Written);

            // The flush that was posted for "queued" finds nothing left.
            ui.Pump();
            Assert.Equal(3, ui.Written.Count);
            Assert.Equal(0, ui.WritesOffThread);
        }

        [Fact]
        public void ManyLines_KeepTheirOrder_AndScheduleOneFlush()
        {
            FakeUIThread ui = new FakeUIThread();
            LogQueue log = ui.Queue();
            string[] lines = Enumerable.Range(0, 500).Select(i => $"line {i}").ToArray();

            foreach (string line in lines)
            {
                log.Log(line);
            }

            Assert.Equal(1, ui.Posts);
            Assert.Empty(ui.Written);
            ui.Pump();
            Assert.Equal(lines, ui.Written);

            // After a flush the next line schedules the next one.
            log.Log("later");
            Assert.Equal(2, ui.Posts);
            ui.Pump();
            Assert.Equal("later", ui.Written.Last());
        }

        [Fact]
        public void LinesFromSeveralThreads_AreAllWritten_EachThreadsInItsOrder()
        {
            FakeUIThread ui = new FakeUIThread();
            LogQueue log = ui.Queue();

            Thread[] threads = Enumerable.Range(0, 8).Select(t => new Thread(() =>
            {
                for (int i = 0; i < 200; i++)
                {
                    log.Log($"{t}:{i}");
                }
            })).ToArray();
            foreach (Thread thread in threads)
            {
                thread.Start();
            }

            foreach (Thread thread in threads)
            {
                thread.Join();
            }

            // Nothing ran on the "UI thread" meanwhile: one flush was scheduled for all of them.
            Assert.Equal(1, ui.Posts);
            ui.Pump();

            Assert.Equal(8 * 200, ui.Written.Count);
            Assert.Equal(0, ui.WritesOffThread);
            for (int t = 0; t < 8; t++)
            {
                string prefix = t + ":";
                Assert.Equal(Enumerable.Range(0, 200).Select(i => prefix + i), ui.Written.Where(line => line.StartsWith(prefix, StringComparison.Ordinal)));
            }
        }

        [Fact]
        public void ALineQueuedDuringAFlush_IsWritten()
        {
            FakeUIThread ui = new FakeUIThread();
            LogQueue log = ui.Queue();
            // While the first line is written, another thread logs (the server's stderr during a flush).
            ui.OnWrite = line =>
            {
                if (line == "one")
                {
                    Thread other = new Thread(() => log.Log("during the flush"));
                    other.Start();
                    other.Join();
                }
            };

            log.Log("one");
            log.Log("two");
            ui.Pump();

            Assert.Equal(new[] { "one", "two", "during the flush" }, ui.Written);
            Assert.Equal(0, ui.WritesOffThread);
            // It scheduled its own flush (the first one was already running), which finds it written.
            Assert.Equal(2, ui.Posts);
        }
    }
}
