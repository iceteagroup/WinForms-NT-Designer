// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Reflection;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  Resolves the type names written in designer code (usually fully qualified: <c>System.Windows.Forms.Button</c>) and
///  in .resx files against the assemblies the designer can see: the framework, winforms-nt, System.Drawing.Managed
///  and the user's project. Simple names resolve through the file's usings and namespace.
/// </summary>
public sealed class TypeResolver
{
    private static readonly Dictionary<string, Type> s_keywords = new(StringComparer.Ordinal)
    {
        ["bool"] = typeof(bool), ["byte"] = typeof(byte), ["sbyte"] = typeof(sbyte), ["char"] = typeof(char),
        ["short"] = typeof(short), ["ushort"] = typeof(ushort), ["int"] = typeof(int), ["uint"] = typeof(uint),
        ["long"] = typeof(long), ["ulong"] = typeof(ulong), ["float"] = typeof(float), ["double"] = typeof(double),
        ["decimal"] = typeof(decimal), ["string"] = typeof(string), ["object"] = typeof(object),
    };

    private readonly IReadOnlyList<Assembly> _assemblies;
    private readonly ConcurrentDictionary<string, Type?> _cache = new(StringComparer.Ordinal);

    /// <param name="projectAssemblies">The user's assemblies (searched first), e.g. a project load context's.</param>
    /// <param name="namespaces">Namespaces of the file (its own and its usings) for simple names.</param>
    public TypeResolver(IEnumerable<Assembly> projectAssemblies, IEnumerable<string>? namespaces = null)
    {
        _assemblies =
        [
            .. projectAssemblies,
            typeof(System.Windows.Forms.Control).Assembly,
            typeof(System.Drawing.Font).Assembly,
            typeof(System.Drawing.Color).Assembly,
            typeof(System.ComponentModel.Container).Assembly,
            typeof(System.ComponentModel.ISupportInitialize).Assembly,
            typeof(System.ComponentModel.TypeConverter).Assembly,
            typeof(object).Assembly,
            .. AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.GetName().Name is { } n && (n.StartsWith("System.", StringComparison.Ordinal) || n == "System")),
        ];
        Namespaces = namespaces?.ToArray() ?? [];
    }

    public IReadOnlyList<string> Namespaces { get; }


    private readonly ConcurrentDictionary<(string, Type), MethodInfo?> _extensionAccessors = new();

    /// <summary>
    ///  The accessor of a C# 14 extension property for <paramref name="receiver"/>: <c>extension(Control c) {
    ///  public string Key { set ... } }</c> compiles to a public static <c>set_Key(Control, string)</c> of its static
    ///  class. <paramref name="accessor"/> is <c>set_Key</c> or <c>get_Key</c>; the project's assemblies are searched
    ///  first, then winforms-nt's; the most derived receiver wins. Null when there is none.
    /// </summary>
    public MethodInfo? ExtensionAccessor(string accessor, Type receiver)
        => _extensionAccessors.GetOrAdd((accessor, receiver), key =>
        {
            int arity = accessor.StartsWith("set_", StringComparison.Ordinal) ? 2 : 1;
            MethodInfo? best = null;
            foreach (Assembly assembly in _assemblies.Where(a => !a.GetName().Name!.StartsWith("System", StringComparison.Ordinal) || a == typeof(System.Windows.Forms.Control).Assembly).Distinct())
            {
                foreach (Type type in ExportedTypes(assembly).Where(t => t.IsAbstract && t.IsSealed && !t.IsGenericType))
                {
                    foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        ParameterInfo[] parameters = method.GetParameters();
                        if (method.Name == accessor && parameters.Length == arity && parameters[0].ParameterType.IsAssignableFrom(receiver)
                            && (best is null || best.GetParameters()[0].ParameterType.IsAssignableFrom(parameters[0].ParameterType)))
                        {
                            best = method;
                        }
                    }
                }

                if (best is not null)
                {
                    break;
                }
            }

            return best;
        });

    private static IEnumerable<Type> ExportedTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetExportedTypes();
        }
        catch (Exception ex) when (ex is ReflectionTypeLoadException or NotSupportedException or FileNotFoundException)
        {
            return ex is ReflectionTypeLoadException load ? load.Types.OfType<Type>() : [];
        }
    }

    /// <summary>Resolves a C# type name (dotted, keyword, generic arity not supported), or null.</summary>
    public Type? Resolve(string name)
    {
        name = name.Replace("global::", "", StringComparison.Ordinal).Trim();
        return _cache.GetOrAdd(name, Find);
    }

    /// <summary>Resolves an assembly-qualified or plain type name from a .resx file, ignoring the assembly part.</summary>
    public Type? ResolveQualified(string assemblyQualifiedName)
    {
        int comma = assemblyQualifiedName.IndexOf(',', StringComparison.Ordinal);
        return Resolve(comma < 0 ? assemblyQualifiedName : assemblyQualifiedName[..comma]);
    }

    private Type? Find(string name)
    {
        if (s_keywords.TryGetValue(name, out Type? keyword))
        {
            return keyword;
        }

        if (FindExact(name) is { } exact)
        {
            return exact;
        }

        foreach (string ns in Namespaces)
        {
            if (FindExact($"{ns}.{name}") is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private Type? FindExact(string fullName)
    {
        // Nested types are written A.B in C# and A+B in metadata.
        for (string candidate = fullName; ; )
        {
            foreach (Assembly assembly in _assemblies)
            {
                if (assembly.GetType(candidate, throwOnError: false) is { } type)
                {
                    return type;
                }
            }

            int dot = candidate.LastIndexOf('.');
            if (dot < 0)
            {
                return null;
            }

            candidate = candidate[..dot] + "+" + candidate[(dot + 1)..];
            if (candidate.IndexOf('.') < 0)
            {
                return null;
            }
        }
    }
}
