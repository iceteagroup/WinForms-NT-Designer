// The template pack the extension bundles (IceTeaGroup.WinForms-NT.Templates, the dotnet new templates of WinForms NT) and the arguments of
// dotnet new: no VS Code here, so the unit tests run on plain Node.
import { readdirSync } from "node:fs";
import { join } from "node:path";
import type { BaseClassKind } from "./baseclasses";

/** A template of the pack: its short name for dotnet new, and what the pickers show. */
export interface TemplateInfo {
  readonly shortName: string;
  readonly label: string;
  readonly description: string;
  /** An item that inherits from a class of the user's: which classes are offered (baseclasses.ts). */
  readonly inherits?: BaseClassKind;
  /** An item with a design whose template can write it in XAML (Form1.Designer.xaml). */
  readonly xaml?: true;
}

/** The pack of this extension: its package id, the project and item templates, and the options of the app template. */
export const pack = {
  id: "IceTeaGroup.WinForms-NT.Templates",
  stack: "WinForms NT",
  app: "winforms-nt",
  projects: [
    { shortName: "winforms-nt", label: "WinForms NT App", description: "A Windows Forms application for WinForms-NT: one project for Windows, macOS and Linux, with optional Android, iOS and browser (WebAssembly) targets, a theme, MCP for AI agents and fluent markup." },
    { shortName: "winforms-nt-controllib", label: "WinForms NT Control Library", description: "A library of user controls for WinForms NT apps; its controls show in the WinForms NT designer's toolbox." },
    { shortName: "winforms-nt-lib", label: "WinForms NT Class Library", description: "A class library that references WinForms-NT: forms, controls and code shared by WinForms NT apps." },
    { shortName: "winforms-nt-test", label: "WinForms NT UI Tests", description: "An xUnit project that runs WinForms NT forms on the headless platform (HeadlessApp): clicks, typing, assertions and screenshots, on any machine." },
  ] as readonly TemplateInfo[],
  items: [
    { shortName: "winforms-nt-component", label: "WinForms NT Component", description: "A component (Component1.cs, Component1.Designer.cs): a non-visual part that sits in the designer's component tray." },
    { shortName: "winforms-nt-dialog", label: "WinForms NT Dialog", description: "A modal dialog with OK and Cancel (AcceptButton, CancelButton, fixed border), shown with ShowDialog(owner)." },
    { shortName: "winforms-nt-form", label: "WinForms NT Form", description: "A form (Form1.cs, Form1.Designer.cs, Form1.resx) that opens in the WinForms NT designer.", xaml: true },
    { shortName: "winforms-nt-inheritedform", label: "WinForms NT Inherited Form", description: "A form that inherits from another form of the project, its references or its packages: it starts with the base form's controls and opens in the WinForms NT designer.", inherits: "form", xaml: true },
    { shortName: "winforms-nt-inheritedusercontrol", label: "WinForms NT Inherited User Control", description: "A user control that inherits from another one of the project, its references or its packages: it starts with the base control's controls and opens in the WinForms NT designer.", inherits: "userControl", xaml: true },
    { shortName: "winforms-nt-markupform", label: "WinForms NT Markup Form", description: "A form written in fluent markup (System.Windows.Forms.Markup): layout, bindings and handlers in one C# expression, no designer file." },
    { shortName: "winforms-nt-pdfform", label: "WinForms NT PDF Viewer Form", description: "A form with the WinForms NT PDF viewer (view, annotate, fill and sign): adds the IceTeaGroup.WinForms-NT.PdfViewer package." },
    { shortName: "winforms-nt-theme", label: "WinForms NT Theme", description: "A theme file (Themes/Theme1.json) built on a WinForms NT theme: palette and metrics, applied with Application.SetTheme(\"Themes/Theme1.json\") and editable in the Theme Builder." },
    { shortName: "winforms-nt-usercontrol", label: "WinForms NT User Control", description: "A user control (UserControl1.cs, .Designer.cs, .resx) that opens in the WinForms NT designer.", xaml: true },
  ] as readonly TemplateInfo[],
  /** The values of the app template option --ui, the first the default. */
  ui: [
    { value: "designer", label: "Designer: a form with Form1.Designer.cs, edited in the WinForms NT Designer" },
    { value: "markup", label: "Fluent markup: the form written in C#, no designer file" },
  ] as readonly { readonly value: string; readonly label: string }[],
  /** The platform heads the app template adds on request (each an on/off option). */
  platforms: [
    { value: "android", label: "Android" },
    { value: "ios", label: "iOS and iPadOS" },
    { value: "browser", label: "Browser (WebAssembly)" },
  ] as readonly { readonly value: string; readonly label: string }[],
};

