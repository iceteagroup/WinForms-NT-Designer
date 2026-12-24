// The WinForms NT templates in VS Code: the extension bundles the template pack (templates/IceTeaGroup.WinForms-NT.Templates.<version>.nupkg)
// and installs it with dotnet new when no pack or an older one is installed, so the templates show in the terminal
// (dotnet new winforms-nt) and in the New Project and New File pickers of C# Dev Kit. WinForms NT: New Project... and New
// Item... create a project or an item with dotnet new, also without C# Dev Kit; WinForms NT: Install Templates installs
// the bundled pack again.
import { execFile } from "node:child_process";
import { existsSync, readdirSync, statSync } from "node:fs";
import { join } from "node:path";
import * as vscode from "vscode";
import { listBaseClasses, pickBaseClass, type BaseClassKind } from "./baseclasses";
import { ownNativeDialog } from "./nativedialog";
import { findProject, isWinFormsNTProject, type ServerManager } from "./server";
import { bundledPack, installedVersion, itemArguments, nameProblem, needsInstall, pack, projectArguments, type TemplateInfo } from "./templatepack";

export const templateCommands = {
  install: "winformsNT.templates.install",
  newProject: "winformsNT.templates.newProject",
  newItem: "winformsNT.templates.newItem",
};

/** Runs dotnet with arguments; resolves with its output, rejects with its output when it fails. */
function run(dotnet: string, args: readonly string[], cwd?: string): Promise<string> {
  return new Promise((resolve, reject) => {
    execFile(dotnet, args, { cwd, timeout: 300_000, maxBuffer: 16 * 1024 * 1024, env: { ...process.env, DOTNET_NOLOGO: "1", DOTNET_CLI_TELEMETRY_OPTOUT: process.env.DOTNET_CLI_TELEMETRY_OPTOUT ?? "1" } },
      (error, stdout, stderr) => {
        const output = `${stdout}${stderr}`;
        if (error) reject(new Error(output.trim() || error.message));
        else resolve(output);
      });
  });
}

/** The file of the active editor tab, a text editor's or a designer's (a custom editor), when it is a file on disk. */
function activeFile(): string | undefined {
  const input = vscode.window.tabGroups.activeTabGroup.activeTab?.input;
  const uri = input instanceof vscode.TabInputText || input instanceof vscode.TabInputCustom ? input.uri : vscode.window.activeTextEditor?.document.uri;
  return uri?.scheme === "file" ? uri.fsPath : undefined;
}

