using System;
using System.Windows.Forms;

namespace Corpus
{
    // Runs one form of the corpus: `dotnet run -- ColorsForm`, or LoginForm without an argument.
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            ApplicationConfiguration.Initialize();
            string name = args.Length > 0 ? args[0] : nameof(LoginForm);
            Type type = typeof(Program).Assembly.GetType("Corpus." + name);
            if (type is null || !typeof(Form).IsAssignableFrom(type))
            {
                Console.Error.WriteLine($"No form Corpus.{name} in the corpus.");
                Environment.ExitCode = 1;
                return;
            }

            Application.Run((Form)Activator.CreateInstance(type));
        }
    }
}
