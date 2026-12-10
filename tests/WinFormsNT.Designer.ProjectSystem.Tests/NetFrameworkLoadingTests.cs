// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Runtime.Loader;
using System.Windows.Forms;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.ProjectSystem.Tests;

/// <summary>
///  A .NET Framework 4.8 project (samples/NetFrameworkControls, on the WinForms-NT package's lib/net48) built and
///  loaded by the designer, which runs on .NET 10: winforms-nt, System.Drawing.Managed and the framework resolve to the
///  server's, package assemblies to their .NET builds.
/// </summary>
public sealed class NetFrameworkLoadingTests : IDisposable
{
    private readonly SampleProject _sample = SampleProject.Copy("NetFrameworkControls");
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
    public async Task Build_ReadsANetFrameworkProject()
    {
        BuildOutcome outcome = await new ProjectBuilder(_sample.ProjectPath).BuildAsync();

        Assert.True(outcome.Succeeded, string.Join("\n", outcome.Diagnostics.Select(d => d.Message)));
        ProjectOutputs outputs = outcome.Outputs!;
        Assert.True(outputs.IsNetFramework, outputs.TargetFrameworkIdentifier);
        Assert.Contains($"{Path.DirectorySeparatorChar}net48{Path.DirectorySeparatorChar}", outputs.TargetPath, StringComparison.Ordinal);
        Assert.True(File.Exists(outputs.ProjectAssetsFile), outputs.ProjectAssetsFile);
        Assert.False(File.Exists(outputs.DepsFile), outputs.DepsFile);
    }

    [Fact]
    public async Task LoadContext_LoadsANetFrameworkBuild_OnTheServersWinFormsNT()
    {
        ProjectOutputs outputs = (await new ProjectBuilder(_sample.ProjectPath).BuildAsync()).Outputs!;

        ProjectLoadContext context = ProjectLoadContext.Create(1, outputs, _shadow);
        try
        {
            Type dial = context.ExportedTypes().Single(t => t.FullName == "NetFrameworkControls.Dial");
            Type form = context.ExportedTypes().Single(t => t.FullName == "NetFrameworkControls.DialForm");

            // System.Windows.Forms 10.0.0.0 (the net48 build's reference) is the server's winforms-nt.
            Assert.Same(typeof(Control), dial.BaseType);
            Assert.Same(typeof(Form), form.BaseType);
            Assert.Same(typeof(Control).Assembly, context.LoadFromAssemblyName(new("System.Windows.Forms, Version=10.0.0.0")));

            // mscorlib and System.Drawing 4.0.0.0 are .NET's facades: the control's Color is .NET's.
            Assert.Same(typeof(System.Drawing.Color), dial.GetProperty("ArcColor")!.PropertyType);

            // Microsoft.Bcl.AsyncInterfaces is the package's .NET build, which forwards IAsyncDisposable to .NET's.
            Assert.True(typeof(IAsyncDisposable).IsAssignableFrom(dial));
            string asyncInterfaces = context.PackageAsset("Microsoft.Bcl.AsyncInterfaces")!;
            Assert.DoesNotContain($"{Path.DirectorySeparatorChar}net462{Path.DirectorySeparatorChar}", asyncInterfaces, StringComparison.Ordinal);
            Assert.Equal(new AssemblyOrigin("package", "Microsoft.Bcl.AsyncInterfaces", "10.0.0"), context.Origin("Microsoft.Bcl.AsyncInterfaces"));

            // The control works: created, sized and painted by the server's winforms-nt.
            using Control instance = (Control)Activator.CreateInstance(dial)!;
            Assert.Equal(40, dial.GetProperty("Value")!.GetValue(instance));
            using System.Drawing.Bitmap bitmap = new(96, 96);
            instance.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, 96, 96));

            Assert.Same(context, AssemblyLoadContext.GetLoadContext(dial.Assembly));
            Assert.StartsWith(context.ShadowDirectory, context.MainAssembly.Location, StringComparison.Ordinal);
        }
        finally
        {
            context.Unload();
        }
    }

    [Theory]
    [InlineData(new[] { "lib/net462/A.dll", "lib/netstandard2.0/A.dll", "lib/netstandard2.1/A.dll" }, "lib/netstandard2.1/")]
    [InlineData(new[] { "lib/net462/A.dll", "lib/net8.0/A.dll", "lib/net10.0/A.dll", "lib/netstandard2.0/A.dll" }, "lib/net10.0/")]
    [InlineData(new[] { "lib/net462/A.dll", "lib/netcoreapp2.1/_._", "lib/netstandard2.0/A.dll", "lib/netstandard2.1/_._" }, null)]
    [InlineData(new[] { "lib/net462/A.dll", "lib/net47/A.dll" }, null)]
    [InlineData(new[] { "lib/net99.0/A.dll", "lib/net9.0/A.dll" }, "lib/net9.0/")]
    [InlineData(new[] { "ref/net8.0/A.dll", "lib/netstandard2.0/A.dll" }, "lib/netstandard2.0/")]
    public void DotNetLibFolder_TakesThePackagesBestDotNetBuild(string[] files, string? expected)
        => Assert.Equal(expected, ProjectLoadContext.DotNetLibFolder(files));
}
