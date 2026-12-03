// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using System.Globalization;
using System.Reflection;
using System.Resources;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  Stands in for <c>new ComponentResourceManager(typeof(Form1))</c> at design time: the resources come from the
///  form's .resx file (the compiled project may be older or missing), read with winforms-nt's ResX reader and the
///  designer's type resolution. <c>GetObject</c>, <c>GetString</c> and <c>ApplyResources</c> (localizable forms)
///  work as at run time.
/// </summary>
public sealed class DesignResources : ComponentResourceManager
{
    private readonly ResourceSet? _set;

    /// <param name="resxPath">The neutral .resx (the form's own).</param>
    /// <param name="types">The designer's type resolution.</param>
    /// <param name="resxText">The neutral .resx's text when it differs from the file.</param>
    /// <param name="cultures">
    ///  The files of the language the design is shown in: the culture's own, then
    ///  its parents', the most specific first. A name is answered from the first file that has it, the neutral one last.
    /// </param>
    public DesignResources(string? resxPath, TypeResolver types, string? resxText = null, IReadOnlyList<CultureResx>? cultures = null)
    {
        ResxPath = resxPath;
        TypeResolution resolution = new(types);
        ResourceSet? neutral = Read(resxPath, resxText, resolution);
        if (cultures is not { Count: > 0 })
        {
            _set = neutral;
            return;
        }

        // One set for every lookup, ApplyResources included: the neutral values, then each file over them, the
        // culture's own last.
        Dictionary<string, object?> values = new(StringComparer.Ordinal);
        foreach (ResourceSet? set in ((ResourceSet?[])[neutral]).Concat(cultures.Reverse().Select(c => Read(c.Path, c.Text, resolution))))
        {
            if (set is null)
            {
                continue;
            }

            foreach (System.Collections.DictionaryEntry entry in set)
            {
                values[(string)entry.Key] = entry.Value;
            }
        }

        _set = new ResourceSet(new MergedReader(values));
    }

    private static ResourceSet? Read(string? path, string? text, TypeResolution resolution)
    {
        if (text is not null)
        {
            // The text being edited (not saved yet), read as the file would be.
            using System.Resources.ResXResourceReader reader = System.Resources.ResXResourceReader.FromFileContents(text, resolution);
            reader.BasePath = path is null ? null : Path.GetDirectoryName(path);
            return new ResourceSet(reader);
        }

        if (path is not null && File.Exists(path))
        {
            using System.Resources.ResXResourceReader reader = new(path, resolution);
            return new ResourceSet(reader);
        }

        return null;
    }

    /// <summary>The merged values of a language's files, as a resource set reads them.</summary>
    private sealed class MergedReader(Dictionary<string, object?> values) : IResourceReader
    {
        public void Close()
        {
        }

        public void Dispose()
        {
        }

        public System.Collections.IDictionaryEnumerator GetEnumerator() => ((System.Collections.IDictionary)values).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public string? ResxPath { get; }

    protected override ResourceSet? InternalGetResourceSet(CultureInfo culture, bool createIfNotExists, bool tryParents) => _set;

    public override object? GetObject(string name) => _set?.GetObject(name);

    public override object? GetObject(string name, CultureInfo? culture) => _set?.GetObject(name);

    public override string? GetString(string name) => _set?.GetString(name);

    public override string? GetString(string name, CultureInfo? culture) => _set?.GetString(name);

    internal sealed class TypeResolution(TypeResolver types) : ITypeResolutionService
    {
        public Assembly? GetAssembly(AssemblyName name) => GetAssembly(name, throwOnError: false);

        public Assembly? GetAssembly(AssemblyName name, bool throwOnError)
        {
            try
            {
                return Assembly.Load(name);
            }
            catch (Exception) when (!throwOnError)
            {
                return null;
            }
        }

        public string? GetPathOfAssembly(AssemblyName name) => null;

        public Type? GetType(string name) => GetType(name, throwOnError: false, ignoreCase: false);

        public Type? GetType(string name, bool throwOnError) => GetType(name, throwOnError, ignoreCase: false);

