// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;
using System.Text.Json;
using WinFormsNT.Designer.ProtocolGen;

string root = Generator.FindRepoRoot();
bool check = args is ["check"];
if (args.Length > 0 && !check)
{
    Console.Error.WriteLine("Usage: dotnet run --project tools/ProtocolGen [-- check]");
    return 2;
}

IReadOnlyDictionary<string, byte[]> outputs = Generator.Generate();
string outputRoot = Path.Combine(root, Generator.OutputFolder);
List<string> problems = [];

foreach ((string relative, byte[] content) in outputs)
{
    string path = Path.Combine(outputRoot, relative);
    bool same = File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(content);
    if (same)
    {
        continue;
    }

    if (check)
    {
        problems.Add($"out of date: {Generator.OutputFolder}/{relative}");
    }
    else
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        Console.WriteLine($"wrote {Generator.OutputFolder}/{relative}");
    }
}

// Generated folders hold only generated files: anything else is stale.
foreach (string folder in Generator.GeneratedFolders)
{
    string full = Path.Combine(outputRoot, folder);
    if (!Directory.Exists(full))
    {
        continue;
    }

    foreach (string file in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
    {
        string relative = Path.GetRelativePath(outputRoot, file).Replace('\\', '/');
        if (!outputs.ContainsKey(relative))
        {
            if (check)
            {
                problems.Add($"stale: {Generator.OutputFolder}/{relative}");
            }
            else
            {
                File.Delete(file);
                Console.WriteLine($"deleted {Generator.OutputFolder}/{relative}");
            }
        }
    }
}

if (problems.Count > 0)
{
    foreach (string problem in problems)
    {
        Console.Error.WriteLine(problem);
    }

    Console.Error.WriteLine("Run: dotnet run --project tools/ProtocolGen (then tools/shared-hash.sh)");
    return 1;
}

Console.WriteLine(check ? "shared/protocol-ts is up to date." : "done.");
return 0;
