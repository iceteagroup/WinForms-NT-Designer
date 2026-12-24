// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Data;
using System.Globalization;
using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;

namespace WinFormsNT.Designer.DataSources;

/// <summary>
///  A typed DataSet: a class with a typed table per table of the database, their relations, and a table adapter for each
///  that reads and saves it. The names are the ones Visual Studio gives (NorthwindDataSet, CustomersDataTable,
///  CustomersRow, CustomersTableAdapter with Fill, GetData and Update), so code written for its datasets reads the same.
/// </summary>
public static class TypedDataSetSource
{
    public static async Task<DataSourcePlan> PlanAsync(DatabaseClient client, TargetProject project, DatabaseConnection connection, IReadOnlyList<DatabaseTable> tables, SourceOptions options, CancellationToken cancellationToken = default)
    {
        string @namespace = options.Namespace(project.RootNamespace);
        string folder = options.Directory(project.Directory);
        (IReadOnlyList<DatabaseTable> read, string driverVersion, IReadOnlyList<string> warnings) = await client.ColumnsAsync(connection, tables, cancellationToken).ConfigureAwait(false);
        ConnectionFiles files = new(project, connection, options.Name);
        TypedDataSetCode code = new(connection.Kind, options.Name, @namespace, files.ClassName, read);
        return new DataSourcePlan
        {
            Name = options.Name,
            Files =
            [
                PlannedFile.Write(Path.Combine(folder, code.DataSet + ".cs"), code.DataSetFile()),
                PlannedFile.Write(Path.Combine(folder, code.DataSet + ".TableAdapters.cs"), code.AdaptersFile()),
                PlannedFile.Write(Path.Combine(folder, files.ClassName + ".cs"), files.Class(@namespace)),
                files.AppConfig(),
                .. project.Add([(connection.Kind.DriverPackage, driverVersion), .. files.Packages()], files.CopiedToOutput, connection.HasPassword),
            ],
            Copy = files.Copy,
            Secret = files.Secret,
            Warnings = warnings,
            Sources = [.. code.Tables.Select(t => new BindableSource(t, $"{@namespace}.{code.DataSet}", null) { Table = t })],
        };
    }
}

/// <summary>Writes the files of a typed DataSet.</summary>
internal sealed class TypedDataSetCode
{
    private readonly DatabaseKind _kind;
    private readonly string _name;
    private readonly string _namespace;
    private readonly string _connectionClass;
    private readonly List<Table> _tables = [];
    private readonly List<Relation> _relations = [];

    private sealed record Column(string Name, string Member, DatabaseColumn Source, Type? Type, bool IsKey, bool IsIdentity)
    {
        /// <summary>The type as code: a type of the framework, or object.</summary>
        public string TypeName => Type is null ? "object" : Type.IsArray ? TypeCode(Type.GetElementType()!) + "[]" : TypeCode(Type);

        /// <summary>A new row may have no value: the column takes none, or the database gives one.</summary>
        public bool AllowsNull => !IsIdentity && !IsKey && (Source.IsNullable || Source.IsReadOnly || Source.DefaultSql is not null);

        /// <summary>Whether the program gives its value.</summary>
        public bool IsWritten => !Source.IsReadOnly && !IsIdentity;

        private static string TypeCode(Type type) => System.Type.GetTypeCode(type) switch
        {
            System.TypeCode.Boolean => "bool",
            System.TypeCode.Byte => "byte",
            System.TypeCode.Int16 => "short",
            System.TypeCode.Int32 => "int",
            System.TypeCode.Int64 => "long",
            System.TypeCode.Single => "float",
            System.TypeCode.Double => "double",
            System.TypeCode.Decimal => "decimal",
            System.TypeCode.Char => "char",
            System.TypeCode.String => "string",
            _ => type == typeof(object) ? "object" : "global::" + type.FullName,
        };
    }

    private sealed record Table(DatabaseTable Source, string Name, List<Column> Columns)
    {
        public string Row => Name + "Row";

        public string Type => Name + "DataTable";

        public IReadOnlyList<Column> Key => [.. Source.PrimaryKey.Select(k => Columns.First(c => c.Name == k))];
    }