        public Type? GetType(string name, bool throwOnError, bool ignoreCase)
            => types.ResolveQualified(name) ?? (throwOnError ? throw new TypeLoadException($"Unknown type {name}.") : null);

        public void ReferenceAssembly(AssemblyName name)
        {
        }
    }
}

/// <summary>
///  One culture's resource file of a form (<c>Form1.it.resx</c>): its culture name, its path, and its text when the
///  designer holds one that differs from the file (an edit not saved yet); a null text reads the file.
/// </summary>
public sealed partial record CultureResx(string Culture, string Path, string? Text = null)
{
    /// <summary>The shape of a culture name in a file's name: a language of two or three letters, then its subtags.</summary>
    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z]{2,3}(-[A-Za-z0-9]{1,8})*$")]
    private static partial System.Text.RegularExpressions.Regex Name();

    /// <summary>Whether <paramref name="culture"/> has the shape of a culture name (the runtime's list is not asked: it differs by system).</summary>
    public static bool IsName(string? culture) => culture is not null && Name().IsMatch(culture);

    /// <summary>
    ///  Whether <paramref name="culture"/> names a culture the runtime knows (<c>it</c>, <c>pt-BR</c>): what tells a
    ///  culture's file (<c>Form1.it.resx</c>) from another file of that shape (<c>Form1.old.resx</c>, the
    ///  <c>Order.New.resx</c> of a form named Order.New).
    /// </summary>
    public static bool IsCulture(string? culture)
    {
        if (!IsName(culture))
        {
            return false;
        }

        try
        {
            // The runtime makes a culture of any well-formed tag: it knows this one when it knows its language (its
            // ISO code; "old" and "tmp" have none) and keeps the name as given ("bak" becomes "ba", Bashkir). Not the
            // runtime's list of cultures, which differs by system: "it-XX" on disk is Italian wherever it is read.
            CultureInfo known = CultureInfo.GetCultureInfo(culture!);
            return known.ThreeLetterISOLanguageName.Length > 0 && string.Equals(known.Name, culture, StringComparison.OrdinalIgnoreCase);
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    /// <summary>The culture's file beside the neutral one: <c>Form1.it.resx</c> for <c>Form1.resx</c>.</summary>
    public static string PathOf(string neutralResxPath, string culture)
        => neutralResxPath[..^".resx".Length] + "." + culture + ".resx";

    /// <summary>
    ///  A culture and its parents, the most specific first (<c>it-IT</c>, <c>it</c>), as the runtime looks resources
    ///  up; empty for the default language. A name the runtime does not know loses its last subtag at each step.
    /// </summary>
    public static IReadOnlyList<string> Chain(string? culture)
    {
        List<string> chain = [];
        string? current = string.IsNullOrEmpty(culture) ? null : culture;
        while (!string.IsNullOrEmpty(current) && chain.Count < 8)
        {
            chain.Add(current);
            try
            {
                current = CultureInfo.GetCultureInfo(current).Parent.Name;
            }
            catch (CultureNotFoundException)
            {
                current = current.Contains('-', StringComparison.Ordinal) ? current[..current.LastIndexOf('-')] : null;
            }
        }

        return chain;
    }

    /// <summary>The cultures that have a file beside the neutral .resx, by name.</summary>
    public static IReadOnlyList<string> Existing(string neutralResxPath)
    {
        string? folder = System.IO.Path.GetDirectoryName(neutralResxPath);
        string prefix = System.IO.Path.GetFileNameWithoutExtension(neutralResxPath) + ".";
        if (folder is null || !Directory.Exists(folder))
        {
            return [];
        }

        return
        [
            .. Directory.EnumerateFiles(folder, prefix + "*.resx")
                .Select(f => System.IO.Path.GetFileName(f))
                .Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(f => f[prefix.Length..^".resx".Length])
                // A culture the runtime knows, and not the neutral file of another form (Order.New.resx of Order.New).
                .Where(c => IsCulture(c) && !File.Exists(System.IO.Path.Combine(folder, prefix + c + ".Designer.cs")))
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
    }
}
