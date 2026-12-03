// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;
using System.Text;

namespace WinFormsNT.Designer.ProjectSystem;

/// <summary>The result of a <c>dotnet</c> command.</summary>
public sealed record CliResult(int ExitCode, string Output);

/// <summary>
///  Runs the <c>dotnet</c> CLI out of process: builds and evaluations use the SDK the user's project uses,
///  and no MSBuild code is loaded into the designer server.
/// </summary>
public static class DotNetCli
{
    /// <summary>The <c>dotnet</c> host: the one running this process when it is <c>dotnet</c>, else from PATH.</summary>
    public static string HostPath { get; } = ResolveHost();

    /// <summary>
    ///  Runs <c>dotnet</c> to its end. When <paramref name="cancellationToken"/> is cancelled or the
    ///  <paramref name="timeout"/> passes, the process is ended with every process it started (a build's nodes and
    ///  compilers, which would keep the project's obj folder locked) and the call throws: an
    ///  <see cref="OperationCanceledException"/> for a cancel, a <see cref="TimeoutException"/> for the timeout.
    ///  <paramref name="onLine"/> is called with each output line as it is written (on a thread-pool thread).
    /// </summary>
    public static async Task<CliResult> RunAsync(IReadOnlyList<string> arguments, string workingDirectory, TimeSpan timeout, CancellationToken cancellationToken, Action<string>? onLine = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ProcessStartInfo start = new(HostPath)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        // Build servers would outlive the designer and keep files of the user's project open.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        start.Environment["UseSharedCompilation"] = "false";

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet.");
        StringBuilder output = new();
        object gate = new();
        process.OutputDataReceived += (_, e) => Append(e.Data);
        process.ErrorDataReceived += (_, e) => Append(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            KillTree(process);
            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException($"dotnet {arguments[0]} was cancelled.", cancellationToken);
            }

            throw new TimeoutException($"dotnet {string.Join(' ', arguments.Take(2))} did not finish in {timeout.TotalSeconds:F0} s.");
        }

        process.WaitForExit();
        lock (gate)
        {
            return new CliResult(process.ExitCode, output.ToString());
        }

        void Append(string? line)
        {
            if (line is not null)
            {
                lock (gate)
                {
                    output.AppendLine(line);
                }

                onLine?.Invoke(line);
            }
        }
    }

    /// <summary>Ends the process and the processes it started, and waits until it is gone (a while at most).</summary>
    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException or NotSupportedException)
        {
            // It ended meanwhile, or a process of the tree could not be ended (it is gone, or not ours).
        }

        try
        {
            process.WaitForExit(TimeSpan.FromSeconds(10));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private static string ResolveHost()
    {
        if (Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host))
        {
            return host;
        }

        string? current = Environment.ProcessPath;
        if (current is not null && Path.GetFileNameWithoutExtension(current).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        return "dotnet";
    }
}