    private sealed record Relation(string Name, Table Parent, IReadOnlyList<Column> ParentColumns, Table Child, IReadOnlyList<Column> ChildColumns, string ParentMember, string ChildrenMember);

    public TypedDataSetCode(DatabaseKind kind, string name, string @namespace, string connectionClass, IReadOnlyList<DatabaseTable> tables)
    {
        _kind = kind;
        _name = name;
        _namespace = @namespace;
        _connectionClass = connectionClass;
        HashSet<string> names = [.. Members(typeof(DataSet)), DataSet];
        foreach (DatabaseTable table in tables)
        {
            string tableName = Identifiers.Unique(Identifiers.Pascal(table.Name, "Table"), names);
            HashSet<string> members = [.. Members(typeof(DataRow)), tableName + "Row"];
            _tables.Add(new Table(table, tableName, [.. table.Columns.Select(c => new Column(
                c.Name, Identifiers.Unique(Identifiers.Pascal(c.Name, "Column"), members), c, TypeOf(c), table.PrimaryKey.Contains(c.Name), IsIdentity(table, c)))]));
        }

        HashSet<string> relations = [];
        Dictionary<Table, HashSet<string>> used = _tables.ToDictionary(t => t, t => new HashSet<string>([.. Members(typeof(DataRow)), .. t.Columns.Select(c => c.Member), t.Row]));
        foreach (Table child in _tables)
        {
            foreach (DatabaseForeignKey key in child.Source.ForeignKeys)
            {
                if (_tables.FirstOrDefault(t => t.Source.Name == key.ParentTable && t.Source.Schema == key.ParentSchema) is not { } parent)
                {
                    continue;
                }

                Column[] parents = [.. key.ParentColumns.Select(n => parent.Columns.First(c => c.Name == n))];
                Column[] children = [.. key.Columns.Select(n => child.Columns.First(c => c.Name == n))];
                if (parents.Zip(children).Any(p => p.First.Type != p.Second.Type))
                {
                    continue; // a DataRelation needs the same types
                }

                string by = Identifiers.Pascal(string.Join(' ', key.Columns), "Key");
                string parentMember = used[child].Contains(parent.Row) ? $"{parent.Row}By{by}" : parent.Row;
                string childrenMember = $"Get{child.Row}s";
                childrenMember = used[parent].Contains(childrenMember) ? $"{childrenMember}By{by}" : childrenMember;
                _relations.Add(new Relation(
                    Identifiers.Unique(key.Name is { Length: > 0 } relation ? relation : $"{parent.Name}_{child.Name}", relations), parent, parents, child, children,
                    Identifiers.Unique(parentMember, used[child]), Identifiers.Unique(childrenMember, used[parent])));
            }
        }
    }

    public string DataSet => _name + "DataSet";

    /// <summary>The tables' members, in order.</summary>
    public IEnumerable<string> Tables => _tables.Select(t => t.Name);

    /// <summary>The names a class derived from a type cannot use for its own members.</summary>
    private static IEnumerable<string> Members(Type type)
        => type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(m => m is not MethodBase { IsPrivate: true } and not MethodBase { IsAssembly: true } and not FieldInfo { IsPrivate: true } and not FieldInfo { IsAssembly: true }).Select(m => m.Name);

    /// <summary>
    ///  The column's type in the table: the one its driver reads. SQLite reads numbers, text and bytes only, and a table
    ///  converts these to the declared type where .NET can.
    /// </summary>
    private Type? TypeOf(DatabaseColumn column)
    {
        Type? type = Type.GetType((_kind.IsFile ? null : column.ReadType) ?? column.ClrType);
        return type is null || !_kind.IsFile ? type
            : type == typeof(byte[]) || type == typeof(string) || (Type.GetTypeCode(type) is not TypeCode.Object and not TypeCode.Char) ? type : typeof(string);
    }

    private bool IsIdentity(DatabaseTable table, DatabaseColumn column)
        => !column.IsReadOnly && (column.IsIdentity
            // The rows' own number, whether or not it is declared AUTOINCREMENT.
            || (_kind.IsFile && table.PrimaryKey.Count == 1 && table.PrimaryKey[0] == column.Name && string.Equals(column.StoreType, "integer", StringComparison.OrdinalIgnoreCase)));

