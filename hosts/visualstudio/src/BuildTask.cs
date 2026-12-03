// The designer server's build among Visual Studio's background tasks: the Task Status Center, the icon at the
// left of the status bar that shows what runs in the background, its progress text, and Cancel for a task that can be
// cancelled. One task while any designer's page says a build runs (BuildStatus says which line); Cancel there is
// sent to the pages that can cancel their own build. All of it on the UI thread, but the cancellation, which the
// Task Status Center raises on a thread of its own.
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TaskStatusCenter;
using Microsoft.VisualStudio.Threading;

namespace WinFormsNT.Designer.VisualStudio
{
    internal sealed class BuildTask
    {
        private const string Title = "WinForms NT Designer";

        private readonly Func<Type, object?> _service;
        private readonly JoinableTaskFactory _tasks;
        private readonly Action<string> _log;
        private readonly BuildStatus<DesignerPane> _status;
        private ITaskHandler? _handler;
        private TaskCompletionSource<bool>? _done;
        private CancellationTokenRegistration _cancelled;

        /// <summary>The user cancelled the task that is shown (UI thread).</summary>
        private bool _userCancelled;

        /// <summary>The text this put in the status bar where there is no Task Status Center, and has not cleared.</summary>
        private string? _statusText;

        public BuildTask(Func<Type, object?> service, JoinableTaskFactory tasks, Action<string> log)
        {
            _service = service;
            _tasks = tasks;
            _log = log;
            _status = new BuildStatus<DesignerPane>(Show);
        }

        /// <summary>A designer's page told its line (a null text: no build runs, or the page is gone).</summary>
        public void Set(DesignerPane pane, string? text, bool cancellable)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _status.Set(pane, text, cancellable);
        }

        private void Show(BuildLine? line)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                if (line == null)
                {
                    End();
                    return;
                }

                TaskProgressData data = default;
                data.ProgressText = line.Text;
                data.CanBeCanceled = line.Cancellable;
                data.PercentComplete = null;
                if (_handler != null)
                {
                    _handler.Progress.Report(data);
                    return;
                }

                if (!(_service(typeof(SVsTaskStatusCenterService)) is IVsTaskStatusCenterService center))
                {
                    // No Task Status Center (it is not there while the shell closes): the status bar's text says it.
                    StatusText(line.Text);
                    return;
                }

                TaskHandlerOptions options = default;
                options.Title = Title;
                options.ActionsAfterCompletion = CompletionActions.None;
                ITaskHandler handler = center.PreRegister(options, data);
                // The task's continuations are the Task Status Center's: not run inside End, on the UI thread.
                var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _userCancelled = false;
                _handler = handler;
                _done = done;
                _cancelled = handler.UserCancellation.Register(Cancelled);
                handler.RegisterTask(done.Task);
            }
            catch (Exception e)
            {
                _log($"The build's progress could not be shown: {e.Message}");
            }
        }

        /// <summary>The build is over (or its pages are gone): the task ends.</summary>
        private void End()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _cancelled.Dispose();
            _cancelled = default;
            // A build the user cancelled there ends as cancelled, not as done.
            if (_userCancelled)
            {
                _done?.TrySetCanceled();
            }
            else
            {
                _done?.TrySetResult(true);
            }

            _userCancelled = false;
            _done = null;
            _handler = null;
            StatusText(null);
        }

        /// <summary>The user cancelled the task: each page that can cancel its build is told (cancelBuild).</summary>
        private void Cancelled()
        {
            _tasks.RunAsync(async () =>
            {
                await _tasks.SwitchToMainThreadAsync();
                _userCancelled = true;
                foreach (DesignerPane pane in _status.Cancellable)
                {
                    pane.Post(Messages.CancelBuild());
                }
            }).FileAndForget("WinFormsNT.Designer/CancelBuild");
        }

        private void StatusText(string? text)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (text == null && _statusText == null)
            {
                return;
            }

            if (_service(typeof(SVsStatusbar)) is IVsStatusbar bar && Microsoft.VisualStudio.ErrorHandler.Succeeded(bar.IsFrozen(out int frozen)) && frozen == 0)
            {
                if (text != null)
                {
                    bar.SetText(text);
                }
                else if (Microsoft.VisualStudio.ErrorHandler.Succeeded(bar.GetText(out string shown)) && shown == _statusText)
                {
                    bar.Clear();
                }
            }

            _statusText = text;
        }
    }
}
