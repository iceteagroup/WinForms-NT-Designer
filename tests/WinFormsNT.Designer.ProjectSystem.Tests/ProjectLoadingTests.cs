// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.ProjectSystem.Tests;

/// <summary>Builds of a real user-style project, loading in collectible contexts, and unloading.</summary>
public sealed class ProjectLoadingTests : IDisposable
{
    private readonly SampleProject _sample = SampleProject.CopyCustomControls();
    private readonly string _shadow = Directory.CreateTempSubdirectory("designer-shadow-").FullName;

    public void Dispose()
    {
        _sample.Dispose();
        try
        {
            Directory.Delete(_shadow, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task Build_ProducesTheOutputs()
    {
        BuildOutcome outcome = await new ProjectBuilder(_sample.ProjectPath).BuildAsync();

        Assert.True(outcome.Succeeded, string.Join("\n", outcome.Diagnostics.Select(d => d.Message)));
        ProjectOutputs outputs = outcome.Outputs!;
        Assert.Equal("CustomControls", outputs.AssemblyName);
        Assert.True(File.Exists(outputs.TargetPath), outputs.TargetPath);
        Assert.True(File.Exists(outputs.DepsFile), outputs.DepsFile);
        Assert.True(Directory.Exists(outputs.NuGetPackageRoot), outputs.NuGetPackageRoot);
    }

    [Fact]
    public async Task BrokenBuild_ReportsTheCompilerError_WithItsLocation()
    {
        _sample.BreakBuild();

        BuildOutcome outcome = await new ProjectBuilder(_sample.ProjectPath).BuildAsync();

        Assert.False(outcome.Succeeded);
        Assert.Null(outcome.Outputs);
        Diagnostic error = Assert.Single(outcome.Diagnostics, d => d.Code == "CS0103");
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.EndsWith("Broken.cs", error.Path, StringComparison.Ordinal);
        Assert.Equal(5, error.Line);
    }

    [Fact]
    public async Task LoadContext_SharesWinFormsNT_AndLoadsTheProjectFromItsShadowCopy()
    {
        ProjectOutputs outputs = (await new ProjectBuilder(_sample.ProjectPath).BuildAsync()).Outputs!;

        ProjectLoadContext context = ProjectLoadContext.Create(1, outputs, _shadow);
        try
        {
            Type gauge = context.ExportedTypes().Single(t => t.FullName == "CustomControls.Gauge");

            // One System.Windows.Forms in the process: the project's Control is the server's Control.
            Assert.Same(typeof(Control), gauge.BaseType);
            Assert.True(context.IsCollectible);
            Assert.StartsWith(context.ShadowDirectory, context.MainAssembly.Location, StringComparison.Ordinal);
            Assert.NotEqual(outputs.TargetPath, context.MainAssembly.Location);
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>
    ///  A reference with "Copy Local" off (Private false) is in neither the output nor a package: a control derived from
    ///  one of its types still loads, from a copy, so the referenced file is not locked.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReferenceThatIsNotCopied_Loads(bool projectReference)
    {
        using SampleProject vendor = SampleProject.Copy("ThirdPartyControl", Path.Combine("App", "App.csproj"));
        // Without the vendor's design assembly, which needs the designer's API.
        string project = string.Join('\n', (await File.ReadAllLinesAsync(vendor.ProjectPath)).Where(l => !l.Contains("Vendor.Gauges.Design.csproj", StringComparison.Ordinal)));
        const string Reference = "<ProjectReference Include=\"../Vendor.Gauges/Vendor.Gauges.csproj\" />";
        Assert.Contains(Reference, project, StringComparison.Ordinal);
        string gauges = Path.Combine(vendor.Directory, "Vendor.Gauges", "bin", "Debug", "net10.0", "Vendor.Gauges.dll");
        await File.WriteAllTextAsync(vendor.ProjectPath, project.Replace(Reference, projectReference
            ? "<ProjectReference Include=\"../Vendor.Gauges/Vendor.Gauges.csproj\" Private=\"false\" />"
            : $"<Reference Include=\"Vendor.Gauges\"><HintPath>{gauges}</HintPath><Private>false</Private></Reference>", StringComparison.Ordinal));
        if (!projectReference)
        {
            BuildOutcome library = await new ProjectBuilder(Path.Combine(vendor.Directory, "Vendor.Gauges", "Vendor.Gauges.csproj")).BuildAsync();
            Assert.True(library.Succeeded, string.Join("\n", library.Diagnostics.Select(d => d.Message)));
        }

        BuildOutcome outcome = await new ProjectBuilder(vendor.ProjectPath).BuildAsync();
        Assert.True(outcome.Succeeded, string.Join("\n", outcome.Diagnostics.Select(d => d.Message)));
        ProjectOutputs outputs = outcome.Outputs!;
        Assert.False(File.Exists(Path.Combine(outputs.TargetDirectory, "Vendor.Gauges.dll")));

        ProjectLoadContext context = ProjectLoadContext.Create(1, outputs, _shadow);
        try
        {
            System.Reflection.Assembly? loaded = context.DesignAssemblies().SingleOrDefault(a => a.GetName().Name == "Vendor.Gauges");
            Assert.NotNull(loaded);
            Assert.Same(typeof(Control), loaded.GetType("Vendor.Gauges.Dial", throwOnError: true)!.BaseType);
            Assert.StartsWith(context.ShadowDirectory, loaded.Location, StringComparison.Ordinal);
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>A project that is not restored has no resolved references, but its other outputs are still read.</summary>
    [Fact]
    public async Task Evaluate_WithoutARestore_StillGivesTheOutputs()
    {
        ProjectOutputs outputs = await new ProjectBuilder(_sample.ProjectPath).EvaluateAsync();

        Assert.Equal("CustomControls", outputs.AssemblyName);
        Assert.NotEmpty(outputs.CompileItems);
        Assert.Empty(outputs.UncopiedReferences);
    }

    [Fact]
    public async Task OldGeneration_Unloads_AfterItsControlsWereRendered()
    {
        ProjectOutputs outputs = (await new ProjectBuilder(_sample.ProjectPath).BuildAsync()).Outputs!;

        WeakReference context = await RenderAndUnloadAsync(outputs, _shadow);

        for (int i = 0; i < 20 && context.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await UiThread.Current.InvokeAsync(UiThread.DoEvents);
        }

        Assert.False(context.IsAlive, "The project's load context is still referenced after Unload.");
    }

    /// <summary>Loads a generation, shows its Gauge in a form on the UI thread, renders, closes, and unloads.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> RenderAndUnloadAsync(ProjectOutputs outputs, string shadow)
    {
        ProjectLoadContext context = ProjectLoadContext.Create(1, outputs, shadow);
        UiThread ui = UiThread.Current;
        Color fill = await ui.InvokeAsync(() => RenderGauge(context));
        Assert.Equal(Color.FromArgb(0x00, 0x7A, 0xCC).ToArgb(), fill.ToArgb());
        WeakReference weak = new(context);
        context.Unload();
        return weak;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Color RenderGauge(ProjectLoadContext context)
    {
        Type type = context.ExportedTypes().Single(t => t.FullName == "CustomControls.Gauge");
        using Form form = new() { ClientSize = new Size(300, 100) };
        Control gauge = (Control)Activator.CreateInstance(type)!;
        gauge.Bounds = new Rectangle(10, 10, 240, 48);
        form.Controls.Add(gauge);
        using Bitmap bitmap = new(300, 100);
        form.CreateControl();
        gauge.DrawToBitmap(bitmap, new Rectangle(0, 0, 240, 48));
        Color fill = bitmap.GetPixel(5, 5);
        form.Close();
        return fill;
    }

    [Fact]
    public async Task OutputWatcher_ReportsARebuild_OnceItSettles_ButNotAnAcknowledgedOne()
    {
        ProjectOutputs outputs = (await new ProjectBuilder(_sample.ProjectPath).BuildAsync()).Outputs!;
        using OutputWatcher watcher = new(outputs.TargetPath, TimeSpan.FromMilliseconds(300));
        int rebuilt = 0;
        watcher.Rebuilt += () => Interlocked.Increment(ref rebuilt);

        File.SetLastWriteTimeUtc(outputs.TargetPath, DateTime.UtcNow.AddSeconds(5));
        await WaitUntil(() => Volatile.Read(ref rebuilt) == 1);

        File.SetLastWriteTimeUtc(outputs.TargetPath, DateTime.UtcNow.AddSeconds(10));
        watcher.Acknowledge();
        await Task.Delay(1000);

        Assert.Equal(1, Volatile.Read(ref rebuilt));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(100);
        }

        Assert.True(condition());
    }
}