    private static string Literal(string text) => SymbolDisplay.FormatLiteral(text, quote: true);

    private const string Header = """
        // Generated by the data source wizard. Extend the partial classes in files of your own: running the wizard again
        // writes this file anew.
        #nullable enable

        """;

    /// <summary>The DataSet, its tables and their rows.</summary>
    public string DataSetFile()
    {
        CodeText code = new();
        code.Lines(Header);
        code.Lines($$"""
            using System;
            using System.ComponentModel;
            using System.Data;

            namespace {{_namespace}};

            /// <summary>The tables {{string.Join(", ", _tables.Select(t => t.Name))}} in memory. The adapters in {{_namespace}}.{{DataSet}}TableAdapters load and save them.</summary>
            [DesignerCategory("code")]
            [ToolboxItem(true)]
            public partial class {{DataSet}} : DataSet
            {
                public {{DataSet}}()
                {
                    DataSetName = {{Literal(DataSet)}};
            """);
        foreach (Table table in _tables)
        {
            code.Line($"        base.Tables.Add(new {table.Type}());");
        }

        foreach (Relation relation in _relations)
        {
            // Without constraints: one table can be loaded without the others.
            string Columns(Table table, IEnumerable<Column> columns) => $"[{string.Join(", ", columns.Select(c => $"{table.Name}.{ColumnMember(c)}"))}]";
            code.Line($"        base.Relations.Add(new DataRelation({Literal(relation.Name)}, {Columns(relation.Parent, relation.ParentColumns)}, {Columns(relation.Child, relation.ChildColumns)}, createConstraints: false));");
        }

        code.Lines("""
                }

            """);
        foreach (Table table in _tables)
        {
            code.Lines($"""
                    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
                    public {table.Type} {table.Name} => ({table.Type})base.Tables[{Literal(table.Name)}]!;

                """);
        }

        code.Lines("""
                [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
                public new DataTableCollection Tables => base.Tables;

                [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
                public new DataRelationCollection Relations => base.Relations;
            """);
        foreach (Table table in _tables)
        {
            code.Line();
            WriteTable(code, table);
            code.Line();
            WriteRow(code, table);
        }

        code.Line("}");
        return code.ToString();
    }

    private static string ColumnMember(Column column) => column.Member + "Column";

