// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  A form with controls of a reference that is not copied to the output (<c>Private</c> false, "Copy Local" off): they
///  are on the design surface like any other.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class UncopiedReferenceTests : FormServerTests
{
    private protected override SampleProject CreateSample()
    {
        SampleProject sample = SampleProject.Copy("ThirdPartyControl", Path.Combine("App", "App.csproj"), typeof(WinFormsNT.Design.ComponentDesigner).Assembly.Location);
        string project = File.ReadAllText(sample.ProjectPath);
        const string Reference = "Vendor.Gauges.csproj\"";
        Assert.Contains(Reference, project, StringComparison.Ordinal);
        File.WriteAllText(sample.ProjectPath, project.Replace(Reference, Reference + " Private=\"false\"", StringComparison.Ordinal));
        return sample;
    }

    [Fact]
    public async Task TheControls_AreOnTheForm()
    {
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_sample.Directory, "App", "bin"), "Vendor.Gauges.dll", SearchOption.AllDirectories));

        (TestClient client, int documentId, _) = await OpenAsync("GaugesForm");
        await using (client)
        {
            object? dial = await Find(_server.Documents.Find(documentId)!.File!, "dial1");
            Assert.Equal("Vendor.Gauges.Dial", dial?.GetType().FullName);
        }
    }
}
