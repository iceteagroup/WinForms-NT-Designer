// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.DataSources;

/// <summary>A request to the database helper (Tool/Database/Program.cs has the same names).</summary>
internal sealed record DataToolRequest
{
    public required string Command { get; init; }
    public string? ProviderAssembly { get; init; }
    public string? ConnectionType { get; init; }
    public string? ConnectionString { get; init; }
    public string? Query { get; init; }
    public IReadOnlyList<string>? Tables { get; init; }
    public IReadOnlyList<TableSelect>? Selects { get; init; }
    public string? ContextName { get; init; }
    public string? Namespace { get; init; }
    public bool Nullable { get; init; }

    /// <summary>Never the connection string, which may hold a password.</summary>
    public override string ToString() => $"DataToolRequest {Command}";
}

/// <summary>What a helper answers: <see cref="Error"/>, or what the command gives.</summary>
internal sealed record DataToolResponse
{
    public string? Error { get; init; }
    public List<string>? Warnings { get; init; }
    public string? ServerVersion { get; init; }
    public string? Database { get; init; }
    public string? DefaultSchema { get; init; }
    public List<string>? Databases { get; init; }
    public List<DatabaseTable>? Tables { get; init; }
    public GeneratedFile? Context { get; init; }
    public List<GeneratedFile>? Files { get; init; }
    public List<EntityMap>? Entities { get; init; }
    public string? EFCoreVersion { get; init; }
    public string? ProviderVersion { get; init; }
    public string? DriverVersion { get; init; }
}

/// <summary>A query of a table's columns, to read their types from.</summary>
internal sealed record TableSelect(string? Schema, string Name, string Sql);

public sealed record GeneratedFile(string Name, string Code);

/// <summary>A table's entity class and the context's set of it.</summary>
public sealed record EntityMap(string Table, string? Schema, string Name, string Set);

/// <summary>A table or view of a database.</summary>
public sealed record DatabaseTable
{
    public required string Name { get; init; }
    public string? Schema { get; init; }
    public bool IsView { get; init; }
    public IReadOnlyList<string> PrimaryKey { get; init; } = [];
    public IReadOnlyList<DatabaseColumn> Columns { get; init; } = [];
    public IReadOnlyList<DatabaseForeignKey> ForeignKeys { get; init; } = [];
}

/// <summary>A column: its type in the database and in .NET.</summary>
public sealed record DatabaseColumn
{
    public required string Name { get; init; }
    public string? StoreType { get; init; }
    public string ClrType { get; init; } = "System.Object";

    /// <summary>The type the driver reads the column as, where it was asked for (typed DataSets).</summary>
    public string? ReadType { get; init; }

    /// <summary>The database's default for the column, as SQL.</summary>
    public string? DefaultSql { get; init; }
    public bool IsNullable { get; init; }

    /// <summary>The database gives the value when a row is added.</summary>
    public bool IsIdentity { get; init; }

    /// <summary>Only the database gives the value (a computed column, a row version).</summary>
    public bool IsReadOnly { get; init; }
    public int? MaxLength { get; init; }
}

public sealed record DatabaseForeignKey
{
    public string? Name { get; init; }
    public IReadOnlyList<string> Columns { get; init; } = [];
    public required string ParentTable { get; init; }
    public string? ParentSchema { get; init; }
    public IReadOnlyList<string> ParentColumns { get; init; } = [];
}

/// <summary>A request to the OpenAPI helper (Tool/OpenApi/Program.cs has the same names).</summary>
internal sealed record OpenApiRequest(string Document, string ClassName, string Namespace);

internal sealed record OpenApiResponse
{
    public string? Error { get; init; }
    public string? Title { get; init; }
    public List<string>? Servers { get; init; }
    public List<OpenApiOperation>? Operations { get; init; }
    public string? Code { get; init; }
}

/// <summary>An operation of a description: its method on the client, and what the description says of it.</summary>
internal sealed record OpenApiOperation(string Name, string Method, string Path, string? Summary, List<string?> Required);
