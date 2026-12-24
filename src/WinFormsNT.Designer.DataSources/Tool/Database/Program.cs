// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Design.Internal;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Scaffolding;
using Microsoft.EntityFrameworkCore.Scaffolding.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace WinFormsNT.Designer.DataTool;

/// <summary>
///  The designer's database helper: one request as JSON on the standard input, one answer as JSON on the standard output.
///  A process of its own, so a driver's native code and files never get into the designer; the connection string, which
///  may hold a password, comes on the standard input and is never an argument, a file or an output.
/// </summary>
internal static class Program
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private static int Main()
    {
        List<string> warnings = [];
        Response response;
        try
        {
            Request request = JsonSerializer.Deserialize<Request>(Console.In.ReadToEnd(), s_json) ?? throw new InvalidOperationException("No request.");
            response = Run(request, warnings);
            response.Warnings = warnings.Count == 0 ? null : [.. warnings.Distinct()];
        }
        catch (Exception ex)
        {
            Exception cause = ex is TargetInvocationException or AggregateException ? ex.GetBaseException() : ex;
            response = new Response { Error = cause.Message };
        }

        Console.Out.Write(JsonSerializer.Serialize(response, s_json));
        return 0;
    }

    private static Response Run(Request request, List<string> warnings)
    {
        ServiceCollection services = new();
        services.AddEntityFrameworkDesignTimeServices(new OperationReporter(new OperationReportHandler(errorHandler: null, warningHandler: warnings.Add)));
        string assemblyName = request.ProviderAssembly ?? throw new InvalidOperationException("No provider.");
        Assembly provider = Assembly.Load(new AssemblyName(assemblyName));
        string designType = provider.GetCustomAttribute<DesignTimeProviderServicesAttribute>()?.TypeName
            ?? throw new InvalidOperationException($"{assemblyName} has no design-time services.");
        ((IDesignTimeServices)Activator.CreateInstance(provider.GetType(designType, throwOnError: true)!)!).ConfigureDesignTimeServices(services);
        ServiceDescriptor factory = services.Last(d => d.ServiceType == typeof(IDatabaseModelFactory));
        services.AddSingleton<IDatabaseModelFactory>(p => new DeclaredTypes((IDatabaseModelFactory)ActivatorUtilities.CreateInstance(p, factory.ImplementationType!)));
        using ServiceProvider root = services.BuildServiceProvider();
        using IServiceScope scope = root.CreateScope();

        return request.Command switch
        {
            "test" => Test(request),
            "databases" => Databases(request),
            "schema" => Schema(request, scope.ServiceProvider),
            "scaffold" => Scaffold(request, scope.ServiceProvider),
            _ => throw new InvalidOperationException($"Unknown command {request.Command}."),
        };
    }

    /// <summary>The provider's ADO.NET connection, from its connection type's name.</summary>
    private static DbConnection Connect(Request request)
    {
        Type type = Type.GetType(request.ConnectionType!, throwOnError: true)!;
        DbConnection connection = (DbConnection)Activator.CreateInstance(type)!;
        connection.ConnectionString = request.ConnectionString;
        return connection;
    }

    private static Response Test(Request request)
    {
        using DbConnection connection = Connect(request);
        connection.Open();
        if (request.Query is { } query)
        {
            using DbCommand command = connection.CreateCommand();
            command.CommandText = query;
            command.ExecuteScalar();
        }

        return new Response { ServerVersion = connection.ServerVersion, Database = connection.Database };
    }

    private static Response Databases(Request request)
    {
        using DbConnection connection = Connect(request);
        connection.Open();
        using DbCommand command = connection.CreateCommand();
        command.CommandText = request.Query;
        using DbDataReader reader = command.ExecuteReader();
        List<string> names = [];
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return new Response { Databases = names };
    }

    private static Response Schema(Request request, IServiceProvider services)
    {
        IRelationalTypeMappingSource mappings = services.GetRequiredService<IRelationalTypeMappingSource>();
        using DbConnection connection = Connect(request);
        DatabaseModel model = services.GetRequiredService<IDatabaseModelFactory>().Create(connection, new DatabaseModelFactoryOptions(request.Tables ?? [], []));
        Dictionary<string, Type> read = request.Selects is null ? [] : ReadTypes(connection, request.Selects);
        List<Table> tables = [];
        foreach (DatabaseTable table in model.Tables.Where(t => t.Name != "__EFMigrationsHistory"))
        {
            tables.Add(new Table
            {
                Name = table.Name,
                Schema = table.Schema,
                IsView = table is DatabaseView,
                PrimaryKey = [.. table.PrimaryKey?.Columns.Select(c => c.Name) ?? []],
                Columns = [.. table.Columns.Select(c => new Column
                {
                    Name = c.Name,
                    StoreType = c.StoreType,
                    ClrType = Clr(c, mappings).FullName,
                    ReadType = read.GetValueOrDefault($"{table.Schema}.{table.Name}.{c.Name}")?.FullName,
                    DefaultSql = c.DefaultValueSql,
                    IsNullable = c.IsNullable,
                    IsIdentity = c.ValueGenerated is not null || c.ComputedColumnSql is not null,
                    IsReadOnly = c.ComputedColumnSql is not null || c.ValueGenerated is ValueGenerated.OnAddOrUpdate,
                    MaxLength = c.StoreType is { } store ? mappings.FindMapping(store)?.Size : null,
                })],
                ForeignKeys = [.. table.ForeignKeys.Select(k => new ForeignKey
                {
                    Name = k.Name,
                    Columns = [.. k.Columns.Select(c => c.Name)],
                    ParentTable = k.PrincipalTable.Name,
                    ParentSchema = k.PrincipalTable.Schema,
                    ParentColumns = [.. k.PrincipalColumns.Select(c => c.Name)],
                })],
            });
        }

        return new Response
        {
            Tables = tables,
            DefaultSchema = model.DefaultSchema,
            DriverVersion = Informational(connection.GetType().Assembly),
        };
    }

    /// <summary>The types the driver itself reads the columns as, which are not always Entity Framework Core's (<c>date</c>).</summary>
    private static Dictionary<string, Type> ReadTypes(DbConnection connection, Select[] selects)
    {
        Dictionary<string, Type> types = [];
        if (connection.State != ConnectionState.Open)
        {
            connection.Open();
        }

        foreach (Select select in selects)
        {
            using DbCommand command = connection.CreateCommand();
            command.CommandText = select.Sql;
            using DbDataReader reader = command.ExecuteReader(CommandBehavior.SchemaOnly);
            for (int i = 0; i < reader.FieldCount; i++)
            {
                try
                {
                    types[$"{select.Schema}.{select.Name}.{reader.GetName(i)}"] = reader.GetFieldType(i);
                }
                catch (Exception ex) when (ex is not DbException)
                {
                    // A type the driver has no class for: the column stays an object.
                }
            }
        }

        return types;
    }

    /// <summary>A column's type: the one the provider found in the data (SQLite's own types say little), else its store type's.</summary>
    private static Type Clr(DatabaseColumn column, IRelationalTypeMappingSource mappings)
    {
        Type? found = column["ClrType"] as Type;
        return found ?? (column.StoreType is { } store ? mappings.FindMapping(store)?.ClrType : null) ?? typeof(object);
    }

    private static Response Scaffold(Request request, IServiceProvider services)
    {
        ScaffoldedModel model = services.GetRequiredService<IReverseEngineerScaffolder>().ScaffoldModel(
            request.ConnectionString!,
            new DatabaseModelFactoryOptions(request.Tables ?? [], []),
            new ModelReverseEngineerOptions { UseDatabaseNames = false, NoPluralize = false },
            new ModelCodeGenerationOptions
            {
                Language = "C#",
                ContextName = request.ContextName!,
                ContextNamespace = request.Namespace,
                ModelNamespace = request.Namespace,
                RootNamespace = request.Namespace,
                UseNullableReferenceTypes = request.Nullable,
                UseDataAnnotations = false,
                // The designer writes the connection itself, beside the context (never the connection string in code).
                SuppressOnConfiguring = true,
                SuppressConnectionStringWarning = true,
                ConnectionString = "Name=unused",
            });

        // The entity of each table, by the names the same model gives them.
        using DbConnection connection = Connect(request);
        IModel entities = services.GetRequiredService<IScaffoldingModelFactory>().Create(
            services.GetRequiredService<IDatabaseModelFactory>().Create(connection, new DatabaseModelFactoryOptions(request.Tables ?? [], [])),
            new ModelReverseEngineerOptions { UseDatabaseNames = false, NoPluralize = false });
        return new Response
        {
            Context = new GeneratedFile(Path.GetFileName(model.ContextFile.Path), model.ContextFile.Code),
            Files = [.. model.AdditionalFiles.Select(f => new GeneratedFile(Path.GetFileName(f.Path), f.Code))],
            Entities = [.. entities.GetEntityTypes().Select(e => new Entity(e.GetTableName() ?? e.GetViewName() ?? e.Name, e.GetTableName() is null ? e.GetViewSchema() : e.GetSchema(), e.Name,
                e.FindAnnotation("Scaffolding:DbSetName")?.Value as string ?? e.Name))],
            EFCoreVersion = Informational(typeof(DatabaseModel).Assembly),
            ProviderVersion = Informational(Assembly.Load(new AssemblyName(request.ProviderAssembly!))),
        };
    }

    private static string? Informational(Assembly assembly)
        => assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
}

