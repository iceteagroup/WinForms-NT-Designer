// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Net;
using System.Text;

namespace WinFormsNT.Designer.DataSources.Tests;

/// <summary>REST services, described by OpenAPI or by an answer, up to a program that calls them.</summary>
public sealed class RestTests
{
    private const string Description = """
        openapi: 3.0.1
        info: { title: "Shop REST API v1", version: "1" }
        servers: [{ url: /api }]
        paths:
          /customers:
            get:
              operationId: listCustomers
              summary: All customers
              parameters: [{ name: state, in: query, required: true, schema: { type: string, enum: [on-hold, active], default: on-hold } }]
              responses: { "200": { description: ok, content: { application/json: { schema: { type: array, items: { $ref: "#/components/schemas/Customer" } } } } } }
          /orders:
            get:
              parameters: [{ name: page, in: query, schema: { type: integer } }]
              responses: { "200": { description: ok, content: { application/json: { schema: { $ref: "#/components/schemas/OrderPage" } } } } }
          /customers/{id}:
            get:
              operationId: getCustomer
              parameters: [{ name: id, in: path, required: true, schema: { type: integer } }]
              responses: { "200": { description: ok, content: { application/json: { schema: { $ref: "#/components/schemas/Customer" } } } } }
          /version:
            get:
              responses: { "200": { description: ok, content: { application/json: { schema: { type: string } } } } }
        components:
          schemas:
            Customer: { type: object, required: [id, name], properties: { id: { type: integer }, name: { type: string }, since: { type: string, format: date } } }
            Order: { type: object, properties: { id: { type: integer, format: int64 }, placed: { type: string, format: date-time }, status: { type: string, enum: [open, shipped] } } }
            OrderPage: { type: object, properties: { total: { type: integer }, items: { type: array, items: { $ref: "#/components/schemas/Order" } } } }
        """;

    [Fact]
    public async Task ADescription_BecomesAClient_ThatSignsIn()
    {
        using Service service = new("Authorization", "Bearer t0ken")
        {
            ["/swagger/index.html"] = "<html></html>",
            ["/openapi/v1.json"] = Description,
            ["/api/customers"] = """[{"id":1,"name":"Ada","since":"2020-01-02"},{"id":2,"name":"Linus"}]""",
            ["/api/orders"] = """{"total":1,"items":[{"id":5000000000,"placed":"2026-12-24T10:00:00Z","status":"shipped"}]}""",
        };
        using TestProject project = new();
        RestSource rest = new(TestProject.Tools, 10, project.Directory);

        // Refused without the token; with it, the page of the service leads to its description.
        ServiceAddress address = new() { Location = service.Url + "swagger/index.html" };
        Assert.Contains("401", (await Assert.ThrowsAsync<DataSourceException>(() => rest.ReadAsync(address))).Message, StringComparison.Ordinal);
        address = address with { SignIn = ServiceSignIn.BearerToken, Secret = "t0ken" };
        ServiceDescription description = await rest.ReadAsync(address);
        Assert.Equal(("Shop", service.Url + "api", 1), (description.SuggestedName, description.BaseUrl, description.WithArguments));
        Assert.Equal(
            [new("ListCustomersAsync", "GET", "/customers", "All customers", "Customer", true, null, "State.OnHold"), new("GetOrdersAsync", "GET", "/orders", null, "Order", true, "Items")],
            description.Operations);

        TargetProject target = project.Target;
        DataSourcePlan plan = await rest.PlanAsync(target, description, address, description.BaseUrl, description.Operations[1], new SourceOptions("Shop", "Services"));
        BindableSource source = Assert.Single(plan.Sources);
        DataSourcePlan customers = await rest.PlanAsync(target, description, address, description.BaseUrl, description.Operations[0], new SourceOptions("Shop", "Services"));
        Assert.Contains("    var data = await ShopService.Client.ListCustomersAsync(State.OnHold);", customers.Sources[0].Loading!.Body);
        Assert.Equal(("Shop.Services.Order", "LoadOrders", true), (source.TypeName, source.Loading!.Method, source.Loading.IsAsync));
        string secrets = Path.GetDirectoryName(UserSecrets.PathOf(target.UserSecretsId))!;
        try
        {
            plan.Write();
            Assert.DoesNotContain(Directory.EnumerateFiles(project.Directory, "*", SearchOption.AllDirectories), f => File.ReadAllText(f).Contains("t0ken", StringComparison.Ordinal));
            project.Write("Program.cs", """
                using System;
                using System.Linq;
                using Shop.Services;

                Console.WriteLine(string.Join(",", (await ShopService.Client.ListCustomersAsync(State.OnHold)).Select(c => $"{c.Name} {c.Since?.Year}")));
                Order order = (await ShopService.Client.GetOrdersAsync()).Items!.Single();
                Console.WriteLine($"{order.Id} {order.Placed?.Hour} {order.Status}");

                """);
            Assert.Equal("Ada 2020,Linus \n5000000000 10 Shipped", await project.RunAsync());
        }
        finally
        {
            Directory.Delete(secrets, recursive: true);
        }
    }

