// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Server.Hosts;

/// <summary>
///  What differs between IDEs. Phase 1 needs only the startup step; dirty state
///  and save, IDE undo, theme colors, "view code" and telemetry are added by the phases that use them.
/// </summary>
public interface IHostAdapter
{
    HostKind Kind { get; }

    /// <summary>The server listens; <paramref name="clientUrl"/> opens the web client (with the token in its fragment).</summary>
    Task OnListeningAsync(Uri clientUrl, CancellationToken cancellationToken);
}

/// <summary>The adapters available in this build.</summary>
public static class HostAdapters
{
    /// <summary>The adapter for <paramref name="kind"/>, or null with the reason it is not available yet.</summary>
    public static IHostAdapter? Create(HostKind kind, ServerOptions options, Action<Uri> openBrowser, out string? unavailable)
    {
        unavailable = null;
        return kind is HostKind.VSCode or HostKind.Rider or HostKind.VisualStudio ? new IdeHostAdapter(kind)
            : new StandaloneHostAdapter(options.NoBrowser, openBrowser);
    }
}

/// <summary><c>--host standalone</c>: the server serves the web client and opens it in the default browser.</summary>
public sealed class StandaloneHostAdapter(bool noBrowser, Action<Uri> openBrowser) : IHostAdapter
{
    public HostKind Kind => HostKind.Standalone;

    public Task OnListeningAsync(Uri clientUrl, CancellationToken cancellationToken)
    {
        if (!noBrowser)
        {
            openBrowser(clientUrl);
        }

        return Task.CompletedTask;
    }
}

/// <summary>
///  <c>--host vscode</c>, <c>--host rider</c> and <c>--host vs</c> (Phases 10 to 12): the IDE's
///  extension launched the server and shows the web client (a webview, a JCEF browser, a WebView2); it owns the text, the undo stack and saving
///  (<c>document/reload</c> brings its changes in). No browser is opened.
/// </summary>
public sealed class IdeHostAdapter(HostKind kind) : IHostAdapter
{
    public HostKind Kind => kind;

    public Task OnListeningAsync(Uri clientUrl, CancellationToken cancellationToken) => Task.CompletedTask;
}
