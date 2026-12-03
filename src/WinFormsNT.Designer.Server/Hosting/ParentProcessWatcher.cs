// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;

namespace WinFormsNT.Designer.Server.Hosting;

/// <summary><c>--parent-pid</c>: completes when the IDE process exits (or does not exist).</summary>
public static class ParentProcessWatcher
{
    public static async Task WaitForExitAsync(int processId, TimeSpan pollInterval, CancellationToken cancellationToken)
    {
        // Polling works for any process on every OS (the parent is not our child, so no exit notification exists).
        while (IsRunning(processId))
        {
            await Task.Delay(pollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    public static bool IsRunning(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
