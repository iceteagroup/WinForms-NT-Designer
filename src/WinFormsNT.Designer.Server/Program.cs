// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.Server.Hosting;
using WinFormsNT.Designer.Server.Hosts;

namespace WinFormsNT.Designer.Server;

public static class Program
{
    /// <summary>Exit code for a command line or environment that cannot be used.</summary>
    public const int ExitUsage = 2;

    /// <summary>Exit code for a host adapter that is not implemented yet.</summary>
    public const int ExitNotImplemented = 3;

    public static Task<int> Main(string[] args)
    {
        // macOS: AppKit takes windows only from the process's main thread, so a server whose editor dialogs are windows of
        // the system runs its UI thread there, and the rest on the thread pool. Elsewhere the UI thread is one
        // of its own. (Thread 1 is the main thread; the tests call Main from others.)
        if (OperatingSystem.IsMacOS() && Environment.CurrentManagedThreadId == 1 && ServerOptionsParser.Parse(args).Options?.NativeDialogs == true)
        {
            return Task.FromResult(Core.Platform.UiThread.RunOnCurrentThread(() => RunAsync(args)));
        }

        return RunAsync(args);
    }

    private static async Task<int> RunAsync(string[] args)
    {
        ParseResult result = ServerOptionsParser.Parse(args);
        if (result.HelpRequested)
        {
            Console.Out.WriteLine(ServerOptionsParser.Usage);
            return 0;
        }

        if (!result.Succeeded)
        {
            Console.Error.WriteLine(result.Error);
            Console.Error.WriteLine("Run with --help for the list of options.");
            return ExitUsage;
        }

        ServerOptions options = result.Options!;
        IHostAdapter? adapter = HostAdapters.Create(options.Host, options, OpenBrowser, out string? unavailable);
        if (adapter is null)
        {
            Console.Error.WriteLine(unavailable);
            return ExitNotImplemented;
        }

        SessionToken? token = SessionToken.Resolve(options.Host, Environment.GetEnvironmentVariable(SessionToken.EnvironmentVariable), out string? tokenError);
        if (token is null)
        {
            Console.Error.WriteLine(tokenError);
            return ExitUsage;
        }

        if (options.ParentProcessId is { } parent && !ParentProcessWatcher.IsRunning(parent))
        {
            Console.Error.WriteLine($"The parent process {parent} is not running.");
            return ExitUsage;
        }

        await using DesignerServer server = DesignerServer.Create(options, token);
        await server.StartAsync().ConfigureAwait(false);
        ILogger logger = server.Services.GetRequiredService<ILoggerFactory>().CreateLogger("WinFormsNT.Designer.Server");
        IHostApplicationLifetime lifetime = server.Services.GetRequiredService<IHostApplicationLifetime>();

        // The first stdout line tells the host where to connect (plan, --port 0). The token is in the URL only when
        // this server generated it (standalone); a host already knows the token it passed.
        JsonObject listening = new()
        {
            ["port"] = server.Port,
            ["url"] = token.Generated ? server.ClientUrl.ToString() : $"http://127.0.0.1:{server.Port}/",
        };
        Console.Out.WriteLine(listening.ToJsonString());
        Console.Out.Flush();

        if (options.ParentProcessId is { } parentId)
        {
            _ = WatchParentAsync(parentId, lifetime, logger);
        }

        await adapter.OnListeningAsync(server.ClientUrl, lifetime.ApplicationStopping).ConfigureAwait(false);
        logger.LogInformation("Listening on 127.0.0.1:{Port} (host {Host}).", server.Port, options.Host);
        await server.WaitForShutdownAsync(CancellationToken.None).ConfigureAwait(false);
        return 0;
    }

    private static async Task WatchParentAsync(int processId, IHostApplicationLifetime lifetime, ILogger logger)
    {
        try
        {
            await ParentProcessWatcher.WaitForExitAsync(processId, TimeSpan.FromMilliseconds(250), lifetime.ApplicationStopping).ConfigureAwait(false);
            logger.LogInformation("The parent process {ProcessId} exited; stopping.", processId);
            lifetime.StopApplication();
        }
        catch (OperationCanceledException)
        {
            // Stopping anyway.
        }
    }

    private static void OpenBrowser(Uri url)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(url.ToString()) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            Console.Error.WriteLine($"Could not open a browser ({ex.Message}). Open the URL printed above.");
        }
    }
}
