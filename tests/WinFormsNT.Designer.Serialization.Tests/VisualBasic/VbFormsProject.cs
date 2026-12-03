// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Serialization.VisualBasic;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Serialization.Tests.VisualBasic;

/// <summary>
///  samples/VbForms, built once (proving every form is valid VB against winforms-nt) and loaded the way the designer
///  loads a project: its build, its Import items and its root namespace.
/// </summary>
public sealed class VbFormsProject : IAsyncLifetime
{
    private ProjectLoadContext? _context;

    public static string Directory { get; } = Path.Combine(SampleProject.RepoRoot, "samples", "VbForms");

    public IReadOnlyList<Assembly> Assemblies => _context?.Assemblies.ToList() ?? throw new InvalidOperationException("VbForms is not loaded.");

    public ProjectOutputs Outputs => _context?.Outputs ?? throw new InvalidOperationException("VbForms is not loaded.");

    public async Task InitializeAsync()
    {
        BuildOutcome outcome = await new ProjectBuilder(Path.Combine(Directory, "VbForms.vbproj")).BuildAsync();
        Assert.True(outcome.Succeeded, "samples/VbForms does not build:\n" + string.Join('\n', outcome.Diagnostics.Select(d => $"{d.Path}({d.Line}): {d.Code} {d.Message}")));
        _context = ProjectLoadContext.Create(1, outcome.Outputs!, System.IO.Directory.CreateTempSubdirectory("designer-vbforms-").FullName);
    }

    public Task DisposeAsync()
    {
        _context?.Unload();
        _context = null;
        return Task.CompletedTask;
    }

    /// <summary>A form of the sample as the server opens it: its files, its projection with the code file's Handles.</summary>
    public (string Designer, string Code, VisualBasicDesign Design) Form(string form)
    {
        string designer = File.ReadAllText(Path.Combine(Directory, form + ".Designer.vb"));
        string code = File.ReadAllText(Path.Combine(Directory, form + ".vb"));
        return (designer, code, VisualBasicDesign.Parse(designer, Outputs.RootNamespace, [code]));
    }

    /// <summary>What the loader reads for a VB form (as the server's DesignerFile gives it).</summary>
    public DesignerSource Source(string form, VisualBasicDesign design, string code)
    {
        string resx = Path.Combine(Directory, form + ".resx");
        return new DesignerSource(design.Shadow, VisualBasicDesign.Skeleton(code, design.ClassName, Outputs.RootNamespace), Path.Combine(Directory, form + ".Designer.vb"), File.Exists(resx) ? resx : null)
        {
            GlobalUsings = Outputs.GlobalUsings,
        }.WithLanguage(null);
    }

    public Task LoadAsync(DesignerSource source, Action<LoadedDesign> check) => Corpus.Ui.InvokeAsync(() =>
    {
        LoadedDesign design = DesignerLoader.Load(source, Assemblies);
        try
        {
            check(design);
        }
        finally
        {
            design.Container.Dispose();
        }
    });

    /// <summary>The VB compiler's errors for the project with <paramref name="replaced"/> files (by name) in place of its own.</summary>
    public IReadOnlyList<string> CompileErrors(IReadOnlyDictionary<string, string> replaced)
    {
        List<string> files = [];
        foreach (string path in System.IO.Directory.EnumerateFiles(Directory, "*.vb"))
        {
            files.Add(replaced.TryGetValue(Path.GetFileName(path), out string? text) ? text : File.ReadAllText(path));
        }

        return VbForm.CompileErrors([.. Assemblies.Where(a => a.GetName().Name != "VbForms")], "VbForms", Outputs.GlobalUsings, [.. files]);
    }
}

[CollectionDefinition(Name)]
public sealed class VbFormsCollection : ICollectionFixture<VbFormsProject>
{
    public const string Name = "VbForms";
}
