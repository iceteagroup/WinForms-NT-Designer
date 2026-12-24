// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;

namespace WinFormsNT.Designer.DataSources;

/// <summary>
///  Classes for an answer of a service that has no description, from the answer itself. All items of a list count: a
///  member some do not have can be null, and one with whole and broken numbers is a decimal.
/// </summary>
internal sealed class SampleClasses
{
    private readonly HashSet<string> _names;
    private readonly List<(string Name, List<(string Json, string Member, string Type, bool CanBeNull)> Members)> _classes = [];

    /// <summary>The type of the whole answer.</summary>
    public string Root { get; }

    /// <param name="root">What the answer is of, in the plural or not: <c>customers</c>.</param>
    /// <param name="taken">Names the classes cannot have.</param>
    public SampleClasses(string json, string root, IEnumerable<string> taken)
    {
        _names = [.. taken];
        using JsonDocument document = JsonDocument.Parse(json.TrimStart('\uFEFF'), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        Root = TypeOf([document.RootElement], root).Type;
        if (_classes.Count == 0)
        {
            throw new DataSourceException("The answer has no objects to make a class of. An empty list says nothing about its items.");
        }
    }

    public void Write(CodeText code)
    {
        foreach ((string name, List<(string Json, string Member, string Type, bool CanBeNull)> members) in _classes)
        {
            code.Line();
            code.Line($"public partial class {name}");
            code.Line("{");
            for (int i = 0; i < members.Count; i++)
            {
                (string json, string member, string type, bool canBeNull) = members[i];
                if (i > 0)
                {
                    code.Line();
                }

                code.Line($"    [JsonPropertyName({SymbolDisplay.FormatLiteral(json, quote: true)})]");
                string initial = canBeNull ? "" : type == "string" ? " = \"\";" : type.StartsWith("List<", StringComparison.Ordinal) ? " = [];" : _classes.Any(c => c.Name == type) ? " = new();" : "";
                code.Line($"    public {type}{(canBeNull ? "?" : "")} {member} {{ get; set; }}{initial}");
            }

            code.Line("}");
        }
    }

    /// <summary>The type all of some values have, and whether one of them is null.</summary>
    private (string Type, bool CanBeNull) TypeOf(IReadOnlyList<JsonElement> values, string name)
    {
        JsonElement[] given = [.. values.Where(v => v.ValueKind != JsonValueKind.Null)];
        bool canBeNull = given.Length < values.Count;
        JsonValueKind[] kinds = [.. given.Select(v => v.ValueKind == JsonValueKind.False ? JsonValueKind.True : v.ValueKind).Distinct()];
        return kinds switch
        {
            [JsonValueKind.True] => ("bool", canBeNull),
            [JsonValueKind.Number] => (Number(given), canBeNull),
            [JsonValueKind.String] => (Text(given), canBeNull),
            [JsonValueKind.Array] => ($"List<{Item(given, name)}>", canBeNull),
            [JsonValueKind.Object] => (Class(given, name), canBeNull),
            // Nothing is known, or it is one thing here and another there.
            _ => ("object", true),
        };
    }

    private string Item(JsonElement[] arrays, string name)
    {
        (string type, bool canBeNull) = TypeOf([.. arrays.SelectMany(a => a.EnumerateArray())], Singular(name));
        return type + (canBeNull ? "?" : "");
    }

    private string Class(JsonElement[] objects, string name)
    {
        string type = Identifiers.Unique(Identifiers.Pascal(name, "Item"), _names);
        List<(string, string, string, bool)> members = [];
        // Before the classes of its members: the file reads from the outside in.
        _classes.Add((type, members));
        HashSet<string> used = [type, .. typeof(object).GetMembers().Select(m => m.Name)];
        foreach (string json in objects.SelectMany(o => o.EnumerateObject().Select(p => p.Name)).Distinct())
        {
            JsonElement[] values = [.. objects.Where(o => o.TryGetProperty(json, out _)).Select(o => o.GetProperty(json))];
            (string memberType, bool canBeNull) = TypeOf(values, json);
            members.Add((json, Identifiers.Unique(Identifiers.Pascal(json, "Value"), used), memberType, canBeNull || values.Length < objects.Length));
        }

        return type;
    }

    private static string Number(JsonElement[] values)
        => values.All(v => v.TryGetInt32(out _)) ? "int" : values.All(v => v.TryGetInt64(out _)) ? "long" : values.All(v => v.TryGetDecimal(out _)) ? "decimal" : "double";

    private static string Text(JsonElement[] values)
        => values.All(v => v.TryGetGuid(out _)) ? "Guid"
            : values.All(v => v.GetString() is { Length: 10 } s && DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) ? "DateOnly"
            : values.All(v => v.GetString()!.Length > 10 && v.TryGetDateTimeOffset(out _)) ? "DateTimeOffset"
            : "string";

    /// <summary>An item's name from its list's: customers, categories, addresses.</summary>
    internal static string Singular(string name)
        => name.EndsWith("ies", StringComparison.OrdinalIgnoreCase) && name.Length > 4 ? name[..^3] + "y"
            : name.EndsWith("sses", StringComparison.OrdinalIgnoreCase) || name.EndsWith("xes", StringComparison.OrdinalIgnoreCase) || name.EndsWith("ches", StringComparison.OrdinalIgnoreCase) || name.EndsWith("shes", StringComparison.OrdinalIgnoreCase) ? name[..^2]
            : name.EndsWith('s') && !name.EndsWith("ss", StringComparison.Ordinal) && !name.EndsWith("us", StringComparison.Ordinal) && !name.EndsWith("is", StringComparison.Ordinal) && name.Length > 2 ? name[..^1]
            : name + "Item";
}