    [Fact]
    public async Task AnAnswer_BecomesClasses()
    {
        using Service service = new("X-Key", "abc")
        {
            ["/v1/order-lines"] = """
                [{"id":1,"price":5,"item name":"bolt","made":"2026-01-02","at":"2026-01-02T03:04:05Z","uid":"6f9619ff-8b86-d011-b42d-00c04fc964ff","tags":["a"],"maker":{"name":"x"},"note":null},
                 {"id":3000000000,"price":5.25,"item name":"nut","made":"2026-01-03","at":"2026-01-02T03:04:05+01:00","uid":"6f9619ff-8b86-d011-b42d-00c04fc964fe","tags":[],"maker":{"name":"y","size":2},"extra":true}]
                """,
        };
        using TestProject project = new();
        RestSource rest = new(TestProject.Tools, 10, project.Directory);
        ServiceAddress address = new() { Location = service.Url + "v1/order-lines", SignIn = ServiceSignIn.ApiKey, Header = "X-Key", Secret = "abc" };
        ServiceDescription description = await rest.ReadAsync(address);
        Assert.True(description.FromSample);
        ServiceOperation operation = Assert.Single(description.Operations);
        Assert.Equal(("OrderLines", "GetOrderLinesAsync", "OrderLine", true), (description.SuggestedName, operation.Name, operation.Item, operation.IsList));
        TargetProject target = project.Target;
        DataSourcePlan plan = await rest.PlanAsync(target, description, address, description.BaseUrl, operation, new SourceOptions("Shop", ""));
        string secrets = Path.GetDirectoryName(UserSecrets.PathOf(target.UserSecretsId))!;
        try
        {
            plan.Write();
            string code = project.Read("ShopClient.cs");
            foreach (string member in new[] { "long Id ", "decimal Price ", "string ItemName ", "DateOnly Made ", "DateTimeOffset At ", "Guid Uid ", "List<string> Tags ", "Maker Maker ", "object? Note ", "bool? Extra ", "int? Size " })
            {
                Assert.Contains("public " + member, code, StringComparison.Ordinal);
            }

            project.Write("Program.cs", """
                using System;
                using System.Linq;

                Console.WriteLine(string.Join(",", (await Shop.ShopService.Client.GetOrderLinesAsync()).Select(l => $"{l.ItemName} {l.Price} {l.Maker.Size}")));

                """);
            Assert.Equal("bolt 5 ,nut 5.25 2", await project.RunAsync());
        }
        finally
        {
            Directory.Delete(secrets, recursive: true);
        }
    }

    /// <summary>The answer saved in a file, a page around its list: the form shows the list. The address is not known.</summary>
    [Fact]
    public async Task APage_IsItsList()
    {
        string file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, """{"total":2,"customers":[{"a":1}],"links":["x"]}""");
            ServiceDescription description = await new RestSource(TestProject.Tools, 10).ReadAsync(new ServiceAddress { Location = file });
            ServiceOperation operation = Assert.Single(description.Operations);
            Assert.Equal(("", "Customer", "Customers"), (description.BaseUrl, operation.Item, operation.ListMember));
            await File.WriteAllTextAsync(file, "[]");
            Assert.Contains("empty list", (await Assert.ThrowsAsync<DataSourceException>(() => new RestSource(TestProject.Tools, 10).ReadAsync(new ServiceAddress { Location = file }))).Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("customers", "customer")]
    [InlineData("Categories", "Category")]
    [InlineData("boxes", "box")]
    [InlineData("addresses", "address")]
    [InlineData("status", "statusItem")]
    [InlineData("data", "dataItem")]
    public void AnItem_IsNamedAfterItsList(string list, string item) => Assert.Equal(item, SampleClasses.Singular(list));

    /// <summary>A web server that answers some paths, to those who send the right header.</summary>
    private sealed class Service : Dictionary<string, string>, IDisposable
    {
        private readonly HttpListener _listener = new();

        public Service(string header, string value)
        {
            // A free port: asked for, then taken.
            System.Net.Sockets.TcpListener free = new(IPAddress.Loopback, 0);
            free.Start();
            Url = $"http://localhost:{((IPEndPoint)free.LocalEndpoint).Port}/";
            free.Stop();
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    HttpListenerContext context = await _listener.GetContextAsync();
                    string? text = null;
                    context.Response.StatusCode = context.Request.Headers[header] != value ? 401 : TryGetValue(context.Request.Url!.AbsolutePath, out text) ? 200 : 404;
                    context.Response.ContentType = "application/json";
                    context.Response.Close(Encoding.UTF8.GetBytes(context.Response.StatusCode == 200 ? text! : ""), willBlock: false);
                }
            });
        }

        public string Url { get; }

        public void Dispose() => _listener.Close();
    }
}
