// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Hosting;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Which folder of a package a design assembly is taken from, on generated
///  package layouts: <c>design/&lt;level&gt;/[&lt;tfm&gt;/]</c> for the highest API level not above the designer's, then
///  <c>design/&lt;tfm&gt;/</c> and <c>design/</c> as before. The files are stand-ins: only where they are matters.
/// </summary>
public sealed class DesignFolderTests : IDisposable
{
    private const string Name = "Vendor.Gauges.Design";
    private readonly string _root = Directory.CreateTempSubdirectory("designer-folders-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>A package folder with lib/net10.0/Vendor.Gauges.dll and a stand-in design assembly in each of <paramref name="folders"/>.</summary>
    private string Package(params string[] folders)
    {
        string package = Path.Combine(_root, Path.GetRandomFileName());
        Touch(Path.Combine(package, "lib", "net10.0", "Vendor.Gauges.dll"));
        foreach (string folder in folders)
        {
            Touch(Path.Combine(package, folder.Replace('/', Path.DirectorySeparatorChar), Name + ".dll"));
        }

        return Path.Combine(package, "lib", "net10.0");
    }

    private static void Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
    }

    private static DesignAssemblyLocation Find(string lib, int level = 2) => DesignFolders.Find([lib], Name, level);

    private static void AssertFolder(string expected, int? level, DesignAssemblyLocation location, string? lib)
    {
        Assert.Equal(expected, location.Folder);
        Assert.Equal(level, location.Level);
        if (lib is null)
        {
            return;
        }

        string package = Path.GetFullPath(Path.Combine(lib, "..", ".."));
        Assert.Equal(Path.Combine(package, expected.Replace('/', Path.DirectorySeparatorChar), Name + ".dll"), location.Path);
        Assert.True(File.Exists(location.Path));
    }

    [Fact]
    public void SeveralLevels_TheHighestNotAboveTheDesigners()
    {
        string lib = Package("design/1", "design/2", "design/9");
        DesignAssemblyLocation location = Find(lib);
        AssertFolder("design/2", 2, location, lib);
        Assert.Equal([9], location.LevelsAbove);

        // The same package in an older and in a newer designer.
        AssertFolder("design/1", 1, Find(lib, level: 1), lib);
        Assert.Equal([9, 2], Find(lib, level: 1).LevelsAbove);
        AssertFolder("design/2", 2, Find(lib, level: 8), lib);
        AssertFolder("design/9", 9, Find(lib, level: 9), lib);
        AssertFolder("design/9", 9, Find(lib, level: 12), lib);
        Assert.Empty(Find(lib, level: 12).LevelsAbove);
    }

    [Fact]
    public void Levels_AreComparedAsNumbers()
    {
        // As text "10" sorts before "9" and "2".
        string lib = Package("design/2", "design/9", "design/10");
        AssertFolder("design/10", 10, Find(lib, level: 10), lib);
        AssertFolder("design/9", 9, Find(lib, level: 9), lib);
        AssertFolder("design/2", 2, Find(lib, level: 3), lib);
    }

    [Fact]
    public void ALevel_MayHoldTheTargetFramework_WhichComesFirst()
    {
        string lib = Package("design/2/net10.0", "design/2", "design/1/net10.0");
        AssertFolder("design/2/net10.0", 2, Find(lib), lib);

        // Another framework's folder is not this one's: the level's own folder is taken.
        lib = Package("design/2/net9.0", "design/2");
        AssertFolder("design/2", 2, Find(lib), lib);
    }

    [Fact]
    public void ALevelWithoutTheAssembly_IsPassedOver()
    {
        // design/2 exists and holds something else: the assembly of level 1 is the highest there is.
        string lib = Package("design/1");
        Touch(Path.Combine(lib, "..", "..", "design", "2", "Other.Design.dll"));
        DesignAssemblyLocation location = Find(lib);
        AssertFolder("design/1", 1, location, lib);
        Assert.Empty(location.LevelsAbove);
    }

    [Fact]
    public void ALevelFolder_ComesBeforeTheFoldersWithoutOne()
    {
        string lib = Package("design/1", "design/net10.0", "design");
        AssertFolder("design/1", 1, Find(lib), lib);
    }

    [Fact]
    public void NoneMatching_FallsBackToTheFrameworkFolder()
    {
        // Every level is above the designer's: the folders without a level, as before, the framework's first.
        string lib = Package("design/3", "design/9", "design/net10.0", "design");
        DesignAssemblyLocation location = Find(lib);
        AssertFolder("design/net10.0", null, location, lib);
        Assert.Equal([9, 3], location.LevelsAbove);

        lib = Package("design/3", "design");
        AssertFolder("design", null, Find(lib), lib);
    }

    [Fact]
    public void NoneMatching_AndNoFallback_IsNoDesignAssembly()
    {
        string lib = Package("design/3/net10.0", "design/9");
        DesignAssemblyLocation location = Find(lib);
        Assert.Null(location.Path);
        Assert.Null(location.Folder);
        Assert.Equal([9, 3], location.LevelsAbove);
    }

    [Fact]
    public void WithoutLevels_AsBefore()
    {
        string lib = Package("design/net10.0", "design");
        AssertFolder("design/net10.0", null, Find(lib), lib);
        Assert.Empty(Find(lib).LevelsAbove);

        lib = Package("design");
        AssertFolder("design", null, Find(lib), lib);

        lib = Package();
        Assert.Null(Find(lib).Path);
        Assert.Empty(Find(lib).LevelsAbove);
    }

