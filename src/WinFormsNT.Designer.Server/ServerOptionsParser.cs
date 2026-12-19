// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Server;

/// <summary>The result of <see cref="ServerOptionsParser.Parse"/>.</summary>
public sealed record ParseResult(ServerOptions? Options, string? Error, bool HelpRequested)
{
    public bool Succeeded => Options is not null;
}

/// <summary>Parses the server command line. Switches take the form <c>--name value</c> or <c>--name=value</c>.</summary>
public static class ServerOptionsParser
{
    public const string Usage = """
        Usage: winforms-nt-designer [options]

          --host <vs|vscode|rider|standalone>   The IDE adapter (default: standalone).
          --port <n>                            The port on 127.0.0.1; 0 picks a free one (default: 0).
          --project <path.csproj|.vbproj>       The project to open.
          --configuration <name>                The project's build configuration (default: Debug).
          --framework <tfm>                     The target framework of a multi-targeted project (default: the
                                                first one of .NET 10 or later).
          --file <path>                         The file to open (.cs with its .Designer.cs).
          --parent-pid <pid>                    Exit when this process exits.
          --log <path>                          Write the log to this file.
          --log-level <level>                   trace|debug|information|warning|error|none (default: information).
          --no-browser                          Standalone: do not open a browser.
          --client-root <dir>                   Serve the web client from this folder (development).
          --samples                             Allow sample:<name> documents, /debug/pixels and /debug/editorParts (tests).
          --classic-code                        Start with "Write modern C#" off: the code the designer writes is
                                                Visual Studio's classic style (an IDE's settings/changed may
                                                turn it on again).
          --mcp                                 Serve the MCP endpoint at /mcp (Copilot; bearer token), with a
                                                discovery file in ~/.nt-designer/winforms for the launcher
                                                (winforms-nt-designer-mcp). Under an IDE host it also adds the
                                                launcher to the user config of every agent found.
          --no-mcp-register                     With --mcp: do not write the launcher into the agents' configs.
          --no-mcp-headless                     With --mcp: open_document never opens a form in a standalone
                                                server alone (headless); it only asks an IDE's designer.
          --frame-compression <auto|none|lz4>   LZ4 for frames (default: auto, large frames only).
          --dialogs <streamed|native>           Editor dialogs: streamed into the page, or windows of the system
                                                (Win32, macOS, X11), for a server on the user's desktop (default:
                                                streamed).
          --help                                Show this help.

        The session token is read from the WINFORMS_NT_DESIGNER_TOKEN environment variable; in standalone mode the
        server generates one when it is not set.
        """;

    public static ParseResult Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        ServerOptions options = new();
        HashSet<string> seen = new(StringComparer.Ordinal);

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (arg is "--help" or "-h" or "-?")
            {
                return new ParseResult(null, null, HelpRequested: true);
            }

            if (!arg.StartsWith("--", StringComparison.Ordinal) || arg.Length == 2)
            {
                return Fail($"Unexpected argument '{arg}'.");
            }

            if (arg is "--no-browser" or "--samples" or "--classic-code" or "--mcp" or "--no-mcp-register" or "--no-mcp-headless")
            {
                if (!seen.Add(arg[2..]))
                {
                    return Fail($"{arg} is given more than once.");
                }

                options = arg switch
                {
                    "--samples" => options with { Samples = true },
                    "--classic-code" => options with { ClassicCode = true },
                    "--mcp" => options with { Mcp = true },
                    "--no-mcp-register" => options with { McpRegister = false },
                    "--no-mcp-headless" => options with { McpHeadless = false },
                    _ => options with { NoBrowser = true },
                };
                continue;
            }

            string name;
            string? value;
            int equals = arg.IndexOf('=', StringComparison.Ordinal);
            if (equals >= 0)
            {
                name = arg[2..equals];
                value = arg[(equals + 1)..];
            }
            else
            {
                name = arg[2..];
                value = i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : null;
            }