export function registerTemplates(context: vscode.ExtensionContext, output: vscode.OutputChannel, dotnet: () => string, servers: () => ServerManager): void {
  const folder = join(context.extensionPath, "templates");
  let installing: Promise<boolean> | undefined;

  /** Installs the bundled pack when it is newer than the installed one (or force); true when the templates are there. */
  const ensure = (force: boolean, quiet: boolean): Promise<boolean> => {
    installing ??= (async () => {
      const bundled = bundledPack(folder);
      try {
        const installed = installedVersion(await run(dotnet(), ["new", "uninstall"]));
        if (!bundled) {
          if (installed === undefined && !quiet) {
            void vscode.window.showWarningMessage(`This build of the extension has no ${pack.id} package. Install the templates with: dotnet new install ${pack.id}`);
          } else if (installed !== undefined && force && !quiet) {
            // Install Templates with nothing to install: it says what is there.
            void vscode.window.showInformationMessage(`${pack.stack} templates ${installed} are installed; this build of the extension bundles no package to install.`);
          }
          return installed !== undefined;
        }
        if (!force && !needsInstall(installed, bundled.version)) return true;
        output.appendLine(`Templates: installing ${pack.id} ${bundled.version}${installed ? ` (installed: ${installed})` : ""}.`);
        // The installed pack goes first: one installed from nuget.org and one from a file would both stay, their
        // templates in conflict. Each uninstall removes one entry.
        for (let i = 0; i < 3 && installedVersion(await run(dotnet(), ["new", "uninstall"])) !== undefined; i++) {
          output.appendLine(await run(dotnet(), ["new", "uninstall", pack.id]));
        }
        output.appendLine(await run(dotnet(), ["new", "install", bundled.path]));
        if (!quiet) void vscode.window.showInformationMessage(`${pack.stack} templates ${bundled.version} are installed.`);
        return true;
      } catch (error) {
        output.appendLine(`Templates: ${(error as Error).message}`);
        if (!quiet) {
          void vscode.window.showErrorMessage(`The ${pack.stack} templates could not be installed (a .NET SDK is needed): see the output.`, "Show Output").then(c => c && output.show());
        }
        return false;
      }
    })().finally(() => { installing = undefined; });
    return installing;
  };

  const pick = <T extends TemplateInfo>(templates: readonly T[], title: string) =>
    vscode.window.showQuickPick(templates.map(t => ({ label: t.label, description: t.shortName, detail: t.description, template: t })), { title, matchOnDescription: true, matchOnDetail: true });

  const askName = (title: string, value: string, exists?: (name: string) => boolean) =>
    vscode.window.showInputBox({
      title, value, valueSelection: [0, value.length],
      validateInput: n => nameProblem(n) ?? (exists?.(n) ? `${n} exists already here.` : undefined),
    });

  const newProject = async () => {
    if (!(await ensure(false, false))) return;
    const chosen = await pick(pack.projects, `New ${pack.stack} Project`);
    if (!chosen) return;
    const options: { ui?: string; platforms?: string[] } = {};
    if (chosen.template.shortName === pack.app) {
      const ui = await vscode.window.showQuickPick(pack.ui.map(u => ({ label: u.label, value: u.value })), { title: "User interface" });
      if (!ui) return;
      options.ui = ui.value;
      const platforms = await vscode.window.showQuickPick(pack.platforms.map(p => ({ label: p.label, value: p.value })),
        { title: "Platforms besides Windows, macOS and Linux (none for a desktop app)", canPickMany: true });
      if (!platforms) return;
      options.platforms = platforms.map(p => p.value);
    }
    const parent = await vscode.window.showOpenDialog({
      title: "Folder to create the project in", canSelectFolders: true, canSelectFiles: false, openLabel: "Create Here",
      defaultUri: vscode.workspace.workspaceFolders?.[0]?.uri,
    });
    if (!parent?.[0]) return;
    const parentPath = parent[0].fsPath;
    const name = await askName("Project name", chosen.template.shortName === pack.app ? "MyApp" : "MyLibrary", n => existsSync(join(parentPath, n)));
    if (!name) return;
    const target = join(parentPath, name);
    try {
      await vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title: `Creating ${name} (dotnet new ${chosen.template.shortName})` },
        async () => output.appendLine(await run(dotnet(), projectArguments(chosen.template.shortName, name, target, options), parentPath)));
    } catch (error) {
      output.appendLine((error as Error).message);
      void vscode.window.showErrorMessage(`dotnet new ${chosen.template.shortName} failed: see the output.`, "Show Output").then(c => c && output.show());
      return;
    }
    const targetUri = vscode.Uri.file(target);
    const inWorkspace = vscode.workspace.getWorkspaceFolder(targetUri) !== undefined;
    const open = await vscode.window.showInformationMessage(`${name} is created in ${target}.`, ...(inWorkspace ? [] : ["Open Folder", "Add to Workspace"]));
    if (open === "Open Folder") await vscode.commands.executeCommand("vscode.openFolder", targetUri);
    else if (open === "Add to Workspace") vscode.workspace.updateWorkspaceFolders(vscode.workspace.workspaceFolders?.length ?? 0, 0, { uri: targetUri });
  };

  /** The class an inherited item of a project inherits from: the designer's Inheritance Picker, else a list of VS Code's; undefined when cancelled. */
  const askBaseClass = async (project: string, kind: BaseClassKind, name: string): Promise<string | undefined> => {
    // The server's start and the project's build, which can be cancelled; the picker then opens at once.
    const found = await vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title: `Finding the classes ${name} can inherit from`, cancellable: true }, async (_, cancelled) => {
      const ended = new AbortController();
      const stopped = new Promise<undefined>((resolve) => cancelled.onCancellationRequested(() => {
        ended.abort();
        resolve(undefined);
      }));
      const listed = servers().get(project).then(async (server) => ({ server, list: await listBaseClasses(server, kind, ended.signal) }));
      listed.catch(() => undefined);
      return Promise.race([listed, stopped]);
    });
    if (!found) return undefined;
    const { server, list } = found;
    const theme = vscode.window.activeColorTheme.kind === vscode.ColorThemeKind.Light || vscode.window.activeColorTheme.kind === vscode.ColorThemeKind.HighContrastLight ? "light" : "dark";
    const picked = await pickBaseClass(server, kind, name, theme, handle => ownNativeDialog(handle, line => output.appendLine(line)));
    if (picked !== undefined) return picked ?? undefined;
    if (list.notice) void vscode.window.showWarningMessage(list.notice);
    if (list.classes.length === 0) {
      if (!list.notice) void vscode.window.showInformationMessage(`There is no ${kind === "form" ? "form" : "user control"} to inherit from in the project, its references or its packages.`);
      return undefined;
    }
    const chosen = await vscode.window.showQuickPick(list.classes.map(c => ({ label: c.name, description: c.namespace, detail: c.origin, fullName: c.fullName })),
      { title: `The ${kind === "form" ? "form" : "user control"} that ${name} inherits from`, matchOnDescription: true, matchOnDetail: true });
    return chosen?.fullName;
  };

  const newItem = async (uri?: vscode.Uri) => {
    // From the palette: the folder of the file being edited (or designed), as the Explorer's menu takes a file's folder.
    let folderPath = uri?.fsPath ?? activeFile();
    if (folderPath && existsSync(folderPath) && !statSync(folderPath).isDirectory()) folderPath = join(folderPath, "..");
    if (!folderPath) {
      const chosenFolder = await vscode.window.showOpenDialog({ title: "Folder of the project to add the item to", canSelectFolders: true, canSelectFiles: false, openLabel: "Add Here", defaultUri: vscode.workspace.workspaceFolders?.[0]?.uri });
      folderPath = chosenFolder?.[0]?.fsPath;
      if (!folderPath) return;
    }
    if (!(await ensure(false, false))) return;
    const chosen = await pick(pack.items, `New ${pack.stack} Item`);
    if (!chosen) return;
    const where = folderPath;
    const name = await askName("Name", defaultItemName(chosen.template.shortName), n => existsSync(join(where, `${n}.cs`)) || existsSync(join(where, `${n}.vb`)) || existsSync(join(where, `${n}.xaml`)));
    if (!name) return;
    let inherited: { base: string; visualBasic: boolean } | undefined;
    if (chosen.template.inherits) {
      const project = findProject(join(where, `${name}.cs`));
      if (!project || !isWinFormsNTProject(project)) {
        void vscode.window.showErrorMessage(`${where} is not in a ${pack.stack} project: an inherited item takes its base class from one.`);
        return;
      }
      try {
        const base = await askBaseClass(project, chosen.template.inherits, name);
        if (!base) return;
        inherited = { base, visualBasic: project.toLowerCase().endsWith(".vbproj") };
      } catch (error) {
        output.appendLine(String(error));
        void vscode.window.showErrorMessage(`The base class could not be chosen: ${(error as Error).message}`);
        return;
      }
    }
    let xaml = false;
    if (chosen.template.xaml) {
      const design = await vscode.window.showQuickPick([
        { label: "Code", description: "InitializeComponent, in the .Designer.cs or .Designer.vb file", xaml: false },
        { label: "XAML", description: `${name}.Designer.xaml, nested and embedded, loaded by InitializeComponent`, xaml: true },
      ], { title: `Where the designer writes ${name}` });
      if (!design) return;
      xaml = design.xaml;
    }
    const before = new Set(readdirSync(where));
    try {
      output.appendLine(await run(dotnet(), itemArguments(chosen.template.shortName, name, where, inherited, xaml), where));
    } catch (error) {
      output.appendLine((error as Error).message);
      void vscode.window.showErrorMessage(`dotnet new ${chosen.template.shortName} failed: see the output.`, "Show Output").then(c => c && output.show());
      return;
    }
    // The new main file: the .xaml or the .cs named after the item (not its .Designer.cs or code-behind).
    const created = readdirSync(where).filter(n => !before.has(n));
    const main = [`${name}.xaml`, `${name}.cs`, `${name}.vb`, `${name}.json`].find(n => created.includes(n)) ?? created.find(n => n.startsWith(name));
    if (main) await vscode.window.showTextDocument(vscode.Uri.file(join(where, main)));
  };

  context.subscriptions.push(
    vscode.commands.registerCommand(templateCommands.install, () => ensure(true, false)),
    vscode.commands.registerCommand(templateCommands.newProject, newProject),
    vscode.commands.registerCommand(templateCommands.newItem, newItem),
  );

  // The bundled pack, installed once the extension runs (unless turned off), quietly: a machine without a .NET SDK
  // hears about it when it asks for a template.
  if (vscode.workspace.getConfiguration("winformsNT.designer").get<boolean>("installTemplates", true)) {
    void ensure(false, true);
  }
}

/** The name an item starts with, as Visual Studio names a new one. */
function defaultItemName(shortName: string): string {
  const kind = shortName.slice(shortName.lastIndexOf("-") + 1);
  const names: Record<string, string> = {
    form: "Form2", inheritedform: "Form2", inheritedusercontrol: "UserControl2", dialog: "Dialog1", usercontrol: "UserControl1", component: "Component1", markupform: "MarkupForm1",
    theme: "Theme1", pdfform: "PdfForm1", window: "Window1", page: "Page1", customcontrol: "CustomControl1",
    resourcedictionary: "Dictionary1", markupwindow: "MarkupWindow1", pdfwindow: "PdfWindow1", markuppage: "MarkupPage1",
    view: "View1", markupview: "MarkupView1", pdfpage: "PdfPage1",
  };
  return names[kind] ?? "Item1";
}
