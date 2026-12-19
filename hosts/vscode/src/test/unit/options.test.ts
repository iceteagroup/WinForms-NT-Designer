// The extension's options (options.ts) on plain Node: npm run test:unit. What a server is started with, which
// servers a change of the settings restarts, the designer options a page is sent, and the log's timing lines.
import * as assert from "node:assert";
import { join, resolve } from "node:path";
import { readFileSync } from "node:fs";
import { readyMessages } from "../../hoststate";
import {
  configurationName,
  defaultDesignerSettings,
  Delayed,
  designerSettings,
  logFile,
  logLevel,
  logLevels,
  restartPlan,
  SaidOnce,
  sameStart,
  startArguments,
  startedText,
  timingsText,
  type StartOptions,
} from "../../options";

const options: StartOptions = { dll: "/x/server.dll", configuration: "Debug", mcp: false, logLevel: "information", logFile: null };

describe("the options", () => {
  it("the log level is one of the server's, the default otherwise", () => {
    for (const level of logLevels) {
      assert.strictEqual(logLevel(level), level);
    }

    assert.strictEqual(logLevel(" Debug "), "debug");
    assert.strictEqual(logLevel("TRACE"), "trace");
    assert.strictEqual(logLevel("verbose"), "information");
    assert.strictEqual(logLevel(""), "information");
    assert.strictEqual(logLevel(undefined), "information");
    assert.strictEqual(logLevel(3), "information");
  });

  it("the log file is an absolute path on one line without a quote, in a folder that exists; or none with the reason", () => {
    const folders = (...existing: string[]) => (folder: string) => existing.includes(folder);
    const linux = { platform: "linux" as const, folderExists: folders("/var/log") };
    const windows = { platform: "win32" as const, folderExists: folders("C:\\logs", "\\\\server\\share\\logs", "C:\\") };
    const file = "/var/log/designer log.txt";
    assert.deepStrictEqual(logFile(file, linux), { path: file, problem: null });
    assert.deepStrictEqual(logFile(`  ${file} `, linux), { path: file, problem: null });
    for (const none of ["", "   ", undefined, 7]) {
      assert.deepStrictEqual(logFile(none, linux), { path: null, problem: null });
    }

    assert.deepStrictEqual(logFile("logs/designer.log", linux), {
      path: null,
      problem: "winformsNT.designer.logFile 'logs/designer.log' is not an absolute path: the designer servers write no log file.",
    });
    for (const bad of [`${file}"`, `${file}\n--samples`, `${file}\r`, `a\tb${file}`, `${file}\u0000`]) {
      const read = logFile(bad, linux);
      assert.strictEqual(read.path, null, JSON.stringify(bad));
      assert.strictEqual(read.problem, "winformsNT.designer.logFile has a quote or a control character: the designer servers write no log file.");
    }

    // A folder that does not exist (a path that is still being typed): not passed, so the servers still start.
    assert.deepStrictEqual(logFile("/var/lo/designer.log", linux), {
      path: null,
      problem: "winformsNT.designer.logFile '/var/lo/designer.log': its folder does not exist. The designer servers write no log file.",
    });

    // Windows: with its drive or its share. A path from the current drive's root is another file on each drive.
    assert.deepStrictEqual(logFile("C:\\logs\\designer.log", windows), { path: "C:\\logs\\designer.log", problem: null });
    assert.deepStrictEqual(logFile("c:/logs/designer.log", { ...windows, folderExists: folders("c:/logs") }), { path: "c:/logs/designer.log", problem: null });
    assert.deepStrictEqual(logFile("\\\\server\\share\\logs\\designer.log", windows), { path: "\\\\server\\share\\logs\\designer.log", problem: null });
    for (const relative of ["\\logs\\designer.log", "/logs/designer.log", "C:designer.log", "logs\\designer.log", "designer.log"]) {
      assert.deepStrictEqual(logFile(relative, { ...windows, folderExists: () => true }), {
        path: null,
        problem: `winformsNT.designer.logFile '${relative}' is not an absolute path: the designer servers write no log file.`,
      });
    }

    assert.strictEqual(logFile("C:\\lo\\designer.log", windows).problem, "winformsNT.designer.logFile 'C:\\lo\\designer.log': its folder does not exist. The designer servers write no log file.");

    // On this machine: the folder of this test exists, one below it does not.
    assert.deepStrictEqual(logFile(join(__dirname, "designer.log")), { path: join(__dirname, "designer.log"), problem: null });
    assert.strictEqual(logFile(join(__dirname, "no-such-folder", "designer.log")).path, null);
    assert.strictEqual(logFile(resolve("no-such-folder-here", "designer.log")).path, null);
  });

  it("the configuration is a name the server accepts, or Debug with the reason", () => {
    assert.deepStrictEqual(configurationName("Release"), { name: "Release", problem: null });
    assert.deepStrictEqual(configurationName(" Debug-x64_1.0 \n"), { name: "Debug-x64_1.0", problem: null });
    assert.deepStrictEqual(configurationName(""), { name: "Debug", problem: null });
    assert.deepStrictEqual(configurationName(undefined), { name: "Debug", problem: null });
    assert.deepStrictEqual(configurationName(3), { name: "Debug", problem: null });
    assert.deepStrictEqual(configurationName("Release;x"), {
      name: "Debug",
      problem: "winformsNT.designer.configuration 'Release;x' is not a configuration name (letters, digits, '.', '_' and '-'): the designer builds Debug.",
    });
  });

  it("a setting's problem is said once per value", () => {
    const said: string[] = [];
    const once = new SaidOnce((line) => said.push(line));
    once.say(null);
    once.say("a");
    once.say("a");
    once.say("a");
    assert.deepStrictEqual(said, ["a"]);
    once.say("b");
    once.say(null);
    once.say(null);
    // The same problem again after it was gone is said again.
    once.say("a");
    assert.deepStrictEqual(said, ["a", "b", "a"]);
  });

  it("the settings are applied a moment after the last change, once", async () => {
    let applied = 0;
    const delayed = new Delayed(() => applied++, 60);
    const wait = (ms: number) => new Promise((r) => setTimeout(r, ms));
    assert.strictEqual(delayed.pending, false);

    // Changes that follow each other (a text being typed) start the wait again.
    delayed.trigger();
    await wait(25);
    delayed.trigger();
    await wait(25);
    delayed.trigger();
    await wait(25);
    assert.strictEqual(applied, 0);
    assert.strictEqual(delayed.pending, true);
    await wait(150);
    assert.strictEqual(applied, 1);
    assert.strictEqual(delayed.pending, false);

    // A later change applies again; a disposed one (the extension is deactivated) never does.
    delayed.trigger();
    await wait(150);
    assert.strictEqual(applied, 2);
    delayed.trigger();
    delayed.dispose();
    await wait(150);
    assert.strictEqual(applied, 2);
    assert.strictEqual(delayed.pending, false);
  });

  it("the command line: the server's options, the log's only when they are set", () => {
    assert.deepStrictEqual(startArguments(options, "/p/App.csproj", 41), ["/x/server.dll", "--host", "vscode", "--port", "0", "--project", "/p/App.csproj", "--configuration", "Debug", "--parent-pid", "41"]);
    // A local workspace: editor dialogs as windows of the system.
    assert.deepStrictEqual(startArguments(options, "/p/App.csproj", 41, true).slice(-2), ["--dialogs", "native"]);
    assert.deepStrictEqual(
      startArguments({ dll: "/x/server.dll", configuration: "Release", mcp: true, logLevel: "none", logFile: "/logs/a b.log" }, "/p/App.csproj", 41).slice(7),
      ["--configuration", "Release", "--parent-pid", "41", "--mcp", "--log-level", "none", "--log", "/logs/a b.log"],
    );
  });

  it("two starts are the same when every option is (the configuration without case)", () => {
    assert.ok(sameStart(options, { ...options }));
    assert.ok(sameStart(options, { ...options, configuration: "debug" }));
    assert.ok(!sameStart(options, { ...options, configuration: "Release" }));
    assert.ok(!sameStart(options, { ...options, mcp: true }));
    assert.ok(!sameStart(options, { ...options, logLevel: "debug" }));
    assert.ok(!sameStart(options, { ...options, logFile: "/logs/a.log" }));
    assert.ok(!sameStart({ ...options, logFile: "/logs/a.log" }, { ...options, logFile: "/logs/b.log" }));
    assert.ok(!sameStart(options, { ...options, dll: "/y/server.dll" }));
  });

  it("the plan restarts the servers started with other options, running or starting, and no other", () => {
    const servers = [
      { project: "/a/A.csproj", options },
      { project: "/b/B.csproj", options: { ...options, configuration: "Release" } },
      { project: "/c/C.csproj", options: { ...options, logLevel: "debug" as const } },
    ];

    assert.deepStrictEqual(restartPlan(servers, options), ["/b/B.csproj", "/c/C.csproj"]);
    assert.deepStrictEqual(restartPlan(servers, { ...options, configuration: "RELEASE" }), ["/a/A.csproj", "/c/C.csproj"]);
    assert.deepStrictEqual(restartPlan(servers, { ...options, mcp: true }), ["/a/A.csproj", "/b/B.csproj", "/c/C.csproj"]);
    assert.deepStrictEqual(restartPlan([servers[0]!], options), []);
    assert.deepStrictEqual(restartPlan([], options), []);
  });

  it("the designer options: a whole grid size from 2 to 200, the server's defaults otherwise", () => {
    assert.deepStrictEqual(defaultDesignerSettings, { gridSize: 8, snapToGrid: false, modernCode: true });
    assert.deepStrictEqual(designerSettings(16, true), { gridSize: 16, snapToGrid: true, modernCode: true });
    assert.deepStrictEqual(designerSettings(undefined, undefined), defaultDesignerSettings);
    assert.deepStrictEqual(designerSettings("16", "true"), defaultDesignerSettings);
    assert.deepStrictEqual(designerSettings(Number.NaN, 1), defaultDesignerSettings);
    assert.strictEqual(designerSettings(0, false).gridSize, 2);
    assert.strictEqual(designerSettings(-4, false).gridSize, 2);
    assert.strictEqual(designerSettings(1000, false).gridSize, 200);
    assert.strictEqual(designerSettings(7.6, false).gridSize, 8);
    assert.strictEqual(designerSettings(8, false, false).modernCode, false);
    assert.strictEqual(designerSettings(8, false, "no").modernCode, true);
  });

  it("a ready page is sent the designer options", () => {
    assert.deepStrictEqual(readyMessages({ settings: { gridSize: 16, snapToGrid: true, modernCode: true }, debugging: false, building: false }), [{ type: "settings", gridSize: 16, snapToGrid: true, modernCode: true }]);
  });

  it("the timing lines of the log", () => {
    assert.strictEqual(startedText("App.csproj", 411.6, 5123, options), "The designer server for App.csproj started in 412 ms (port 5123, Debug).");
    assert.strictEqual(startedText("App.csproj", 3, 5123, { ...options, configuration: "Release", logLevel: "trace" }), "The designer server for App.csproj started in 3 ms (port 5123, Release, log level trace).");
    assert.strictEqual(timingsText("Form1.cs", 412, 468), "Form1.cs: opened in 412 ms, first frame after 468 ms.");
    // With the page's connection, which its status line said; a version is a version, whatever is sent.
    assert.strictEqual(timingsText("Form1.cs", 412, 468, 19, "0.1.300"), "Form1.cs: opened in 412 ms, first frame after 468 ms. Connected: protocol v19, server 0.1.300.");
    assert.strictEqual(timingsText("Form1.cs", 1, 2, 19, "1\n[x](y)"), "Form1.cs: opened in 1 ms, first frame after 2 ms. Connected: protocol v19, server 1??x??y?.");
  });

  it("package.json has the settings with the defaults the code reads", () => {
    // out/test/unit -> the extension's folder.
    const manifest = JSON.parse(readFileSync(join(__dirname, "..", "..", "..", "package.json"), "utf8")) as {
      contributes: { configuration: { properties: Record<string, { default: unknown; enum?: string[]; minimum?: number; maximum?: number; scope?: string }> } };
    };
    const properties = manifest.contributes.configuration.properties;
    assert.deepStrictEqual(properties["winformsNT.designer.logLevel"]!.enum, [...logLevels]);
    assert.strictEqual(properties["winformsNT.designer.logLevel"]!.default, "information");
    assert.strictEqual(properties["winformsNT.designer.logFile"]!.default, "");
    // Paths of the machine the extension runs on: not a workspace's to set without the user's trust.
    assert.strictEqual(properties["winformsNT.designer.logFile"]!.scope, "machine-overridable");
    assert.strictEqual(properties["winformsNT.designer.serverPath"]!.scope, "machine-overridable");
    assert.strictEqual(properties["winformsNT.designer.gridSize"]!.default, defaultDesignerSettings.gridSize);
    assert.strictEqual(properties["winformsNT.designer.gridSize"]!.minimum, 2);
    assert.strictEqual(properties["winformsNT.designer.gridSize"]!.maximum, 200);
    assert.strictEqual(properties["winformsNT.designer.snapToGrid"]!.default, defaultDesignerSettings.snapToGrid);
  });
});