    private void WriteTable(CodeText code, Table table)
    {
        code.Lines($$"""
                /// <summary>{{(table.Source.IsView ? "The view" : "The table")}} {{Xml(table.Source.Name)}}.</summary>
                [Serializable]
                [DesignerCategory("code")]
                [ToolboxItem(false)]
                public partial class {{table.Type}} : TypedTableBase<{{table.Row}}>
                {
                    public {{table.Type}}()
                    {
                        TableName = {{Literal(table.Name)}};
            """);
        foreach (Column column in table.Columns)
        {
            List<string> settings = [];
            if (column.IsIdentity && column.Type is { } t && (t == typeof(int) || t == typeof(long) || t == typeof(short)))
            {
                // New rows count down from -1 until the database gives their number.
                settings.AddRange(["AutoIncrement = true", "AutoIncrementSeed = -1", "AutoIncrementStep = -1"]);
            }
            else if (!column.AllowsNull && !column.IsIdentity)
            {
                settings.Add("AllowDBNull = false");
            }

            if (column.Source.IsReadOnly)
            {
                settings.Add("ReadOnly = true");
            }

            if (!_kind.IsFile && column.Type == typeof(string) && column.Source.MaxLength is > 0 and { } length)
            {
                settings.Add($"MaxLength = {length.ToString(CultureInfo.InvariantCulture)}");
            }

            if (IsUtc(column))
            {
                settings.Add("DateTimeMode = DataSetDateTime.Utc");
            }

            code.Line($"            Columns.Add(new DataColumn({Literal(column.Name)}, typeof({column.TypeName})){(settings.Count == 0 ? "" : $" {{ {string.Join(", ", settings)} }}")});");
        }

        if (table.Key.Count > 0)
        {
            code.Line($"            PrimaryKey = [{string.Join(", ", table.Key.Select(ColumnMember))}];");
        }

        code.Lines($$"""
                    }

                    public int Count => Rows.Count;

                    public {{table.Row}} this[int index] => ({{table.Row}})Rows[index];

            """);
        foreach (Column column in table.Columns)
        {
            code.Line($"        public DataColumn {ColumnMember(column)} => Columns[{Literal(column.Name)}]!;");
        }

        Column[] given = [.. table.Columns.Where(c => c.IsWritten)];
        // The optional ones last.
        Column[] ordered = [.. given.Where(c => !c.AllowsNull), .. given.Where(c => c.AllowsNull)];
        code.Lines($$"""

                    public {{table.Row}} New{{table.Row}}() => ({{table.Row}})NewRow();

                    public void Add{{table.Row}}({{table.Row}} row) => Rows.Add(row);

            """);
        if (ordered.Length > 0)
        {
            code.Lines($$"""
                        public {{table.Row}} Add{{table.Row}}({{string.Join(", ", ordered.Select(c => $"{c.TypeName}{(c.AllowsNull ? "?" : "")} {Parameter(c)}{(c.AllowsNull ? " = null" : "")}"))}})
                        {
                            {{table.Row}} row = New{{table.Row}}();
                """);
            foreach (Column column in given)
            {
                code.Line($"            row.{column.Member} = {Parameter(column)};");
            }

            code.Lines($$"""
                            Rows.Add(row);
                            return row;
                        }

                """);
        }

        code.Line($"        public void Remove{table.Row}({table.Row} row) => Rows.Remove(row);");
        if (table.Key.Count > 0)
        {
            code.Lines($$"""

                        /// <summary>The row with this key, or null.</summary>
                        public {{table.Row}}? FindBy{{string.Concat(table.Key.Select(c => c.Member))}}({{string.Join(", ", table.Key.Select(c => $"{c.TypeName} {Parameter(c)}"))}})
                            => ({{table.Row}}?)Rows.Find([{{string.Join(", ", table.Key.Select(Parameter))}}]);
                """);
        }

        code.Lines($$"""

                    protected override DataTable CreateInstance() => new {{table.Type}}();

                    protected override DataRow NewRowFromBuilder(DataRowBuilder builder) => new {{table.Row}}(builder);

                    protected override Type GetRowType() => typeof({{table.Row}});
                }
            """);
    }

    private static string Parameter(Column column)
    {
        string name = Identifiers.Camel(column.Member);
        return name == "row" ? "row1" : Identifiers.IsValid(name) ? name : "@" + name;
    }

    private void WriteRow(CodeText code, Table table)
    {
        code.Lines($$"""
                /// <summary>A row of {{Xml(table.Source.Name)}}.</summary>
                public partial class {{table.Row}} : DataRow
                {
                    internal {{table.Row}}(DataRowBuilder builder)
                        : base(builder)
                    {
                    }
            """);
        foreach (Column column in table.Columns)
        {
            string name = Literal(column.Name);
            code.Line();
            if (column.AllowsNull)
            {
                string type = column.TypeName;
                code.Lines($$"""
                            public {{type}}? {{column.Member}}
                            {
                                get => this[{{name}}] is {{type}} value{{(type == "object" ? " and not DBNull" : "")}} ? value : null;
                                set => this[{{name}}] = (object?)value ?? DBNull.Value;
                            }
                    """);
            }
            else
            {
                code.Lines($$"""
                            public {{column.TypeName}} {{column.Member}}
                            {
                                get => ({{column.TypeName}})this[{{name}}];
                                set => this[{{name}}] = value;
                            }
                    """);
            }
        }

        foreach (Relation relation in _relations.Where(r => r.Child == table))
        {
            code.Lines($$"""

                        /// <summary>The row of {{relation.Parent.Name}} this one belongs to, when it is loaded.</summary>
                        public {{relation.Parent.Row}}? {{relation.ParentMember}}
                        {
                            get => ({{relation.Parent.Row}}?)GetParentRow({{Literal(relation.Name)}});
                            set => SetParentRow(value, Table.ParentRelations[{{Literal(relation.Name)}}]);
                        }
                """);
        }

        foreach (Relation relation in _relations.Where(r => r.Parent == table))
        {
            code.Lines($$"""

                        /// <summary>The loaded rows of {{relation.Child.Name}} that belong to this one.</summary>
                        public {{relation.Child.Row}}[] {{relation.ChildrenMember}}() => ({{relation.Child.Row}}[])GetChildRows({{Literal(relation.Name)}});
                """);
        }

        code.Line("    }");
    }

