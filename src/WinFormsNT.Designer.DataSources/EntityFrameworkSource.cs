// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.DataSources;

/// <summary>What the wizard's last page asks for a source with generated classes.</summary>
/// <param name="Name">The source's name (Northwind): the connection string's, and the classes' prefix.</param>
/// <param name="Folder">The project's folder the classes go to (Data), also the last part of their namespace; empty: the project's own.</param>
public sealed record SourceOptions(string Name, string Folder)
{
    /// <summary>What is wrong with the names, or null.</summary>
    public string? Problem()
        => !Identifiers.IsValid(Name) ? "The name must be an identifier (letters, digits and _)."
            : Folder.Length > 0 && !Folder.Split('/', '\\').All(Identifiers.IsValid) ? "The folder is part of the namespace: use letters, digits and _."
            : null;

    public string Namespace(string rootNamespace)
        => string.Join('.', new[] { rootNamespace }.Concat(Folder.Split('/', '\\')).Where(p => p.Length > 0));

    public string Directory(string projectDirectory) => Path.Combine([projectDirectory, .. Folder.Split('/', '\\')]);
}

/// <summary>An Entity Framework Core data source: a context and an entity class per table.</summary>
public static class EntityFrameworkSource
{
    public static async Task<DataSourcePlan> PlanAsync(DatabaseClient client, TargetProject project, DatabaseConnection connection, IReadOnlyList<DatabaseTable> tables, SourceOptions options, CancellationToken cancellationToken = default)
    {
        string context = options.Name + "Context";
        string @namespace = options.Namespace(project.RootNamespace);
        string folder = options.Directory(project.Directory);
        EntityModel model = await client.ScaffoldAsync(connection, tables, context, @namespace, project.Nullable, cancellationToken).ConfigureAwait(false);
        ConnectionFiles files = new(project, connection, options.Name);
        List<PlannedFile> planned =
        [
            PlannedFile.Write(Path.Combine(folder, model.Context.Name), model.Context.Code.ReplaceLineEndings("\n")),
            PlannedFile.Write(Path.Combine(folder, $"{context}.Connection.cs"), Connection(context, @namespace, connection.Kind, files.ClassName)),
            PlannedFile.Write(Path.Combine(folder, files.ClassName + ".cs"), files.Class(@namespace)),
            .. model.Files.Select(f => PlannedFile.Write(Path.Combine(folder, f.Name), f.Code.ReplaceLineEndings("\n"))),
            files.AppConfig(),
            .. project.Add([(connection.Kind.ProviderPackage, model.ProviderVersion), .. files.Packages()], files.CopiedToOutput, connection.HasPassword),
        ];

        List<BindableSource> sources = [];
        foreach (DatabaseTable table in tables)
        {
            // A table that only links two others has no class of its own.
            if (model.Entities.FirstOrDefault(e => e.Table == table.Name && (e.Schema is null || table.Schema is null || e.Schema == table.Schema)) is { } entity)
            {
                sources.Add(new BindableSource(entity.Name, $"{@namespace}.{entity.Name}", LoadingCode.EntityFramework(@namespace, context, entity, tracked: !table.IsView && table.PrimaryKey.Count > 0, project.Nullable)));
            }
        }

        return new DataSourcePlan { Name = options.Name, Files = planned, Copy = files.Copy, Secret = files.Secret, Warnings = model.Warnings, Sources = sources };
    }

    /// <summary>The context's other half: the connection, apart from the generated code so generating it again keeps this file.</summary>
    private static string Connection(string context, string @namespace, DatabaseKind kind, string connectionClass) => $$"""
        using Microsoft.EntityFrameworkCore;

        namespace {{@namespace}};

        public partial class {{context}}
        {
            /// <summary>Connects with the connection string of App.config.</summary>
            public {{context}}()
            {
            }

            protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
            {
                if (!optionsBuilder.IsConfigured)
                {
                    optionsBuilder.{{kind.UseMethod}}({{connectionClass}}.ConnectionString);
                }
            }
        }

        """.ReplaceLineEndings("\n");
}