/** The pack bundled in a folder (templates/ of the extension): its version and file, or undefined. */
export function bundledPack(folder: string, id: string = pack.id): { version: string; path: string } | undefined {
  let names: string[];
  try {
    names = readdirSync(folder);
  } catch {
    return undefined;
  }
  const prefix = `${id.toLowerCase()}.`;
  const found = names
    .filter(n => n.toLowerCase().startsWith(prefix) && n.toLowerCase().endsWith(".nupkg"))
    .map(n => ({ version: n.slice(prefix.length, -".nupkg".length), path: join(folder, n) }))
    .filter(p => /^\d/.test(p.version))
    .sort((a, b) => compareVersions(a.version, b.version));
  return found.at(-1);
}

/**
 * The version of a pack dotnet new has installed, from the output of `dotnet new uninstall` (no arguments), which lists
 * each installed package by its id with a Version line under it: the newest when it is listed more than once (installed
 * from nuget.org and from a file), undefined when it is not installed.
 */
export function installedVersion(output: string, id: string = pack.id): string | undefined {
  return installedVersions(output, id).sort(compareVersions).at(-1);
}

/** Every listed version of a pack (an entry without a Version line as an empty string). */
export function installedVersions(output: string, id: string = pack.id): string[] {
  const lines = output.split(/\r?\n/);
  const found: string[] = [];
  for (let i = 0; i < lines.length; i++) {
    if (lines[i].trim().toLowerCase() !== id.toLowerCase()) continue;
    let version = "";
    for (let j = i + 1; j < lines.length && j < i + 4; j++) {
      const match = /^\s*Version:\s*(\S+)/.exec(lines[j]);
      if (match) { version = match[1]; break; }
    }
    found.push(version);
  }
  return found;
}

/** Compares two NuGet versions (1.0.0-preview.8): negative when a is older, 0 when equal, positive when newer. */
export function compareVersions(a: string, b: string): number {
  const split = (v: string) => {
    const [release, ...pre] = v.split("+")[0].split("-");
    return { release: release.split(".").map(n => Number(n) || 0), pre: pre.join("-") };
  };
  const x = split(a);
  const y = split(b);
  for (let i = 0; i < Math.max(x.release.length, y.release.length, 3); i++) {
    const d = (x.release[i] ?? 0) - (y.release[i] ?? 0);
    if (d !== 0) return d;
  }
  if (x.pre === y.pre) return 0;
  if (x.pre === "") return 1;
  if (y.pre === "") return -1;
  const p = x.pre.split(".");
  const q = y.pre.split(".");
  for (let i = 0; i < Math.max(p.length, q.length); i++) {
    if (p[i] === undefined) return -1;
    if (q[i] === undefined) return 1;
    const numeric = /^\d+$/.test(p[i]) && /^\d+$/.test(q[i]);
    const d = numeric ? Number(p[i]) - Number(q[i]) : p[i].localeCompare(q[i]);
    if (d !== 0) return d;
  }
  return 0;
}

/** Whether the bundled pack is to be installed: none is installed, or an older one. */
export function needsInstall(installed: string | undefined, bundled: string): boolean {
  return installed === undefined || installed === "" || compareVersions(installed, bundled) < 0;
}

/** Why a project or item name is refused (dotnet new makes it a namespace or a class name), or undefined. */
export function nameProblem(name: string): string | undefined {
  if (name.trim() === "") return "Enter a name.";
  if (!/^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$/.test(name)) {
    return "Use letters, digits, underscores and dots, starting with a letter (it becomes a namespace or a class name).";
  }
  return undefined;
}

/** The dotnet new arguments of a project: the template, its name, its folder and, for the app, the chosen options. */
export function projectArguments(shortName: string, name: string, folder: string, options: { ui?: string; platforms?: readonly string[] } = {}): string[] {
  const args = ["new", shortName, "--name", name, "--output", folder];
  if (shortName === pack.app) {
    if (options.ui && options.ui !== pack.ui[0]?.value) args.push("--ui", options.ui);
    for (const platform of options.platforms ?? []) {
      if (pack.platforms.some(p => p.value === platform)) args.push(`--${platform}`);
    }
  }
  return args;
}

/**
 * The dotnet new arguments of an item, created in a folder of a project (whose root namespace it takes); an inherited
 * item's with its base class, in the project's language; one with its design in XAML (Form1.Designer.xaml) if asked.
 */
export function itemArguments(shortName: string, name: string, folder: string, inherited?: { base: string; visualBasic: boolean }, xaml = false): string[] {
  const args = ["new", shortName, "--name", name, "--output", folder];
  if (inherited) {
    args.push("--base", inherited.base);
    if (inherited.visualBasic) args.push("--language", "VB");
  }
  if (xaml) args.push("--design", "xaml");
  return args;
}
