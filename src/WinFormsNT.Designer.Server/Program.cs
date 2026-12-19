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

    /// <summary>Exit code for a server that has no winforms-nt to load: no project, or one without the package.</summary>
    public const int ExitNoWinFormsNT = 4;

    public static Task<int> Main(string[] args)
    {
        // The designer ships no winforms-nt: the project's own (its restore) is loaded when the server first needs it,
        // so this comes before anything that uses winforms-nt (ProjectPackages).
        if (ServerOptionsParser.Parse(args).Options is { ProjectPath: { } project } parsed)
        {
            ProjectSystem.ProjectPackages.Install(project, parsed.Framework);
        }

        // Checked before anything that uses winforms-nt, which would fail with a FileNotFoundException for
        // System.Windows.Forms. Help and a command line that cannot be used are answered without it (RunAsync).
        if (ServerOptionsParser.Parse(args) is { Succeeded: true, HelpRequested: false } && !ProjectSystem.ProjectPackages.HasWinFormsNT)
        {
            Console.Error.WriteLine("error: WinForms-NT comes from the project being designed, and none was found: open a project (--project) "
                + "that references the IceTeaGroup.WinForms-NT package (a ProjectReference to WinForms-NT's source is not supported).");
            return Task.FromResult(ExitNoWinFormsNT);
        }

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
        if (options.Mcp && options.McpDiscoveryRoot is null)
        {
            options = options with { McpDiscoveryRoot = McpLauncher.Discovery.DefaultRoot };
        }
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

        if (options.Mcp && options.McpRegister && options.Host != HostKind.Standalone && options.McpDiscoveryRoot is { } root)
        {
            _ = Task.Run(() => RegisterWithAgents(root, logger));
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

    // The launcher's entry in every agent's user config (written once, refreshed after an update; never repo files).
    private static void RegisterWithAgents(string root, ILogger logger)
    {
        try
        {
            McpLauncher.LauncherCommand command = McpLauncher.AgentConfigs.InstallLauncher(root);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string? localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) is { Length: > 0 } l ? l : null;
            foreach (string line in McpLauncher.AgentConfigs.Apply(McpLauncher.AgentConfigs.Known(home, localAppData), command, remove: false))
            {
                logger.LogInformation("MCP: {Line}", line);
            }

            // The WinForms NT agent skill in the agents' user skills folders, beside the MCP entries.
            foreach (string line in McpLauncher.AgentSkills.Apply(McpLauncher.AgentSkills.Known(home, localAppData), McpLauncher.AgentSkills.Content(), remove: false))
            {
                logger.LogInformation("MCP: {Line}", line);
            }

            // The rule that a form's designer files change through the tools, for the agents with path-scoped user rules.
            foreach (string line in McpLauncher.AgentRules.Apply(McpLauncher.AgentRules.Known(home, localAppData), remove: false))
            {
                logger.LogInformation("MCP: {Line}", line);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("MCP: the launcher could not be installed in {Root} ({Message}).", root, e.Message);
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
