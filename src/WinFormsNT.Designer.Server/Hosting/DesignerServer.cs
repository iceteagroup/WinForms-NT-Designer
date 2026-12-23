// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using System.Drawing;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Logging;
using WinFormsNT.Designer.Server.Mcp;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Hosting;

/// <summary>
///  The HTTP and WebSocket server: Kestrel on 127.0.0.1 only, the web client as static files, and the protocol on
///  <see cref="ProtocolInfo.WebSocketPath"/> behind the session token and a Host header check.
/// </summary>
public sealed class DesignerServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly SessionToken _token;
    private readonly FileLoggerProvider? _fileLogger;
    private readonly ServerOptions _options;
    private ProjectHost? _project;
    private Action<DesignAssemblyLocation>? _designAssemblyFound;
    private McpDiscoveryFile? _discovery;

    private DesignerServer(WebApplication app, SessionToken token, FileLoggerProvider? fileLogger, ServerOptions options)
    {
        _app = app;
        _token = token;
        _fileLogger = fileLogger;
        _options = options;
        if (options.ClassicCode)
        {
            Documents.Preferences.Set(new SettingsChangedParams(ModernCode: false));
        }
    }

    /// <summary>The project given with <c>--project</c>, or null.</summary>
    public ProjectHost? Project => _project;

    /// <summary>The documents open in this server.</summary>
    public DocumentRegistry Documents { get; } = new();

    /// <summary>Raised for every new session (tests observe frames through it).</summary>
    public event Action<RpcSession, DocumentHost>? SessionStarted;

    /// <summary>The path of the MCP endpoint (<c>--mcp</c>).</summary>
    public const string McpPath = "/mcp";

    /// <summary>The port Kestrel listens on (after <see cref="StartAsync"/>).</summary>
    public int Port { get; private set; }

    /// <summary>The web client's URL; the token is in the fragment, which browsers never send to servers.</summary>
    public Uri ClientUrl => new($"http://127.0.0.1:{Port}/#token={Uri.EscapeDataString(_token.Value)}");

    public IServiceProvider Services => _app.Services;

    /// <summary>The folder served as the web client: <c>--client-root</c>, or wwwroot next to the server.</summary>
    public static string DefaultClientRoot => Path.Combine(AppContext.BaseDirectory, "wwwroot");

    public static DesignerServer Create(ServerOptions options, SessionToken token, ILoggerProvider? extraLogger = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            Args = [],
        });

        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(ToLogLevel(options.LogLevel));
        // stdout carries the port line only (plan, --port 0): logs go to stderr.
        builder.Logging.AddSimpleConsole(o => o.SingleLine = true);
        builder.Services.Configure<Microsoft.Extensions.Logging.Console.ConsoleLoggerOptions>(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        // ASP.NET Core's request logs contain the query string, which holds the token: never write them.
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.None);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Routing", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Http.Result", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.AspNetCore.StaticFiles", LogLevel.Warning);
        // A provider added as an instance is not disposed by the host: the server owns it (and closes the file).
        FileLoggerProvider? fileLogger = options.LogPath is { } logPath ? new FileLoggerProvider(logPath) : null;
        if (fileLogger is not null)
        {
            builder.Logging.AddProvider(fileLogger);
        }

        if (extraLogger is not null)
        {
            builder.Logging.AddProvider(extraLogger);
        }

        builder.WebHost.UseKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Listen(IPAddress.Loopback, options.Port);
            options.Kestrel?.Invoke(k);
        });

        // The MCP endpoint: its tools reach the documents through one in-process session.
        DesignerServer? created = null;
        if (options.Mcp)
        {
            builder.Services.AddSingleton(services => new McpDesigner(created!.Documents, UiThread.Current, options, services.GetRequiredService<ILoggerFactory>().CreateLogger("WinFormsNT.Designer.Server.Mcp"), created._project));
            builder.Services.AddMcpServer(o =>
                {
                    o.ServerInfo = new ModelContextProtocol.Protocol.Implementation { Name = "winforms-nt-designer", Version = RpcSession.ServerVersion };
                    o.ServerInstructions = DesignerTools.Instructions;
                })
                .WithHttpTransport(o => o.Stateless = true)
                .WithTools<DesignerTools>();
        }

        WebApplication app = builder.Build();
        DesignerServer server = new(app, token, fileLogger, options);
        created = server;
        server.Configure(options.ClientRoot ?? DefaultClientRoot);
        ILogger logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("WinFormsNT.Designer.Server");
        UiThread.Current.UnhandledException += ex => logger.LogError(ex, "Unhandled exception in user code on the UI thread.");
        // Editor dialogs as windows of the system: the backend starts with the first dialog, on the UI thread.
        UiThread.Current.Platform.NativeDialogs = options.NativeDialogs;
        if (options.NativeDialogs)
        {
            // Their file dialogs (Select Resource's Import..., a file name's editor) are the system's own: winforms-nt
            // shows them over a window of the system by default (NativeUI.Dialogs).
            logger.LogInformation("Editor dialogs open as windows of the system.");
        }
        server._designAssemblyFound = location => LogDesignAssembly(logger, location);
        ComponentDesigners.DesignAssemblyFound += server._designAssemblyFound;
        try
        {
            if (options.ProjectPath is { } projectPath)
            {
                server._project = new ProjectHost(projectPath, logger, options.Configuration, options.Framework);
                server._project.Start();
            }
        }
        catch
        {
            // No server is returned to dispose: the static event must not keep this one's logger.
            ComponentDesigners.DesignAssemblyFound -= server._designAssemblyFound;
            throw;
        }

        return server;
    }

    /// <summary>The folder a design assembly is loaded from (docs/EXTENDING.md; a path, never a file's contents).</summary>
    internal static void LogDesignAssembly(ILogger logger, DesignAssemblyLocation location)
    {
        string above = location.LevelsAbove.Count == 0 ? "" : $" (passed over: {string.Join(", ", location.LevelsAbove.Select(l => "design/" + l.ToString(CultureInfo.InvariantCulture)))}, above this designer's API level {WinFormsNT.Design.DesignerApi.Level})";
        if (location.Path is null)
        {
            logger.LogWarning("Design assembly {Assembly}: none for this designer's API level{Above}; the built-in designers are used.", location.AssemblyName, above);
        }
        else if (location.Level is { } level)
        {
            logger.LogInformation("Design assembly {Assembly}: folder {Folder} (API level {Level}) of {Path}{Above}.", location.AssemblyName, location.Folder, level, location.Path, above);
        }
        else
        {
            logger.LogInformation("Design assembly {Assembly}: folder {Folder} of {Path}{Above}.", location.AssemblyName, location.Folder, location.Path, above);
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _app.StartAsync(cancellationToken).ConfigureAwait(false);
        string address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        Port = new Uri(address).Port;
        if (_options.Mcp && _options.McpDiscoveryRoot is { } root)
        {
            _discovery = new McpDiscoveryFile(root, this, _token, _options, _app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("WinFormsNT.Designer.Server.Mcp"));
            _discovery.Start();
        }
    }

    /// <summary>The MCP endpoint's discovery file (null without one).</summary>
    internal McpDiscoveryFile? Discovery => _discovery;

    /// <summary>How long a page that is shown may leave a write untaken (<see cref="RpcConnection.WriteDeadline"/>); the tests shorten it.</summary>
    internal TimeSpan WriteDeadline { get; set; } = TimeSpan.FromSeconds(30);

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        _discovery?.Dispose();
        return _app.StopAsync(cancellationToken);
    }

    public Task WaitForShutdownAsync(CancellationToken cancellationToken) => Microsoft.Extensions.Hosting.HostingAbstractionsHostExtensions.WaitForShutdownAsync(_app, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        ComponentDesigners.DesignAssemblyFound -= _designAssemblyFound;
        _discovery?.Dispose();
        await _app.DisposeAsync().ConfigureAwait(false);
        _project?.Dispose();
        _fileLogger?.Dispose();
    }

    /// <summary>Whether a request carries the session token as its bearer token (the MCP clients and the IDE hosts do).</summary>
    private bool BearerMatches(HttpContext context)
        => context.Request.Headers.Authorization.FirstOrDefault() is { } header && header.StartsWith("Bearer ", StringComparison.Ordinal) && _token.Matches(header["Bearer ".Length..]);

    private void Configure(string clientRoot)
    {
        ILogger logger = _app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("WinFormsNT.Designer.Server");

        // DNS rebinding defense: a page on another site that resolves its name to 127.0.0.1 sends its own Host header.
        _app.Use(async (context, next) =>
        {
            HostString host = context.Request.Host;
            if (host.Port != Port || host.Host is not ("127.0.0.1" or "localhost"))
            {
                context.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
                return;
            }

            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Cache-Control"] = "no-store";
            await next(context).ConfigureAwait(false);
        });

        if (_options.Mcp)
        {
            // MCP clients send the session token as a bearer token (the hosts configure them); refused without it.
            _app.UseWhen(c => c.Request.Path.StartsWithSegments(McpPath), branch => branch.Use(async (context, next) =>
            {
                if (!BearerMatches(context))
                {
                    logger.LogWarning("Refused an MCP request: missing or wrong session token.");
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }

                await next(context).ConfigureAwait(false);
            }));
            _app.MapMcp(McpPath);
        }

        BaseClassEndpoints.Map(_app, BearerMatches, () => _project, logger);

        _app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
        _app.Map(ProtocolInfo.WebSocketPath, async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            if (!_token.Matches(context.Request.Query[ProtocolInfo.TokenQueryParameter].FirstOrDefault()))
            {
                logger.LogWarning("Refused a WebSocket connection: missing or wrong session token.");
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            // The web server's own patience with a slow reader ends here. Its minimum response rate aborts a
            // connection whose client takes a write too slowly, and a page that a browser has suspended (hidden: the
            // IDE minimised, the workstation locked) takes nothing at all for as long as it is. What guards the
            // channel is the connection's own deadline, which knows whether the page is shown.
            if (context.Features.Get<Microsoft.AspNetCore.Server.Kestrel.Core.Features.IHttpMinResponseDataRateFeature>() is { } responseRate)
            {
                responseRate.MinDataRate = null;
            }

            using System.Net.WebSockets.WebSocket socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            RpcSession session = new(logger);
            DocumentHost documents = new(session, UiThread.Current, Documents, _options, logger, _project);
            SessionStarted?.Invoke(session, documents);
            logger.LogInformation("Connection {SessionId} opened.", session.SessionId);
            await new RpcConnection(socket, session, logger) { WriteDeadline = WriteDeadline }.RunAsync(context.RequestAborted).ConfigureAwait(false);
            logger.LogInformation("Connection {SessionId} closed.", session.SessionId);
        });

        if (_options.Samples)
        {
            // The server-side render of a document, for the end-to-end pixel comparison (Phase 2): RGBA8, row by row.
            _app.MapGet("/debug/pixels", (HttpContext context) =>
            {
                if (!_token.Matches(context.Request.Query[ProtocolInfo.TokenQueryParameter].FirstOrDefault()))
                {
                    return Results.StatusCode(StatusCodes.Status401Unauthorized);
                }

                if (!int.TryParse(context.Request.Query["document"], out int id) || Documents.Find(id) is not { } document)
                {
                    return Results.NotFound();
                }

                Size size = document.Pixels.Size;
                byte[] rgba = new byte[size.Width * size.Height * 4];
                document.Pixels.CopyTo(new Rectangle(Point.Empty, size), rgba);
                context.Response.Headers["X-Width"] = size.Width.ToString(System.Globalization.CultureInfo.InvariantCulture);
                context.Response.Headers["X-Height"] = size.Height.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Results.Bytes(rgba, "application/octet-stream");
            });

            // The named controls of an editor's surface and where they are on it (design units from the surface's
            // corner, its frame and caption included): the end-to-end tests click a dialog's parts by name ("ok",
            // "add", "down"), whatever the dialog's layout.
            _app.MapGet("/debug/editorParts", async (HttpContext context) =>
            {
                if (!_token.Matches(context.Request.Query[ProtocolInfo.TokenQueryParameter].FirstOrDefault()))
                {
                    return Results.StatusCode(StatusCodes.Status401Unauthorized);
                }

                if (!int.TryParse(context.Request.Query["document"], out int id) || Documents.Find(id) is not { } document)
                {
                    return Results.NotFound();
                }

                var parts = await UiThread.Current.InvokeAsync(() =>
                {
                    System.Windows.Forms.Form form = document.Form;
                    Point origin = form.Location;
                    return Descendants(form)
                        .Where(c => c.Visible && !string.IsNullOrEmpty(c.Name))
                        .Select(c =>
                        {
                            Point corner = c.PointToScreen(Point.Empty);
                            return new { name = c.Name, text = c.Text, x = corner.X - origin.X, y = corner.Y - origin.Y, width = c.Width, height = c.Height };
                        })
                        .ToList();
                }).ConfigureAwait(false);
                return Results.Json(parts);

                static IEnumerable<System.Windows.Forms.Control> Descendants(System.Windows.Forms.Control control)
                    => control.Controls.Cast<System.Windows.Forms.Control>().SelectMany(c => Descendants(c).Prepend(c));
            });
        }

        if (File.Exists(Path.Combine(clientRoot, "index.html")))
        {
            PhysicalFileProvider files = new(Path.GetFullPath(clientRoot));
            _app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
            _app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = files,
                OnPrepareResponse = c => c.Context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; connect-src 'self'; img-src 'self' data:",
            });
        }
        else
        {
            logger.LogError("The web client is not built: {ClientRoot}/index.html is missing.", clientRoot);
            _app.MapGet("/", () => Results.Text(
                "The designer web client is not built. Run `npm ci && npm run build` in shared/, then build the server again.",
                statusCode: StatusCodes.Status503ServiceUnavailable));
        }
    }

    public static LogLevel ToLogLevel(ServerLogLevel level) => level switch
    {
        ServerLogLevel.Trace => LogLevel.Trace,
        ServerLogLevel.Debug => LogLevel.Debug,
        ServerLogLevel.Information => LogLevel.Information,
        ServerLogLevel.Warning => LogLevel.Warning,
        ServerLogLevel.Error => LogLevel.Error,
        _ => LogLevel.None,
    };
}
