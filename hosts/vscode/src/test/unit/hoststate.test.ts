// VS Code's state as the designers are told it (hoststate.ts) and what follows from a change VS Code refuses
// (editgate.ts), on plain Node: npm run test:unit.
import * as assert from "node:assert";
import { join } from "node:path";
import { ChangeQueue, editOutcome, isReadOnlyMode, PartSync, type ApplyResult } from "../../editgate";
import {
  buildCapMilliseconds,
  debuggingReason,
  isBuildTask,
  isDotNetDebugSession,
  readOnlyMessage,
  readyMessages,
  Running,
  taskInfo,
  type HostState,
  type TaskInfo,
  type TaskShape,
} from "../../hoststate";

const state: HostState = { settings: { gridSize: 8, snapToGrid: false, modernCode: true }, debugging: false, building: false };
const settings = { type: "settings", gridSize: 8, snapToGrid: false, modernCode: true };

describe("VS Code's state for the designers", () => {
  it("a ready page gets the settings, readOnly when it is, buildState when a build runs", () => {
    assert.deepStrictEqual(readyMessages(state), [settings]);
    assert.deepStrictEqual(readyMessages({ ...state, debugging: true }), [settings, { type: "readOnly", readOnly: true, reason: "Read-only while debugging." }]);
    assert.deepStrictEqual(readyMessages({ ...state, building: true }), [settings, { type: "buildState", building: true }]);
    assert.deepStrictEqual(readyMessages({ ...state, debugging: true, building: true }, "refused"), [
      settings,
      { type: "readOnly", readOnly: true, reason: "Read-only while debugging." },
      { type: "buildState", building: true },
    ]);
    assert.deepStrictEqual(readyMessages(state, "refused"), [settings, { type: "readOnly", readOnly: true, reason: "refused" }]);
  });

  it("read-only: the debugger's reason first, then a refused change's, else editable", () => {
    assert.strictEqual(debuggingReason, "Read-only while debugging.");
    assert.deepStrictEqual(readOnlyMessage(true, null), { type: "readOnly", readOnly: true, reason: debuggingReason });
    assert.deepStrictEqual(readOnlyMessage(true, "refused"), { type: "readOnly", readOnly: true, reason: debuggingReason });
    assert.deepStrictEqual(readOnlyMessage(false, "refused"), { type: "readOnly", readOnly: true, reason: "refused" });
    assert.deepStrictEqual(readOnlyMessage(false, null), { type: "readOnly", readOnly: false });
  });

  it("the debug sessions and build tasks that run: the first one's start and the last one's end are the changes", () => {
    const running = new Running<string>();
    assert.strictEqual(running.any, false);
    // An end that had no start changes nothing.
    assert.strictEqual(running.delete("a"), false);

    assert.strictEqual(running.add("a"), true);
    assert.strictEqual(running.any, true);
    // A second one (a child session, another task), and the first told twice.
    assert.strictEqual(running.add("b"), false);
    assert.strictEqual(running.add("a"), false);
    assert.strictEqual(running.delete("a"), false);
    assert.strictEqual(running.any, true);
    assert.strictEqual(running.delete("a"), false);
    assert.strictEqual(running.delete("b"), true);
    assert.strictEqual(running.any, false);
    assert.strictEqual(running.add("c"), true);
  });

  it("a build task that never ends is dropped at the cap, and the designers are told once", async () => {
    assert.strictEqual(buildCapMilliseconds, 10 * 60 * 1000);
    let expired = 0;
    const running = new Running<string>(60, () => expired++);
    const wait = (ms: number) => new Promise((r) => setTimeout(r, ms));

    // One that ends in time: nothing expires.
    assert.strictEqual(running.add("ends"), true);
    assert.strictEqual(running.delete("ends"), true);
    await wait(150);
    assert.strictEqual(expired, 0);

    // Two that never end: dropped at their caps; the state changes when the last one is, and is told once.
    assert.strictEqual(running.add("a"), true);
    await wait(30);
    assert.strictEqual(running.add("b"), false);
    // Told again, it keeps its first start's cap.
    assert.strictEqual(running.add("a"), false);
    await wait(55);
    assert.strictEqual(running.any, true);
    assert.strictEqual(expired, 0);
    await wait(150);
    assert.strictEqual(running.any, false);
    assert.strictEqual(expired, 1);
    // Their late ends change nothing.
    assert.strictEqual(running.delete("a"), false);
    assert.strictEqual(running.delete("b"), false);

    // Disposed (the extension is deactivated): nothing is told later.
    running.add("c");
    running.dispose();
    await wait(150);
    assert.strictEqual(expired, 1);
    assert.strictEqual(running.any, false);
  });

  it("read-only while debugging is for .NET sessions, and the sessions they are parents of", () => {
    for (const type of ["coreclr", "clr", "dotnet", "mono", "CoreCLR"]) {
      assert.ok(isDotNetDebugSession({ type }), type);
    }

    for (const type of ["node", "pwa-node", "python", "chrome", "cppvsdbg", "", "dotnet-script"]) {
      assert.ok(!isDotNetDebugSession({ type }), type);
    }

    // A child session keeps what its parent debugs, whatever its own type says.
    assert.ok(isDotNetDebugSession({ type: "child", parentSession: { type: "coreclr" } }));
    assert.ok(isDotNetDebugSession({ type: "x", parentSession: { type: "y", parentSession: { type: "dotnet" } } }));
    assert.ok(isDotNetDebugSession({ type: "coreclr", parentSession: { type: "blazorwasm" } }));
    assert.ok(!isDotNetDebugSession({ type: "pwa-chrome", parentSession: { type: "pwa-node" } }));
  });

  it("a build task: the build group, the C# extensions' dotnet build, a dotnet build or msbuild command; never a background task", () => {
    const task = (info: Partial<TaskInfo>): TaskInfo => ({ background: false, type: "shell", ...info });
    assert.ok(isBuildTask(task({ group: "build", type: "npm" })));
    assert.ok(!isBuildTask(task({ group: "build", background: true })));
    assert.ok(!isBuildTask(task({ group: "test", type: "npm" })));
    assert.ok(!isBuildTask(task({ type: "npm" })));
    // C# Dev Kit and the C# extension.
    assert.ok(isBuildTask(task({ type: "dotnet", task: "build" })));
    assert.ok(isBuildTask(task({ type: "dotnet", task: "build /p/App.csproj" })));
    assert.ok(isBuildTask(task({ type: "dotnet", task: "Rebuild" })));
    assert.ok(!isBuildTask(task({ type: "dotnet", task: "clean" })));
    assert.ok(!isBuildTask(task({ type: "dotnet", task: "watch" })));
    assert.ok(!isBuildTask(task({ type: "dotnet" })));
    // A process.
    assert.ok(isBuildTask(task({ type: "process", program: "dotnet", args: ["build", "/p/App.csproj", "/property:GenerateFullPaths=true"] })));
    assert.ok(isBuildTask(task({ type: "process", program: "C:\\Program Files\\dotnet\\dotnet.exe", args: ["publish"] })));
    assert.ok(isBuildTask(task({ type: "process", program: "/usr/share/dotnet/dotnet", args: ["msbuild"] })));
    assert.ok(isBuildTask(task({ type: "process", program: "msbuild", args: ["/t:Build"] })));
    assert.ok(isBuildTask(task({ type: "process", program: "C:\\VS\\MSBuild\\Current\\Bin\\MSBuild.exe", args: [] })));
    assert.ok(!isBuildTask(task({ type: "process", program: "dotnet", args: ["run"] })));
    assert.ok(!isBuildTask(task({ type: "process", program: "dotnet", args: ["watch", "build"] })));
    assert.ok(!isBuildTask(task({ type: "process", program: "dotnet", args: ["test"] })));
    assert.ok(!isBuildTask(task({ type: "process", program: "dotnet", args: [] })));
    assert.ok(!isBuildTask(task({ type: "process", program: "dotnet", args: ["build"], background: true })));
    assert.ok(!isBuildTask(task({ type: "process", program: "not-dotnet", args: ["build"] })));
    assert.ok(!isBuildTask(task({ type: "process", program: "npm", args: ["run", "build"] })));
    // A shell line, command by command.
    assert.ok(isBuildTask(task({ commandLine: "dotnet build" })));
    assert.ok(isBuildTask(task({ commandLine: "  dotnet build App.csproj -c Release" })));
    assert.ok(isBuildTask(task({ commandLine: "\"C:\\Program Files\\dotnet\\dotnet.exe\" pack" })));
    assert.ok(isBuildTask(task({ commandLine: "cd src && dotnet build" })));
    assert.ok(isBuildTask(task({ commandLine: "cd src; dotnet publish -c Release" })));
    assert.ok(isBuildTask(task({ commandLine: "dotnet restore && dotnet build --no-restore" })));
    assert.ok(isBuildTask(task({ commandLine: "msbuild.exe /t:Build App.sln" })));
    assert.ok(isBuildTask(task({ commandLine: "'/opt/my tools/msbuild' App.sln" })));
    assert.ok(!isBuildTask(task({ commandLine: "dotnet run" })));
    assert.ok(!isBuildTask(task({ commandLine: "dotnet builder" })));
    assert.ok(!isBuildTask(task({ commandLine: "echo dotnet build" })));
    assert.ok(!isBuildTask(task({ commandLine: "mydotnet build" })));
    assert.ok(!isBuildTask(task({ commandLine: "cd src && dotnet test" })));
    assert.ok(!isBuildTask(task({ commandLine: "" })));
    assert.ok(!isBuildTask(task({})));
  });

  it("reads tasks as tasks.json and the C# extensions give them", () => {
    const build = (shape: Partial<TaskShape>): boolean => isBuildTask(taskInfo({ isBackground: false, definition: { type: "process" }, ...shape }));

    // The "build" task the C# extension writes into tasks.json: a process, no group.
    const generated: TaskShape = {
      isBackground: false,
      definition: { type: "process", label: "build", command: "dotnet" },
      execution: { process: "dotnet", args: ["build", "${workspaceFolder}/App.csproj", "/property:GenerateFullPaths=true", "/consoleloggerparameters:NoSummary"] },
    };
    assert.deepStrictEqual(taskInfo(generated), {
      group: undefined,
      background: false,
      type: "process",
      task: undefined,
      program: "dotnet",
      args: ["build", "${workspaceFolder}/App.csproj", "/property:GenerateFullPaths=true", "/consoleloggerparameters:NoSummary"],
    });
    assert.ok(isBuildTask(taskInfo(generated)));
    // Its "watch" task: dotnet watch run, and "publish".
    assert.ok(!build({ execution: { process: "dotnet", args: ["watch", "run", "--project", "${workspaceFolder}/App.csproj"] } }));
    assert.ok(build({ execution: { process: "dotnet", args: ["publish", "${workspaceFolder}/App.csproj"] } }));

    // A shell task with one command text, and one with its arguments apart (texts and quoted texts).
    assert.ok(build({ definition: { type: "shell" }, execution: { commandLine: "dotnet build -c Release", command: undefined, args: undefined } }));
    assert.deepStrictEqual(taskInfo({ isBackground: false, definition: { type: "shell" }, execution: { command: "dotnet", args: ["build", { value: "My App.csproj", quoting: 2 }] } }).commandLine, "dotnet build My App.csproj");
    assert.ok(build({ definition: { type: "shell" }, execution: { command: "dotnet", args: ["build", { value: "My App.csproj", quoting: 2 }] } }));
    assert.ok(build({ definition: { type: "shell" }, execution: { command: { value: "C:\\Program Files\\dotnet\\dotnet.exe", quoting: 2 }, args: ["build"] } }));
    assert.ok(build({ definition: { type: "shell" }, execution: { command: "cd src && dotnet build", args: [] } }));
    assert.ok(!build({ definition: { type: "shell" }, execution: { command: "npm", args: ["run", "build"] } }));

    // C# Dev Kit's task: a custom execution; the definition says what it is.
    assert.ok(build({ definition: { type: "dotnet", task: "build", file: "/p/App.csproj" }, execution: {} }));
    assert.ok(!build({ definition: { type: "dotnet", task: "clean" }, execution: {} }));
    // Any task of the build group, and never a background one (tsc --watch as the default build task).
    assert.ok(build({ group: { id: "build" }, definition: { type: "npm", script: "compile" }, execution: { commandLine: "npm run compile" } }));
    assert.ok(!build({ group: { id: "build" }, isBackground: true, definition: { type: "npm", script: "watch" }, execution: { commandLine: "npm run watch" } }));
    assert.ok(!build({ group: { id: "test" }, definition: { type: "npm", script: "test" }, execution: { commandLine: "npm test" } }));
    // No execution at all.
    assert.ok(!build({ definition: { type: "custom" } }));
    assert.ok(!build({ definition: { type: "custom" }, execution: null }));
  });
});