    [Fact]
    public void FoldersThatAreNoLevel_AreNotOne()
    {
        // A level is an integer from 1, written plainly: none of these is, and none is a framework's folder here.
        string lib = Package("design/02", "design/0", "design/2.0", "design/v2", "design/+2", "design/-1", "design/2x");
        Assert.Null(Find(lib).Path);
        Assert.Empty(Find(lib).LevelsAbove);

        // A number no integer holds is no level either (not an error, and not a level above).
        lib = Package("design/99999999999", "design/4294967298", "design/1");
        DesignAssemblyLocation location = Find(lib, level: int.MaxValue);
        AssertFolder("design/1", 1, location, lib);
        Assert.Empty(location.LevelsAbove);
        AssertFolder("design/2147483647", int.MaxValue, Find(Package("design/2147483647"), level: int.MaxValue), lib: null);
    }

    [Fact]
    public void TheVersionedAndThePlainLayout_BothResolve()
    {
        // What a vendor packs for old and new designers (docs/EXTENDING.md, "Packing"): a designer with level folders
        // takes its level's; one of a level the package has no folder for, and every designer before level folders
        // (which reads only these two), the plain ones.
        string lib = Package("design/2/net10.0", "design/net10.0");
        AssertFolder("design/2/net10.0", 2, Find(lib, level: 2), lib);
        AssertFolder("design/2/net10.0", 2, Find(lib, level: 3), lib);
        AssertFolder("design/net10.0", null, Find(lib, level: 1), lib);
        Assert.Equal([2], Find(lib, level: 1).LevelsAbove);
    }

    [Fact]
    public void AFind_IsSaidOncePerLoadContext()
    {
        string lib = Package("design/2", "design/9");
        DesignAssemblyLocation found = Find(lib);
        DesignAssemblyLocation none = Find(Package("design/9"));
        DesignAssemblyLocation nothing = Find(Package());
        System.Runtime.Loader.AssemblyLoadContext first = new("first", isCollectible: true);
        System.Runtime.Loader.AssemblyLoadContext second = new("second", isCollectible: true);

        // A file that cannot be loaded is found again with every component; none usable likewise: said once.
        Assert.True(ComponentDesigners.FirstInContext(first, found, lib));
        Assert.False(ComponentDesigners.FirstInContext(first, found, lib));
        Assert.True(ComponentDesigners.FirstInContext(first, none, "place"));
        Assert.False(ComponentDesigners.FirstInContext(first, none, "place"));
        Assert.True(ComponentDesigners.FirstInContext(first, none, "another place"));

        // No design assembly and no level passed over is nothing to say.
        Assert.False(ComponentDesigners.FirstInContext(first, nothing, "place"));

        // The project loaded again (a build): said again.
        Assert.True(ComponentDesigners.FirstInContext(second, found, lib));
        Assert.True(ComponentDesigners.FirstInContext(second, none, "place"));
        Assert.False(ComponentDesigners.FirstInContext(second, none, "place"));

        // From several threads at once: one of them is the first.
        DesignAssemblyLocation raced = Find(Package("design/1"));
        int firsts = 0;
        Parallel.For(0, 64, _ =>
        {
            if (ComponentDesigners.FirstInContext(first, raced, "place"))
            {
                Interlocked.Increment(ref firsts);
            }
        });
        Assert.Equal(1, firsts);
    }

    [Fact]
    public void NextToTheRuntimeAssembly_ComesFirst()
    {
        string lib = Package("design/2", "design");
        Touch(Path.Combine(lib, Name + ".dll"));
        DesignAssemblyLocation location = Find(lib);
        Assert.Equal(".", location.Folder);
        Assert.Null(location.Level);
        Assert.Equal(Path.Combine(lib, Name + ".dll"), location.Path);
    }

    [Fact]
    public void TheOutputFolder_ThenThePackage()
    {
        // A project's output holds a copy of lib/ only (no design assembly): the package's folder is looked at next.
        string output = Path.Combine(_root, "bin", "Release", "net10.0");
        Directory.CreateDirectory(output);
        string lib = Package("design/2/net10.0");
        DesignAssemblyLocation location = DesignFolders.Find([output, lib], Name, 2);
        AssertFolder("design/2/net10.0", 2, location, lib);

        // A folder that is no package's lib/<tfm>/ has no design folder.
        Touch(Path.Combine(_root, "bin", "Release", "design", Name + ".dll"));
        Assert.Null(DesignFolders.Find([output], Name, 2).Path);
    }

    [Fact]
    public void TheLog_NamesTheFolder()
    {
        string lib = Package("design/1", "design/2", "design/9");
        ListLogger logger = new();
        DesignerServer.LogDesignAssembly(logger, Find(lib));
        (LogLevel level, string message) = Assert.Single(logger.Messages);
        Assert.Equal(LogLevel.Information, level);
        Assert.Contains("Vendor.Gauges.Design", message, StringComparison.Ordinal);
        Assert.Contains("folder design/2 (API level 2)", message, StringComparison.Ordinal);
        Assert.Contains("passed over: design/9", message, StringComparison.Ordinal);

        logger.Messages.Clear();
        lib = Package("design/net10.0");
        DesignerServer.LogDesignAssembly(logger, Find(lib));
        Assert.Contains("folder design/net10.0 of", Assert.Single(logger.Messages).Message, StringComparison.Ordinal);
        Assert.DoesNotContain("API level", logger.Messages[0].Message, StringComparison.Ordinal);

        // None usable: a warning that says which levels there are.
        logger.Messages.Clear();
        lib = Package("design/9");
        DesignerServer.LogDesignAssembly(logger, Find(lib));
        (level, message) = Assert.Single(logger.Messages);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains($"passed over: design/9, above this designer's API level {WinFormsNT.Design.DesignerApi.Level}", message, StringComparison.Ordinal);
    }

    private sealed class ListLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add((logLevel, formatter(state, exception)));
    }
}