/// <summary>
///  SQLite keeps no strict column types, so its provider looks at the data: a <c>decimal(10,2)</c> column that holds only
///  whole numbers would become an <c>int</c>. A column declared as a decimal stays one.
/// </summary>
internal sealed class DeclaredTypes(IDatabaseModelFactory inner) : IDatabaseModelFactory
{
    public DatabaseModel Create(string connectionString, DatabaseModelFactoryOptions options) => Declared(inner.Create(connectionString, options));

    public DatabaseModel Create(DbConnection connection, DatabaseModelFactoryOptions options) => Declared(inner.Create(connection, options));

    private static DatabaseModel Declared(DatabaseModel model)
    {
        foreach (DatabaseColumn column in model.Tables.SelectMany(t => t.Columns))
        {
            if (column["ClrType"] is Type && column.StoreType is { } store
                && (store.StartsWith("decimal", StringComparison.OrdinalIgnoreCase) || store.StartsWith("numeric", StringComparison.OrdinalIgnoreCase) || store.StartsWith("money", StringComparison.OrdinalIgnoreCase)))
            {
                column["ClrType"] = typeof(decimal);
            }
        }

        return model;
    }
}

internal sealed record Request
{
    public string? Command { get; init; }
    public string? ProviderAssembly { get; init; }
    public string? ConnectionType { get; init; }
    public string? ConnectionString { get; init; }
    public string? Query { get; init; }
    public string[]? Tables { get; init; }
    public Select[]? Selects { get; init; }
    public string? ContextName { get; init; }
    public string? Namespace { get; init; }
    public bool Nullable { get; init; }
}