    /// <summary>The table adapters, and the class they share.</summary>
    public string AdaptersFile()
    {
        string connectionType = "global::" + _kind.ConnectionType.Split(',')[0];
        string commandType = connectionType[..^"Connection".Length] + "Command";
        CodeText code = new();
        code.Lines(Header);
        code.Lines($$"""
            using System.Collections.Generic;
            using System.ComponentModel;
            using System.Data;
            using System.Data.Common;

            namespace {{_namespace}}.{{DataSet}}TableAdapters;

            /// <summary>
            /// Loads a table of {{DataSet}} from the database and saves its changes. A row is found by its key; when it is gone,
            /// or its row version has changed, saving it throws a DBConcurrencyException.
            /// </summary>
            [DesignerCategory("code")]
            public abstract partial class {{_name}}TableAdapter<TTable> : Component
                where TTable : DataTable, new()
            {
                private readonly RowAdapter _adapter = new();
                private DbCommand[]? _commands;
                private DbConnection? _connection;
                private DbTransaction? _transaction;
                private bool _ownsConnection;

                /// <summary>Whether Fill empties the table first.</summary>
                [DefaultValue(true)]
                public bool ClearBeforeFill { get; set; } = true;

                /// <summary>The connection: the one of App.config, unless another is set. It is opened when needed.</summary>
                [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
                public DbConnection Connection
                {
                    get
                    {
                        if (_connection is null)
                        {
                            Connection = new {{connectionType}}({{_connectionClass}}.ConnectionString);
                            _ownsConnection = true;
                        }

                        return _connection!;
                    }
                    set
                    {
                        if (_ownsConnection)
                        {
                            _connection?.Dispose();
                            _ownsConnection = false;
                        }

                        _connection = value;
                        foreach (DbCommand command in Commands)
                        {
                            command.Connection = value;
                        }
                    }
                }

                /// <summary>The transaction the commands take part in, begun on <see cref="Connection"/>.</summary>
                [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
                public DbTransaction? Transaction
                {
                    get => _transaction;
                    set
                    {
                        _transaction = value;
                        foreach (DbCommand command in Commands)
                        {
                            command.Transaction = value;
                        }
                    }
                }

                /// <summary>Loads the rows into a table; returns how many there are.</summary>
                public virtual int Fill(TTable dataTable)
                {
                    _ = Connection;
                    if (ClearBeforeFill)
                    {
                        dataTable.Clear();
                    }

                    return _adapter.Fill(dataTable);
                }

                /// <summary>Loads the rows into a new table.</summary>
                public virtual TTable GetData()
                {
                    TTable table = new();
                    Fill(table);
                    return table;
                }

                /// <summary>Saves the added, changed and deleted rows of a table; returns how many.</summary>
                public virtual int Update(TTable dataTable)
                {
                    _ = Connection;
                    return _adapter.Update(dataTable);
                }

                /// <summary>Saves some rows of the table.</summary>
                public virtual int Update(params DataRow[] dataRows)
                {
                    _ = Connection;
                    return _adapter.Update(dataRows);
                }

                /// <summary>Made when first used: a form in the designer needs none.</summary>
                private DbCommand[] Commands
                {
                    get
                    {
                        if (_commands is null)
                        {
                            _adapter.SelectCommand = CreateSelect();
                            _adapter.InsertCommand = CreateInsert();
                            _adapter.UpdateCommand = CreateUpdate();
                            _adapter.DeleteCommand = CreateDelete();
                            List<DbCommand> commands = [_adapter.SelectCommand];
                            foreach (DbCommand? command in new[] { _adapter.InsertCommand, _adapter.UpdateCommand, _adapter.DeleteCommand })
                            {
                                if (command is not null)
                                {
                                    commands.Add(command);
                                }
                            }

                            _commands = [.. commands];
                        }

                        return _commands;
                    }
                }

                protected abstract DbCommand CreateSelect();

                /// <summary>Null: rows cannot be added.</summary>
                protected virtual DbCommand? CreateInsert() => null;

                protected virtual DbCommand? CreateUpdate() => null;

                protected virtual DbCommand? CreateDelete() => null;

                /// <summary>A command whose parameters take their values from a row's columns.</summary>
                protected static DbCommand Command(string text, bool returnsRow, params (string Name, string Column, DbType? Type, bool Original)[] parameters)
                {
                    DbCommand command = new {{commandType}}
                    {
                        CommandText = text,
                        UpdatedRowSource = returnsRow ? UpdateRowSource.FirstReturnedRecord : UpdateRowSource.None,
                    };
                    foreach ((string name, string column, DbType? type, bool original) in parameters)
                    {
                        DbParameter parameter = command.CreateParameter();
                        parameter.ParameterName = name;
                        parameter.SourceColumn = column;
                        parameter.SourceVersion = original ? DataRowVersion.Original : DataRowVersion.Current;
                        if (type is { } dbType)
                        {
                            parameter.DbType = dbType;
                        }

                        command.Parameters.Add(parameter);
                    }

                    return command;
                }

                protected override void Dispose(bool disposing)
                {
                    if (disposing)
                    {
                        foreach (DbCommand command in _commands ?? [])
                        {
                            command.Dispose();
                        }

                        _adapter.Dispose();
                        if (_ownsConnection)
                        {
                            _connection?.Dispose();
                        }
                    }

                    base.Dispose(disposing);
                }

                private sealed class RowAdapter : DbDataAdapter;
            }
            """);
        foreach (Table table in _tables)
        {
            code.Line();
            WriteAdapter(code, table);
        }

        return code.ToString();
    }

