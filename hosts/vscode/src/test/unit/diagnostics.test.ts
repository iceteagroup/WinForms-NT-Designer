// The designer's problems for VS Code's Problems view (diagnostics.ts) on plain Node: npm run test:unit. Which
// diagnostics are shown, on which file and where, and what each file has while designers come and go.
import * as assert from "node:assert";
import { readFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { fileKey, isDesignerCode, problems, problemSource, ProblemStore, type Problem } from "../../diagnostics";
import { toHost, type HostDiagnostic } from "../../messages";

const project = resolve("work", "App");
const form = join(project, "Form1.cs");
const designer = join(project, "Form1.Designer.cs");

describe("the designer's problems", () => {
  it("only the designer's own codes are shown", () => {
    assert.ok(isDesignerCode("WFD1001"));
    assert.ok(isDesignerCode("WFD3005"));
    assert.ok(!isDesignerCode("CS0168"));
    assert.ok(!isDesignerCode("WFD"));
    assert.ok(!isDesignerCode("wfd1001"));
    assert.ok(!isDesignerCode("XWFD1001"));
    assert.ok(!isDesignerCode(""));
    assert.strictEqual(problemSource, "WinForms NT Designer");
  });

  it("a list becomes problems: the filter, the file, the position from 1-based to 0-based", () => {
    const list: HostDiagnostic[] = [
      { severity: "error", code: "WFD1001", message: "The type \"Gauge\" was not found.", path: designer, line: 31, column: 13 },
      // The compiler's: already in VS Code from its own build.
      { severity: "warning", code: "CS0168", message: "The variable is declared but never used.", path: form, line: 7 },
      // Without a file: on the form's .Designer.cs, at its start.
      { severity: "info", code: "WFD3005", message: "The project was never built." },
      // A line without a column, in another file of the project, given relative to it.
      { severity: "warning", code: "WFD4002", message: "A statement was not understood.", path: join("Controls", "Gauge.cs"), line: 7 },
    ];

    assert.deepStrictEqual(problems(form, project, list), [
      { file: designer, severity: "error", code: "WFD1001", message: "The type \"Gauge\" was not found.", line: 30, column: 12 },
      { file: designer, severity: "info", code: "WFD3005", message: "The project was never built.", line: 0, column: 0 },
      { file: join(project, "Controls", "Gauge.cs"), severity: "warning", code: "WFD4002", message: "A statement was not understood.", line: 6, column: 0 },
    ]);
    assert.deepStrictEqual(problems(form, project, []), []);
  });

  it("the default file is the form's .Designer.cs, whichever of its files the designer was opened on", () => {
    const list: HostDiagnostic[] = [{ severity: "info", code: "WFD3002", message: "Another winforms-nt version." }];
    assert.strictEqual(problems(form, project, list)[0]!.file, designer);
    assert.strictEqual(problems(designer, project, list)[0]!.file, designer);
  });

  it("a file outside the project's folder is not named: the problem goes on the .Designer.cs, at its start", () => {
    const outside = resolve("work", "Other", "Secret.cs");
    const list: HostDiagnostic[] = [
      { severity: "error", code: "WFD1001", message: "x", path: outside, line: 31, column: 13 },
      { severity: "error", code: "WFD1002", message: "y", path: join("..", "Other", "Secret.cs"), line: 2 },
      // A line that is no line of a file.
      { severity: "error", code: "WFD1003", message: "z", path: designer, line: 0, column: -4 },
    ];

    assert.deepStrictEqual(problems(form, project, list), [
      // The message keeps where it is, as the page named it.
      { file: designer, severity: "error", code: "WFD1001", message: `x (in ${outside}, line 31)`, line: 0, column: 0 },
      { file: designer, severity: "error", code: "WFD1002", message: `y (in ${join("..", "Other", "Secret.cs")}, line 2)`, line: 0, column: 0 },
      { file: designer, severity: "error", code: "WFD1003", message: "z", line: 0, column: 0 },
    ]);
    assert.strictEqual(problems(form, project, [{ severity: "error", code: "WFD1001", message: "x", path: outside }])[0]!.message, `x (in ${outside})`);
  });

  it("a column counts only with its line", () => {
    const at = (line: number | undefined, column: number | undefined): [number, number] => {
      const shown = problems(form, project, [{ severity: "error", code: "WFD1001", message: "x", path: designer, ...(line !== undefined ? { line } : {}), ...(column !== undefined ? { column } : {}) }])[0]!;
      return [shown.line, shown.column];
    };
    assert.deepStrictEqual(at(31, 13), [30, 12]);
    assert.deepStrictEqual(at(31, undefined), [30, 0]);
    assert.deepStrictEqual(at(undefined, 13), [0, 0]);
    assert.deepStrictEqual(at(0, 13), [0, 0]);
    assert.deepStrictEqual(at(31, 0), [30, 0]);
    assert.deepStrictEqual(at(1, 1), [0, 0]);
  });

  it("files are compared without case only where the file system has none", () => {
    assert.strictEqual(fileKey("/p/Form1.cs", "linux"), fileKey("/p/./Form1.cs", "linux"));
    assert.notStrictEqual(fileKey("/p/Form1.cs", "linux"), fileKey("/p/form1.cs", "linux"));
    assert.strictEqual(fileKey("/p/Form1.cs", "darwin"), fileKey("/p/form1.cs", "darwin"));
    assert.strictEqual(fileKey("/p/Form1.cs", "win32"), fileKey("/p/FORM1.CS", "win32"));
  });

  it("reads the fixtures' diagnostics as the page sends them", () => {
    // out/test/unit -> the repository's shared/ folder.
    const fixtures = JSON.parse(readFileSync(join(__dirname, "..", "..", "..", "..", "..", "shared", "web-client", "test", "hostbridge.fixtures.json"), "utf8")) as {
      toHost: { name: string; message: unknown }[];
    };
    const message = toHost(fixtures.toHost.find((f) => f.name === "diagnostics")!.message);
    assert.ok(message !== null && message.type === "diagnostics");

    // /p/Form1.Designer.cs in the fixtures: inside the project /p (on Windows, of the current drive).
    const shown = problems(resolve("/p/Form1.cs"), resolve("/p"), message.diagnostics);

    assert.deepStrictEqual(shown.map((p) => [p.severity, p.code, p.line, p.column]), [["error", "WFD1001", 30, 12], ["info", "WFD3005", 0, 0]]);
    assert.ok(shown.every((p) => p.file === shown[0]!.file && /Form1\.Designer\.cs$/.test(p.file)));
  });
});

describe("ProblemStore", () => {
  const problem = (file: string, code: string, line = 0): Problem => ({ file, severity: "error", code, message: code, line, column: 0 });
  const other = join(project, "Form2.Designer.cs");

  it("a designer's list replaces its last one; the files to refresh are the old and the new", () => {
    const store = new ProblemStore<string>();
    assert.ok(store.empty);

    assert.deepStrictEqual(store.set("a", [problem(designer, "WFD1001"), problem(designer, "WFD1002", 3), problem(form, "WFD4002")]), [designer, form]);
    assert.deepStrictEqual(store.of(designer).map((p) => p.code), ["WFD1001", "WFD1002"]);
    assert.deepStrictEqual(store.of(form).map((p) => p.code), ["WFD4002"]);
    assert.ok(!store.empty);

    // Replaced: the form's .cs has none any more, and is among the files to refresh.
    assert.deepStrictEqual(store.set("a", [problem(designer, "WFD1002", 3)]), [designer, form]);
    assert.deepStrictEqual(store.of(designer).map((p) => p.code), ["WFD1002"]);
    assert.deepStrictEqual(store.of(form), []);

    // An empty list: nothing left.
    assert.deepStrictEqual(store.set("a", []), [designer]);
    assert.deepStrictEqual(store.of(designer), []);
    assert.ok(store.empty);
    assert.deepStrictEqual(store.set("a", []), []);
  });

  it("removal: a closed designer's problems go, another designer's stay", () => {
    const store = new ProblemStore<string>();
    store.set("a", [problem(designer, "WFD1001")]);
    store.set("b", [problem(other, "WFD1001"), problem(designer, "WFD4002", 9)]);
    assert.deepStrictEqual(store.of(designer).map((p) => p.code), ["WFD1001", "WFD4002"]);

    assert.deepStrictEqual(store.delete("a"), [designer]);

    assert.deepStrictEqual(store.of(designer).map((p) => p.code), ["WFD4002"]);
    assert.deepStrictEqual(store.of(other).map((p) => p.code), ["WFD1001"]);
    // Removed twice, and one that never had any.
    assert.deepStrictEqual(store.delete("a"), []);
    assert.deepStrictEqual(store.delete("c"), []);
    assert.deepStrictEqual(store.delete("b").sort(), [designer, other].sort());
    assert.ok(store.empty);
  });

  it("on a file system with case, two files that differ in case keep their own problems", () => {
    const store = new ProblemStore<string>("linux");
    store.set("a", [problem("/p/Form1.Designer.cs", "WFD1001")]);
    store.set("b", [problem("/p/form1.designer.cs", "WFD4002")]);

    assert.deepStrictEqual(store.of("/p/Form1.Designer.cs").map((p) => p.code), ["WFD1001"]);
    assert.deepStrictEqual(store.of("/p/form1.designer.cs").map((p) => p.code), ["WFD4002"]);
    assert.deepStrictEqual(store.delete("a"), ["/p/Form1.Designer.cs"]);
    assert.deepStrictEqual(store.of("/p/form1.designer.cs").map((p) => p.code), ["WFD4002"]);
  });

  it("two designers of one form: each problem once, and still there when one of them closes", () => {
    const store = new ProblemStore<string>("win32");
    const list = [problem(designer, "WFD1001", 30), problem(designer, "WFD1001", 31)];
    store.set("a", list);
    // The same file, written in another case.
    store.set("b", list.map((p) => ({ ...p, file: p.file.toUpperCase() })));

    assert.strictEqual(store.of(designer).length, 2);
    assert.deepStrictEqual(store.of(designer.toUpperCase()).map((p) => p.line), [30, 31]);

    store.delete("a");
    assert.strictEqual(store.of(designer).length, 2);
    store.delete("b");
    assert.deepStrictEqual(store.of(designer), []);
  });
});