            if (value is null || value.Length == 0)
            {
                return Fail($"--{name} needs a value.");
            }

            if (!seen.Add(name))
            {
                return Fail($"--{name} is given more than once.");
            }

            switch (name)
            {
                case "host":
                    HostKind? host = value switch
                    {
                        "vs" => HostKind.VisualStudio,
                        "vscode" => HostKind.VSCode,
                        "rider" => HostKind.Rider,
                        "standalone" => HostKind.Standalone,
                        _ => null,
                    };
                    if (host is null)
                    {
                        return Fail($"--host must be vs, vscode, rider or standalone, not '{value}'.");
                    }

                    options = options with { Host = host.Value };
                    break;

                case "port":
                    if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int port) || port > 65535)
                    {
                        return Fail($"--port must be a number from 0 to 65535, not '{value}'.");
                    }

                    options = options with { Port = port };
                    break;

                case "project":
                    options = options with { ProjectPath = value };
                    break;

                case "configuration":
                    // A configuration name as MSBuild takes it (Debug, Release, Staging-2): letters, digits, '.', '-', '_'.
                    if (!System.Text.RegularExpressions.Regex.IsMatch(value, @"^[A-Za-z0-9][A-Za-z0-9._-]*\z"))
                    {
                        return Fail($"--configuration must be a configuration name such as Debug or Release, not '{value}'.");
                    }

                    options = options with { Configuration = value };
                    break;

                case "framework":
                    // A target framework moniker (net10.0, net10.0-windows).
                    if (!System.Text.RegularExpressions.Regex.IsMatch(value, @"^[A-Za-z]+[0-9][A-Za-z0-9.\-]*\z"))
                    {
                        return Fail($"--framework must be a target framework such as net10.0, not '{value}'.");
                    }

                    options = options with { Framework = value };
                    break;

                case "file":
                    options = options with { FilePath = value };
                    break;

                case "parent-pid":
                    if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int pid) || pid <= 0)
                    {
                        return Fail($"--parent-pid must be a positive process id, not '{value}'.");
                    }

                    options = options with { ParentProcessId = pid };
                    break;

                case "log":
                    options = options with { LogPath = value };
                    break;

                case "client-root":
                    options = options with { ClientRoot = value };
                    break;

                case "frame-compression":
                    Streaming.FrameCompressionMode? mode = value switch
                    {
                        "auto" => Streaming.FrameCompressionMode.Auto,
                        "none" => Streaming.FrameCompressionMode.None,
                        "lz4" => Streaming.FrameCompressionMode.Lz4,
                        _ => null,
                    };
                    if (mode is null)
                    {
                        return Fail($"--frame-compression must be auto, none or lz4, not '{value}'.");
                    }

                    options = options with { FrameCompression = mode.Value };
                    break;

                case "dialogs":
                    bool? native = value switch
                    {
                        "streamed" => false,
                        "native" => true,
                        _ => null,
                    };
                    if (native is null)
                    {
                        return Fail($"--dialogs must be streamed or native, not '{value}'.");
                    }

                    options = options with { NativeDialogs = native.Value };
                    break;

                case "log-level":
                    ServerLogLevel? level = value.ToLowerInvariant() switch
                    {
                        "trace" => ServerLogLevel.Trace,
                        "debug" => ServerLogLevel.Debug,
                        "information" or "info" => ServerLogLevel.Information,
                        "warning" or "warn" => ServerLogLevel.Warning,
                        "error" => ServerLogLevel.Error,
                        "none" => ServerLogLevel.None,
                        _ => null,
                    };
                    if (level is null)
                    {
                        return Fail($"--log-level must be trace, debug, information, warning, error or none, not '{value}'.");
                    }

                    options = options with { LogLevel = level.Value };
                    break;

                default:
                    return Fail($"Unknown option --{name}.");
            }
        }

        return new ParseResult(options, null, HelpRequested: false);

        static ParseResult Fail(string error) => new(null, error, HelpRequested: false);
    }
}
