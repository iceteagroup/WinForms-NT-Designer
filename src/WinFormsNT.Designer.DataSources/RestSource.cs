// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WinFormsNT.Designer.DataSources;

/// <summary>Something a service gives without the user's arguments, which a control can show.</summary>
/// <param name="Name">The client's method.</param>
/// <param name="Item">The class of the items, or of the one object.</param>
/// <param name="IsList">Whether there are several.</param>
/// <param name="Arguments">What the call passes: the defaults the description has for required arguments, as code.</param>
/// <param name="ListMember">Where the list is in the answer, when it is a page around it (<c>Items</c>).</param>
public sealed record ServiceOperation(string Name, string Method, string Path, string? Summary, string Item, bool IsList, string? ListMember, string Arguments = "");

/// <summary>A service that was read: what it offers, and what its client is generated from.</summary>
public sealed record ServiceDescription
{
    /// <summary>What the source is called when the user gives no other name.</summary>
    public required string SuggestedName { get; init; }

    /// <summary>The address the client calls, or empty when the description does not say it.</summary>
    public required string BaseUrl { get; init; }

    public required IReadOnlyList<ServiceOperation> Operations { get; init; }

    /// <summary>How many operations need arguments: the client has them, but a form cannot load them by itself.</summary>
    public int WithArguments { get; init; }

    /// <summary>Whether the classes are from a sample answer, not from a description.</summary>
    public bool FromSample { get; init; }

    internal ServiceDocument Document { get; init; } = null!;
}

/// <summary>A REST service: a client and its classes, from the service's OpenAPI description or, without one, from an answer.</summary>
public sealed class RestSource(DataToolHost host, int dotnetMajor, string? projectDirectory = null)
{
    private const string NSwagVersion = "14.8.0";

    /// <summary>Called (on any thread) when the helper has to be built first.</summary>
    public Action? Preparing { get; set; }

