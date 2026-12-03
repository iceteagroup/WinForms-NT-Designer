// The stand-in for the designer server: ServerManager starts it in place of dotnet, with
// the server's arguments. How it behaves is the name of the folder of --project:
//   listen      listens on a free port and prints the server's first line ({"port": n, ...}), then a line on stdout
//               and one on stderr; runs until it is stopped
//   hang        prints nothing and runs until it is stopped
//   garbage     prints a line that is not JSON and runs until it is stopped
//   exit-early  writes a line on stderr and exits with code 3 before any port
//   crash       as listen; exits with code 7 once the file crash.now exists in the folder
//   child       starts a process of its own (this program with --child), then as listen
// Each start writes start-<pid>.txt in that folder (the token of the environment, then one argument per line); the
// child writes child-<pid>.txt. It ends by itself when the process of --parent-pid is gone, and after ten minutes, so a
// failed test leaves nothing behind.
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace WinFormsNT.Designer.VisualStudio.Tests.FakeServer
{
    internal static class Program
    {
        private const string TokenVariable = "WINFORMS_NT_DESIGNER_TOKEN";

        private static int Main(string[] args)
        {
            int self = Process.GetCurrentProcess().Id;
            if (args.Length == 3 && args[0] == "--child")
            {
                // The child of the "child" mode: it only runs, until the tests' process is gone (not until its parent,
                // the stand-in, is: stopping the stand-in must stop it).
                Record(Path.Combine(args[1], $"child-{self}.txt"), "child");
                return Run(int.Parse(args[2]), () => false, 0);
            }

            string project = Value(args, "--project") ?? throw new ArgumentException("No --project.");
            string folder = Path.GetDirectoryName(project)!;
            int parent = int.TryParse(Value(args, "--parent-pid"), out int id) ? id : 0;
            Record(Path.Combine(folder, $"start-{self}.txt"), (Environment.GetEnvironmentVariable(TokenVariable) ?? "") + "\n" + string.Join("\n", args));
            switch (Path.GetFileName(folder))
            {
                case "listen":
                    Listen();
                    return Run(parent, () => false, 0);
                case "hang":
                    return Run(parent, () => false, 0);
                case "garbage":
                    Console.Out.WriteLine("this is not the server's first line");
                    Console.Out.Flush();
                    return Run(parent, () => false, 0);
                case "exit-early":
                    Console.Error.WriteLine("the stand-in fails before it listens");
                    Console.Error.Flush();
                    return 3;
                case "crash":
                    Listen();
                    return Run(parent, () => File.Exists(Path.Combine(folder, "crash.now")), 7);
                case "child":
                    using (Process.Start(new ProcessStartInfo(typeof(Program).Assembly.Location, $"--child \"{folder}\" {parent}") { UseShellExecute = false, CreateNoWindow = true }))
                    {
                    }

                    Listen();
                    return Run(parent, () => false, 0);
                default:
                    Console.Error.WriteLine($"Unknown stand-in mode '{Path.GetFileName(folder)}'.");
                    return 2;
            }
        }

        private static string? Value(string[] args, string name)
        {
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        /// <summary>Written under another name first: a reader never sees half a file.</summary>
        private static void Record(string path, string text)
        {
            File.WriteAllText(path + ".tmp", text);
            File.Move(path + ".tmp", path);
        }

        private static TcpListener? s_listener;

        private static void Listen()
        {
            s_listener = new TcpListener(IPAddress.Loopback, 0);
            s_listener.Start();
            int port = ((IPEndPoint)s_listener.LocalEndpoint).Port;
            Console.Out.WriteLine($"{{\"port\":{port},\"url\":\"http://127.0.0.1:{port}/\"}}");
            Console.Out.WriteLine("stand-in stdout line");
            Console.Out.Flush();
            Console.Error.WriteLine("stand-in stderr line");
            Console.Error.Flush();
        }

        /// <summary>Runs until <paramref name="exit"/> says so (the code is returned), the parent is gone, or ten minutes passed.</summary>
        private static int Run(int parent, Func<bool> exit, int code)
        {
            Stopwatch lifetime = Stopwatch.StartNew();
            while (lifetime.Elapsed < TimeSpan.FromMinutes(10))
            {
                if (exit())
                {
                    return code;
                }

                if (parent > 0 && !Alive(parent))
                {
                    return 98;
                }

                Thread.Sleep(50);
            }

            return 99;
        }

        private static bool Alive(int pid)
        {
            try
            {
                using (Process process = Process.GetProcessById(pid))
                {
                    return !process.HasExited;
                }
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // It exists and is not ours to ask.
                return true;
            }
        }
    }
}
