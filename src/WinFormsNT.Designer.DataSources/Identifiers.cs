// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace WinFormsNT.Designer.DataSources;

/// <summary>Names of a database or a service as C# identifiers.</summary>
public static class Identifiers
{
    /// <summary>"order details" as <c>OrderDetails</c>; <paramref name="fallback"/> when nothing is left.</summary>
    public static string Pascal(string name, string fallback)
    {
        StringBuilder text = new();
        bool upper = true;
        foreach (char c in name)
        {
            if (!char.IsLetterOrDigit(c))
            {
                upper = true;
                continue;
            }

            if (text.Length == 0 && char.IsDigit(c))
            {
                text.Append('_');
            }

            text.Append(upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }

        return text.Length == 0 ? fallback : text.ToString();
    }

    /// <summary>A name that is not taken yet, which it is from now on: <c>Region</c>, then <c>Region1</c>.</summary>
    public static string Unique(string name, HashSet<string> used)
    {
        string unique = name;
        for (int n = 1; !used.Add(unique); n++)
        {
            unique = name + n;
        }

        return unique;
    }

    /// <summary><c>NorthwindContext</c> as <c>northwindContext</c>.</summary>
    public static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>Whether a name can be written as it is: an identifier that is no keyword.</summary>
    public static bool IsValid(string name) => SyntaxFacts.IsValidIdentifier(name) && SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None;

    /// <summary>Whether every part of a namespace is a valid name.</summary>
    public static bool IsNamespace(string name) => name.Length > 0 && name.Split('.').All(IsValid);
}