    /// <summary>Reads an address or a file, and finds what a form can show.</summary>
    public async Task<ServiceDescription> ReadAsync(ServiceAddress address, CancellationToken cancellationToken = default)
    {
        ServiceDocument document;
        try
        {
            document = await ServiceReader.ReadAsync(address, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DataSourceException(ex.Message, ex);
        }

        if (!document.IsDescription)
        {
            if (document.Url is not { } url)
            {
                // The answer in a file: the classes are known, the address is not.
                return Sample(document, Path.GetFileNameWithoutExtension(address.Location), "");
            }

            string last = Uri.UnescapeDataString(url.AbsolutePath.TrimEnd('/').Split('/')[^1]);
            return Sample(document, Path.GetFileNameWithoutExtension(last) is { Length: > 0 } name ? name : url.Host, url.AbsoluteUri);
        }

        OpenApiResponse response = await GenerateAsync(document, "ServiceClient", "Service", cancellationToken).ConfigureAwait(false);
        OpenApiOperation[] reads = [.. response.Operations!.Where(o => o.Method == "GET")];
        string title = Regex.Replace(response.Title ?? "", @"\b(open\s?api|swagger|rest|api|v?\d+(\.\d+)*)\b", "", RegexOptions.IgnoreCase);
        return new ServiceDescription
        {
            SuggestedName = Identifiers.Pascal(title, "Service") is { Length: <= 40 } suggested ? suggested : "Service",
            BaseUrl = BaseUrl(response.Servers!.FirstOrDefault(), document.Url),
            Operations = Bindable(response.Code!, "ServiceClient", [.. reads.Where(o => !o.Required.Contains(null))]),
            WithArguments = response.Operations!.Count(o => o.Required.Contains(null)),
            Document = document,
        };
    }

    /// <summary>The server of a description: relative ones are next to the description itself.</summary>
    private static string BaseUrl(string? server, Uri? document)
        => server is not null && ServiceAddress.WebUrl(server) is { } absolute ? absolute.AbsoluteUri
            : document is null ? ""
            : Uri.TryCreate(document, string.IsNullOrEmpty(server) || server.Contains('{') ? "/" : server, out Uri? url) ? url.AbsoluteUri : "";

    private static ServiceDescription Sample(ServiceDocument document, string name, string url)
    {
        string plural = Identifiers.Pascal(name, "Data");
        CodeText code = new();
        SampleClient(code, document, "Service", "ServiceClient", plural);
        return new ServiceDescription
        {
            SuggestedName = plural,
            BaseUrl = url,
            Operations = Bindable(code.ToString(), "ServiceClient", [new OpenApiOperation($"Get{plural}Async", "GET", url.Length == 0 ? name : new Uri(url).PathAndQuery, null, [])]),
            FromSample = true,
            Document = document,
        };
    }

    /// <summary>The files of a service's client, bound to one of its operations.</summary>
    public async Task<DataSourcePlan> PlanAsync(TargetProject project, ServiceDescription description, ServiceAddress address, string baseUrl, ServiceOperation operation, SourceOptions options, CancellationToken cancellationToken = default)
    {
        string @namespace = options.Namespace(project.RootNamespace);
        string folder = options.Directory(project.Directory);
        string client = options.Name + "Client";
        string code;
        if (description.FromSample)
        {
            CodeText text = new();
            SampleClient(text, description.Document, @namespace, client, operation.Name["Get".Length..^"Async".Length]);
            code = text.ToString();
        }
        else
        {
            code = (await GenerateAsync(description.Document, client, @namespace, cancellationToken).ConfigureAwait(false)).Code!.ReplaceLineEndings("\n");
        }

        // The names may differ from the ones read first: a class can be called as the client is now.
        ServiceOperation bound = Bindable(code, client, [new OpenApiOperation(operation.Name, operation.Method, operation.Path, operation.Summary, [])]).FirstOrDefault()
            ?? throw new DataSourceException($"The client has no usable {operation.Name}.");
        bound = bound with { Arguments = operation.Arguments };
        string version = $"{project.DotnetMajor}.0.0";
        List<(string, string)> packages = [("System.Configuration.ConfigurationManager", version)];
        if (address.HasSecret)
        {
            packages.Add(("Microsoft.Extensions.Configuration.UserSecrets", version));
        }

        return new DataSourcePlan
        {
            Name = options.Name,
            Files =
            [
                PlannedFile.Write(Path.Combine(folder, client + ".cs"), code),
                PlannedFile.Write(Path.Combine(folder, options.Name + "Service.cs"), ServiceClass(@namespace, options.Name, address)),
                AppConfigFile.With(project, "appSettings", new XElement("add", new XAttribute("key", options.Name + ".Address"), new XAttribute("value", baseUrl))),
                .. project.Add(packages, null, address.HasSecret),
            ],
            Secret = address.HasSecret ? new PlannedSecret(project.UserSecretsId, $"{options.Name}:Secret", address.Secret) : null,
            Sources = [new BindableSource(bound.Item, $"{@namespace}.{bound.Item}", LoadingCode.Service(@namespace, options.Name + "Service", bound))],
        };
    }

    private async Task<OpenApiResponse> GenerateAsync(ServiceDocument document, string className, string @namespace, CancellationToken cancellationToken)
    {
        string assembly = await host.EnsureAsync("OpenApi", new Dictionary<string, string> { ["ToolFramework"] = $"net{dotnetMajor}.0", ["NSwagVersion"] = NSwagVersion }, projectDirectory, Preparing, cancellationToken).ConfigureAwait(false);
        return await DataToolHost.RunAsync<OpenApiRequest, OpenApiResponse>(assembly, new OpenApiRequest(document.Text, className, @namespace), r => r.Error, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The operations whose answer a control can show, by what the generated client returns.</summary>
    private static IReadOnlyList<ServiceOperation> Bindable(string code, string client, IReadOnlyList<OpenApiOperation> operations)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(code).GetCompilationUnitRoot();
        Dictionary<string, ClassDeclarationSyntax> classes = [];
        foreach (ClassDeclarationSyntax type in root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.TypeParameterList is null && c.Parent is BaseNamespaceDeclarationSyntax))
        {
            classes.TryAdd(type.Identifier.Text, type);
        }

        ILookup<string, MethodDeclarationSyntax> methods = classes[client].Members.OfType<MethodDeclarationSyntax>().ToLookup(m => m.Identifier.Text);
        List<ServiceOperation> found = [];
        foreach (OpenApiOperation operation in operations)
        {
            if (methods[operation.Name].FirstOrDefault() is not { } method || Argument(method.ReturnType, "Task") is not { } answer || Arguments(method, operation) is not { } arguments)
            {
                continue;
            }

            if (Argument(answer, "List") is { } item)
            {
                if (ClassOf(item) is { } itemClass)
                {
                    found.Add(new ServiceOperation(operation.Name, operation.Method, operation.Path, operation.Summary, itemClass, IsList: true, null, arguments));
                }
            }
            else if (ClassOf(answer) is { } answerClass)
            {
                // A page around a list: the one list of objects among its members.
                (string Member, string Item)[] lists = [.. classes[answerClass].Members.OfType<PropertyDeclarationSyntax>()
                    .Select(p => (p.Identifier.Text, Item: Argument(p.Type, "List") is { } i ? ClassOf(i) : null)).Where(p => p.Item is not null).Select(p => (p.Text, p.Item!))];
                found.Add(lists is [var (member, listItem)]
                    ? new ServiceOperation(operation.Name, operation.Method, operation.Path, operation.Summary, listItem, IsList: true, member, arguments)
                    : new ServiceOperation(operation.Name, operation.Method, operation.Path, operation.Summary, answerClass, IsList: false, null, arguments));
            }
        }

        return found;

        // The defaults of the required arguments, which the generator puts first; null when one cannot be written.
        string? Arguments(MethodDeclarationSyntax method, OpenApiOperation operation)
        {
            if (operation.Required.Count == 0)
            {
                return "";
            }

            ParameterSyntax[] required = [.. method.ParameterList.Parameters.Where(p => p.Default is null)];
            string?[] values = [.. required.Zip(operation.Required, (p, value) => Literal(p.Type!, value!))];
            return required.Length != operation.Required.Count || values.Contains(null) ? null : string.Join(", ", values);
        }

        string? Literal(TypeSyntax type, string value) => Plain(type) switch
        {
            PredefinedTypeSyntax { Keyword.Text: "string" } => SymbolDisplay.FormatLiteral(value, quote: true),
            PredefinedTypeSyntax { Keyword.Text: "bool" } => value.ToLowerInvariant(),
            PredefinedTypeSyntax { Keyword.Text: "int" or "long" or "double" } => value,
            IdentifierNameSyntax name when root.DescendantNodes().OfType<EnumDeclarationSyntax>().FirstOrDefault(e => e.Identifier.Text == name.Identifier.Text) is { } declaration
                && declaration.Members.FirstOrDefault(m => m.AttributeLists.ToString().Contains($"@\"{value}\"", StringComparison.Ordinal)) is { } member => $"{name}.{member.Identifier.Text}",
            _ => null,
        };

        string? ClassOf(TypeSyntax type)
            => Plain(type) is IdentifierNameSyntax name && classes.TryGetValue(name.Identifier.Text, out ClassDeclarationSyntax? c) && c.Members.OfType<PropertyDeclarationSyntax>().Any() ? name.Identifier.Text : null;

        static TypeSyntax Plain(TypeSyntax type) => type is NullableTypeSyntax nullable ? Plain(nullable.ElementType) : type is QualifiedNameSyntax qualified ? qualified.Right : type;

        // The T of a Task<T> or a List<T>, qualified or not.
        static TypeSyntax? Argument(TypeSyntax type, string generic)
            => Plain(type) is GenericNameSyntax { TypeArgumentList.Arguments: [var argument] } name && name.Identifier.Text == generic ? argument : null;
    }

    private const string Header = """
        // Generated by the data source wizard. Extend the partial classes in files of your own: running the wizard again
        // writes this file anew.
        #nullable enable

        """;

    /// <summary>The client and classes for a sample answer.</summary>
    private static void SampleClient(CodeText code, ServiceDocument document, string @namespace, string client, string plural)
    {
        SampleClasses classes = new(document.Text, plural, [client]);
        code.Lines(Header);
        code.Lines($$"""
            using System;
            using System.Collections.Generic;
            using System.Net.Http;
            using System.Net.Http.Json;
            using System.Text.Json.Serialization;
            using System.Threading;
            using System.Threading.Tasks;

            namespace {{@namespace}};

            /// <summary>Reads {{plural}}. The classes are made from an answer of the service: a member it did not have is not in them.</summary>
            public partial class {{client}}(HttpClient httpClient)
            {
                /// <summary>The address of {{plural}}.</summary>
                public string BaseUrl { get; set; } = "";

                public virtual async Task<{{classes.Root}}> Get{{plural}}Async(CancellationToken cancellationToken = default)
                    => await httpClient.GetFromJsonAsync<{{classes.Root}}>(BaseUrl, cancellationToken).ConfigureAwait(false)
                        ?? throw new HttpRequestException("The service answered nothing.");
            }
            """);
        classes.Write(code);
    }

    /// <summary>The client the app uses: its address from App.config, its secret from the user secrets.</summary>
    private static string ServiceClass(string @namespace, string name, ServiceAddress address)
    {
        bool secret = address.HasSecret;
        string add = address.SignIn == ServiceSignIn.BearerToken
            ? "http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(\"Bearer\", secret);"
            : $"http.DefaultRequestHeaders.Add({SymbolDisplay.FormatLiteral(address.Header, quote: true)}, secret);";
        CodeText code = new();
        code.Lines(Header);
        code.Lines("using System;\nusing System.Net.Http;");
        if (secret)
        {
            if (address.SignIn == ServiceSignIn.BearerToken)
            {
                code.Line("using System.Net.Http.Headers;");
            }

            code.Line("using Microsoft.Extensions.Configuration;");
        }

        code.Lines($$"""

            namespace {{@namespace}};

            /// <summary>
            /// The app's {{name}}Client. Its address is the setting {{name}}.Address of App.config; the environment variable
            /// {{name}}__Address replaces it.
            /// </summary>
            internal static class {{name}}Service
            {
                private static readonly Lazy<{{name}}Client> s_client = new(Create);

                public static {{name}}Client Client => s_client.Value;

                private static {{name}}Client Create()
                {
                    string address = Environment.GetEnvironmentVariable("{{name}}__Address")
                        ?? System.Configuration.ConfigurationManager.AppSettings["{{name}}.Address"]
                        ?? throw new InvalidOperationException("App.config has no setting {{name}}.Address.");
                    HttpClient http = new();
            """);
        if (secret)
        {
            code.Lines($$"""

                        // Not in the project: in the user secrets of whoever develops it (dotnet user-secrets set "{{name}}:Secret" ...),
                        // or in the environment variable {{name}}__Secret.
                        string? secret = Environment.GetEnvironmentVariable("{{name}}__Secret")
                            ?? new ConfigurationBuilder().AddUserSecrets(typeof({{name}}Service).Assembly, optional: true).Build()["{{name}}:Secret"];
                        if (!string.IsNullOrEmpty(secret))
                        {
                            {{add}}
                        }

                """);
        }

        code.Lines($$"""
                    return new {{name}}Client(http) { BaseUrl = address };
                }
            }
            """);
        return code.ToString();
    }
}
