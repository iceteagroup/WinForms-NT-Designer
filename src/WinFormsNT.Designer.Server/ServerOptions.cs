// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Server;

/// <summary>The IDE that launched the server (<c>--host</c>).</summary>
public enum HostKind
{
    Standalone,
    VisualStudio,
    VSCode,
    Rider,
}

/// <summary>Log verbosity (<c>--log-level</c>).</summary>
public enum ServerLogLevel
{
    Trace,
    Debug,
    Information,
    Warning,
    Error,
    None,
}

/// <summary>The command-line switches of the server.</summary>
public sealed record ServerOptions
{
    public HostKind Host { get; init; } = HostKind.Standalone;

    /// <summary>The port to listen on; 0 picks a free port (printed as the first stdout line).</summary>
    public int Port { get; init; }

    public string? ProjectPath { get; init; }

    /// <summary>The configuration the project is built and evaluated in: the IDE's active one, Debug by default.</summary>
    public string Configuration { get; init; } = "Debug";

    /// <summary>The target framework of a multi-targeted project; null picks the first one of .NET 10 or later.</summary>
    public string? Framework { get; init; }

    public string? FilePath { get; init; }

    /// <summary>The server exits when this process exits.</summary>
    public int? ParentProcessId { get; init; }

    public string? LogPath { get; init; }

    public ServerLogLevel LogLevel { get; init; } = ServerLogLevel.Information;

    /// <summary>Standalone mode: do not open a browser (tests, CI, remote machines).</summary>
    public bool NoBrowser { get; init; }

    /// <summary>Serve the web client from this folder instead of the server's wwwroot (development).</summary>
    public string? ClientRoot { get; init; }

    /// <summary>Allow <c>sample:</c> documents and the pixel debug endpoint (development and tests).</summary>
    public bool Samples { get; init; }

    /// <summary>For the tests: changes the web server's limits after the designer's own were set (a stricter minimum response rate).</summary>
    internal Action<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>? Kestrel { get; init; }

    /// <summary>
    ///  <c>--classic-code</c>: the server starts with "Write modern C#" off (Visual Studio's classic style), as a
    ///  host's <c>settings/changed</c> would turn it off. An IDE says the option itself; the tests' golden files are
    ///  in the classic style.
    /// </summary>
    public bool ClassicCode { get; init; }

    /// <summary>Serve the MCP endpoint at <c>/mcp</c>: off unless the host turns it on.</summary>
    public bool Mcp { get; init; }

    /// <summary>
    ///  Where the MCP endpoint's discovery file is written (the root, <c>~/.nt-designer</c>; null writes none): the
    ///  launcher finds the server through it. The server sets it with <see cref="Mcp"/>; the tests use their own.
    /// </summary>
    public string? McpDiscoveryRoot { get; init; }

    /// <summary>
    ///  Under an IDE host, with <see cref="Mcp"/>: add the MCP launcher to the user config of every agent found
    ///  (<c>--no-mcp-register</c> turns it off).
    /// </summary>
    public bool McpRegister { get; init; } = true;

    /// <summary>
    ///  With <see cref="Mcp"/>: open_document may open a form in a standalone server alone (headless) when no IDE
    ///  designer can show it (<c>--no-mcp-headless</c> turns it off). A server under an IDE never does: the IDE owns the
    ///  files' text there.
    /// </summary>
    public bool McpHeadless { get; init; } = true;

    /// <summary>
    ///  Editor dialogs open as windows of the operating system (<c>--dialogs native</c>), not as streamed
    ///  surfaces. For a server on the user's desktop only: a remote server's windows would open where nobody sees them.
    /// </summary>
    public bool NativeDialogs { get; init; }

    /// <summary>When frames are LZ4-compressed.</summary>
    public Streaming.FrameCompressionMode FrameCompression { get; init; } = Streaming.FrameCompressionMode.Auto;
}