/// <summary>A query of a table's columns, to read their types from.</summary>
internal sealed record Select(string? Schema, string Name, string Sql);

internal sealed record Response
{
    /// <summary>What the provider says of the tables: a column it has no type for, a table without a key.</summary>
    public List<string>? Warnings { get; set; }
    public string? Error { get; init; }
    public string? ServerVersion { get; init; }
    public string? Database { get; init; }
    public string? DefaultSchema { get; init; }
    public List<string>? Databases { get; init; }
    public List<Table>? Tables { get; init; }
    public GeneratedFile? Context { get; init; }
    public List<GeneratedFile>? Files { get; init; }
    public List<Entity>? Entities { get; init; }
    public string? EFCoreVersion { get; init; }
    public string? ProviderVersion { get; init; }
    public string? DriverVersion { get; init; }
}

internal sealed record GeneratedFile(string Name, string Code);

/// <summary>A table's entity class and the context's set of it.</summary>
internal sealed record Entity(string Table, string? Schema, string Name, string Set);

internal sealed record Table
{
    public required string Name { get; init; }
    public string? Schema { get; init; }
    public bool IsView { get; init; }
    public required string[] PrimaryKey { get; init; }
    public required List<Column> Columns { get; init; }
    public required List<ForeignKey> ForeignKeys { get; init; }
}

internal sealed record Column
{
    public required string Name { get; init; }
    public string? StoreType { get; init; }
    public string? ClrType { get; init; }
    public string? ReadType { get; init; }
    public string? DefaultSql { get; init; }
    public bool IsNullable { get; init; }
    public bool IsIdentity { get; init; }
    public bool IsReadOnly { get; init; }
    public int? MaxLength { get; init; }
}

internal sealed record ForeignKey
{
    public string? Name { get; init; }
    public required string[] Columns { get; init; }
    public required string ParentTable { get; init; }
    public string? ParentSchema { get; init; }
    public required string[] ParentColumns { get; init; }
}
