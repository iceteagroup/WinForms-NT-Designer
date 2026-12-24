// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.DataSources;

/// <summary>A kind of database the wizard connects to, with its Entity Framework Core provider and its ADO.NET driver.</summary>
public sealed record DatabaseKind
{
    /// <summary>The name the wizard shows.</summary>
    public required string Name { get; init; }

    /// <summary>The database is a file: no server, no sign-in.</summary>
    public bool IsFile { get; init; }

    /// <summary>The server can take the user's operating system account.</summary>
    public bool HasIntegratedSecurity { get; init; }

    /// <summary>The Entity Framework Core provider's package, which is its assembly's name too.</summary>
    public required string ProviderPackage { get; init; }

    /// <summary>The ADO.NET driver's package.</summary>
    public required string DriverPackage { get; init; }

    /// <summary>The driver's connection type, assembly qualified.</summary>
    public required string ConnectionType { get; init; }

    /// <summary>The provider's method on the options builder (<c>UseSqlite</c>).</summary>
    public required string UseMethod { get; init; }

    /// <summary>What makes sure the database answers, where opening it does not (SQLite reads the file only when asked).</summary>
    public string? TestQuery { get; init; }

    /// <summary>What lists the databases of a server; null for a file.</summary>
    public string? DatabasesQuery { get; init; }

    /// <summary>The database to connect to for that list, before one is chosen.</summary>
    public string? DefaultDatabase { get; init; }

    /// <summary>The server the connection dialog starts with.</summary>
    public string DefaultServer { get; init; } = "localhost";

    public static DatabaseKind SqlServer { get; } = new()
    {
        Name = "Microsoft SQL Server",
        HasIntegratedSecurity = true,
        ProviderPackage = "Microsoft.EntityFrameworkCore.SqlServer",
        DriverPackage = "Microsoft.Data.SqlClient",
        ConnectionType = "Microsoft.Data.SqlClient.SqlConnection, Microsoft.Data.SqlClient",
        UseMethod = "UseSqlServer",
        DatabasesQuery = "SELECT name FROM sys.databases WHERE HAS_DBACCESS(name) = 1 ORDER BY CASE WHEN database_id <= 4 THEN 1 ELSE 0 END, name",
        DefaultDatabase = "master",
    };

    public static DatabaseKind Sqlite { get; } = new()
    {
        Name = "SQLite",
        IsFile = true,
        ProviderPackage = "Microsoft.EntityFrameworkCore.Sqlite",
        DriverPackage = "Microsoft.Data.Sqlite",
        ConnectionType = "Microsoft.Data.Sqlite.SqliteConnection, Microsoft.Data.Sqlite",
        UseMethod = "UseSqlite",
        TestQuery = "SELECT count(*) FROM sqlite_master",
    };

    public static DatabaseKind PostgreSql { get; } = new()
    {
        Name = "PostgreSQL",
        ProviderPackage = "Npgsql.EntityFrameworkCore.PostgreSQL",
        DriverPackage = "Npgsql",
        ConnectionType = "Npgsql.NpgsqlConnection, Npgsql",
        UseMethod = "UseNpgsql",
        DatabasesQuery = "SELECT datname FROM pg_database WHERE NOT datistemplate AND has_database_privilege(datname, 'CONNECT') ORDER BY datname = 'postgres', datname",
        DefaultDatabase = "postgres",
    };

    public static IReadOnlyList<DatabaseKind> All { get; } = [SqlServer, Sqlite, PostgreSql];

    /// <summary>A table's name as the provider's table filter reads it.</summary>
    public string Filter(string? schema, string table) => IsFile ? table : Quote(schema, table);

    /// <summary>A name in SQL.</summary>
    public string Quote(string name) => this == SqlServer ? $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]" : $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    /// <summary>A table's name in SQL.</summary>
    public string Quote(string? schema, string table) => schema is null ? Quote(table) : $"{Quote(schema)}.{Quote(table)}";

    public override string ToString() => Name;
}
