// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.DataSources.Tests;

/// <summary>What is changed in the user's files, and what is not: project files, App.config, passwords.</summary>
public sealed class ProjectFileTests
{
    private static readonly DatabaseConnection s_server = new() { Kind = DatabaseKind.SqlServer, Server = "db", Database = "Shop", User = "app", Password = "hunter2" };

    [Fact]
    public void AProjectFile_KeepsItsText_AndItsLineEndings()
    {
        const string Text = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n\t<!-- mine -->\r\n  <ItemGroup><PackageReference Include=\"Have.It\" Version=\"1.0.0\"/></ItemGroup>\r\n</Project>\r\n";
        using TestProject project = new(Text);
        PlannedFile file = Assert.Single(project.Target.Add([("have.it", "2.0.0"), ("Not.Yet", "3.0.0")], "data/a&b.db", userSecrets: false));
        Assert.Equal(Text.Replace("</Project>\r\n", """
              <ItemGroup>
                <PackageReference Include="Not.Yet" Version="3.0.0" />
              </ItemGroup>
              <ItemGroup>
                <None Update="data/a&amp;b.db" CopyToOutputDirectory="PreserveNewest" />
              </ItemGroup>
            </Project>

            """.ReplaceLineEndings("\r\n"), StringComparison.Ordinal), file.After);
        Assert.Empty(project.Target.Add([("Have.It", "2.0.0")], null, userSecrets: false));
    }

    [Fact]
    public void CentralPackageVersions_GoToTheirFile()
    {
        using TestProject project = new();
        project.Write("Directory.Packages.props", "<Project>\n  <PropertyGroup>\n    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>\n  </PropertyGroup>\n  <ItemGroup>\n    <PackageVersion Include=\"A\" Version=\"1.0.0\" />\n  </ItemGroup>\n</Project>\n");
        IReadOnlyList<PlannedFile> files = project.Target.Add([("A", "9.0.0"), ("B", "2.0.0")], null, userSecrets: false);
        Assert.Equal(["Shop.csproj", "Directory.Packages.props"], files.Select(f => Path.GetFileName(f.Path)));
        Assert.Contains("<PackageReference Include=\"A\" />\n    <PackageReference Include=\"B\" />", files[0].After, StringComparison.Ordinal);
        Assert.Contains("<PackageVersion Include=\"B\" Version=\"2.0.0\" />", files[1].After, StringComparison.Ordinal);
        Assert.DoesNotContain("9.0.0", files[1].After, StringComparison.Ordinal);
    }

    [Fact]
    public void APassword_IsOnlyInTheUserSecrets()
    {
        using TestProject project = new();
        TargetProject target = project.Target;
        ConnectionFiles files = new(target, s_server, "Shop");
        DataSourcePlan plan = new()
        {
            Name = "Shop", Sources = [], Secret = files.Secret,
            Files = [files.AppConfig(), PlannedFile.Write(Path.Combine(project.Directory, "ShopConnection.cs"), files.Class("Shop")), .. target.Add([], null, userSecrets: true)],
        };
        string secrets = Path.GetDirectoryName(UserSecrets.PathOf(target.UserSecretsId))!;
        try
        {
            plan.Write();
            Assert.DoesNotContain(Directory.EnumerateFiles(project.Directory), f => File.ReadAllText(f).Contains("hunter2", StringComparison.Ordinal));
            Assert.DoesNotContain("hunter2", plan.ToString(), StringComparison.Ordinal);
            Assert.Contains("connectionString=\"Data Source=db;Initial Catalog=Shop;User ID=app\"", project.Read("App.config"), StringComparison.Ordinal);

            // The project read again has the whole connection.
            Assert.Equal(new NamedConnection("Shop", s_server), Assert.Single(ProjectConnections.Read(project.Target)));
        }
        finally
        {
            Directory.Delete(secrets, recursive: true);
        }
    }

    [Fact]
    public void AppConfig_KeepsWhatItHas()
    {
        using TestProject project = new();
        project.Write("app.config", "<?xml version=\"1.0\"?>\n<configuration>\n  <!-- mine -->\n  <connectionStrings>\n    <add name=\"Other\" connectionString=\"x\" />\n  </connectionStrings>\n  <appSettings />\n</configuration>\n");
        PlannedFile file = new ConnectionFiles(project.Target, s_server, "Shop").AppConfig();
        Assert.Equal("app.config", Path.GetFileName(file.Path));
        Assert.Equal(file.Before!.Replace("  </connectionStrings>", "    <add name=\"Shop\" connectionString=\"Data Source=db;Initial Catalog=Shop;User ID=app\" providerName=\"Microsoft.Data.SqlClient\" />\n  </connectionStrings>", StringComparison.Ordinal), file.After);
    }

    [Fact]
    public void APlan_IsWrittenWholeOrNotAtAll()
    {
        using TestProject project = new();
        project.Write("a.cs", "before");
        project.Write("folder", "a file where a folder is needed");
        DataSourcePlan plan = new()
        {
            Name = "Shop", Sources = [],
            Files = [PlannedFile.Write(Path.Combine(project.Directory, "a.cs"), "after"), PlannedFile.Write(Path.Combine(project.Directory, "b.cs"), "new"), PlannedFile.Write(Path.Combine(project.Directory, "folder", "c.cs"), "new")],
        };
        Assert.Throws<DataSourceException>(plan.Write);
        Assert.Equal("before", project.Read("a.cs"));
        Assert.False(File.Exists(Path.Combine(project.Directory, "b.cs")));

        // A file saved by the user meanwhile is not overwritten.
        DataSourcePlan stale = plan with { Files = [plan.Files[0]] };
        project.Write("a.cs", "edited");
        Assert.Contains("changed while", Assert.Throws<DataSourceException>(stale.Write).Message, StringComparison.Ordinal);
        Assert.Equal("edited", project.Read("a.cs"));
    }

    [Theory]
    [InlineData("localhost:5433", "Host=localhost;Port=5433;Database=shop;Username=app")]
    [InlineData("::1", "Host=::1;Database=shop;Username=app")]
    [InlineData("[::1]:5433", "Host=::1;Port=5433;Database=shop;Username=app")]
    public void AServersPort_IsReadFromItsName(string server, string expected)
        => Assert.Equal(expected, (s_server with { Kind = DatabaseKind.PostgreSql, Server = server, Database = "shop" }).ForProject());
}
