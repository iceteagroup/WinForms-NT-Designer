// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using WinFormsNT.Design;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Phase 6.3: the vendor's controls from a package (samples/ThirdPartyControl/PackageApp). Vendor.Gauges is packed into
///  a local feed with its design assembly in the package's design/2/net10.0/ folder (API level 2) and in
///  design/net10.0/ (for designers without level folders), neither copied to the application's output: the designer
///  finds it in the package. The test adds files that are no assemblies for the levels 1 and 9 and in design/
///: loading any of them would fail.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class PackageExtensibilityTests : FormServerTests, IDisposable
{
    private string _version = "";
    private readonly string _feed = Directory.CreateTempSubdirectory("designer-feed-").FullName;

    private protected override SampleProject CreateSample()
    {
        // A version of its own, so the NuGet cache never has an older build of the package.
        string version = _version = "1.0.0-t" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture);
        SampleProject sample = SampleProject.Copy("ThirdPartyControl", Path.Combine("PackageApp", "PackageApp.csproj"), typeof(WinFormsNT.Design.ComponentDesigner).Assembly.Location,
            _feed, new Dictionary<string, string> { ["VendorGaugesVersion"] = version });
        Run(sample, "build", Path.Combine("Vendor.Gauges.Design", "Vendor.Gauges.Design.csproj"), "-c", "Release");
        Run(sample, "pack", Path.Combine("Vendor.Gauges", "Vendor.Gauges.csproj"), "-c", "Release", "--no-build", "-o", _feed, $"-p:Version={version}");
        using (ZipArchive package = ZipFile.Open(Directory.EnumerateFiles(_feed, "Vendor.Gauges.*.nupkg").Single(), ZipArchiveMode.Update))
        {
            Assert.NotNull(package.GetEntry("design/2/net10.0/Vendor.Gauges.Design.dll"));
            Assert.NotNull(package.GetEntry("design/net10.0/Vendor.Gauges.Design.dll"));
            foreach (string folder in (string[])["design/1/net10.0", "design/9/net10.0", "design"])
            {
                using Stream entry = package.CreateEntry(folder + "/Vendor.Gauges.Design.dll").Open();
                entry.Write("not an assembly"u8);
            }
        }

        return sample;
    }

    [Fact]
    public async Task TheDesignAssembly_IsFoundInThePackage()
    {
        string output = Path.Combine(_sample.Directory, "PackageApp", "bin");
        Assert.Empty(Directory.EnumerateFiles(output, "Vendor.Gauges.Design.dll", SearchOption.AllDirectories));

        List<DesignAssemblyLocation> found = [];
        void OnFound(DesignAssemblyLocation location)
        {
            // Other test classes' servers run in this process: only this sample's package.
            if (location.AssemblyName == "Vendor.Gauges.Design" && location.Path is { } path && path.Contains(_version, StringComparison.OrdinalIgnoreCase))
            {
                lock (found)
                {
                    found.Add(location);
                }
            }
        }

        ComponentDesigners.DesignAssemblyFound += OnFound;
        try
        {
            await OpenAndUseTheDialAsync();
        }
        finally
        {
            ComponentDesigners.DesignAssemblyFound -= OnFound;
        }

        // Of design/1, design/2, design/9, design/net10.0 and design: the highest level not above the designer's (4:
        // the package has no design/3 or design/4, so design/2).
        // Every find says so (the project may be loaded more than once while the test runs: one find per load).
        Assert.Equal(4, DesignerApi.Level);
        Assert.NotEmpty(found);
        Assert.All(found, location =>
        {
            Assert.Equal("design/2/net10.0", location.Folder);
            Assert.Equal(2, location.Level);
            Assert.Equal([9], location.LevelsAbove);
            Assert.EndsWith(Path.Combine("design", "2", "net10.0", "Vendor.Gauges.Design.dll"), location.Path, StringComparison.Ordinal);
        });

        // The other layout of the same package, as a designer of level 1 with level folders would take it: level 1's
        // folder (the test's file that is no assembly). A designer without level folders reads design/net10.0/, which
        // holds the sample's real assembly, the same file as design/2/net10.0/.
        string chosen = found[0].Path!;
        string package = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(chosen)!, "..", "..", ".."));
        string lib = Path.Combine(package, "lib", "net10.0");
        Assert.Equal("design/1/net10.0", DesignFolders.Find([lib], "Vendor.Gauges.Design", 1).Folder);
        string plain = Path.Combine(package, "design", "net10.0", "Vendor.Gauges.Design.dll");
        Assert.Equal("Vendor.Gauges.Design", System.Reflection.AssemblyName.GetAssemblyName(plain).Name);
        Assert.Equal(File.ReadAllBytes(chosen), File.ReadAllBytes(plain));
    }

    private async Task OpenAndUseTheDialAsync()
    {
        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            // The dial's designer: no handles, a smart tag, its adorner; its smart tag writes the source.
            JsonElement[] glyphs = await SelectAsync(client, documentId, "dial1");
            Assert.DoesNotContain(glyphs, g => g.GetProperty("kind").GetString() == "grabHandle");
            Assert.Contains(glyphs, g => g.GetProperty("kind").GetString() == "smartTag");
            Assert.Contains(glyphs, g => g.GetProperty("kind").GetString() == "adorner");

            JsonElement[] items = [.. (await CallAsync(client, "action/list", new { documentId, componentId = "dial1" })).GetProperty("items").EnumerateArray()];
            await CallAsync(client, "action/invoke", new { documentId, componentId = "dial1", actionId = items[1].GetProperty("id").GetString(), value = 60 });
            Assert.Contains("this.dial1.Value = 60;", Text(documentId), StringComparison.Ordinal);

            // Its input adorners (API level 2) come from the package's design assembly too: the button under it sets 50.
            await CallAsync(client, "adorner/click", new { documentId, adornerId = "dial1:half" });
            Assert.Contains("this.dial1.Value = 50;", Text(documentId), StringComparison.Ordinal);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_feed, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static void Run(SampleProject sample, params string[] arguments)
    {
        CliResult result = DotNetCli.RunAsync(arguments, sample.Directory, TimeSpan.FromMinutes(5), CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(result.ExitCode == 0, $"dotnet {string.Join(' ', arguments)}:\n{result.Output}");
    }
}