describe("a designer change in VS Code (the edit gate)", () => {
  const file = join("p", "Form1.Designer.cs");
  const warn = "Form1.Designer.cs could not be changed in VS Code: it is read-only, or it changed at the same moment. The designer's last change was undone.";
  const reason = "Form1.Designer.cs is read-only in VS Code: the designer's last change was undone. Switch to this designer again to edit.";

  it("applied: nothing to say, nothing to send, editable", () => {
    assert.deepStrictEqual(editOutcome(file, { applied: true }), { log: null, post: [], warn: null, refused: null });
  });

  it("refused: the document's text goes back as a reload, the log names the file, the user is told; the designer stays editable", () => {
    assert.deepStrictEqual(editOutcome(file, { applied: false, text: "partial class Form1 { }" }), {
      log: "VS Code did not apply the designer's change to Form1.Designer.cs. The designer was set back to the file's text.",
      post: [{ type: "reload", path: file, text: "partial class Form1 { }" }],
      warn,
      refused: null,
    });
    assert.strictEqual(editOutcome(file, { applied: false, text: "x", readOnly: false }).refused, null);
    // An empty document is a text too.
    assert.deepStrictEqual(editOutcome(file, { applied: false, text: "" }).post, [{ type: "reload", path: file, text: "" }]);
  });

  it("refused for a file that is read-only: the designer is read-only too, with the reason", () => {
    assert.deepStrictEqual(editOutcome(file, { applied: false, text: "t", readOnly: true }), {
      log: "VS Code did not apply the designer's change to Form1.Designer.cs (the file is read-only). The designer was set back to the file's text.",
      post: [{ type: "reload", path: file, text: "t" }],
      warn,
      refused: reason,
    });
    // The mode of a file nobody may write: the read-only attribute on Windows (0444), no write bit elsewhere.
    assert.ok(isReadOnlyMode(0o100444));
    assert.ok(isReadOnlyMode(0o100555));
    assert.ok(isReadOnlyMode(0o100000));
    assert.ok(!isReadOnlyMode(0o100644));
    assert.ok(!isReadOnlyMode(0o100666));
    assert.ok(!isReadOnlyMode(0o100464));
  });

  it("failed with an error: the error is in the log, never the file's text", () => {
    const outcome = editOutcome(file, { applied: false, text: "secret source", error: "the edit failed" });
    assert.strictEqual(outcome.log, "VS Code did not apply the designer's change to Form1.Designer.cs: the edit failed. The designer was set back to the file's text.");
    assert.ok(!outcome.log!.includes("secret source") && !outcome.warn!.includes("secret source"));
    assert.deepStrictEqual(outcome.post, [{ type: "reload", path: file, text: "secret source" }]);
  });

  it("a file VS Code cannot open: no text to go back to", () => {
    assert.deepStrictEqual(editOutcome(file, { applied: false, text: null, error: "cannot open the file" }), {
      log: "VS Code did not apply the designer's change to Form1.Designer.cs: cannot open the file. The designer may differ from the file until it is opened again.",
      post: [],
      warn,
      refused: null,
    });
  });

  it("dropped behind a change that was not applied: set back, logged, and the user is not told a second time", () => {
    assert.deepStrictEqual(editOutcome(file, { applied: false, text: "t", superseded: true }), {
      log: "The designer's change to Form1.Designer.cs was not applied: a change before it was not. The designer was set back to the file's text.",
      post: [{ type: "reload", path: file, text: "t" }],
      warn: null,
      refused: null,
    });
  });
});

