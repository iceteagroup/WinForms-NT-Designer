// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections.Immutable;
using System.ComponentModel;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.VisualBasic;
using WinFormsNT.Designer.Serialization.VisualBasic;

namespace WinFormsNT.Designer.Serialization.Tests.VisualBasic;

/// <summary>A corpus form written in VB (<see cref="VbConvert"/>): its designer file, its code file and its projection.</summary>
internal sealed record VbForm(string Name, string DesignerText, string CodeText, string? RootNamespace, string CSharpText)
{
    /// <summary>The namespaces a VB project of the SDK imports in every file, and the two a WinForms one adds.</summary>
    public static IReadOnlyList<string> ProjectImports { get; } =
    [
        "Microsoft.VisualBasic", "System", "System.Collections", "System.Collections.Generic", "System.Data", "System.Diagnostics",
        "System.Linq", "System.Xml.Linq", "System.Threading.Tasks", "System.Drawing", "System.Windows.Forms",
    ];

    public string DesignerPath => Path.Combine(Corpus.Directory, Name + ".Designer.vb");

    public string CodePath => Path.Combine(Corpus.Directory, Name + ".vb");

    public static VbForm FromCorpus(string form)
    {
        string csharp = VbNames(File.ReadAllText(Path.Combine(Corpus.Directory, form + ".Designer.cs")));
        string main = File.ReadAllText(Path.Combine(Corpus.Directory, form + ".cs"));
        ClassDeclarationSyntax? mainClass = ((CompilationUnitSyntax)CSharpSyntaxTree.ParseText(main).GetRoot()).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .FirstOrDefault(c => c.Identifier.ValueText == form);
        string? baseType = mainClass?.BaseList?.Types[0].Type.ToString() switch
        {
            null => null,
            "Form" or "UserControl" or "Control" => "System.Windows.Forms." + mainClass!.BaseList!.Types[0].Type,
            string written => written,
        };
        return new VbForm(form, VbConvert.DesignerFile(csharp, baseType), VbConvert.CodeFile(csharp), DesignerCode.Parse(csharp).Namespace, csharp);
    }

    /// <summary>
    ///  The C# form with the names VB would give it: a field whose name is a member of the form's but for its case
    ///  (cancelButton beside the form's CancelButton) is one name in VB, the field hiding the member, so Visual Studio's
    ///  VB templates name it otherwise (Cancel_Button). Renamed here with a trailing underscore.
    /// </summary>
    private static string VbNames(string csharp)
    {
        HashSet<string> members = new(typeof(System.Windows.Forms.Form).GetMembers().Concat(typeof(System.Windows.Forms.UserControl).GetMembers()).Select(m => m.Name), StringComparer.OrdinalIgnoreCase);
        DesignerCodeEditor editor = new(csharp);
        foreach (string field in editor.Code.Fields.Select(f => f.Name).Where(members.Contains).ToList())
        {
            editor.RenameComponent(field, field + "_");
        }

        return editor.Text;
    }

    /// <summary>The C# form as VB has it (<see cref="VbNames"/>), for the loader.</summary>
    public DesignerSource CSharpSource() => Corpus.Source(Name) with { DesignerText = CSharpText };

    public VisualBasicDesign Project() => VisualBasicDesign.Parse(DesignerText, RootNamespace, [CodeText]);

    /// <summary>What the server gives the loader for this form: the shadow, the skeleton of its code file, the project's imports.</summary>
    public DesignerSource Source(VisualBasicDesign design) => new(design.Shadow, VisualBasicDesign.Skeleton(CodeText, design.ClassName, RootNamespace), DesignerPath)
    {
        GlobalUsings = ProjectImports,
        ProjectResources = Corpus.Source(Name).ProjectResources,
        ResxPath = File.Exists(Path.Combine(Corpus.Directory, Name + ".resx")) ? Path.Combine(Corpus.Directory, Name + ".resx") : null,
    };

    /// <summary>
    ///  The VB compiler's errors for the two files, compiled with the corpus's build (for its own controls) and
    ///  winforms-nt: what Visual Studio would report for them.
    /// </summary>
    public static IReadOnlyList<string> CompileErrors(IEnumerable<Assembly> project, params string[] files)
        => CompileErrors(project, "VbCheck", [.. ProjectImports, "Corpus"], files);

    /// <summary>The VB compiler's errors for <paramref name="files"/> as a project with that root namespace and those imports.</summary>
    public static IReadOnlyList<string> CompileErrors(IEnumerable<Assembly> project, string rootNamespace, IReadOnlyList<string> imports, string[] files)
    {
        IEnumerable<string> locations = AppDomain.CurrentDomain.GetAssemblies().Concat(project)
            .Where(a => !a.IsDynamic && a.Location.Length > 0 && File.Exists(a.Location))
            .Select(a => a.Location)
            .Concat(((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator))
            // The stock System.Drawing.Common comes with a test dependency; a winforms-nt project does not reference it
            // (System.Drawing.Managed has the same types).
            .Where(l => !Path.GetFileName(l).Equals("System.Drawing.Common.dll", StringComparison.OrdinalIgnoreCase))
            .GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First());
        VisualBasicCompilationOptions options = new VisualBasicCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            .WithRootNamespace(rootNamespace)
            .WithOptionStrict(OptionStrict.On)
            .WithGlobalImports(imports.Select(GlobalImport.Parse));
        VisualBasicCompilation compilation = VisualBasicCompilation.Create(rootNamespace + "Check",
            files.Select(f => VisualBasicSyntaxTree.ParseText(f)),
            locations.Select(l => MetadataReference.CreateFromFile(l)),
            options);
        ImmutableArray<Microsoft.CodeAnalysis.Diagnostic> diagnostics = compilation.GetDiagnostics();
        // The corpus is a C# project: its Properties.Resources and Properties.Settings are Friend in its build, where a
        // VB project's own (My.Resources, My.Settings) are in the same assembly as its forms. Not the form's error.
        return [.. diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .Where(d => !(d.Id == "BC30389" && d.GetMessage().Contains("'Corpus.Properties.", StringComparison.Ordinal)))
            .Select(d => d.ToString())];
    }

    /// <summary>
    ///  A loaded design as text, to compare two loads: each component with its type and the code of every value that
    ///  differs from its default, the events, and the diagnostics' codes.
    /// </summary>
    public static string Dump(LoadedDesign design)
    {
        List<string> lines = [];
        foreach (IComponent component in design.Container.Components.Cast<IComponent>().OrderBy(c => c.Site!.Name, StringComparer.Ordinal))
        {
            lines.Add($"{component.Site!.Name}: {component.GetType().FullName}");
            foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(component).Cast<PropertyDescriptor>().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                if (property.SerializationVisibility == DesignerSerializationVisibility.Hidden || property.Name is "Site" or "Container")
                {
                    continue;
                }

                string? code;
                try
                {
                    if (design.IsDefaultValue(component, property))
                    {
                        continue;
                    }

                    object? value = property.GetValue(component);
                    code = property.SerializationVisibility == DesignerSerializationVisibility.Content
                        ? value is System.Collections.ICollection collection ? $"({collection.Count} items)" : "(content)"
                        : design.ValueCode(component, property, value);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    code = "(throws " + e.GetType().Name + ")";
                }

                lines.Add($"  {property.Name} = {code}");
            }
        }

        lines.AddRange(design.Events.Select(e => $"event {e.Component}.{e.Event} -> {e.Handler}").Order(StringComparer.Ordinal));
        lines.AddRange(design.Diagnostics.Select(d => $"diagnostic {d.Code}").Order(StringComparer.Ordinal));
        return string.Join('\n', lines);
    }
}