    private void WriteAdapter(CodeText code, Table table)
    {
        string dataTable = $"{DataSet}.{table.Type}";
        string name = _kind.Quote(table.Source.Schema, table.Source.Name);
        code.Lines($$"""
            /// <summary>Loads{{(CanSave(table) ? " and saves" : "")}} {{Xml(table.Source.Name)}}.</summary>
            [DesignerCategory("code")]
            [ToolboxItem(true)]
            public partial class {{table.Name}}TableAdapter : {{_name}}TableAdapter<{{dataTable}}>
            {
                protected override DbCommand CreateSelect() => Command({{Literal($"SELECT {string.Join(", ", table.Columns.Select(c => _kind.Quote(c.Name)))} FROM {name}")}}, returnsRow: true);
            """);
        if (CanSave(table))
        {
            code.Lines($$"""

                    /// <summary>Saves the changes of {{table.Name}}.</summary>
                    public int Update({{DataSet}} dataSet) => Update(dataSet.{{table.Name}});
                """);
            Column[] written = [.. table.Columns.Where(c => c.IsWritten)];
            Column? version = table.Columns.FirstOrDefault(IsRowVersion);

            // What the database gives: read back into the row.
            Column[] given = [.. table.Columns.Where(c => c.IsIdentity || c.Source.IsReadOnly || c.Source.DefaultSql is not null)];
            string columns = string.Join(", ", written.Select(c => _kind.Quote(c.Name)));
            string values = string.Join(", ", written.Select(c => c.Source.DefaultSql is { } value ? $"COALESCE({Value(c)}, {value})" : Value(c)));
            string insert = written.Length == 0 ? $"INSERT INTO {name} DEFAULT VALUES" : $"INSERT INTO {name} ({columns}) VALUES ({values})";
            WriteCommand(code, "Insert", insert, table, given, written, [], inserted: true);

            Column[] set = [.. written.Where(c => !c.IsKey)];
            Column[] where = [.. table.Key, .. version is null || table.Key.Contains(version) ? [] : new[] { version }];
            string condition = string.Join(" AND ", where.Select(c => $"{_kind.Quote(c.Name)} = {Value(c, original: true)}"));

            // The key too, where the program gives it: it can be changed.
            Column[] changed = [.. table.Key.Where(c => c.IsWritten), .. set];
            if (changed.Length > 0)
            {
                WriteCommand(code, "Update", $"UPDATE {name} SET {string.Join(", ", changed.Select(c => $"{_kind.Quote(c.Name)} = {Value(c)}"))} WHERE {condition}", table,
                    [.. table.Columns.Where(c => c.Source.IsReadOnly)], changed, where, inserted: false);
            }

            WriteCommand(code, "Delete", $"DELETE FROM {name} WHERE {condition}", table, [], [], where, inserted: false);
        }

        code.Line("}");
    }