describe("another file of the form's class (PartSync)", () => {
  const part = "C:\\p\\Form1.Logic.cs";

  it("a file never seen takes a change only while its document has no unsaved change", () => {
    const sync = new PartSync();
    assert.strictEqual(sync.knows(part), false);
    assert.strictEqual(sync.accepts(part, "on disk", false), true);
    assert.strictEqual(sync.accepts(part, "typed", true), false);
  });

  it("a file the designer changed takes the next change only for the text that change left", () => {
    const sync = new PartSync();
    sync.agree(part, "renamed once");
    // The same file in another case only where the file system has none.
    const caseless = process.platform !== "linux";
    assert.strictEqual(sync.knows(part.toUpperCase()), caseless);
    // Dirty or not: the first change left the document dirty, and that is the text the server has.
    assert.strictEqual(sync.accepts(part, "renamed once", true), true);
    // (On Linux another file, never seen and not dirty: it takes the change too.)
    assert.strictEqual(sync.accepts(part.toUpperCase(), "renamed once", false), true);
    // Typed since, or undone back to the saved text (the document is then not dirty): another text.
    assert.strictEqual(sync.accepts(part, "renamed once and typed", true), false);
    assert.strictEqual(sync.accepts(part, "on disk", false), false);
    // The designer was sent the document's text (the reload that set it back): they agree again.
    sync.agree(part, "renamed once and typed");
    assert.strictEqual(sync.accepts(part, "renamed once and typed", true), true);
  });

  it("the outcome of a change that was not tried: the reload, a warning that says to rename again, no read-only", () => {
    assert.deepStrictEqual(editOutcome(part, { applied: false, text: "typed", unknownText: true }), {
      log: "The designer's change to Form1.Logic.cs was not applied: the file has changes the designer did not know of. The designer was set back to the file's text.",
      post: [{ type: "reload", path: part, text: "typed" }],
      warn: "Form1.Logic.cs has unsaved changes the designer did not know of; the rename was undone. Rename again.",
      refused: null,
    });
  });
});

