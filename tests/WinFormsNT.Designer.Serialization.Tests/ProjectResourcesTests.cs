// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>the project's resource files as the image dialog lists them, and the class of a new one.</summary>
public sealed class ProjectResourcesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("designer-resources-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(string relative, string text = "")
    {
        string path = Path.Combine(_folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>The project of a file whose folder does not exist yet (Properties/Resources.resx in a project without Properties).</summary>
    [Fact]
    public void ProjectDirectory_PassesOverAFolderThatDoesNotExist()
    {
        Write("App.csproj");
        Assert.Equal(_folder, ProjectResources.ProjectDirectory(ProjectResources.DefaultPath(_folder)));
        Assert.Empty(ProjectResources.Files(_folder));
    }

    /// <summary>
    ///  Every .resx that is not a form's: the default file first, then by path; not a form's (beside its .cs) nor a
    ///  form's language file, nothing of bin, obj, a hidden folder or another project's folder.
    /// </summary>
    [Fact]
    public void Files_AreTheResxFilesThatAreNotAForms()
    {
        Write("App.csproj");
        string strings = Write("Strings.resx");
        string defaults = Write(Path.Combine("Properties", "Resources.resx"));
        string icons = Write(Path.Combine("Assets", "Icons.resx"));
        string italian = Write("Strings.it.resx");
        Write("Form1.cs");
        Write("Form1.resx");
        Write("Form1.it.resx");
        Write(Path.Combine("bin", "Debug", "Built.resx"));
        Write(Path.Combine("obj", "Generated.resx"));
        Write(Path.Combine(".vs", "Hidden.resx"));
        Write(Path.Combine("Other", "Other.csproj"));
        Write(Path.Combine("Other", "Theirs.resx"));

        Assert.Equal([defaults, icons, italian, strings], ProjectResources.Files(_folder));
    }

    [Fact]
    public void RootNamespace_IsTheProjectFilesOrItsNameAsAnIdentifier()
    {
        string project = Write("My App-2.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
        Assert.Equal("My_App_2", ProjectResources.RootNamespace(_folder));
        Assert.Equal("My_App_2.Resource1", ProjectResources.NewClassName(_folder, ProjectResources.FirstPath(_folder)));
        Assert.Equal("My_App_2.Assets.Icons", ProjectResources.NewClassName(_folder, Path.Combine(_folder, "Assets", "Icons.resx")));

        File.WriteAllText(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><RootNamespace>Acme.Desk</RootNamespace></PropertyGroup></Project>");
        Assert.Equal("Acme.Desk.Resource1", ProjectResources.NewClassName(_folder, ProjectResources.FirstPath(_folder)));
    }

    /// <summary>A new class is one the designer reads back and adds a property to, as it does to the default file's.</summary>
    [Fact]
    public void NewClass_IsAResourceClass_ThatTakesAProperty()
    {
        string text = ProjectResources.NewClass("Acme.Desk.Resource1", "\n");
        Assert.Equal("Acme.Desk.Resource1", ProjectResources.ClassName(text));
        Assert.Contains("new global::System.Resources.ResourceManager(\"Acme.Desk.Resource1\", typeof(Resource1).Assembly);", text, StringComparison.Ordinal);
        Assert.Empty(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(text).GetDiagnostics());

        string with = ProjectResources.AddImageProperty(text, "logo", "System.Drawing.Bitmap");
        Assert.Contains("internal static System.Drawing.Bitmap logo", with, StringComparison.Ordinal);
        Assert.Empty(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(with).GetDiagnostics());
        Assert.Equal(with, ProjectResources.AddImageProperty(with, "logo", "System.Drawing.Bitmap"));

        // Without a namespace (a project whose root namespace is empty is not written so, but the shape holds).
        Assert.Equal("Resource1", ProjectResources.ClassName(ProjectResources.NewClass("Resource1", "\n")));
    }
}
