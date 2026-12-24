// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.DataSources;

/// <summary>The classes Entity Framework Core generates for a database's tables, and the versions that generated them.</summary>
public sealed record EntityModel(GeneratedFile Context, IReadOnlyList<GeneratedFile> Files, IReadOnlyList<EntityMap> Entities, string ProviderVersion, IReadOnlyList<string> Warnings);

/// <summary>Asks a database through its helper. <paramref name="dotnetMajor"/> is the user's project's .NET version, which Entity Framework Core's follows.</summary>
public sealed class DatabaseClient(DataToolHost host, int dotnetMajor, string? projectDirectory = null)
{
    /// <summary>Called (on any thread) when a helper has to be built first, which can take a minute.</summary>
    public Action? Preparing { get; set; }

    /// <summary>Connects; returns the server's version.</summary>
    public async Task<string> TestAsync(DatabaseConnection connection, CancellationToken cancellationToken = default)
        => (await RunAsync(connection, new DataToolRequest { Command = "test", Query = connection.Kind.TestQuery }, cancellationToken).ConfigureAwait(false)).ServerVersion ?? "";

    /// <summary>The databases of the connection's server its user may open.</summary>
    public async Task<IReadOnlyList<string>> DatabasesAsync(DatabaseConnection connection, CancellationToken cancellationToken = default)
        => (await RunAsync(connection with { Database = "" }, new DataToolRequest { Command = "databases", Query = connection.Kind.DatabasesQuery }, cancellationToken).ConfigureAwait(false)).Databases ?? [];

    /// <summary>The tables and views, tables first, by name.</summary>
    public async Task<IReadOnlyList<DatabaseTable>> TablesAsync(DatabaseConnection connection, CancellationToken cancellationToken = default)
        => [.. ((await RunAsync(connection, new DataToolRequest { Command = "schema" }, cancellationToken).ConfigureAwait(false)).Tables ?? [])
            .OrderBy(t => t.IsView).ThenBy(t => t.Schema, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>Some tables again, with what a typed DataSet needs of their columns, and the driver's version.</summary>
    public async Task<(IReadOnlyList<DatabaseTable> Tables, string DriverVersion, IReadOnlyList<string> Warnings)> ColumnsAsync(DatabaseConnection connection, IReadOnlyList<DatabaseTable> tables, CancellationToken cancellationToken = default)
    {
        DataToolResponse response = await RunAsync(connection, new DataToolRequest
        {
            Command = "schema",
            Tables = [.. tables.Select(t => connection.Kind.Filter(t.Schema, t.Name))],
            Selects = [.. tables.Select(t => new TableSelect(t.Schema, t.Name, $"SELECT * FROM {connection.Kind.Quote(t.Schema, t.Name)}"))],
        }, cancellationToken).ConfigureAwait(false);
        // In the order of the tables chosen.
        return ([.. tables.Select(t => response.Tables!.FirstOrDefault(f => f.Name == t.Name && f.Schema == t.Schema) ?? throw new DataSourceException($"{t.Name} is no longer in the database."))], response.DriverVersion!, response.Warnings ?? []);
    }

    /// <summary>The entity classes and the context of some tables, as Entity Framework Core's own scaffolding writes them.</summary>
    public async Task<EntityModel> ScaffoldAsync(DatabaseConnection connection, IReadOnlyList<DatabaseTable> tables, string contextName, string @namespace, bool nullable, CancellationToken cancellationToken = default)
    {
        if (tables.Count == 0)
        {
            throw new ArgumentException("No tables.", nameof(tables));
        }

        DataToolResponse response = await RunAsync(connection, new DataToolRequest
        {
            Command = "scaffold",
            Tables = [.. tables.Select(t => connection.Kind.Filter(t.Schema, t.Name))],
            ContextName = contextName,
            Namespace = @namespace,
            Nullable = nullable,
        }, cancellationToken).ConfigureAwait(false);
        return new EntityModel(response.Context!, response.Files ?? [], response.Entities ?? [], response.ProviderVersion!, response.Warnings ?? []);
    }

    private async Task<DataToolResponse> RunAsync(DatabaseConnection connection, DataToolRequest request, CancellationToken cancellationToken)
    {
        string version = $"{dotnetMajor}.0.*";
        string assembly = await host.EnsureAsync("Database", new Dictionary<string, string>
        {
            ["ToolFramework"] = $"net{dotnetMajor}.0",
            ["EFCoreVersion"] = version,
            ["ProviderPackage"] = connection.Kind.ProviderPackage,
            ["ProviderVersion"] = version,
        }, projectDirectory, Preparing, cancellationToken).ConfigureAwait(false);
        return await DataToolHost.RunAsync<DataToolRequest, DataToolResponse>(assembly, request with
        {
            ProviderAssembly = connection.Kind.ProviderPackage,
            ConnectionType = connection.Kind.ConnectionType,
            ConnectionString = connection.ForConnecting(),
        }, r => r.Error, cancellationToken).ConfigureAwait(false);
    }
}