describe("ChangeQueue", () => {
  /** A document the queued changes append to; <c>refuse</c> names the changes VS Code does not take. */
  function document(refuse: string[] = []): { text: string; tried: string[]; apply: (change: string) => () => Promise<ApplyResult>; current: () => Promise<string | null> } {
    const doc = {
      text: "",
      tried: [] as string[],
      apply: (change: string) => async (): Promise<ApplyResult> => {
        // As VS Code: the answer comes later.
        await new Promise((resolve) => setTimeout(resolve, 5));
        doc.tried.push(change);
        if (refuse.includes(change)) {
          return { applied: false, text: doc.text, readOnly: true };
        }

        doc.text += change;
        return { applied: true };
      },
      current: async () => doc.text,
    };
    return doc;
  }

  it("applies changes one at a time, in the order they arrive", async () => {
    const doc = document();
    const queue = new ChangeQueue();

    const results = await Promise.all(["a", "b", "c"].map((change) => queue.enqueue(doc.apply(change), doc.current)));

    assert.deepStrictEqual(results, [{ applied: true }, { applied: true }, { applied: true }]);
    assert.strictEqual(doc.text, "abc");
  });

  it("two changes queued behind a refused one are not tried: each answers with the text as it is", async () => {
    const doc = document(["b"]);
    const queue = new ChangeQueue();

    // All four arrive before the first is applied: c and d were computed for a text with b in it.
    const results = await Promise.all(["a", "b", "c", "d"].map((change) => queue.enqueue(doc.apply(change), doc.current)));

    assert.deepStrictEqual(results, [
      { applied: true },
      { applied: false, text: "a", readOnly: true },
      { applied: false, text: "a", superseded: true },
      { applied: false, text: "a", superseded: true },
    ]);
    assert.deepStrictEqual(doc.tried, ["a", "b"]);
    assert.strictEqual(doc.text, "a");

    // A change that arrives afterwards was computed for the text the reload gave: it is tried.
    assert.deepStrictEqual(await queue.enqueue(doc.apply("e"), doc.current), { applied: true });
    assert.strictEqual(doc.text, "ae");
  });

  it("a change that fails with an error counts as not applied, and the queue goes on", async () => {
    const doc = document();
    const queue = new ChangeQueue();
    const failing = queue.enqueue(() => Promise.reject(new Error("the edit failed")), doc.current);
    const behind = queue.enqueue(doc.apply("b"), () => Promise.reject(new Error("cannot open")));

    assert.deepStrictEqual(await failing, { applied: false, text: "", error: "the edit failed" });
    // Its file cannot be read either: no text to go back to.
    assert.deepStrictEqual(await behind, { applied: false, text: null, superseded: true });
    assert.deepStrictEqual(await queue.enqueue(doc.apply("c"), doc.current), { applied: true });
    assert.deepStrictEqual(doc.tried, ["c"]);
  });
});
