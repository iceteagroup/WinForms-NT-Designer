// Phase 10 checks: the extension activates, starts the project's designer server, opens the
// custom editor, applies the designer's changes to VS Code's documents, and sends other changes back as reloads.
import * as assert from "node:assert";
import { existsSync, rmSync } from "node:fs";
import { join } from "node:path";
import * as vscode from "vscode";
import { applyChange, DocumentFollower } from "../../bridge";
import { editOutcome } from "../../editgate";
import type { ExtensionApi } from "../../extension";
import { projectFile, views } from "../../provider";
import { formBadge, formDecoration } from "../../decorations";
import { mcpDefinition, mcpProviderId } from "../../mcp";
import { toolWindowUrl } from "../../toolwindows";

const workspace = process.env["DESIGNER_TEST_WORKSPACE"]!;
const loginForm = join(workspace, "samples/Corpus/LoginForm.cs");
const loginDesigner = join(workspace, "samples/Corpus/LoginForm.Designer.cs");

async function api(): Promise<ExtensionApi> {
  const extension = vscode.extensions.getExtension<ExtensionApi>("icetea.winforms-nt-designer")!;
  return extension.isActive ? extension.exports : extension.activate();
}

async function until(condition: () => boolean, what: string, seconds = 60): Promise<void> {
  const started = Date.now();
  while (!condition()) {
    assert.ok(Date.now() - started < seconds * 1000, `Not within ${seconds} seconds: ${what}.`);
    await new Promise((resolve) => setTimeout(resolve, 100));
  }
}

