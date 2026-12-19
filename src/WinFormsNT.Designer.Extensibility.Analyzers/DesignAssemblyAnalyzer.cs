// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace WinFormsNT.Design.Analyzers;

/// <summary>
///  The rules for a vendor's design assembly (docs/EXTENDING.md, "The analyzer"). It looks at a compilation that
///  references WinFormsNT.Designer.Extensibility and at nothing else:
///  WFDA001 a reference to one of the stock desktop or design-time assemblies; WFDA002 native code; WFDA003 a
///  <c>[Designer]</c> or <c>[Editor]</c> attribute that names a type this assembly does not have, or one of the wrong
///  base; WFDA004 a designer or editor so named that the designer cannot create; WFDA005 a member of an API level above
///  the one the assembly says it targets (the MSBuild property <c>WinFormsNTDesignerApiLevel</c>); WFDA006 a value of
///  that property that is no level.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DesignAssemblyAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The MSBuild property with the API level a design assembly targets, as the compiler sees it.</summary>
    public const string LevelOption = "build_property.WinFormsNTDesignerApiLevel";

    private const string Category = "WinFormsNT.Design";

    internal static readonly DiagnosticDescriptor StockAssembly = new(
        "WFDA001",
        "A design assembly references a stock design-time or desktop assembly",
        "The design assembly references {0}: the designer runs on winforms-nt and loads none of the stock desktop or design-time assemblies",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A design assembly is loaded by the WinForms-NT designer, on every operating system, next to winforms-nt. Types of the built-in Windows Forms, WPF or design-time assemblies do not exist there. Do not set UseWindowsForms or UseWPF and do not reference these assemblies.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor NativeCode = new(
        "WFDA002",
        "Native code in a design assembly",
        "'{0}' calls native code: a design assembly may contain only .NET code",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The designer runs on every operating system. Reported: a method or local function declared extern or with DllImport or LibraryImport. Not looked for: native libraries shipped with the assembly, function pointers, NativeLibrary and Marshal calls.");

    internal static readonly DiagnosticDescriptor NamedType = new(
        "WFDA003",
        "A [Designer] or [Editor] attribute names a type that is missing or of the wrong base",
        "The [{0}] attribute of '{1}' names '{2}', {3}",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A control names its designer and a property its editor by type and assembly name. The designer looks the type up in the design assembly and uses it only when it derives from the API's base: ComponentDesigner (ControlDesigner for a control) or PropertyEditor. Otherwise the built-in designer or editor is used, without a message. A name whose assembly part is not this assembly's name is not looked at.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor NotCreatable = new(
        "WFDA004",
        "A [Designer] or [Editor] attribute names a type the designer cannot create",
        "'{0}' cannot be created by the designer: {1}",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The designer creates the designer or property editor an attribute names through its public constructor without parameters. A named type that has none, is abstract or is generic without type arguments cannot be used. Types that no attribute names are not looked at.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor AboveLevel = new(
        "WFDA005",
        "A member of an API level above the one the design assembly targets",
        "'{0}' is of API level {1}, above level {2} that this design assembly targets (WinFormsNTDesignerApiLevel)",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A design assembly is loaded by every designer that reads the folder it is packed in. A designer of a lower API level does not have the members of later levels: using one fails there, and the control gets the built-in designer. Set WinFormsNTDesignerApiLevel to the lowest level of the designers that load the assembly.");

    internal static readonly DiagnosticDescriptor NoLevel = new(
        "WFDA006",
        "WinFormsNTDesignerApiLevel is not an API level",
        "WinFormsNTDesignerApiLevel is '{0}', which is no API level: write an integer from 1 in plain digits, as the design/<level>/ folder is named",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The property names the API level a design assembly targets, written like its folder: 1, 2, 10; not 02, 2.0 or v2. With another value the level is unknown and WFDA005 reports nothing.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    // Not WindowsBase: .NET itself has an assembly of that name (it forwards a few types), referenced by every project.
    // Not System.Windows.Forms.Design: winforms-nt's design assembly has that name too; the stock one is told by its
    // key and version, as System.Windows.Forms is.
    private static readonly ImmutableHashSet<string> s_stockAssemblies = ImmutableHashSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "System.Design", "System.Drawing.Design", "System.Windows.Forms.Design.Editors", "System.Windows.Forms.Primitives",
        "System.Windows.Forms.DataVisualization", "Microsoft.VisualBasic.Forms", "PresentationFramework", "PresentationCore", "ReachFramework", "System.Xaml",
        "WindowsFormsIntegration", "Accessibility", "Microsoft.WinForms.Utilities.Shared");

    /// <summary>
    ///  The public key token of the stock System.Windows.Forms and System.Windows.Forms.Design. winforms-nt's assemblies
    ///  have the same names, and since winforms-nt 1.0.0-preview.8 the same key. Up to 1.0.0-preview.17 they are version
    ///  1.0.0.0, the stock ones 4.0 and later; later ones carry upstream's version (12.0.0.0) and are told by their
    ///  content (<see cref="IsWinFormsNT"/>).
    /// </summary>
    private static readonly ImmutableArray<byte> s_stockToken = [0xb7, 0x7a, 0x5c, 0x56, 0x19, 0x34, 0xe0, 0x89];

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [StockAssembly, NativeCode, NamedType, NotCreatable, AboveLevel, NoLevel];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(Start);
        context.RegisterCompilationAction(AnalyzeCompilation);
    }

    /// <summary>The API's base types in a compilation; null when the compilation is not a design assembly.</summary>
    private sealed class Api
    {
        private Api(INamedTypeSymbol componentDesigner, Compilation compilation)
        {
            ComponentDesigner = componentDesigner;
            ControlDesigner = compilation.GetTypeByMetadataName(ApiLevels.Namespace + ".ControlDesigner");
            PropertyEditor = compilation.GetTypeByMetadataName(ApiLevels.Namespace + ".PropertyEditor");
            Control = compilation.GetTypeByMetadataName("System.Windows.Forms.Control");
            DesignerAttribute = compilation.GetTypeByMetadataName("System.ComponentModel.DesignerAttribute");
            EditorAttribute = compilation.GetTypeByMetadataName("System.ComponentModel.EditorAttribute");
        }

        public INamedTypeSymbol ComponentDesigner { get; }

        public INamedTypeSymbol? ControlDesigner { get; }

        public INamedTypeSymbol? PropertyEditor { get; }

        public INamedTypeSymbol? Control { get; }

        public INamedTypeSymbol? DesignerAttribute { get; }

        public INamedTypeSymbol? EditorAttribute { get; }

        public static Api? Of(Compilation compilation)
        {
            // A design assembly references the API; the API itself and assemblies without it are not looked at.
            INamedTypeSymbol? componentDesigner = compilation.GetTypeByMetadataName(ApiLevels.Namespace + ".ComponentDesigner");
            return componentDesigner is null || componentDesigner.ContainingAssembly.Name != ApiLevels.Assembly
                || SymbolEqualityComparer.Default.Equals(componentDesigner.ContainingAssembly, compilation.Assembly)
                ? null
                : new Api(componentDesigner, compilation);
        }
    }

    private static void Start(CompilationStartAnalysisContext context)
    {
        if (Api.Of(context.Compilation) is null)
        {
            return;
        }

        context.RegisterSymbolAction(AnalyzeMethod, SymbolKind.Method);
        context.RegisterSyntaxNodeAction(AnalyzeLocalFunction, SyntaxKind.LocalFunctionStatement);

        if (context.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(LevelOption, out string? text)
            && ApiLevels.TryParseLevel(text.Trim(), out int target) && target < ApiLevels.Highest)
        {
            context.RegisterSyntaxNodeAction(c => AnalyzeName(c, target), SyntaxKind.IdentifierName);
            context.RegisterSymbolAction(c => AnalyzeOverride(c, target), SymbolKind.Method, SymbolKind.Property, SymbolKind.Event);
            context.RegisterOperationAction(c => AnalyzeConstructorCall(c, target), OperationKind.ObjectCreation, OperationKind.Invocation);
        }
    }

    // WFDA001, WFDA003, WFDA004 and WFDA006: once per compilation (they are reported when it is built, not while typing).
    private static void AnalyzeCompilation(CompilationAnalysisContext context)
    {
        Compilation compilation = context.Compilation;
        if (Api.Of(compilation) is not { } api)
        {
            return;
        }

        if (context.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(LevelOption, out string? level)
            && level.Trim().Length > 0 && !ApiLevels.TryParseLevel(level.Trim(), out _))
        {
            context.ReportDiagnostic(Diagnostic.Create(NoLevel, Location.None, level.Trim()));
        }

        string[] stock = [.. compilation.SourceModule.ReferencedAssemblySymbols.Where(IsStockDesktop).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)];
        if (stock.Length > 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(StockAssembly, Location.None, string.Join(", ", stock)));
        }

        // The attributes are on the controls, in the runtime assembly this one references (and may be in this one).
        HashSet<INamedTypeSymbol> notCreatable = new(SymbolEqualityComparer.Default);
        AnalyzeAttributes(context, api, compilation.Assembly, notCreatable);
        foreach (MetadataReference reference in compilation.References)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly && MayNameThisAssembly(assembly))
            {
                AnalyzeAttributes(context, api, assembly, notCreatable);
            }
        }
    }

    internal static bool IsStockDesktop(AssemblyIdentity identity)
        => s_stockAssemblies.Contains(identity.Name)
            || identity.Name.StartsWith("Microsoft.DotNet.DesignTools.", StringComparison.OrdinalIgnoreCase)
            || identity.Name.StartsWith("UIAutomation", StringComparison.OrdinalIgnoreCase)
            // winforms-nt's assemblies have the same names and key; the stock ones are version 4.0 and later (and so is
            // winforms-nt since it carries upstream's version: IsWinFormsNT tells them apart by their content).
            || ((string.Equals(identity.Name, "System.Windows.Forms", StringComparison.OrdinalIgnoreCase) || string.Equals(identity.Name, "System.Windows.Forms.Design", StringComparison.OrdinalIgnoreCase))
                && identity.PublicKeyToken.SequenceEqual(s_stockToken) && identity.Version.Major >= 4);

    /// <summary>A referenced assembly: its identity says it is a stock one (<see cref="IsStockDesktop(AssemblyIdentity)"/>) and it is not winforms-nt's.</summary>
    internal static bool IsStockDesktop(IAssemblySymbol assembly)
        => IsStockDesktop(assembly.Identity) && !IsWinFormsNT(assembly);

    /// <summary>
    ///  winforms-nt's System.Windows.Forms, which has the stock name, key and (since it carries upstream's assembly
    ///  version) version: it has the platform interface, Microsoft's has none (WPF NT tells it the same way). winforms-nt's
    ///  System.Windows.Forms.Design is the one built on it.
    /// </summary>
    internal static bool IsWinFormsNT(IAssemblySymbol assembly)
    {
        if (string.Equals(assembly.Name, "System.Windows.Forms", StringComparison.OrdinalIgnoreCase))
        {
            return assembly.GetTypeByMetadataName("System.Windows.Forms.Platform.IPlatform") is not null;
        }

        return string.Equals(assembly.Name, "System.Windows.Forms.Design", StringComparison.OrdinalIgnoreCase)
            && assembly.Modules.SelectMany(m => m.ReferencedAssemblySymbols)
                .Any(r => string.Equals(r.Name, "System.Windows.Forms", StringComparison.OrdinalIgnoreCase) && IsWinFormsNT(r));
    }

    /// <summary>The platform's and the designer's own assemblies name no vendor's design assembly: they are not walked.</summary>
    private static bool MayNameThisAssembly(IAssemblySymbol assembly)
    {
        string name = assembly.Name;
        return name != ApiLevels.Assembly && name is not ("System" or "mscorlib" or "netstandard" or "WindowsBase")
            && !name.StartsWith("System.", StringComparison.Ordinal) && !name.StartsWith("Microsoft.", StringComparison.Ordinal);
    }

    private static void AnalyzeAttributes(CompilationAnalysisContext context, Api api, IAssemblySymbol assembly, HashSet<INamedTypeSymbol> notCreatable)
    {
        bool inSource = SymbolEqualityComparer.Default.Equals(assembly, context.Compilation.Assembly);
        Stack<INamespaceOrTypeSymbol> pending = new();
        pending.Push(assembly.GlobalNamespace);
        while (pending.Count > 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            INamespaceOrTypeSymbol container = pending.Pop();
            if (container is INamespaceSymbol @namespace)
            {
                foreach (INamespaceOrTypeSymbol member in @namespace.GetMembers())
                {
                    pending.Push(member);
                }

                continue;
            }

            INamedTypeSymbol type = (INamedTypeSymbol)container;
            foreach (INamedTypeSymbol nested in type.GetTypeMembers())
            {
                pending.Push(nested);
            }

            AnalyzeAttributes(context, api, type, type, inSource, notCreatable);

            // The properties with an editor: of every type of this assembly; of a referenced one, only of the types whose
            // properties a designer shows (public classes and structs), so that a large reference is not read whole.
            if (inSource || (type.DeclaredAccessibility == Accessibility.Public && type.TypeKind is TypeKind.Class or TypeKind.Struct && !type.IsStatic))
            {
                foreach (ISymbol member in type.GetMembers())
                {
                    if (member is IPropertySymbol property)
                    {
                        AnalyzeAttributes(context, api, property, type, inSource, notCreatable);
                    }
                }
            }
        }
    }

    private static void AnalyzeAttributes(CompilationAnalysisContext context, Api api, ISymbol owner, INamedTypeSymbol ownerType, bool inSource, HashSet<INamedTypeSymbol> notCreatable)
    {
        Compilation compilation = context.Compilation;
        foreach (AttributeData attribute in owner.GetAttributes())
        {
            bool designer = api.DesignerAttribute is not null && SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, api.DesignerAttribute);
            bool editor = !designer && api.EditorAttribute is not null && SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, api.EditorAttribute);
            if ((!designer && !editor) || attribute.ConstructorArguments.Length == 0 || (designer && owner is not INamedTypeSymbol))
            {
                continue;
            }

            // An editor attribute is the designer's when its base type is the API's PropertyEditor (others are winforms-nt's own).
            if (editor && !(attribute.ConstructorArguments.Length > 1 && attribute.ConstructorArguments[1].Value switch
            {
                string baseName => SplitTypeName(baseName).Type == ApiLevels.Namespace + ".PropertyEditor",
                INamedTypeSymbol baseType => SymbolEqualityComparer.Default.Equals(baseType, api.PropertyEditor),
                _ => false,
            }))
            {
                continue;
            }

            string attributeName = designer ? "Designer" : "Editor";
            string ownerName = owner.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
            Location? attributeLocation = inSource ? attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation() : null;
            INamedTypeSymbol? named;
            bool open;
            switch (attribute.ConstructorArguments[0].Value)
            {
                // typeof(Missing) is the compiler's error, not this rule's.
                case INamedTypeSymbol typeArgument when inSource && typeArgument.TypeKind != TypeKind.Error:
                    named = typeArgument;
                    open = typeArgument.IsUnboundGenericType;
                    break;
                case string text:
                    (string typeName, string? assemblyName) = SplitTypeName(text);

                    // Without an assembly the name is looked up in the assembly of the control; with one, in that assembly.
                    // A name with another assembly is that assembly's (a typing error in the assembly's name is not seen).
                    if (assemblyName is null ? !inSource : !string.Equals(assemblyName, compilation.AssemblyName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // Vendor.Editor`1[[System.Int32, System.Private.CoreLib]]: the generic type's own name, then its arguments.
                    int arguments = typeName.IndexOf('[');
                    named = compilation.Assembly.GetTypeByMetadataName(arguments < 0 ? typeName : typeName.Substring(0, arguments).Trim());
                    if (named is null)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(NamedType, attributeLocation ?? Location.None, attributeName, ownerName, typeName, "a type this assembly does not have"));
                        continue;
                    }

                    open = named.IsGenericType && arguments < 0;
                    break;
                default:
                    continue;
            }

            INamedTypeSymbol? required = editor ? api.PropertyEditor : api.Control is not null && DerivesFrom(ownerType, api.Control) ? api.ControlDesigner : api.ComponentDesigner;
            if (required is null || required.TypeKind == TypeKind.Error)
            {
                continue;
            }

            Location? typeLocation = named.Locations.FirstOrDefault(l => l.IsInSource);
            string namedName = named.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
            if (!DerivesFrom(named, required))
            {
                context.ReportDiagnostic(Diagnostic.Create(NamedType, attributeLocation ?? typeLocation ?? Location.None, attributeName, ownerName, namedName,
                    $"which does not derive from '{required.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}'"));
                continue;
            }

            string? reason = named.IsAbstract ? "it is abstract"
                : open ? "it is generic and the name gives no type arguments"
                : !named.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public) ? "it has no public constructor without parameters"
                : null;

            // Once per type, at the type: several controls may name it.
            if (reason is not null && notCreatable.Add(named.OriginalDefinition))
            {
                context.ReportDiagnostic(Diagnostic.Create(NotCreatable, typeLocation ?? attributeLocation ?? Location.None, namedName, $"{reason}, and the [{attributeName}] attribute of '{ownerName}' names it"));
            }
        }
    }

    /// <summary>
    ///  "Type, Assembly, Version=..." as the type's name and the assembly's (null when there is none). The commas inside
    ///  the brackets of a generic type's arguments belong to the type's name.
    /// </summary>
    internal static (string Type, string? Assembly) SplitTypeName(string name)
    {
        int comma = TopLevelComma(name, 0);
        if (comma < 0)
        {
            return (name.Trim(), null);
        }

        int next = TopLevelComma(name, comma + 1);
        return (name.Substring(0, comma).Trim(), (next < 0 ? name.Substring(comma + 1) : name.Substring(comma + 1, next - comma - 1)).Trim());

        static int TopLevelComma(string text, int start)
        {
            int depth = 0;
            for (int i = start; i < text.Length; i++)
            {
                switch (text[i])
                {
                    case '[':
                        depth++;
                        break;
                    case ']':
                        depth--;
                        break;
                    case ',' when depth == 0:
                        return i;
                }
            }

            return -1;
        }
    }

    private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol @base)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, @base))
            {
                return true;
            }
        }

        return false;
    }

    // WFDA002.
    private static bool IsNative(IMethodSymbol method)
        => method.IsExtern || method.GetDllImportData() is not null
            || method.GetAttributes().Any(a => a.AttributeClass is { Name: "LibraryImportAttribute" } c && c.ContainingNamespace.ToDisplayString() == "System.Runtime.InteropServices");

    private static void AnalyzeMethod(SymbolAnalysisContext context)
    {
        IMethodSymbol method = (IMethodSymbol)context.Symbol;

        // A partial method is reported once, at its declaration.
        if (method.PartialDefinitionPart is null && IsNative(method))
        {
            context.ReportDiagnostic(Diagnostic.Create(NativeCode, method.Locations[0], method.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));
        }
    }

    // WFDA002 for a local function (it is no symbol of its own to the analysis of methods).
    private static void AnalyzeLocalFunction(SyntaxNodeAnalysisContext context)
    {
        LocalFunctionStatementSyntax local = (LocalFunctionStatementSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(local, context.CancellationToken) is IMethodSymbol method && IsNative(method))
        {
            context.ReportDiagnostic(Diagnostic.Create(NativeCode, local.Identifier.GetLocation(), method.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));
        }
    }

    // WFDA005: a name in the source that is a type or a member of a later level. An alias of such a type is reported
    // where the using directive names the type.
    private static void AnalyzeName(SyntaxNodeAnalysisContext context, int target)
    {
        IdentifierNameSyntax name = (IdentifierNameSyntax)context.Node;

        // The names the table has, before the symbol is asked for: most identifiers of a source are none of them.
        if (!ApiLevels.Names.Contains(name.Identifier.ValueText) || name.IsPartOfStructuredTrivia())
        {
            return;
        }

        if (context.SemanticModel.GetSymbolInfo(name, context.CancellationToken).Symbol is { } symbol && symbol is not IMethodSymbol { MethodKind: MethodKind.Constructor }
            && ApiLevels.Of(symbol) is { } level && level > target)
        {
            ReportAboveLevel(context.ReportDiagnostic, name.GetLocation(), symbol, level, target);
        }
    }

    // WFDA005: an override of a member of a later level (an older designer never calls it; its types may be missing).
    private static void AnalyzeOverride(SymbolAnalysisContext context, int target)
    {
        ISymbol symbol = context.Symbol;
        if (symbol.IsOverride && symbol is not IMethodSymbol { AssociatedSymbol: not null } && ApiLevels.Of(symbol) is { } level && level > target)
        {
            ReportAboveLevel(context.ReportDiagnostic, symbol.Locations[0], symbol, level, target);
        }
    }

    // WFDA005: a constructor that came later than its type (the type's name does not say which one is called), and a
    // type of a later level created without its name: new(...).
    private static void AnalyzeConstructorCall(OperationAnalysisContext context, int target)
    {
        IMethodSymbol? constructor = context.Operation switch
        {
            IObjectCreationOperation creation => creation.Constructor,
            IInvocationOperation { TargetMethod: { MethodKind: MethodKind.Constructor } initializer } => initializer,
            _ => null,
        };
        if (constructor is null || context.Operation.IsImplicit)
        {
            return;
        }

        bool named = context.Operation.Syntax is ObjectCreationExpressionSyntax;
        int? level = named ? ApiLevels.OfListedMember(constructor) : ApiLevels.Of(constructor);
        if (level > target)
        {
            Location location = context.Operation.Syntax switch
            {
                ObjectCreationExpressionSyntax creation => creation.Type.GetLocation(),
                ImplicitObjectCreationExpressionSyntax creation => creation.NewKeyword.GetLocation(),
                ConstructorInitializerSyntax initializer => initializer.ThisOrBaseKeyword.GetLocation(),
                SyntaxNode other => other.GetLocation(),
            };
            ISymbol shown = ApiLevels.OfListedMember(constructor) is null ? constructor.ContainingType : constructor;
            context.ReportDiagnostic(Diagnostic.Create(AboveLevel, location, shown.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat),
                level.Value.ToString(CultureInfo.InvariantCulture), target.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private static void ReportAboveLevel(Action<Diagnostic> report, Location location, ISymbol symbol, int level, int target)
        => report(Diagnostic.Create(AboveLevel, location, ApiLevels.Declaration(symbol).ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat),
            level.ToString(CultureInfo.InvariantCulture), target.ToString(CultureInfo.InvariantCulture)));
}
