// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WinFormsNT.Designer.DataSources;

/// <summary>A file the wizard writes: its text now (null: it does not exist) and afterwards.</summary>
public sealed record PlannedFile(string Path, string? Before, string After, bool HasBom = false)
{
    public bool IsNew => Before is null;

    public bool IsChanged => !string.Equals(Before, After, StringComparison.Ordinal);

    /// <summary>A file as it is on disk, unchanged.</summary>
    public static PlannedFile Read(string path)
    {
        if (!File.Exists(path))
        {
            return new PlannedFile(path, null, "");
        }

        byte[] bytes = File.ReadAllBytes(path);
        bool bom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        string text = Encoding.UTF8.GetString(bytes.AsSpan(bom ? 3 : 0));
        return new PlannedFile(path, text, text, bom);
    }

    /// <summary>A file with its new text, over what is on disk.</summary>
    public static PlannedFile Write(string path, string text) => Read(path) with { After = text };
}

/// <summary>A password kept in the project's user secrets, outside the project's folder.</summary>
public sealed record PlannedSecret(string SecretsId, string Key, string Value)
{
    /// <summary>Never the value.</summary>
    public override string ToString() => $"PlannedSecret {Key}";
}

/// <summary>
///  Everything a new data source changes, made before anything is written: the wizard shows it, then
///  <see cref="Write"/> writes all of it or nothing.
/// </summary>
public sealed record DataSourcePlan
{
    /// <summary>What was made, for the messages and the undo ("Northwind").</summary>
    public required string Name { get; init; }

    public required IReadOnlyList<PlannedFile> Files { get; init; }

    /// <summary>A database file to copy into the project.</summary>
    public (string From, string To)? Copy { get; init; }

    public PlannedSecret? Secret { get; init; }

    /// <summary>What the source leaves out, for the user to know before writing it.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>What a control of the form can be bound to, the first one by default.</summary>
    public required IReadOnlyList<BindableSource> Sources { get; init; }

    /// <summary>Writes the files. When one cannot be written, the ones already written are put back.</summary>
    /// <exception cref="DataSourceException">A file could not be written, or changed since the plan was made.</exception>
    public void Write()
    {
        PlannedFile[] changed = [.. Files.Where(f => f.IsChanged)];
        if (changed.FirstOrDefault(f => PlannedFile.Read(f.Path).Before != f.Before) is { } stale)
        {
            throw new DataSourceException($"{Path.GetFileName(stale.Path)} changed while the wizard was open. Nothing was written; run the wizard again.");
        }

        Stack<Action> undo = new();
        try
        {
            if (Copy is { } copy && !File.Exists(copy.To))
            {
                undo.Push(() => File.Delete(copy.To));
                File.Copy(copy.From, copy.To);
            }

            foreach (PlannedFile file in changed)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
                byte[]? before = File.Exists(file.Path) ? File.ReadAllBytes(file.Path) : null;
                undo.Push(() =>
                {
                    if (before is null)
                    {
                        File.Delete(file.Path);
                    }
                    else
                    {
                        File.WriteAllBytes(file.Path, before);
                    }
                });
                File.WriteAllText(file.Path, file.After, new UTF8Encoding(file.HasBom));
            }

            if (Secret is { } secret)
            {
                UserSecrets.Set(secret);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            foreach (Action action in undo)
            {
                try
                {
                    action();
                }
                catch (Exception inner) when (inner is IOException or UnauthorizedAccessException)
                {
                    // The rest is still put back.
                }
            }

            throw new DataSourceException($"The data source could not be written: {ex.Message}", ex);
        }
    }
}

/// <summary>
///  One list of a new data source: how the wizard names it, the item's class, and the code that loads it.
/// </summary>
public sealed record BindableSource(string Name, string TypeName, LoadingCode? Loading)
{
    /// <summary>For a table of a typed DataSet, whose type is <see cref="TypeName"/>: the member that is the table.</summary>
    public string? Table { get; init; }
}

/// <summary>The .NET user secrets file of a project, where <c>dotnet user-secrets</c> keeps it.</summary>
public static class UserSecrets
{
    public static string PathOf(string id)
        => OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "UserSecrets", id, "secrets.json")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".microsoft", "usersecrets", id, "secrets.json");

    internal static void Set(PlannedSecret secret)
    {
        string path = PathOf(secret.SecretsId);
        JsonObject values = File.Exists(path)
            ? JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? []
            : [];
        values[secret.Key] = secret.Value;
        string text = values.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        FileStreamOptions options = new() { Mode = FileMode.Create, Access = FileAccess.Write };
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }
        else
        {
            const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!, Private | UnixFileMode.UserExecute);
            options.UnixCreateMode = Private;
        }

        using StreamWriter writer = new(path, options);
        writer.Write(text);
    }
}
