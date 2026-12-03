// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.ProjectSystem.Tests;

/// <summary>a cancelled <c>dotnet</c> command is told from one that ran out of time, and progress names projects only.</summary>
public class DotNetCliTests
{
    [Fact]
    public async Task ACancelledCommand_ThrowsOperationCanceled_WithTheCallersToken()
    {
        using CancellationTokenSource cancel = new();
        Task<CliResult> run = DotNetCli.RunAsync(["--info"], Path.GetTempPath(), TimeSpan.FromMinutes(5), cancel.Token);
        cancel.Cancel();

        OperationCanceledException ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(cancel.Token, ex.CancellationToken);
    }

    [Fact]
    public async Task ATokenCancelledBefore_StartsNothing()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DotNetCli.RunAsync(["--info"], Path.GetTempPath(), TimeSpan.FromMinutes(5), new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task ACommandOutOfTime_ThrowsTimeout_NotACancel()
    {
        await Assert.ThrowsAsync<TimeoutException>(() => DotNetCli.RunAsync(["--info"], Path.GetTempPath(), TimeSpan.FromMilliseconds(1), CancellationToken.None));
    }

    [Fact]
    public async Task OutputLines_AreReportedAsTheyAreWritten()
    {
        List<string> lines = [];
        CliResult result = await DotNetCli.RunAsync(["--version"], Path.GetTempPath(), TimeSpan.FromMinutes(5), CancellationToken.None, line =>
        {
            lock (lines)
            {
                lines.Add(line);
            }
        });

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), lines);
    }

    [Theory]
    [InlineData("  CustomControls -> C:\\work\\bin\\Debug\\net10.0\\CustomControls.dll", "CustomControls")]
    [InlineData("  Vendor.Gauges -> /home/me/app/bin/Debug/net10.0/Vendor.Gauges.dll", "Vendor.Gauges")]
    [InlineData("  My App -> /home/me/app/bin/Debug/net10.0/My App.dll", "My App")]
    [InlineData("C:\\work\\Form1.cs(3,7): error CS1002: ; expected a -> b [C:\\work\\App.csproj]", null)]
    [InlineData("/home/me/Form1.cs(3,7): warning CS0168: x -> y [/home/me/App.csproj]", null)]
    [InlineData("  Determining projects to restore...", null)]
    [InlineData("  Copying a -> b", null)]
    [InlineData("  App -> /home/me/app/bin/Debug/net10.0/App.exe", "App")]
    [InlineData("", null)]
    public void OnlyTheProjectBuiltLines_NameAProject(string line, string? name)
    {
        Assert.Equal(name, ProjectBuilder.BuiltProjectName(line));
    }
}
