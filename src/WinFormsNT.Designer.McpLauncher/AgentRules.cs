// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;

namespace WinFormsNT.Designer.McpLauncher;

/// <summary>
///  The rule that a form's designer files belong to the designer, as a user-scope instructions file scoped to those
///  files: the agent gets it when it reads or edits a <c>.Designer.cs</c>, the moment it would otherwise edit the file
///  by hand, whatever else is in its context (the skill loads only when its description matches the request, and an
///  agent may start before any designer runs). Written beside the MCP entries and the skill by the launcher's install
///  for the agents that read path-scoped user instructions: Claude Code (<c>~/.claude/rules</c>, <c>paths</c>) and
///  GitHub Copilot (<c>~/.copilot/instructions</c>, <c>applyTo</c>). The others get the same rule from the MCP
///  instructions, the skill's description and the app template's AGENTS.md. A file the designer did not write (no
///  <see cref="Marker"/>) is never replaced or removed.
/// </summary>
internal static class AgentRules
{
    /// <summary>The file's name (without the agent's extension).</summary>
    public const string Name = "winforms-nt-designer";

    /// <summary>The text that marks a rules file as the designer's own.</summary>
    public const string Marker = "Installed by the WinForms NT designer";

    /// <summary>The files the rule applies to.</summary>
    public static readonly string[] Globs = ["**/*.Designer.cs", "**/*.Designer.vb", "**/*.Designer.xaml"];

    /// <summary>The rule, under each agent's front matter.</summary>
    public const string Body = """
        <!-- Installed by the WinForms NT designer, which replaces this file when it changes. To keep your own edits, copy it under another name. -->

        # WinForms NT designer files

        In a project that references IceTeaGroup.WinForms-NT, a form's `.Designer.cs` (or `.Designer.vb`: `InitializeComponent`
        and the control fields; or `.Designer.xaml`, when the design is in XAML) and its `.resx` belong to the WinForms NT designer. Do not change them with your file
        editing tools, not even a one-line change. The designer writes `InitializeComponent` itself, as Visual Studio does,
        and a hand edit races it and is overwritten on its next save.

        - Change the form with the `winforms-nt-designer` MCP server's tools: `winforms_apply` adds, moves, resizes and
          deletes controls, sets properties, wires events and sets the tab order in one call; then fix what
          `winforms_check` reports, look with `winforms_render`, and write the files with `winforms_save`.
        - A form whose design is in `.Designer.xaml`: `winforms_write_source` also writes its XAML as text, and reports
          what is wrong with it.
        - A form that is not open in the designer: open it with `winforms_open_document` (its `.cs` or `.Designer.cs`).
        - When the tools answer that no designer is running, ask the user to open the form in the WinForms NT designer
          (Visual Studio, VS Code or Rider). Do not fall back to editing the file.
        - Reading the file is fine; `winforms_get_source` gives the designer's text with its unsaved changes.
        - Event handler bodies and the rest of the form's code go in its own `.cs` file (`Form1.cs`): edit that normally.

        """;

    /// <summary>The rules files the launcher knows: the agent, the file, whether the agent is installed, the content.</summary>
    public static IReadOnlyList<RuleFile> Known(string home, string? localAppData)
    {
        bool Has(string folder) => Directory.Exists(Path.Combine(home, folder));
        bool visualStudio = OperatingSystem.IsWindows() && localAppData is not null && Directory.Exists(Path.Combine(localAppData, "Microsoft", "VisualStudio"));
        return
        [
            new("Claude Code", Path.Combine(home, ".claude", "rules", Name + ".md"), Has(".claude") || File.Exists(Path.Combine(home, ".claude.json")), ClaudeCode()),
            new("GitHub Copilot", Path.Combine(home, ".copilot", "instructions", Name + ".instructions.md"), Has(".copilot") || Has(".vscode") || visualStudio, Copilot()),
        ];
    }

    /// <summary>Claude Code's rule: <c>paths</c> globs, loaded when Claude reads or edits a matching file.</summary>
    public static string ClaudeCode() =>
        "---\npaths:\n" + string.Concat(Globs.Select(g => $"  - \"{g}\"\n")) + "---\n\n" + Body;

    /// <summary>Copilot's instructions file: <c>applyTo</c> globs, attached when the agent works with a matching file.</summary>
    public static string Copilot() =>
        "---\nname: WinForms NT designer files\n"
        + "description: Change WinForms NT forms with the winforms_ designer MCP tools, never by editing .Designer.cs or .resx files.\n"
        + $"applyTo: \"{string.Join(',', Globs)}\"\n---\n\n" + Body;

    /// <summary>Writes (or, with <paramref name="remove"/>, deletes) the rule for each agent that is installed.</summary>
    public static List<string> Apply(IEnumerable<RuleFile> files, bool remove)
    {
        List<string> report = [];
        foreach (RuleFile rule in files)
        {
            if (!rule.Installed)
            {
                continue;
            }

            try
            {
                string? before = File.Exists(rule.Path) ? File.ReadAllText(rule.Path) : null;
                if (before is not null && !before.Contains(Marker, StringComparison.Ordinal))
                {
                    report.Add($"Rules for {rule.Agents}: {rule.Path} skipped (a file of that name the designer did not write).");
                    continue;
                }

                if (remove)
                {
                    if (before is null)
                    {
                        report.Add($"Rules for {rule.Agents}: {rule.Path} unchanged.");
                        continue;
                    }

                    File.Delete(rule.Path);
                    report.Add($"Rules for {rule.Agents}: removed from {rule.Path}.");
                    continue;
                }

                if (before == rule.Content)
                {
                    report.Add($"Rules for {rule.Agents}: {rule.Path} unchanged.");
                    continue;
                }

                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(rule.Path)!);
                string temp = rule.Path + ".nt-designer.tmp";
                File.WriteAllText(temp, rule.Content, new UTF8Encoding(false));
                File.Move(temp, rule.Path, overwrite: true);
                report.Add($"Rules for {rule.Agents}: written to {rule.Path}.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                report.Add($"Rules for {rule.Agents}: {rule.Path} skipped ({e.Message}).");
            }
        }

        return report;
    }
}

/// <summary>A user-scope rules file: the agents that read it, its path, whether one of them is installed, its content.</summary>
internal sealed record RuleFile(string Agents, string Path, bool Installed, string Content);
