// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.McpLauncher;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Hosting;

/// <summary>
///  This server's discovery file (<see cref="McpLauncher.Discovery"/>): written when the MCP endpoint starts, rewritten
///  when the user activates a document (at most once a second), deleted when the server stops. The launcher forwards an
///  agent's requests to the server the user worked in last.
/// </summary>
internal sealed class McpDiscoveryFile(string root, DesignerServer server, SessionToken token, ServerOptions options, ILogger logger) : IDisposable
{
    private static readonly TimeSpan Throttle = TimeSpan.FromSeconds(1);
    private readonly object _gate = new();
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private Timer? _timer;
    private int _pending;
    private bool _disposed;

    public string Path => System.IO.Path.Combine(McpLauncher.Discovery.Folder(root), $"{Environment.ProcessId}.json");

    public void Start()
    {
        server.Documents.Activated += OnActivated;
        _timer = new Timer(_ => Write(), null, Timeout.Infinite, Timeout.Infinite);
        Write();
    }

    // At most one write a second while the user works (not one after they stop).
    private void OnActivated(int id)
    {
        if (Interlocked.Exchange(ref _pending, 1) == 0)
        {
            _timer?.Change(Throttle, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Writes the file now (the tests; the timer).</summary>
    internal void Write()
    {
        lock (_gate)
        {
            Interlocked.Exchange(ref _pending, 0);
            if (_disposed)
            {
                return;
            }

            string? project = options.ProjectPath is { } p ? System.IO.Path.GetFullPath(p) : null;
            string? folder = project is not null ? System.IO.Path.GetDirectoryName(project)
                : options.FilePath is { } f && !f.StartsWith("sample:", StringComparison.Ordinal) ? System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(f))
                : null;
            DateTimeOffset? activeAt = server.Documents.Recent().Select(server.Documents.ActiveAt).FirstOrDefault(a => a is not null);
            try
            {
                McpLauncher.Discovery.Write(root, new ServerEntry(
                    Environment.ProcessId,
                    new Uri($"http://127.0.0.1:{server.Port}{DesignerServer.McpPath}"),
                    token.Value,
                    RpcSession.ServerVersion,
                    options.Host.ToString().ToLowerInvariant(),
                    project,
                    folder,
                    _startedAt,
                    activeAt));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("MCP: the discovery file in {Folder} could not be written ({Message}); agents' launchers will not find this server.", McpLauncher.Discovery.Folder(root), e.Message);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        server.Documents.Activated -= OnActivated;
        _timer?.Dispose();
        McpLauncher.Discovery.Delete(root, Environment.ProcessId);
    }
}
