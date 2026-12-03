import { describe, expect, it } from "vitest";
import type { Diagnostic } from "../../protocol-ts/src/protocol.generated";
import { errorDetails, errorDiagnostics, errorGroups, errorHelp, excerpt, formErrors, lineColumn, problemPlace, problemsSummary, sortedProblems, uniqueProblems } from "../src/problems";

const d = (severity: Diagnostic["severity"], code: string, extra: Partial<Diagnostic> = {}): Diagnostic => ({ severity, code, message: code, ...extra });

describe("problems", () => {
  it("summarizes the counts, errors first", () => {
    expect(problemsSummary([d("warning", "W1"), d("error", "E1"), d("warning", "W2")])).toBe("1 error, 2 warnings");
    expect(problemsSummary([d("info", "I1")])).toBe("1 message");
    expect(problemsSummary([])).toBe("");
  });

  it("names a problem's place by the file's name and line", () => {
    expect(problemPlace(d("error", "E", { path: "/work/App/LoginForm.Designer.cs", line: 42 }))).toBe("LoginForm.Designer.cs:42");
    expect(problemPlace(d("error", "E", { path: "C:\\work\\App\\App.csproj" }))).toBe("App.csproj");
    expect(problemPlace(d("error", "E"))).toBe("");
  });

  it("lists errors before warnings, keeping each group's order", () => {
    expect(sortedProblems([d("warning", "W1"), d("error", "E1"), d("info", "I1"), d("error", "E2")]).map((p) => p.code)).toEqual(["E1", "E2", "W1", "I1"]);
  });

  it("reads the diagnostics an RPC error carries", () => {
    expect(errorDiagnostics({ data: { documentId: 0, diagnostics: [d("error", "WFD4005")] } }).map((p) => p.code)).toEqual(["WFD4005"]);
    expect(errorDiagnostics(new Error("x"))).toEqual([]);
    expect(errorDiagnostics(null)).toEqual([]);
  });

  it("lists a problem reported twice once", () => {
    const twice = [d("error", "CS1002", { path: "/a/F.Designer.cs", line: 44 }), d("error", "CS1002", { path: "/a/F.Designer.cs", line: 44 })];
    expect(uniqueProblems(twice)).toHaveLength(1);
    expect(problemsSummary(twice)).toBe("1 error");
  });

  it("finds the errors in the form's own files, not elsewhere and not warnings", () => {
    const problems = [
      d("error", "CS1002", { path: "C:\\app\\AboutForm.Designer.cs", line: 44 }),
      d("error", "CS0103", { path: "/app/AboutForm.cs", line: 9 }),
      d("error", "CS1525", { path: "/app/Broken.cs", line: 1 }),
      d("warning", "WFD4001", { path: "/app/AboutForm.Designer.cs", line: 50 }),
      d("error", "WFD3001", { path: "/app/App.csproj" }),
    ];
    expect(formErrors(problems, "AboutForm.cs").map((p) => p.code)).toEqual(["CS1002", "CS0103"]);
    expect(formErrors(problems, "sub/AboutForm.Designer.cs").map((p) => p.code)).toEqual(["CS1002", "CS0103"]);
    expect(formErrors(problems, "Other.cs")).toEqual([]);
  });

  it("lists each error of the error page once, with the places it was reported at", () => {
    const at = (line: number) => ({ path: "C:/p/Form1.Designer.cs", line });
    const groups = errorGroups([d("error", "CS1002", at(4)), d("warning", "WFD3005"), d("error", "CS1002", at(9)), d("error", "WFD4005", at(2)), d("error", "CS1002", at(4))], "The designer could not load Form1.Designer.cs.");
    expect(groups.map((g) => [g.code, g.instances.map((i) => i.line)])).toEqual([["CS1002", [4, 9]], ["WFD4005", [2]]]);
    // Without errors, the failure itself is the one error.
    expect(errorGroups([d("warning", "WFD3005")], "The file does not exist.")).toEqual([{ code: "", message: "The file does not exist.", instances: [] }]);
  });

  it("writes a place's line and column as Visual Studio's page does, and has help for each kind of error", () => {
    expect(lineColumn(d("error", "E", { line: 48, column: 42 }))).toBe("line 48, column 42");
    expect(lineColumn(d("error", "E", { line: 48 }))).toBe("line 48");
    expect(lineColumn(d("error", "E"))).toBe("");
    expect(errorHelp("CS0103")).toContain("C# compiler");
    expect(errorHelp("WFD4004")).toContain("does not parse");
    expect(errorHelp("")).toContain("could not open the document");
    expect(errorHelp("WFD9999")).toContain("InitializeComponent");
  });

  it("shows the lines around an error, and copies the details as text", () => {
    const text = "a\nb\nc\nd\ne\nf";
    expect(excerpt(text, 1)).toEqual([{ line: 1, text: "a" }, { line: 2, text: "b" }, { line: 3, text: "c" }]);
    expect(excerpt(text, 4).map((r) => r.line)).toEqual([2, 3, 4, 5, 6]);
    expect(excerpt(text, 7)).toEqual([]);
    expect(errorDetails({ path: "Form1.cs", message: "Cannot load.", diagnostics: [d("warning", "W", { message: "w" }), d("error", "E", { message: "e", path: "Form1.Designer.cs", line: 3, column: 7 })] }))
      .toBe("Form1.cs\nCannot load.\nerror E: e (Form1.Designer.cs:3:7)\nwarning W: w");
  });
});