    /// <summary>A table with a key can be saved: its rows are found by it.</summary>
    private static bool CanSave(Table table) => !table.Source.IsView && table.Key.Count > 0;

    private void WriteCommand(CodeText code, string kind, string sql, Table table, Column[] returned, Column[] current, Column[] original, bool inserted)
    {
        if (returned.Length > 0)
        {
            string columns = string.Join(", ", returned.Select(c => _kind.Quote(c.Name)));
            if (_kind == DatabaseKind.SqlServer)
            {
                // A second query: OUTPUT does not work on a table with triggers.
                string where = string.Join(" AND ", table.Key.Select(c => $"{_kind.Quote(c.Name)} = {(inserted && c.IsIdentity ? "SCOPE_IDENTITY()" : Value(c, original: !c.IsWritten))}"));
                sql += $"; SELECT {columns} FROM {_kind.Quote(table.Source.Schema, table.Source.Name)} WHERE {where}";
            }
            else
            {
                sql += $" RETURNING {columns}";
            }
        }

        code.Lines($$"""

                protected override DbCommand Create{{kind}}() => Command({{Literal(sql)}}, returnsRow: {{(returned.Length > 0 ? "true" : "false")}}
            """);
        foreach ((Column column, bool isOriginal) in current.Select(c => (c, false)).Concat(original.Select(c => (c, true))))
        {
            code.Append(",");
            code.Line($"        ({Literal(ParameterName(column, isOriginal))}, {Literal(column.Name)}, {(DbTypeOf(column) is { } type ? $"DbType.{type}" : "null")}, {(isOriginal ? "true" : "false")})");
        }

        code.Append(");");
    }

    private static string ParameterName(Column column, bool original) => (original ? "@Original_" : "@") + column.Member;

    /// <summary>A parameter in SQL. PostgreSQL does not take a text for a type written as one (json, an enum).</summary>
    private string Value(Column column, bool original = false)
    {
        string name = ParameterName(column, original);
        return _kind == DatabaseKind.PostgreSql && column.Type == typeof(string) && column.Source.StoreType is { } store
            && !store.StartsWith("text", StringComparison.Ordinal) && !store.StartsWith("char", StringComparison.Ordinal)
            ? $"CAST({name} AS {store})" : name;
    }

    /// <summary>The parameter's type, where the value alone does not say it.</summary>
    private DbType? DbTypeOf(Column column)
    {
        string store = column.Source.StoreType ?? "";
        return column.Type == typeof(byte[]) ? DbType.Binary
            : _kind == DatabaseKind.SqlServer && column.Type == typeof(DateTime) && !store.Equals("datetime", StringComparison.OrdinalIgnoreCase) ? DbType.DateTime2
            : null;
    }

    private bool IsRowVersion(Column column)
        => _kind == DatabaseKind.SqlServer && column.Source.StoreType is { } store && (store.Equals("rowversion", StringComparison.OrdinalIgnoreCase) || store.Equals("timestamp", StringComparison.OrdinalIgnoreCase));

    private bool IsUtc(Column column) => _kind == DatabaseKind.PostgreSql && column.Type == typeof(DateTime) && column.Source.StoreType?.EndsWith("with time zone", StringComparison.Ordinal) == true;

    private static string Xml(string text) => System.Security.SecurityElement.Escape(text)!.ReplaceLineEndings(" ");
}
