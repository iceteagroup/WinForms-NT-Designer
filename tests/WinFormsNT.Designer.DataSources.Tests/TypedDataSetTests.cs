// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.DataSources.Tests;

/// <summary>Typed DataSets of a SQLite database, up to a program that loads, changes and saves their rows.</summary>
public sealed class TypedDataSetTests
{
    private static readonly DatabaseConnection s_northwind = new() { Kind = DatabaseKind.Sqlite, File = TestProject.Northwind };

    [Fact]
    public async Task ADataSet_Builds_AndItsAdaptersLoadAndSave()
    {
        using TestProject project = new();
        IReadOnlyList<DatabaseTable> tables = await project.Client.TablesAsync(s_northwind);
        DataSourcePlan plan = await TypedDataSetSource.PlanAsync(project.Client, project.Target, s_northwind, tables, new SourceOptions("Northwind", "Data"));
        Assert.Equal(["Categories", "Customers", "OrderDetails", "Orders", "Products", "CustomerTotals"], plan.Sources.Select(s => s.Table));
        plan.Write();
        project.Write("Program.cs", """
            using System;
            using System.Data;
            using System.Linq;
            using Shop.Data;
            using Shop.Data.NorthwindDataSetTableAdapters;

            NorthwindDataSet data = new();
            using CustomersTableAdapter customers = new();
            using OrdersTableAdapter orders = new();
            using CustomerTotalsTableAdapter totals = new();
            Console.WriteLine($"{customers.Fill(data.Customers)} {totals.GetData().Count}");
            orders.Fill(data.Orders);

            // Relations, both ways.
            NorthwindDataSet.CustomersRow alfki = data.Customers.FindByCustomerID("ALFKI")!;
            Console.WriteLine(alfki.GetOrdersRows().All(o => o.CustomersRow == alfki));

            // A new row gets the number the database gives it; what is left out gets the database's default.
            NorthwindDataSet.OrdersRow added = data.Orders.AddOrdersRow(customerID: "ALFKI", orderDate: new DateTime(2026, 12, 24), freight: 12.5m);
            Console.WriteLine($"{added.OrderID} {added.Shipped is null}");
            Console.WriteLine($"{orders.Update(data)} {added.OrderID > 0} {added.Shipped} {added.RowState}");

            alfki.City = null;
            alfki.CompanyName = "Alfred's";
            customers.Update(data);
            int id = added.OrderID;
            added.Delete();
            Console.WriteLine($"{orders.Update(data)} {orders.GetData().Any(o => o.OrderID == id)}");
            NorthwindDataSet.CustomersRow saved = customers.GetData().FindByCustomerID("ALFKI")!;
            Console.WriteLine($"{saved.CompanyName} {saved.City is null}");

            // Somebody else deleted the row.
            using CustomersTableAdapter other = new();
            NorthwindDataSet.CustomersDataTable theirs = other.GetData();
            NorthwindDataSet.CustomersRow gone = customers.GetData().FindByCustomerID("BERGS")!;
            theirs.FindByCustomerID("BERGS")!.Delete();
            other.Update(theirs);
            gone.City = "x";
            try
            {
                customers.Update(gone);
            }
            catch (DBConcurrencyException)
            {
                Console.WriteLine("gone");
            }

            // A copy is typed too.
            NorthwindDataSet copy = (NorthwindDataSet)data.Copy();
            Console.WriteLine($"{copy.Customers.Count} {copy.Customers[0].CompanyName}");

            """);
        Assert.Equal("4 4\nTrue\n-1 True\n1 True False Unchanged\n1 False\nAlfred's True\ngone\n4 Alfred's", await project.RunAsync());
    }

    [Fact]
    public void Names_AreIdentifiers_AndNeverThoseOfADataSet()
    {
        DatabaseColumn id = new() { Name = "id", ClrType = "System.Int32", IsIdentity = true };
        DatabaseTable[] tables =
        [
            new() { Name = "tables", Schema = "a", PrimaryKey = ["id"], Columns = [id, new() { Name = "table", ClrType = "System.String", IsNullable = true }, new() { Name = "row state", ClrType = "System.String", IsNullable = true }, new() { Name = "class", ClrType = "System.Int32" }] },
            new() { Name = "node", Schema = "a", PrimaryKey = ["id"], Columns = [id, new() { Name = "parent", ClrType = "System.Int32", IsNullable = true }], ForeignKeys = [new() { Columns = ["parent"], ParentTable = "node", ParentSchema = "a", ParentColumns = ["id"] }] },
            new() { Name = "node", Schema = "b", Columns = [new() { Name = "x\"y", ClrType = "System.String", ReadType = "No.Such.Type" }] },
        ];
        TypedDataSetCode code = new(DatabaseKind.PostgreSql, "Shop", "Shop.Data", "ShopConnection", tables);
        Assert.Equal(["Tables1", "Node", "Node1"], code.Tables);
        string text = code.DataSetFile();
        Assert.Contains("public string? Table1", text, StringComparison.Ordinal);
        Assert.Contains("public string? RowState1", text, StringComparison.Ordinal);
        Assert.Contains("AddTables1Row(int @class, ", text, StringComparison.Ordinal);
        Assert.Contains("public NodeRow? NodeRowByParent", text, StringComparison.Ordinal);
        Assert.Contains("public object XY", text, StringComparison.Ordinal);
        Assert.Empty(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(text).GetDiagnostics());
        Assert.Empty(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(code.AdaptersFile()).GetDiagnostics());
    }
}
