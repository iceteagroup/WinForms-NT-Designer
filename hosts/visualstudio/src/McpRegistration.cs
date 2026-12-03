// Registers the running designer servers with Copilot (Phase 12): Visual Studio's Copilot reads the MCP servers
// of <solution>\.vs\mcp.json (a folder that stays out of source control), so each server started with --mcp is written
// there with its port and bearer token, and removed when it stops or the solution closes.
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;

namespace WinFormsNT.Designer.VisualStudio
{
    internal sealed class McpRegistration
    {
        private readonly ServerManager _servers;
        private readonly Func<bool> _enabled;
        private readonly Action<string> _log;
        private readonly object _gate = new object();
        private string? _solutionFolder;

        public McpRegistration(ServerManager servers, Func<bool> enabled, Action<string> log)
        {
            _servers = servers;
            _enabled = enabled;
            _log = log;
            servers.Changed += (_, _) => Task.Run(Update);
        }

        /// <summary>The open solution's folder (null when none is open): its .vs\mcp.json lists the servers.</summary>
        public string? SolutionFolder
        {
            get => _solutionFolder;
            set
            {
                string? before = _solutionFolder;
                _solutionFolder = value;
                if (before != null && !string.Equals(before, value, StringComparison.OrdinalIgnoreCase))
                {
                    Write(before, Array.Empty<RunningServer>());
                }

                Update();
            }
        }

        public void Update()
        {
            if (_solutionFolder is string folder)
            {
                Write(folder, _enabled() ? _servers.Running().Where(s => s.Mcp).ToArray() : Array.Empty<RunningServer>());
            }
        }

        /// <summary>Removes this extension's servers from the solution's mcp.json (the solution closes).</summary>
        public void Clear()
        {
            if (_solutionFolder is string folder)
            {
                Write(folder, Array.Empty<RunningServer>());
            }
        }

        private void Write(string solutionFolder, RunningServer[] servers)
        {
            lock (_gate)
            {
                string path = Path.Combine(solutionFolder, ".vs", "mcp.json");
                try
                {
                    string? existing = File.Exists(path) ? File.ReadAllText(path) : null;
                    if (existing == null && servers.Length == 0)
                    {
                        return;
                    }

                    if (Messages.McpConfig(existing, servers) is string config)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        File.WriteAllText(path, config, new UTF8Encoding(false));
                        _log(servers.Length == 0 ? $"MCP: the designer servers were removed from {path}." : $"MCP: {servers.Length} designer server(s) registered with Copilot in {path}.");
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    _log($"MCP: {path} could not be written: {e.Message}");
                }
            }
        }
    }
}
