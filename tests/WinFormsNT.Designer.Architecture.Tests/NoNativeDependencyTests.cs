// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection;
using System.Text.RegularExpressions;

namespace WinFormsNT.Designer.Architecture.Tests;

/// <summary>
///  The designer core never uses P/Invoke, Win32 or the stock Windows Desktop runtime.
///  System.Windows.Forms must be the winforms-nt assembly.
/// </summary>
public partial class NoNativeDependencyTests
{
    [GeneratedRegex(@"\[\s*(DllImport|LibraryImport)\b|\bstatic\s+extern\s|\bNativeLibrary\.|\bMarshal\.GetDelegateForFunctionPointer\b")]
    private static partial Regex NativeInterop();

    [GeneratedRegex(@"<\s*(UseWindowsForms|UseWPF)\s*>\s*true|Microsoft\.WindowsDesktop\.App|Microsoft\.NET\.Sdk\.WindowsDesktop", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsDesktop();

    [Fact]
    public void Sources_DoNotUseNativeInterop()
    {
        string[] offenders = [.. RepoFiles.Enumerate("src", "*.cs")
            .Where(f => NativeInterop().IsMatch(File.ReadAllText(f)))
            .Select(RepoFiles.Relative)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Projects_DoNotReferenceTheWindowsDesktopRuntime()
    {
        string[] projects = [.. RepoFiles.Enumerate("src", "*.csproj"), .. RepoFiles.Enumerate("tests", "*.csproj"),
            .. RepoFiles.Enumerate("samples", "*.csproj"), .. RepoFiles.Enumerate(".", "*.props"), .. RepoFiles.Enumerate(".", "*.targets")];
        string[] offenders = [.. projects
            .Where(f => WindowsDesktop().IsMatch(StripXmlComments(File.ReadAllText(f))))
            .Select(RepoFiles.Relative)];

        Assert.NotEmpty(projects);
        Assert.Empty(offenders);
    }

    [Fact]
    public void SystemWindowsForms_IsTheWinFormsNTAssembly()
    {
        // The headless platform only exists in winforms-nt; the stock System.Windows.Forms has no such type.
        Assembly swf = Assembly.Load("System.Windows.Forms");

        Assert.NotNull(swf.GetType("System.Windows.Forms.Platform.Headless.HeadlessPlatform"));
        Assert.Contains("winformsnt", swf.Location.Replace('\\', '/').ToLowerInvariant(), StringComparison.Ordinal);
    }

    [Fact]
    public void DesignerAssemblies_DoNotReferenceWpfOrWindowsOnlyAssemblies()
    {
        string[] forbidden = ["PresentationFramework", "PresentationCore", "WindowsBase", "System.Windows.Forms.Primitives", "Accessibility"];
        string[] designer = ["WinFormsNT.Designer.Protocol", "WinFormsNT.Designer.Core", "WinFormsNT.Designer.Serialization",
            "WinFormsNT.Designer.ProjectSystem", "WinFormsNT.Designer.DataSources", "WinFormsNT.Designer.Extensibility", "WinFormsNT.Designer.Designers", "winforms-nt-designer"];

        foreach (string name in designer)
        {
            AssemblyName[] references = Assembly.Load(name).GetReferencedAssemblies();
            Assert.DoesNotContain(references, r => forbidden.Contains(r.Name, StringComparer.OrdinalIgnoreCase));
        }
    }

    private static string StripXmlComments(string xml) => Regex.Replace(xml, "<!--.*?-->", "", RegexOptions.Singleline);
}
