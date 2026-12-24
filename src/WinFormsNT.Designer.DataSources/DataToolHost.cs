// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinFormsNT.Designer.ProjectSystem;

namespace WinFormsNT.Designer.DataSources;

/// <summary>What the wizard tells the user when a helper cannot do what it was asked.</summary>
public sealed class DataSourceException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
///  Builds and runs the helpers of Tool/. A helper is built once per kind of database and .NET version, in a folder of
///  the user's cache, by the .NET SDK that builds the user's project; its driver comes from the user's NuGet sources.
///  It runs as a process per request, so no driver is ever loaded into the designer.
/// </summary>
public sealed class DataToolHost(string cacheDirectory)
{
    private static readonly TimeSpan s_buildTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan s_runTimeout = TimeSpan.FromMinutes(2);
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>One build at a time in this process; another process's build of the same helper is met by the final move.</summary>
    private readonly SemaphoreSlim _building = new(1, 1);

    /// <summary>
    ///  The helper's assembly, built when it is not there yet. <paramref name="building"/> is called before a build,
    ///  which downloads packages the first time.
    /// </summary>
    internal async Task<string> EnsureAsync(string tool, IReadOnlyDictionary<string, string> properties, string? projectDirectory, Action? building, CancellationToken cancellationToken)
    {
        (string Name, string Text)[] sources = Sources(tool);
        StringBuilder identity = new();
        foreach ((string name, string text) in sources)
        {
            identity.Append(name).Append('\n').Append(text).Append('\n');
        }

        foreach ((string name, string value) in properties.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            identity.Append(name).Append('=').Append(value).Append('\n');
        }

        string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToString())))[..16];
        string folder = Path.Combine(cacheDirectory, $"{tool.ToLowerInvariant()}-{key}");
        string assembly = Path.Combine(folder, tool + ".dll");
        if (File.Exists(assembly))
        {
            return assembly;
        }

        await _building.WaitAsync(cancellationToken).ConfigureAwait(false);
        string work = Path.Combine(cacheDirectory, $"build-{Guid.NewGuid():N}");
        try
        {
            if (File.Exists(assembly))
            {
                return assembly;
            }

            building?.Invoke();
            Directory.CreateDirectory(work);
            foreach ((string name, string text) in sources)
            {
                await File.WriteAllTextAsync(Path.Combine(work, name), text, cancellationToken).ConfigureAwait(false);
            }

            // Nothing of a folder above the cache is part of this build.
            foreach (string name in (string[])["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"])
            {
                await File.WriteAllTextAsync(Path.Combine(work, name), "<Project />", cancellationToken).ConfigureAwait(false);
            }

            string output = Path.Combine(work, "out");
            List<string> arguments = ["build", Path.Combine(work, tool + ".csproj"), "-c", "Release", "-nologo", "-v:m", "-tl:off", "-clp:NoSummary;ForceNoAlign", "-o", output,
                .. properties.Select(p => $"-p:{p.Key}={p.Value}")];
            if (projectDirectory is not null)
            {
                // The NuGet sources of the user's project (its NuGet.config), not only the user's.
                arguments.Add($"-p:RestoreRootConfigDirectory={projectDirectory}");
            }

            CliResult result;
            try
            {
                result = await DotNetCli.RunAsync(arguments, work, s_buildTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException ex)
            {
                throw new DataSourceException("Downloading and preparing the database driver took too long. Check the connection to your NuGet sources and try again.", ex);
            }

            if (result.ExitCode != 0)
            {
                string reason = ProjectBuilder.ParseDiagnostics(result.Output).FirstOrDefault(d => d.Severity == Protocol.Messages.DiagnosticSeverity.Error)?.Message
                    ?? $"dotnet build exited with code {result.ExitCode}.";
                throw new DataSourceException($"The database driver could not be prepared: {reason}");
            }

            try
            {
                Directory.Move(output, folder);
            }
            catch (IOException) when (File.Exists(assembly))
            {
                // Another designer built it meanwhile.
            }

            return assembly;
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left in the cache folder.
            }

            _building.Release();
        }
    }

    /// <summary>Runs a helper: the request on its standard input, its answer from the standard output.</summary>
    /// <exception cref="DataSourceException">The helper answered an error (the database's own message), or did not answer.</exception>
    internal static async Task<TResponse> RunAsync<TRequest, TResponse>(string assembly, TRequest request, Func<TResponse, string?> error, CancellationToken cancellationToken)
    {
        ProcessStartInfo start = new(DotNetCli.HostPath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(assembly)!,
        };
        start.ArgumentList.Add(assembly);
        using Process process = Process.Start(start) ?? throw new DataSourceException("Could not start dotnet.");
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(s_runTimeout);
        try
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync(limit.Token);
            Task<string> errors = process.StandardError.ReadToEndAsync(limit.Token);
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(request, s_json).AsMemory(), limit.Token).ConfigureAwait(false);
            process.StandardInput.Close();
            string text = await output.ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            TResponse? response;
            try
            {
                response = JsonSerializer.Deserialize<TResponse>(text, s_json);
            }
            catch (JsonException)
            {
                response = default;
            }

            if (response is null)
            {
                // Its standard error is not shown: a driver may write anything there.
                throw new DataSourceException($"The helper ended without an answer (exit code {process.ExitCode}).");
            }

            return error(response) is { } message ? throw new DataSourceException(message) : response;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DataSourceException("The database did not answer in time.");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    private static (string Name, string Text)[] Sources(string tool)
    {
        Assembly assembly = typeof(DataToolHost).Assembly;
        string prefix = $"Tool/{tool}/";
        return [.. assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(n =>
        {
            using StreamReader reader = new(assembly.GetManifestResourceStream(n)!);
            return (n[prefix.Length..], reader.ReadToEnd());
        })];
    }
}
