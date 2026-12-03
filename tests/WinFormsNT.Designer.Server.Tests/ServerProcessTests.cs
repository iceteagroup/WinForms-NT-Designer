// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;
using System.Text.Json;
using WinFormsNT.Designer.Server.Hosting;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>The real executable, as an IDE adapter starts it.</summary>
public class ServerProcessTests
{
    private static readonly string s_serverDll = Path.Combine(AppContext.BaseDirectory, "winforms-nt-designer.dll");

    private sealed class ServerProcess : IDisposable
    {
        private ServerProcess(Process process, JsonElement listening)
        {
            Process = process;
            Port = listening.GetProperty("port").GetInt32();
            Url = listening.GetProperty("url").GetString()!;
        }

        public Process Process { get; }

        public int Port { get; }

        public string Url { get; }

        public static async Task<ServerProcess> StartAsync(string? token, params string[] args)
        {
            ProcessStartInfo start = new(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add(s_serverDll);
            foreach (string arg in args)
            {
                start.ArgumentList.Add(arg);
            }

            start.Environment.Remove(SessionToken.EnvironmentVariable);
            if (token is not null)
            {
                start.Environment[SessionToken.EnvironmentVariable] = token;
            }

            Process process = Process.Start(start)!;
            process.ErrorDataReceived += (_, _) => { };
            process.BeginErrorReadLine();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
            string? line = await process.StandardOutput.ReadLineAsync(timeout.Token);
            Assert.False(line is null, "The server printed nothing on stdout.");
            return new ServerProcess(process, JsonDocument.Parse(line!).RootElement.Clone());
        }

        public void Dispose()
        {
            if (!Process.HasExited)
            {
                Process.Kill(entireProcessTree: true);
                Process.WaitForExit();
            }

            Process.Dispose();
        }
    }

    [Fact]
    public async Task Standalone_PrintsThePortAndAUrlWithTheToken_ThenServesTheProtocol()
    {
        using ServerProcess server = await ServerProcess.StartAsync(null, "--port", "0", "--no-browser");

        Assert.Matches(@"^http://127\.0\.0\.1:\d+/#token=[A-Za-z0-9_-]{43}$", server.Url);
        Assert.StartsWith($"http://127.0.0.1:{server.Port}/", server.Url, StringComparison.Ordinal);
        string token = Uri.UnescapeDataString(server.Url[(server.Url.IndexOf("#token=", StringComparison.Ordinal) + 7)..]);
        await using TestClient client = await TestClient.ConnectAsync(server.Port, token);
        JsonElement response = await client.RequestAsync(TestClient.InitializeJson);
        Assert.Equal(Protocol.ProtocolInfo.Version, response.GetProperty("result").GetProperty("protocolVersion").GetInt32());
    }

    [Fact]
    public async Task HostSuppliedToken_IsNotPrinted()
    {
        const string token = "host-token-0123456789abcdef0123456789";
        using ServerProcess server = await ServerProcess.StartAsync(token, "--port", "0", "--no-browser");

        Assert.Equal($"http://127.0.0.1:{server.Port}/", server.Url);
        await using TestClient client = await TestClient.ConnectAsync(server.Port, token);
        Assert.True((await client.RequestAsync(TestClient.InitializeJson)).TryGetProperty("result", out _));
    }

    [Fact]
    public async Task ParentPid_StopsTheServerWhenTheParentExits()
    {
        using ServerProcess parent = await ServerProcess.StartAsync(null, "--port", "0", "--no-browser");
        using ServerProcess child = await ServerProcess.StartAsync(null, "--port", "0", "--no-browser", "--parent-pid", parent.Process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));

        parent.Process.Kill(entireProcessTree: true);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
        await child.Process.WaitForExitAsync(timeout.Token);

        Assert.Equal(0, child.Process.ExitCode);
    }

    [Fact]
    public async Task ParentPid_OfAProcessThatIsNotRunning_IsAnError()
    {
        using Process probe = Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", "--version") { RedirectStandardOutput = true })!;
        await probe.WaitForExitAsync();
        int deadPid = probe.Id;

        Assert.Equal(Program.ExitUsage, await Program.Main(["--no-browser", "--parent-pid", deadPid.ToString(System.Globalization.CultureInfo.InvariantCulture)]));
    }
}
