// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Data.Common;
using System.Globalization;

namespace WinFormsNT.Designer.DataSources;

/// <summary>What the connection dialog asks for, and the connection strings made of it.</summary>
public sealed record DatabaseConnection
{
    public required DatabaseKind Kind { get; init; }

    /// <summary>The database file (SQLite), full path.</summary>
    public string? File { get; init; }

    /// <summary>The server, with its port or instance as the user writes it (<c>localhost,1433</c>, <c>localhost:5432</c>).</summary>
    public string Server { get; init; } = "";

    public string Database { get; init; } = "";

    /// <summary>Signs in with the user's operating system account.</summary>
    public bool IntegratedSecurity { get; init; }

    public string User { get; init; } = "";

    public string Password { get; init; } = "";

    /// <summary>Accepts the server's certificate without checking who issued it (SQL Server; a development server's own).</summary>
    public bool TrustServerCertificate { get; init; }

    /// <summary>Whether signing in takes a password, which is then kept apart from the connection string.</summary>
    public bool HasPassword => !Kind.IsFile && !IntegratedSecurity && Password.Length > 0;

    /// <summary>What the source is called when the user gives no other name: the database's name, as an identifier.</summary>
    public string SuggestedName => Identifiers.Pascal(Kind.IsFile ? Path.GetFileNameWithoutExtension(File) ?? "" : Database, "Database");

    /// <summary>
    ///  The connection string to connect with now. It may hold the password: it goes to the database helper's standard
    ///  input and nowhere else.
    /// </summary>
    public string ForConnecting() => Build(File, HasPassword);

    /// <summary>The connection string the project keeps, without the password. <paramref name="file"/>: how the project names the database file.</summary>
    public string ForProject(string? file = null) => Build(file ?? File, withPassword: false);

    private string Build(string? file, bool withPassword)
    {
        DbConnectionStringBuilder builder = [];
        if (Kind.IsFile)
        {
            builder["Data Source"] = file ?? "";
            return builder.ConnectionString;
        }

        string database = Database.Length > 0 ? Database : Kind.DefaultDatabase ?? "";
        if (Kind == DatabaseKind.SqlServer)
        {
            builder["Data Source"] = Server;
            builder["Initial Catalog"] = database;
            if (IntegratedSecurity)
            {
                builder["Integrated Security"] = "True";
            }

            if (TrustServerCertificate)
            {
                builder["Trust Server Certificate"] = "True";
            }
        }
        else
        {
            (string host, string? port) = SplitPort(Server);
            builder["Host"] = host;
            if (port is not null)
            {
                builder["Port"] = port;
            }

            builder["Database"] = database;
        }

        if (!IntegratedSecurity)
        {
            builder[Kind == DatabaseKind.SqlServer ? "User ID" : "Username"] = User;
            if (withPassword)
            {
                builder["Password"] = Password;
            }
        }

        return builder.ConnectionString;
    }

    /// <summary>"host:5433" as host and port. An IPv6 address keeps its colons unless it is in brackets.</summary>
    private static (string Host, string? Port) SplitPort(string server)
    {
        int colon = server.LastIndexOf(':');
        bool several = colon >= 0 && server.IndexOf(':') != colon && !server.StartsWith('[');
        return colon > 0 && !several && int.TryParse(server.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out _)
            ? (server[..colon].Trim('[', ']'), server[(colon + 1)..])
            : (server, null);
    }

    /// <summary>What is missing before it can connect, or null.</summary>
    public string? Problem()
        => Kind.IsFile ? string.IsNullOrWhiteSpace(File) ? "Choose the database file." : !System.IO.File.Exists(File) ? "There is no such file." : null
            : string.IsNullOrWhiteSpace(Server) ? "Enter the server's name."
            : !IntegratedSecurity && string.IsNullOrWhiteSpace(User) ? "Enter the user name."
            : null;
}
