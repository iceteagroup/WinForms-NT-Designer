// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>
///  samples/Corpus, built once (proving every form is valid C#) and loaded the way the designer loads a project, so that
///  the corpus's own types (its Badge control) resolve.
/// </summary>
public sealed class Corpus : IAsyncLifetime
{
    private ProjectLoadContext? _context;

    public static string Directory { get; } = Path.Combine(SampleProject.RepoRoot, "samples", "Corpus");

    /// <summary>The forms of the corpus: the names of its *.Designer.cs files.</summary>
    public static IReadOnlyList<string> Forms { get; } =
    [
        .. System.IO.Directory.EnumerateFiles(Directory, "*.Designer.cs")
            .Select(f => Path.GetFileName(f)[..^".Designer.cs".Length])
            .Order(StringComparer.Ordinal),
    ];

    public static TheoryData<string> FormData() => [.. Forms];

    public IReadOnlyList<Assembly> Assemblies => _context?.Assemblies.ToList() ?? throw new InvalidOperationException("The corpus is not loaded.");

    public static UiThread Ui => UiThread.Current;

    public static DesignerSource Source(string form) => DesignerSource.FromFiles(Path.Combine(Directory, form + ".Designer.cs"));

    public async Task InitializeAsync()
    {
        BuildOutcome outcome = await new ProjectBuilder(Path.Combine(Directory, "Corpus.csproj")).BuildAsync();
        Assert.True(outcome.Succeeded, "samples/Corpus does not build:\n" + string.Join('\n', outcome.Diagnostics.Select(d => $"{d.Path}({d.Line}): {d.Code} {d.Message}")));
        _context = ProjectLoadContext.Create(1, outcome.Outputs!, System.IO.Directory.CreateTempSubdirectory("designer-corpus-").FullName);
    }

    public Task DisposeAsync()
    {
        string? shadow = _context?.ShadowDirectory;
        _context?.Unload();
        _context = null;
        if (shadow is not null)
        {
            try
            {
                System.IO.Directory.Delete(shadow, recursive: true);
            }
            catch (IOException)
            {
                // Still mapped until the context is collected; the temporary folder is left behind.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>Loads <paramref name="source"/> on the UI thread, runs <paramref name="check"/> there, then disposes the design.</summary>
    public Task LoadAsync(DesignerSource source, Action<LoadedDesign> check) => Ui.InvokeAsync(() =>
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
}

[CollectionDefinition(Name)]
public sealed class CorpusCollection : ICollectionFixture<Corpus>
{
    public const string Name = "Corpus";
}
