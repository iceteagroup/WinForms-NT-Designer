// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Server.Hosts;

namespace WinFormsNT.Designer.Server.Tests;

public class ServerOptionsParserTests
{
    [Fact]
    public void NoArguments_GivesDefaults()
    {
        ParseResult result = ServerOptionsParser.Parse([]);

        Assert.True(result.Succeeded);
        Assert.Equal(new ServerOptions(), result.Options);
        Assert.Equal(HostKind.Standalone, result.Options!.Host);
        Assert.Equal(0, result.Options.Port);
        Assert.Equal(ServerLogLevel.Information, result.Options.LogLevel);
        Assert.Equal("Debug", result.Options.Configuration);
        Assert.Null(result.Options.Framework);
    }

    /// <summary>the configuration and target framework the project is built for.</summary>
    [Fact]
    public void ConfigurationAndFramework_AreParsed()
    {
        ParseResult result = ServerOptionsParser.Parse(["--configuration", "Release", "--framework=net10.0-windows"]);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("Release", result.Options!.Configuration);
        Assert.Equal("net10.0-windows", result.Options.Framework);
    }

    [Theory]
    [InlineData("--configuration", "Debug;Release", "--configuration must be a configuration name")]
    [InlineData("--configuration", "my config", "--configuration must be a configuration name")]
    [InlineData("--configuration", "-bl", "--configuration must be a configuration name")]
    [InlineData("--configuration", "..", "--configuration must be a configuration name")]
    [InlineData("--configuration", "Release\n", "--configuration must be a configuration name")]
    [InlineData("--framework", "10.0", "--framework must be a target framework")]
    [InlineData("--framework", "net10.0;net8.0", "--framework must be a target framework")]
    public void ConfigurationAndFramework_RefuseOtherValues(string option, string value, string error)
    {
        ParseResult result = ServerOptionsParser.Parse([option, value]);

        Assert.False(result.Succeeded);
        Assert.StartsWith(error, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void AllSwitches_AreParsed()
    {
        ParseResult result = ServerOptionsParser.Parse(
        [
            "--host", "vscode", "--port", "5123", "--project", "/p/App.csproj", "--file", "/p/Form1.cs",
            "--parent-pid", "42", "--log", "/tmp/designer.log", "--log-level", "debug",
        ]);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(
            new ServerOptions
            {
                Host = HostKind.VSCode,
                Port = 5123,
                ProjectPath = "/p/App.csproj",
                FilePath = "/p/Form1.cs",
                ParentProcessId = 42,
                LogPath = "/tmp/designer.log",
                LogLevel = ServerLogLevel.Debug,
            },
            result.Options);
    }

    [Theory]
    [InlineData("vs", HostKind.VisualStudio)]
    [InlineData("vscode", HostKind.VSCode)]
    [InlineData("rider", HostKind.Rider)]
    [InlineData("standalone", HostKind.Standalone)]
    public void Host_AcceptsEachAdapter(string value, HostKind expected)
    {
        Assert.Equal(expected, ServerOptionsParser.Parse(["--host", value]).Options?.Host);
    }

    [Fact]
    public void EqualsSyntax_IsAccepted()
    {
        ParseResult result = ServerOptionsParser.Parse(["--host=rider", "--port=0"]);

        Assert.Equal(HostKind.Rider, result.Options?.Host);
        Assert.Equal(0, result.Options?.Port);
    }

    [Theory]
    [InlineData("--host", "emacs")]
    [InlineData("--port", "-1")]
    [InlineData("--port", "65536")]
    [InlineData("--port", "abc")]
    [InlineData("--parent-pid", "0")]
    [InlineData("--parent-pid", "x")]
    [InlineData("--log-level", "loud")]
    public void InvalidValues_AreRejectedWithTheOptionName(string option, string value)
    {
        ParseResult result = ServerOptionsParser.Parse([option, value]);

        Assert.False(result.Succeeded);
        Assert.Contains(option, result.Error);
    }

    [Theory]
    [InlineData("--port")]
    [InlineData("--port=")]
    public void MissingValue_IsRejected(string arg)
    {
        ParseResult result = ServerOptionsParser.Parse([arg]);

        Assert.False(result.Succeeded);
        Assert.Contains("needs a value", result.Error);
    }

    [Fact]
    public void MissingValueBeforeAnotherSwitch_IsRejected()
    {
        ParseResult result = ServerOptionsParser.Parse(["--project", "--port", "1"]);

        Assert.False(result.Succeeded);
        Assert.Contains("--project", result.Error);
    }

    [Theory]
    [InlineData("--unknown", "1")]
    [InlineData("stray", null)]
    [InlineData("-p", null)]
    public void UnknownArguments_AreRejected(string arg, string? value)
    {
        string[] args = value is null ? [arg] : [arg, value];

        Assert.False(ServerOptionsParser.Parse(args).Succeeded);
    }

    [Fact]
    public void RepeatedSwitch_IsRejected()
    {
        ParseResult result = ServerOptionsParser.Parse(["--port", "1", "--port", "2"]);

        Assert.False(result.Succeeded);
        Assert.Contains("more than once", result.Error);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    public void Help_IsRequested(string arg)
    {
        ParseResult result = ServerOptionsParser.Parse(["--port", "1", arg]);

        Assert.True(result.HelpRequested);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public void NoBrowserAndClientRoot_AreParsed()
    {
        ParseResult result = ServerOptionsParser.Parse(["--no-browser", "--client-root", "/tmp/client"]);

        Assert.True(result.Options!.NoBrowser);
        Assert.Equal("/tmp/client", result.Options.ClientRoot);
        Assert.False(ServerOptionsParser.Parse(["--no-browser", "--no-browser"]).Succeeded);
        Assert.False(ServerOptionsParser.Parse(["--no-browser=yes"]).Succeeded);
    }

    [Fact]
    public void SamplesAndFrameCompression_AreParsed()
    {
        ServerOptions options = ServerOptionsParser.Parse(["--samples", "--frame-compression", "lz4"]).Options!;
        Assert.False(options.ClassicCode);
        Assert.True(ServerOptionsParser.Parse(["--classic-code"]).Options!.ClassicCode);

        Assert.True(options.Samples);
        Assert.Equal(Streaming.FrameCompressionMode.Lz4, options.FrameCompression);
        Assert.Equal(Streaming.FrameCompressionMode.Auto, new ServerOptions().FrameCompression);
        Assert.False(ServerOptionsParser.Parse(["--frame-compression", "zip"]).Succeeded);
    }

    [Fact]
    public void Mcp_IsOffUnlessAsked()
    {
        Assert.False(new ServerOptions().Mcp);
        Assert.True(ServerOptionsParser.Parse(["--mcp"]).Options!.Mcp);
        Assert.True(new ServerOptions().McpRegister);
        Assert.False(ServerOptionsParser.Parse(["--mcp", "--no-mcp-register"]).Options!.McpRegister);
        Assert.True(ServerOptionsParser.Parse(["--mcp"]).Options!.McpHeadless);
        Assert.False(ServerOptionsParser.Parse(["--mcp", "--no-mcp-headless"]).Options!.McpHeadless);
        Assert.False(ServerOptionsParser.Parse(["--mcp", "--mcp"]).Succeeded);
    }

    [Fact]
    public async Task Main_ReturnsUsageExitCode_ForABadCommandLine()
    {
        Assert.Equal(Program.ExitUsage, await Program.Main(["--host", "emacs"]));
    }

    [Fact]
    public async Task Main_ReturnsZero_ForHelp()
    {
        Assert.Equal(0, await Program.Main(["--help"]));
    }

    [Theory]
    [InlineData(HostKind.VSCode)]
    [InlineData(HostKind.Rider)]
    [InlineData(HostKind.VisualStudio)]
    public void TheIdeHosts_HaveTheirAdapter_AndOpenNoBrowser(HostKind kind)
    {
        bool opened = false;
        IHostAdapter? adapter = HostAdapters.Create(kind, new ServerOptions { Host = kind }, _ => opened = true, out string? unavailable);
        Assert.Null(unavailable);
        Assert.Equal(kind, Assert.IsType<IdeHostAdapter>(adapter).Kind);
        Assert.True(adapter!.OnListeningAsync(new Uri("http://127.0.0.1:1/"), CancellationToken.None).IsCompletedSuccessfully);
        Assert.False(opened);
    }
}
