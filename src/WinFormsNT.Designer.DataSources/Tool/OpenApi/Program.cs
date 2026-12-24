// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NJsonSchema.CodeGeneration.CSharp;
using NSwag;
using NSwag.CodeGeneration.CSharp;
using NSwag.CodeGeneration.OperationNameGenerators;

namespace WinFormsNT.Designer.OpenApiTool;

/// <summary>
///  The designer's OpenAPI helper: a description (JSON or YAML) and names on the standard input as JSON, a client with
///  its classes on the standard output. It opens no connection: the designer has read the description.
/// </summary>
internal static class Program
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private static async Task<int> Main()
    {
        Response response;
        try
        {
            Request request = JsonSerializer.Deserialize<Request>(await Console.In.ReadToEndAsync(), s_json) ?? throw new InvalidOperationException("No request.");
            response = await GenerateAsync(request);
        }
        catch (Exception ex)
        {
            response = new Response { Error = ex.GetBaseException().Message };
        }

        await Console.Out.WriteAsync(JsonSerializer.Serialize(response, s_json));
        return 0;
    }

    private static async Task<Response> GenerateAsync(Request request)
    {
        string text = request.Document!;
        OpenApiDocument document = text.TrimStart().StartsWith('{') ? await OpenApiDocument.FromJsonAsync(text) : await OpenApiYamlDocument.FromYamlAsync(text);

        // Each operation gets a name of its own here, which is then its method's: nothing is left for the generator to number.
        HashSet<string> names = [];
        List<Operation> operations = [];
        foreach (OpenApiOperationDescription description in document.Operations)
        {
            string name = Pascal(string.IsNullOrWhiteSpace(description.Operation.OperationId) ? $"{description.Method} {description.Path}" : description.Operation.OperationId);
            if (name.EndsWith("Async", StringComparison.Ordinal) && name.Length > 5)
            {
                name = name[..^5];
            }

            string unique = name;
            for (int n = 2; !names.Add(unique); n++)
            {
                unique = name + n;
            }

            description.Operation.OperationId = unique;
            operations.Add(new Operation(unique + "Async", description.Method.ToUpperInvariant(), description.Path, description.Operation.Summary ?? description.Operation.Description,
                [.. description.Operation.ActualParameters.Where(p => p.IsRequired).Select(p => Default(p.ActualSchema.Default ?? p.Default))]));
        }

        CSharpClientGeneratorSettings settings = new()
        {
            ClassName = request.ClassName!,
            OperationNameGenerator = new SingleClientFromOperationIdOperationNameGenerator(),
            InjectHttpClient = true,
            DisposeHttpClient = false,
            GenerateOptionalParameters = true,
            ExceptionClass = request.ClassName + "Exception",
            ResponseArrayType = "System.Collections.Generic.List",
            CSharpGeneratorSettings =
            {
                Namespace = request.Namespace!,
                JsonLibrary = CSharpJsonLibrary.SystemTextJson,
                ClassStyle = CSharpClassStyle.Poco,
                GenerateNullableReferenceTypes = true,
                GenerateOptionalPropertiesAsNullable = true,
                ArrayType = "System.Collections.Generic.List",
                ArrayInstanceType = "System.Collections.Generic.List",
                ArrayBaseType = "System.Collections.Generic.List",
                DateType = "System.DateOnly",
            },
        };
        string code = new CSharpClientGenerator(document, settings).GenerateFile();
        return new Response
        {
            Title = document.Info?.Title,
            Servers = [.. document.Servers.Select(s => s.Url).Where(u => !string.IsNullOrEmpty(u))],
            Operations = operations,
            Code = code,
        };
    }

    /// <summary>The default a description has for a parameter, as text; null for none and for a list.</summary>
    private static string? Default(object? value) => value switch
    {
        string or bool or int or long or double or decimal => Convert.ToString(value, CultureInfo.InvariantCulture),
        _ => null,
    };

    private static string Pascal(string text)
    {
        StringBuilder name = new();
        bool upper = true;
        foreach (char c in text)
        {
            if (!char.IsLetterOrDigit(c))
            {
                upper = true;
                continue;
            }

            if (name.Length == 0 && char.IsDigit(c))
            {
                name.Append('_');
            }

            name.Append(upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }

        return name.Length == 0 ? "Call" : name.ToString();
    }
}

internal sealed record Request
{
    public string? Document { get; init; }
    public string? ClassName { get; init; }
    public string? Namespace { get; init; }
}

internal sealed record Response
{
    public string? Error { get; init; }
    public string? Title { get; init; }
    public List<string>? Servers { get; init; }
    public List<Operation>? Operations { get; init; }
    public string? Code { get; init; }
}

/// <summary>An operation: its method on the client, and what the description says of it. Required has the default of each required argument, or null.</summary>
internal sealed record Operation(string Name, string Method, string Path, string? Summary, List<string?> Required);
