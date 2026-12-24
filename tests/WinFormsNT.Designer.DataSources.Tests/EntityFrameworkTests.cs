// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.DataSources.Tests;

/// <summary>Entity Framework Core sources of a SQLite database, up to a program that reads and changes its data.</summary>
public sealed class EntityFrameworkTests
{
    private static readonly DatabaseConnection s_northwind = new() { Kind = DatabaseKind.Sqlite, File = TestProject.Northwind };

    [Fact]
    public async Task ASource_IsWritten_Builds_AndReadsAndChangesTheData()
    {
        using TestProject project = new();
        IReadOnlyList<DatabaseTable> tables = await project.Client.TablesAsync(s_northwind);
        Assert.Equal(["Categories", "Customers", "Order Details", "Orders", "Products", "Customer Totals"], tables.Select(t => t.Name));
        Assert.True(tables[^1].IsView);
        Assert.Equal(["OrderID", "ProductID"], tables[2].PrimaryKey);
        Assert.Equal("System.Decimal", tables[4].Columns.Single(c => c.Name == "UnitPrice").ClrType);

        DataSourcePlan plan = await EntityFrameworkSource.PlanAsync(project.Client, project.Target, s_northwind, tables, new SourceOptions("Northwind", "Data"));
        Assert.Single(Directory.EnumerateFileSystemEntries(project.Directory)); // a plan writes nothing
        Assert.Equal(["Category", "Customer", "OrderDetail", "Order", "Product", "CustomerTotal"], plan.Sources.Select(s => s.Name));
        Assert.Null(plan.Secret);
        plan.Write();
        Assert.True(File.Exists(Path.Combine(project.Directory, "northwind.db")));
        project.Write("Program.cs", """
            using System;
            using System.Linq;
            using Shop.Data;

            using (NorthwindContext context = new())
            {
                Console.WriteLine(string.Join(",", context.Customers.OrderBy(c => c.CustomerId).Select(c => c.CustomerId)));
                Console.WriteLine(context.CustomerTotals.Count());
                context.Customers.First(c => c.CustomerId == "ALFKI").City = "Bonn";
                context.SaveChanges();
            }

            using (NorthwindContext context = new())
            {
                Console.WriteLine(context.Customers.Single(c => c.CustomerId == "ALFKI").City);
            }

            """);
        Assert.Equal("ALFKI,ANATR,AROUT,BERGS\n4\nBonn", await project.RunAsync());

        // The connection is now the project's, and the same source again changes nothing.
        NamedConnection connection = Assert.Single(ProjectConnections.Read(project.Target));
        Assert.Equal(("Northwind", Path.Combine(project.Directory, "northwind.db")), (connection.Name, connection.Connection.File));
        DataSourcePlan again = await EntityFrameworkSource.PlanAsync(project.Client, project.Target, connection.Connection, tables, new SourceOptions("Northwind", "Data"));
        Assert.DoesNotContain(again.Files, f => f.IsChanged);
    }

    [Fact]
    public async Task AProblem_IsTheDatabasesOwnMessage()
    {
        string file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, "This is not a database, only text that is long enough.");
            using TestProject project = new();
            DataSourceException ex = await Assert.ThrowsAsync<DataSourceException>(() => project.Client.TablesAsync(s_northwind with { File = file }));
            Assert.Contains("not a database", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