describe("WinForms NT Designer", () => {
  it("activates and contributes its commands", async () => {
    await api();
    const commands = await vscode.commands.getCommands(true);
    for (const command of ["winformsNT.openDesigner", "winformsNT.undo", "winformsNT.redo", "winformsNT.delete", "winformsNT.selectAll"]) {
      assert.ok(commands.includes(command), command);
    }
  });

  it("starts the project's designer server, which serves the web client", async () => {
    const server = await (await api()).servers.get(join(workspace, "samples/Corpus/Corpus.csproj"));
    const response = await fetch(`http://127.0.0.1:${server.port}/`);
    assert.strictEqual(response.status, 200);
    assert.match(await response.text(), /<canvas id="frame"/);
  });

  it("offers the designer's MCP tools to Copilot behind a setting that is on by default", async () => {
    await api();
    const extension = vscode.extensions.getExtension("icetea.winforms-nt-designer")!;
    const contributes = (extension.packageJSON as { contributes: { mcpServerDefinitionProviders: { id: string }[] } }).contributes;
    assert.deepStrictEqual(contributes.mcpServerDefinitionProviders.map((p) => p.id), [mcpProviderId]);
    assert.strictEqual(vscode.workspace.getConfiguration("winformsNT.designer").get<boolean>("mcp"), true);
    // The launcher next to the server, run by the server's dotnet: no port or token in the definition.
    assert.deepStrictEqual(mcpDefinition("/usr/bin/dotnet", "/ext/server/winforms-nt-designer.dll"), {
      label: "WinForms NT Designer",
      command: "/usr/bin/dotnet",
      args: [join("/ext/server", "winforms-nt-designer-mcp.dll")],
    });
  });

  it("marks forms' .cs files with a badge and nests their .Designer.cs and .resx under them", async () => {
    await api();
    assert.strictEqual(formDecoration(loginForm)?.badge, formBadge);
    assert.strictEqual(formDecoration(loginDesigner), undefined);
    assert.strictEqual(formDecoration(join(workspace, "samples/Corpus/Customer.cs")), undefined);
    assert.strictEqual(vscode.workspace.getConfiguration("winformsNT.designer").get<boolean>("formBadge"), true);
    assert.strictEqual(vscode.workspace.getConfiguration("explorer.fileNesting").get<Record<string, string>>("patterns")?.["*.cs"], "${capture}.Designer.cs, ${capture}.Designer.xaml, ${capture}.resx");
  });

  it("contributes the toolbox, properties and outline as tool windows", async () => {
    await api();
    const extension = vscode.extensions.getExtension("icetea.winforms-nt-designer")!;
    const contributed = (extension.packageJSON as { contributes: { views: Record<string, { id: string }[]> } }).contributes.views["winformsNT"]!.map((v) => v.id);
    assert.deepStrictEqual(contributed, ["winformsNT.toolbox", "winformsNT.properties", "winformsNT.outline"]);
    assert.strictEqual(toolWindowUrl("http://127.0.0.1:5000/", "properties", 7, "dark", "t0k"), "http://127.0.0.1:5000/?view=properties&attach=7&host=vscode&status=host&theme=dark#token=t0k");
    // The views can be shown (their providers are registered).
    await vscode.commands.executeCommand("winformsNT.properties.focus");
  });

  it("opens a form in the designer with Open in Designer", async () => {
    await vscode.window.showTextDocument(vscode.Uri.file(loginForm));
    await vscode.commands.executeCommand("winformsNT.openDesigner");
    const input = vscode.window.tabGroups.activeTabGroup.activeTab?.input;
    assert.ok(input instanceof vscode.TabInputCustom, "a custom editor is active");
    assert.strictEqual((input as vscode.TabInputCustom).viewType, "winformsNT.designer");

    // The view is registered for the tool windows (they attach to its document once its client is ready).
    assert.ok(views.length > 0 && views[0]!.base.startsWith("http"), "the designer view is known to the tool windows");
    await vscode.commands.executeCommand("workbench.action.closeAllEditors");
  });

  it("applies a designer change to the document as a WorkspaceEdit, and does not send it back", async () => {
    const posted: unknown[] = [];
    const follower = new DocumentFollower(loginForm, (m) => posted.push(m));
    try {
      const document = await vscode.workspace.openTextDocument(loginDesigner);
      const at = document.getText().indexOf("\"Sign in\"");
      assert.ok(at > 0);
      assert.ok(await follower.apply(loginDesigner, [{ start: at, end: at + "\"Sign in\"".length, newText: "\"Log in\"" }]));
      assert.ok(document.getText().includes("this.okButton.Text = \"Log in\";"));
      assert.ok(document.isDirty, "VS Code owns the dirty state");
      assert.deepStrictEqual(posted, []);
    } finally {
      follower.dispose();
      await vscode.commands.executeCommand("workbench.action.files.revert");
    }
  });

  it("makes the XAML file of a form converted to XAML, and takes it away again", async () => {
    const posted: { type: string; path?: string; text?: string }[] = [];
    const follower = new DocumentFollower(loginForm, (m) => posted.push(m as { type: string }));
    const xaml = join(workspace, "samples/Corpus/LoginForm.Designer.xaml");
    try {
      const text = "<Form />\n";
      assert.ok(await follower.apply(xaml, [{ start: 0, end: 0, newText: text }]));
      const document = await vscode.workspace.openTextDocument(xaml);
      assert.strictEqual(document.getText(), text);
      assert.strictEqual(posted.length, 0);

      // Typed in the XAML: the designer hears it.
      const edit = new vscode.WorkspaceEdit();
      edit.insert(document.uri, new vscode.Position(0, 5), " Text=\"Log in\"");
      assert.ok(await vscode.workspace.applyEdit(edit));
      assert.ok(posted.some((m) => m.type === "reload" && m.path === document.uri.fsPath && m.text === "<Form Text=\"Log in\" />\n"));

      assert.ok(await follower.apply(xaml, [{ start: 0, end: document.getText().length, newText: "" }]));
      assert.ok(!existsSync(xaml));
    } finally {
      follower.dispose();
      rmSync(xaml, { force: true });
    }
  });

  it("applies changes that arrive back to back in order, each on the text the previous one left (Copilot's bursts)", async () => {
    const follower = new DocumentFollower(loginForm, () => undefined);
    try {
      const document = await vscode.workspace.openTextDocument(loginDesigner);
      const original = document.getText();
      // As the server sends them: each change's offsets are in the text after the previous one.
      const changes: { start: number; end: number; newText: string }[][] = [];
      let expected = original;
      for (const [find, replace] of [["\"Sign in\"", "\"Log in\""], ["\"Cancel\"", "\"Close\""], ["\"Log in\"", "\"Enter\""], ["this.SuspendLayout();", "this.SuspendLayout();\n            // added"]] as const) {
        const at = expected.indexOf(find);
        assert.ok(at > 0, find);
        changes.push([{ start: at, end: at + find.length, newText: replace }]);
        expected = expected.slice(0, at) + replace + expected.slice(at + find.length);
      }

      // Not awaited one by one: they arrive while the previous one is still being applied.
      const results = await Promise.all(changes.map((edits) => follower.apply(loginDesigner, edits)));
      assert.ok(results.every((r) => r));
      assert.strictEqual(document.getText(), expected);
    } finally {
      follower.dispose();
      await vscode.commands.executeCommand("workbench.action.files.revert");
    }
  });

  it("sends a change made outside the designer back as a reload, and a save as a save", async () => {
    const posted: { type: string; path?: string; text?: string }[] = [];
    const follower = new DocumentFollower(loginForm, (m) => posted.push(m as { type: string }));
    try {
      const document = await vscode.workspace.openTextDocument(loginDesigner);
      const edit = new vscode.WorkspaceEdit();
      edit.insert(document.uri, new vscode.Position(0, 0), "// edited\n");
      assert.ok(await vscode.workspace.applyEdit(edit));
      const reload = posted.find((m) => m.type === "reload");
      assert.ok(reload, "a reload was sent");
      assert.strictEqual(reload.path, document.uri.fsPath);
      assert.ok(reload.text!.startsWith("// edited\n"));
      await document.save();
      assert.ok(posted.some((m) => m.type === "save"));
    } finally {
      follower.dispose();
    }
  });

  it("restarts a project's server at once when a setting it is started with changes", async () => {
    const servers = (await api()).servers;
    const project = join(workspace, "samples/Corpus/Corpus.csproj");
    const before = await servers.get(project);
    const settings = vscode.workspace.getConfiguration("winformsNT.designer");
    try {
      await settings.update("logLevel", "debug", vscode.ConfigurationTarget.Global);
      await until(() => servers.running().some((s) => s.project === project && s !== before), "a new server of the project");
      const after = servers.running().find((s) => s.project === project)!;
      assert.strictEqual(after.options.logLevel, "debug");
      assert.notStrictEqual(after.process.pid, before.process.pid);
      assert.ok(before.process.exitCode !== null || before.process.signalCode !== null, "the old server ended before the new one started");
      const response = await fetch(`http://127.0.0.1:${after.port}/`);
      assert.strictEqual(response.status, 200);

      // A designer option concerns no server: the pages are sent it, nothing is restarted.
      await settings.update("gridSize", 16, vscode.ConfigurationTarget.Global);
      await new Promise((resolve) => setTimeout(resolve, 2000));
      assert.strictEqual(servers.running().find((s) => s.project === project), after);
    } finally {
      await settings.update("gridSize", undefined, vscode.ConfigurationTarget.Global);
      await settings.update("logLevel", undefined, vscode.ConfigurationTarget.Global);
      await until(() => servers.running().some((s) => s.project === project && s.options.logLevel === "information"), "the server with the default log level again");
    }
  });

  it("says what became of a designer change: applied, or not with what the designer is set back to", async () => {
    const posted: unknown[] = [];
    const follower = new DocumentFollower(loginForm, (m) => posted.push(m));
    try {
      const document = await vscode.workspace.openTextDocument(loginDesigner);
      const at = document.getText().indexOf("\"Sign in\"");
      assert.deepStrictEqual(await follower.change(loginDesigner, [{ start: at, end: at + "\"Sign in\"".length, newText: "\"Log in\"" }]), { applied: true });
      assert.deepStrictEqual(await follower.change(loginDesigner, []), { applied: true });
      assert.deepStrictEqual(posted, []);

      // A file VS Code cannot open: not applied, no text to go back to, and the designer says so.
      const missing = join(workspace, "samples/Corpus/NoSuchForm.Designer.cs");
      const result = await applyChange(missing, [{ start: 0, end: 0, newText: "x" }]);
      assert.strictEqual(result.applied, false);
      assert.ok(!result.applied && result.text === null && typeof result.error === "string");
      const outcome = editOutcome(missing, result);
      assert.deepStrictEqual(outcome.post, []);
      assert.ok(outcome.log!.startsWith("VS Code did not apply the designer's change to NoSuchForm.Designer.cs: "));
    } finally {
      follower.dispose();
      await vscode.commands.executeCommand("workbench.action.files.revert");
    }
  });

  it("tells the designers that a build runs while a build task does", async () => {
    const state = (await api()).state;
    assert.strictEqual(state().building, false);
    // Node as VS Code has it, running for two seconds, as a task of the build group.
    const task = new vscode.Task(
      { type: "process" },
      vscode.TaskScope.Workspace,
      "designer test build",
      "test",
      new vscode.ProcessExecution(process.execPath, ["-e", "setTimeout(() => undefined, 2000)"], { env: { ELECTRON_RUN_AS_NODE: "1" } }),
    );
    task.group = vscode.TaskGroup.Build;
    task.presentationOptions = { reveal: vscode.TaskRevealKind.Never };

    await vscode.tasks.executeTask(task);

    await until(() => state().building, "the build task's start");
    await until(() => !state().building, "the build task's end");
    assert.strictEqual(state().debugging, false);
  });

  it("shows a designer's problems in the Problems view, and removes them when it closes", async () => {
    const problems = (await api()).problems;
    const designer = {};
    const uri = vscode.Uri.file(loginDesigner);
    const ours = () => vscode.languages.getDiagnostics(uri).filter((d) => d.source === "WinForms NT Designer");
    try {
      problems.update(designer, loginForm, join(workspace, "samples/Corpus"), [
        { severity: "error", code: "WFD1001", message: "The type \"Gauge\" was not found.", path: loginDesigner, line: 31, column: 13 },
        { severity: "warning", code: "CS0168", message: "The variable is declared but never used.", path: loginForm, line: 7 },
        { severity: "info", code: "WFD3005", message: "The project was never built." },
      ]);

      const shown = ours();
      assert.deepStrictEqual(shown.map((d) => [d.code, d.severity, d.range.start.line, d.range.start.character, d.message]), [
        ["WFD1001", vscode.DiagnosticSeverity.Error, 30, 12, "The type \"Gauge\" was not found."],
        ["WFD3005", vscode.DiagnosticSeverity.Information, 0, 0, "The project was never built."],
      ]);
      // The compiler's diagnostic is not the designer's to show.
      assert.deepStrictEqual(vscode.languages.getDiagnostics(vscode.Uri.file(loginForm)).filter((d) => d.source === "WinForms NT Designer"), []);

      // The next list replaces it; the designer closes (or its server exits): none.
      problems.update(designer, loginForm, join(workspace, "samples/Corpus"), [{ severity: "info", code: "WFD3005", message: "The project was never built." }]);
      assert.deepStrictEqual(ours().map((d) => d.code), ["WFD3005"]);
      problems.update(designer, loginForm, join(workspace, "samples/Corpus"), null);
      assert.deepStrictEqual(ours(), []);
    } finally {
      problems.update(designer, loginForm, join(workspace, "samples/Corpus"), null);
    }
  });

  it("reverts a form's unsaved files, its .Designer.cs too, with Revert Form", async () => {
    await api();
    const document = await vscode.workspace.openTextDocument(loginDesigner);
    // Earlier tests leave the document changed: the disk text is what it reverts to.
    const original = new TextDecoder("utf-8").decode(await vscode.workspace.fs.readFile(document.uri)).replace(/^\uFEFF/, "");
    const edit = new vscode.WorkspaceEdit();
    edit.insert(document.uri, new vscode.Position(0, 0), "// unsaved\n");
    assert.ok(await vscode.workspace.applyEdit(edit));
    assert.ok(document.isDirty);
    await vscode.commands.executeCommand("winformsNT.revertForm", vscode.Uri.file(loginForm));
    assert.strictEqual(document.getText(), original);
    assert.ok(!document.isDirty);
  });

  it("opens only the project's own files for the client (View Code, event handlers)", () => {
    const project = join("/repo", "App");
    assert.strictEqual(projectFile(project, join(project, "Form1.Designer.cs")), join(project, "Form1.Designer.cs"));
    assert.strictEqual(projectFile(project, "Forms/Form2.cs"), join(project, "Forms", "Form2.cs"));
    assert.strictEqual(projectFile(project, join("/repo", "Other", "x.cs")), null);
    assert.strictEqual(projectFile(project, "../secret.txt"), null);
    assert.strictEqual(projectFile(project, project), null);
  });
});
