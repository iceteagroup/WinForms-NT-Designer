// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;

namespace WinFormsNT.Designer.DataSources;

/// <summary>A connection of the project, by the name of its connection string.</summary>
public sealed record NamedConnection(string Name, DatabaseConnection Connection)
{
    public override string ToString() => $"{Name} ({Connection.Kind.Name}, {(Connection.Kind.IsFile ? Path.GetFileName(Connection.File) : $"{Connection.Server}, {Connection.Database}")})";
}

/// <summary>The connections a project has in App.config, with their passwords from its user secrets.</summary>
public static class ProjectConnections
{
    public static IReadOnlyList<NamedConnection> Read(TargetProject project)
    {
        List<NamedConnection> connections = [];
        try
        {
            string? path = Directory.EnumerateFiles(project.Directory).FirstOrDefault(f => string.Equals(Path.GetFileName(f), "App.config", StringComparison.OrdinalIgnoreCase));
            if (path is null)
            {
                return connections;
            }

            JsonObject? secrets = Secrets(project);
            foreach (XElement add in XDocument.Load(path).Root?.Element("connectionStrings")?.Elements("add") ?? [])
            {
                if ((string?)add.Attribute("name") is { } name && Identifiers.IsValid(name)
                    && DatabaseKind.All.FirstOrDefault(k => k.DriverPackage == (string?)add.Attribute("providerName")) is { } kind
                    && Parse(kind, (string?)add.Attribute("connectionString") ?? "", project.Directory, secrets?[$"{name}:Password"]?.ToString()) is { } connection)
                {
                    connections.Add(new NamedConnection(name, connection));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            // A file that cannot be read has no connections to offer.
        }

        return connections;
    }

    private static JsonObject? Secrets(TargetProject project)
    {
        try
        {
            return project.Property("UserSecretsId") is { Length: > 0 } id && UserSecrets.PathOf(id) is var path && File.Exists(path)
                ? JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static DatabaseConnection? Parse(DatabaseKind kind, string text, string projectDirectory, string? password)
    {
        DbConnectionStringBuilder values = [];
        try
        {
            values.ConnectionString = text;
        }
        catch (ArgumentException)
        {
            return null;
        }

        string Get(params string[] names) => names.Select(n => values.TryGetValue(n, out object? value) ? value.ToString() : null).FirstOrDefault(v => v is not null) ?? "";
        bool Is(params string[] names) => Get(names) is var value && (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("yes", StringComparison.OrdinalIgnoreCase) || value.Equals("SSPI", StringComparison.OrdinalIgnoreCase));
        if (kind.IsFile)
        {
            string file = Get("Data Source", "DataSource", "Filename").Replace("|DataDirectory|", "", StringComparison.OrdinalIgnoreCase);
            return file.Length == 0 ? null : new DatabaseConnection { Kind = kind, File = Path.GetFullPath(file, projectDirectory) };
        }

        string port = Get("Port");
        return new DatabaseConnection
        {
            Kind = kind,
            Server = Get("Data Source", "Server", "Host") + (port.Length > 0 ? ":" + port : ""),
            Database = Get("Initial Catalog", "Database"),
            IntegratedSecurity = Is("Integrated Security", "Trusted_Connection"),
            User = Get("User ID", "Username", "UID", "User"),
            Password = password ?? Get("Password", "PWD"),
            TrustServerCertificate = Is("Trust Server Certificate", "TrustServerCertificate"),
        };
    }
}
