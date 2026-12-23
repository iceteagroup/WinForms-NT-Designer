// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using System.Windows.Forms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Hosting;

/// <summary>
///  What the IDE hosts call before they create an Inherited Form or Inherited User Control: no form is open yet, so
///  there is no page and no session, and these are plain HTTP requests with the session token as a bearer token.
///  <list type="bullet">
///   <item><c>GET /baseClasses?kind=form|userControl</c>: the classes to inherit from, and a notice when the project does
///   not build. For a host that shows its own list (VS Code away from the user's desktop).</item>
///   <item><c>POST /baseClasses/pick?kind=…&amp;name=…&amp;theme=…</c>: the designer's Inheritance Picker as a window of the
///   system. The answer is JSON lines: <c>{"dialog": handle}</c> once it is shown (the host makes it modal over the
///   IDE), then <c>{"baseClass": "MyApp.BaseForm"}</c>, null when it was cancelled. A host that ends the request closes
///   the dialog. 409 while another is open, 501 where the server opens no windows of the system.</item>
///  </list>
///  Both wait for the project's build, and build it when its sources changed.
/// </summary>
internal static class BaseClassEndpoints
{
    public const string Path = "/baseClasses";

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    /// <summary>One picker at a time: it is modal over the IDE.</summary>
    private static readonly SemaphoreSlim s_picking = new(1, 1);

    public static void Map(WebApplication app, Func<HttpContext, bool> authorized, Func<ProjectHost?> project, ILogger logger)
    {
        app.MapGet(Path, async (HttpContext context) =>
        {
            if (Refusal(context, authorized, project(), out BaseClassKind kind) is { } refusal)
            {
                return refusal;
            }

            ProjectHost host = project()!;
            await host.EnsureCurrentAsync(context.RequestAborted).ConfigureAwait(false);
            return Results.Json(new { classes = await FindAsync(host, kind).ConfigureAwait(false), notice = BaseClasses.Notice(host) }, s_json);
        });

        app.MapPost(Path + "/pick", async (HttpContext context) =>
        {
            if (Refusal(context, authorized, project(), out BaseClassKind kind) is { } refusal)
            {
                return refusal;
            }

            UiThread ui = UiThread.Current;
            if (!await ui.InvokeAsync(() => ui.Platform.OpensNativeDialogs).ConfigureAwait(false))
            {
                return Results.Text("This server opens no windows of the system.", statusCode: StatusCodes.Status501NotImplemented);
            }

            if (!await s_picking.WaitAsync(0).ConfigureAwait(false))
            {
                return Results.Text("The Inheritance Picker is open already.", statusCode: StatusCodes.Status409Conflict);
            }

            try
            {
                ProjectHost host = project()!;
                await host.EnsureCurrentAsync(context.RequestAborted).ConfigureAwait(false);
                IReadOnlyList<BaseClass> classes = await FindAsync(host, kind).ConfigureAwait(false);
                ThemeKind theme = Enum.TryParse(context.Request.Query["theme"], ignoreCase: true, out ThemeKind asked) ? asked : ThemeKind.Light;
                context.Response.ContentType = "application/x-ndjson";
                TaskCompletionSource<long> shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<string?> picked = PickAsync(ui, new BaseClassDialogOptions(kind, context.Request.Query["name"], classes, BaseClasses.Notice(host), theme), shown, context.RequestAborted);
                if (await Task.WhenAny(shown.Task, picked).ConfigureAwait(false) == shown.Task)
                {
                    await WriteAsync(context, new { dialog = await shown.Task.ConfigureAwait(false) }).ConfigureAwait(false);
                }

                string? chosen = await picked.ConfigureAwait(false);
                await WriteAsync(context, new { baseClass = chosen }).ConfigureAwait(false);
                return Results.Empty;
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                logger.LogInformation("The Inheritance Picker's request ended before a class was chosen.");
                return Results.Empty;
            }
            finally
            {
                s_picking.Release();
            }
        });
    }

    /// <summary>Why a request is refused (the token, no project, no kind), or null.</summary>
    private static IResult? Refusal(HttpContext context, Func<HttpContext, bool> authorized, ProjectHost? project, out BaseClassKind kind)
    {
        kind = default;
        return !authorized(context) ? Results.StatusCode(StatusCodes.Status401Unauthorized)
            : project is null ? Results.Text("The server has no project (--project).", statusCode: StatusCodes.Status404NotFound)
            : context.Request.Query["kind"].FirstOrDefault() switch
            {
                "form" => null,
                "userControl" => UserControl(out kind),
                _ => Results.Text("kind must be form or userControl.", statusCode: StatusCodes.Status400BadRequest),
            };

        static IResult? UserControl(out BaseClassKind kind)
        {
            kind = BaseClassKind.UserControl;
            return null;
        }
    }

    // On the UI thread, as the toolbox reads the types: a reload of the project unloads them there.
    private static Task<IReadOnlyList<BaseClass>> FindAsync(ProjectHost project, BaseClassKind kind)
        => UiThread.Current.InvokeAsync(() => BaseClasses.Find(project.Current, kind));

    /// <summary>Shows the picker until it is closed, or <paramref name="ended"/>; the full name of the chosen class, or null.</summary>
    private static Task<string?> PickAsync(UiThread ui, BaseClassDialogOptions options, TaskCompletionSource<long> shown, CancellationToken ended)
        => ui.InvokeAsync(() =>
        {
            using BaseClassDialog dialog = new(options.Kind, options.ItemName, options.Classes, options.Notice, options.Theme);
            SurfaceTheme.ApplyToEditor(dialog, options.Theme);
            long handle = 0;
            void OnCreated(System.Windows.Forms.Platform.IPlatformWindow window) => handle = handle == 0 ? window.NativeHandle : handle;
            dialog.Shown += (_, _) =>
            {
                DocumentHost.CenterOnScreen(dialog);
                shown.TrySetResult(handle);
            };
            ui.Platform.NativeWindowCreated += OnCreated;
            try
            {
                using IDisposable scope = ui.Platform.EditorScope();
                using CancellationTokenRegistration closing = ended.Register(() => ui.Post(() =>
                {
                    if (!dialog.IsDisposed)
                    {
                        dialog.DialogResult = DialogResult.Cancel;
                    }
                }));
                ended.ThrowIfCancellationRequested();
                return dialog.ShowDialog() == DialogResult.OK ? dialog.Chosen?.FullName : null;
            }
            finally
            {
                ui.Platform.NativeWindowCreated -= OnCreated;
            }
        });

    private static async Task WriteAsync(HttpContext context, object line)
    {
        await context.Response.WriteAsync(JsonSerializer.Serialize(line, s_json) + "\n", context.RequestAborted).ConfigureAwait(false);
        await context.Response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
    }

    private sealed record BaseClassDialogOptions(BaseClassKind Kind, string? ItemName, IReadOnlyList<BaseClass> Classes, string? Notice, ThemeKind Theme);
}
