// The helpers that need no VS Code, on plain Node: npm run test:unit. They describe
// today's behavior; the pages and the reloads of a ready page are step 11's.
import * as assert from "node:assert";
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { designerPage, restartLabel, startFailedText, statusPage, stoppedText } from "../../pages";
import { fileStep } from "../../editgate";
import { formFiles, isCultureFile, isFollowed, projectFile, unsavedReloads, xamlFileOf } from "../../paths";
import { findProject, isDesignable, parseListening } from "../../server";

describe("paths", () => {
  let root: string;

  beforeEach(() => {
    root = mkdtempSync(join(tmpdir(), "winforms-nt-vscode-unit-"));
  });

  afterEach(() => {
    rmSync(root, { recursive: true, force: true, maxRetries: 20, retryDelay: 100 });
  });

  function write(...segments: string[]): string {
    const file = join(root, ...segments);
    mkdirSync(join(file, ".."), { recursive: true });
    writeFileSync(file, "");
    return file;
  }

  it("formFiles names a form's .cs, .Designer.cs and .resx", () => {
    const files = [join("p", "F.cs"), join("p", "F.Designer.cs"), join("p", "F.resx")];
    assert.deepStrictEqual(formFiles(join("p", "F.cs")), files);
    assert.deepStrictEqual(formFiles(join("p", "F.Designer.cs")), files);
    // The suffix in any case; a dotted name keeps its dots.
    assert.deepStrictEqual(formFiles(join("p", "F.designer.CS")), files);
    assert.deepStrictEqual(formFiles("My.Form.cs"), ["My.Form.cs", "My.Form.Designer.cs", "My.Form.resx"]);
  });

  it("a form's XAML file is followed, beside its designer file", () => {
    const xaml = join("p", "F.Designer.xaml");
    assert.strictEqual(xamlFileOf(join("p", "F.cs")), xaml);
    assert.strictEqual(xamlFileOf(join("p", "F.Designer.vb")), xaml);
    assert.ok(isFollowed(join("p", "F.cs"), xaml));
    assert.ok(!isFollowed(join("p", "F.cs"), join("p", "G.Designer.xaml")));
  });

  it("isCultureFile tells a form's culture files by their name's shape", () => {
    const form = join("p", "F.Designer.cs");
    assert.ok(isCultureFile(form, join("p", "F.it.resx")));
    // The culture and the extension in any case; the form's name in another case only where the file system has none.
    assert.ok(isCultureFile(join("p", "F.cs"), join("p", "F.PT-br.RESX")));
    assert.strictEqual(isCultureFile(join("p", "F.cs"), join("p", "f.pt-BR.resx")), process.platform !== "linux");
    assert.ok(isCultureFile(form, join("p", "F.zh-Hans-CN.resx")));
    // The neutral file, another form's, another folder's, and names that have no culture's shape.
    assert.ok(!isCultureFile(form, join("p", "F.resx")));
    assert.ok(!isCultureFile(form, join("p", "G.it.resx")));
    assert.ok(!isCultureFile(form, join("q", "F.it.resx")));
    assert.ok(!isCultureFile(form, join("p", "F.backup.resx")));
    assert.ok(!isCultureFile(form, join("p", "F.i.resx")));
    assert.ok(!isCultureFile(form, join("p", "F.it.txt")));
    assert.ok(!isCultureFile(form, join("p", "F.it.de.resx")));
    assert.ok(!isCultureFile(form, join("p", "F..resx")));
    // Followed: the form's three and its culture files.
    assert.ok(isFollowed(form, join("p", "F.resx")));
    assert.ok(isFollowed(form, join("p", "F.it.resx")));
    assert.ok(!isFollowed(form, join("p", "F.Keys.cs")));
  });

  it("unsavedReloads sends a culture file's unsaved text with the form's", () => {
    const form = join("p", "F.cs");
    const reloads = unsavedReloads(form, [
      { path: join("p", "F.it.resx"), text: "<it/>", dirty: true },
      { path: join("p", "F.fr.resx"), text: "<fr/>", dirty: false },
      { path: join("p", "F.resx"), text: "<neutral/>", dirty: true },
      { path: join("p", "G.it.resx"), text: "<other/>", dirty: true },
    ]);
    assert.deepStrictEqual(reloads, [
      { type: "reload", path: join("p", "F.it.resx"), text: "<it/>" },
      { type: "reload", path: join("p", "F.resx"), text: "<neutral/>" },
    ]);
  });

  it("fileStep tells a resource file the designer creates, and one its undo takes away", () => {
    const whole = [{ start: 0, end: 0, newText: "<root/>" }];
    // New: the file is not there and the change is its whole text.
    assert.strictEqual(fileStep(join("p", "F.it.resx"), false, whole, null), "create");
    assert.strictEqual(fileStep(join("p", "F.RESX"), false, whole, null), "create");
    assert.strictEqual(fileStep(join("p", "F.Designer.xaml"), false, whole, null), "create");
    assert.strictEqual(fileStep(join("p", "App.xaml"), false, whole, null), "edit");
    // Not for a file that exists, a file of another kind, or a change that is no whole text.
    assert.strictEqual(fileStep(join("p", "F.it.resx"), true, whole, ""), "edit");
    assert.strictEqual(fileStep(join("p", "F.Keys.cs"), false, whole, null), "edit");
    assert.strictEqual(fileStep(join("p", "F.it.resx"), false, [{ start: 2, end: 4, newText: "x" }], null), "edit");
    assert.strictEqual(fileStep(join("p", "F.it.resx"), false, [{ start: 0, end: 0, newText: "" }], null), "edit");
    // Gone: the change leaves the file no text.
    assert.strictEqual(fileStep(join("p", "F.it.resx"), true, [{ start: 0, end: 7, newText: "" }], "<root/>"), "remove");
    assert.strictEqual(fileStep(join("p", "F.it.resx"), true, [{ start: 0, end: 3, newText: "" }, { start: 0, end: 4, newText: "" }], "<root/>"), "remove");
    assert.strictEqual(fileStep(join("p", "F.it.resx"), true, [{ start: 0, end: 6, newText: "" }], "<root/>"), "edit");
    assert.strictEqual(fileStep(join("p", "F.cs"), true, [{ start: 0, end: 7, newText: "" }], "<root/>"), "edit");
    // A change that does not fit the text is the document's to refuse.
    assert.strictEqual(fileStep(join("p", "F.it.resx"), true, [{ start: 0, end: 70, newText: "" }], "<root/>"), "edit");
  });

  it("projectFile gives only files inside the project's folder", () => {
    const project = join(root, "App");
    assert.strictEqual(projectFile(project, join(project, "Form1.Designer.cs")), join(project, "Form1.Designer.cs"));
    assert.strictEqual(projectFile(project, "Forms/Form2.cs"), join(project, "Forms", "Form2.cs"));
    assert.strictEqual(projectFile(project, join("Forms", "..", "Form3.cs")), join(project, "Form3.cs"));
    assert.strictEqual(projectFile(project, join(root, "Other", "x.cs")), null);
    assert.strictEqual(projectFile(project, "../secret.txt"), null);
    assert.strictEqual(projectFile(project, join("Forms", "..", "..", "secret.txt")), null);
    // The folder itself is not a file of it.
    assert.strictEqual(projectFile(project, project), null);
    assert.strictEqual(projectFile(project, "."), null);
  });

  it("findProject gives the nearest .csproj at or above the file's folder", () => {
    const outer = write("Outer.csproj");
    const form = write("App", "Forms", "Form1.cs");
    assert.strictEqual(findProject(form), outer);

    const app = write("App", "App.CSPROJ");
    assert.strictEqual(findProject(form), app);
    assert.strictEqual(findProject(write("App", "Program.cs")), app);
    assert.strictEqual(findProject(write("Lib", "Class1.cs")), outer);
  });

  it("findProject gives null when no folder up to the root has a project", function () {
    const file = write("Loose", "File.cs");
    // Only meaningful where no folder above the temporary folder has a project (the search goes up to the root).
    if (findProject(join(root, "x.cs")) !== null) {
      this.skip();
    }

    assert.strictEqual(findProject(file), null);
  });

  it("isDesignable is a .cs file whose .Designer.cs exists", () => {
    const form = write("App", "Form1.cs");
    const designer = write("App", "Form1.Designer.cs");
    const plain = write("App", "Program.cs");
    write("App", "Notes.Designer.cs");

    assert.strictEqual(isDesignable(form), true);
    assert.strictEqual(isDesignable(designer), true);
    assert.strictEqual(isDesignable(plain), false);
    assert.strictEqual(isDesignable(write("App", "Notes.txt")), false);
    assert.strictEqual(isDesignable(join(root, "App", "Missing.cs")), false);
    // A .Designer.cs that does not exist.
    assert.strictEqual(isDesignable(join(root, "App", "Missing.Designer.cs")), false);
  });

  it("isDesignable is also a class without a .Designer.cs: a part named otherwise, one file, built in code, a control", () => {
    const at = (name: string, text: string): string => {
      const file = write("D", name);
      writeFileSync(file, text);
      return file;
    };
    assert.strictEqual(isDesignable(at("Parts.Layout.cs", "partial class Parts { private void InitializeComponent() { } }")), true);
    assert.strictEqual(isDesignable(at("CodeFirst.cs", "public class CodeFirst : System.Windows.Forms.Form { }")), true);
    assert.strictEqual(isDesignable(at("Rating.cs", "public class Rating : Control { }")), true);
    assert.strictEqual(isDesignable(at("Lower.cs", "partial class Lower { }")), false);
    write("D", "Lower.designer.cs");
    assert.strictEqual(isDesignable(join(root, "D", "Lower.cs")), true);
    assert.strictEqual(isDesignable(at("Model.cs", "public class Model : INotifyPropertyChanged { }")), false);
  });

  it("formFiles finds a form's parts as the server does: a part named otherwise, one file, a lower-case designer", () => {
    const at = (name: string, text: string): string => {
      const file = write("P", name);
      writeFileSync(file, text);
      return file;
    };
    const main = at("Parts.cs", "public partial class Parts : Form { }");
    const layout = at("Parts.Layout.cs", "partial class Parts { private void InitializeComponent() { } }");
    const expected = [main, layout, join(root, "P", "Parts.resx")];
    assert.deepStrictEqual(formFiles(main), expected);
    assert.deepStrictEqual(formFiles(layout), expected);
    assert.strictEqual(isCultureFile(layout, join(root, "P", "Parts.de.resx")), true);
    assert.strictEqual(isCultureFile(layout, join(root, "P", "Parts.Layout.de.resx")), false);

    const one = at("One.cs", "class One : Form { void InitializeComponent() { } }");
    assert.deepStrictEqual(formFiles(one), [one, one, join(root, "P", "One.resx")]);

    const lower = at("Lower.cs", "partial class Lower : Form { }");
    const lowerDesigner = at("Lower.designer.cs", "partial class Lower { }");
    assert.deepStrictEqual(formFiles(lower).slice(0, 2), [lower, lowerDesigner]);
    assert.deepStrictEqual(formFiles(lowerDesigner).slice(0, 2), [lower, lowerDesigner]);
  });

  it("formFiles and isDesignable know a VB form: .vb, .Designer.vb and .resx", () => {
    const at = (name: string, text: string): string => {
      const file = write("V", name);
      writeFileSync(file, text);
      return file;
    };
    const code = at("Form1.vb", "Public Class Form1\nEnd Class");
    const designer = at("Form1.Designer.vb", "Partial Class Form1\n  Private Sub InitializeComponent()\n  End Sub\nEnd Class");
    const expected = [code, designer, join(root, "V", "Form1.resx")];
    assert.deepStrictEqual(formFiles(code), expected);
    assert.deepStrictEqual(formFiles(designer), expected);
    assert.deepStrictEqual(formFiles(join("p", "F.designer.VB")), [join("p", "F.vb"), join("p", "F.Designer.vb"), join("p", "F.resx")]);
    assert.strictEqual(isDesignable(code), true);
    assert.strictEqual(isDesignable(designer), true);

    // A part named otherwise declares InitializeComponent in VB's spelling, in any case.
    const main = at("Parts.vb", "Public Class Parts\nEnd Class");
    const layout = at("Parts.Layout.vb", "Partial Class Parts\n  private sub initializeComponent()\n  End Sub\nEnd Class");
    assert.deepStrictEqual(formFiles(main).slice(0, 2), [main, layout]);
    assert.strictEqual(isDesignable(layout), true);

    // A module and a class with no design part are not offered.
    assert.strictEqual(isDesignable(at("Module1.vb", "Module Module1\nEnd Module")), false);
    // A C# file's design part is never a .Designer.vb, nor the other way.
    const cs = at("Mixed.cs", "partial class Mixed { }");
    at("Mixed.Designer.vb", "");
    assert.strictEqual(isDesignable(cs), false);
  });

  it("findProject finds a .vbproj, and a .csproj first when a folder has both", () => {
    const form = write("Vb", "Forms", "Form1.vb");
    const vbproj = write("Vb", "Vb.vbproj");
    assert.strictEqual(findProject(form), vbproj);
    const csproj = write("Vb", "Vb.csproj");
    assert.strictEqual(findProject(form), csproj);
  });

  it("parseListening reads the port of the server's first line", () => {
    assert.strictEqual(parseListening('{"port":5123,"url":"http://127.0.0.1:5123/"}'), 5123);
    assert.strictEqual(parseListening('{ "port": 80 }'), 80);
    assert.throws(() => parseListening('{"url":"x"}'), /printed no port: \{"url":"x"\}/);
    assert.throws(() => parseListening('{"port":"5123"}'), /printed no port/);
    assert.throws(() => parseListening('{"port":51.5}'), /printed no port/);
    assert.throws(() => parseListening('{"port":0}'), /printed no port/);
    assert.throws(() => parseListening('{"port":-1}'), /printed no port/);
    // A line that is not JSON is the parser's error.
    assert.throws(() => parseListening("info: listening"), SyntaxError);
  });

  it("unsavedReloads sends the form's unsaved documents, and no others", () => {
    const form = join(root, "p", "F.cs");
    const documents = [
      { path: join(root, "p", "F.cs"), text: "code", dirty: false },
      { path: join(root, "p", "f.designer.cs").toUpperCase(), text: "designer", dirty: true },
      { path: join(root, "p", "F.resx"), text: "resx", dirty: true },
      { path: join(root, "p", "G.Designer.cs"), text: "other", dirty: true },
      { path: join(root, "q", "F.Designer.cs"), text: "elsewhere", dirty: true },
    ];

    // The design part named in another case is the form's only where the file system has no case.
    assert.deepStrictEqual(unsavedReloads(form, documents), [
      ...(process.platform === "linux" ? [] : [{ type: "reload", path: documents[1]!.path, text: "designer" }]),
      { type: "reload", path: documents[2]!.path, text: "resx" },
    ]);
    // The form is the same when it is named by its .Designer.cs.
    assert.strictEqual(unsavedReloads(join(root, "p", "F.Designer.cs"), documents).length, process.platform === "linux" ? 1 : 2);
    assert.deepStrictEqual(unsavedReloads(form, []), []);
  });
});

describe("pages", () => {
  it("a stopped server's page says what happened, as in Visual Studio, and offers Restart", () => {
    assert.strictEqual(restartLabel, "Restart the designer");
    assert.strictEqual(stoppedText(7), "The designer server stopped unexpectedly (exit code 7). The form's unsaved changes are kept; the WinForms NT Designer output channel may say why.");
    assert.strictEqual(stoppedText(null), "The designer server stopped unexpectedly. The form's unsaved changes are kept; the WinForms NT Designer output channel may say why.");
    assert.strictEqual(startFailedText(new Error("no dotnet")), "The designer could not start: no dotnet");
    assert.strictEqual(startFailedText("text"), "The designer could not start: text");

    const page = statusPage(stoppedText(7), true);

    assert.ok(page.includes('<p id="status">The designer server stopped unexpectedly (exit code 7).'), page);
    assert.ok(page.includes('<button id="restart">Restart the designer</button>'), page);
    assert.ok(page.includes('vscode.postMessage({ type: "restart" })'), page);
    // Nothing of the old server stays in the page.
    assert.ok(!page.includes("<iframe"), page);
  });

  it("a status without Restart has no button and no script, and its text is escaped", () => {
    const page = statusPage('<script>alert("x")</script> & more', false);

    assert.ok(page.includes("&lt;script&gt;alert(&quot;x&quot;)&lt;/script&gt; &amp; more"), page);
    assert.ok(!page.includes("<script>"), page);
    assert.ok(!page.includes("<button"), page);
  });

  it("the designer's page frames the client and relays its messages", () => {
    const page = designerPage("http://127.0.0.1:5000/?open=a%20b&host=vscode#token=t", "http://127.0.0.1:5000/");

    assert.ok(page.includes('<iframe id="designer" src="http://127.0.0.1:5000/?open=a%20b&amp;host=vscode#token=t"'), page);
    assert.ok(page.includes("frame-src http://127.0.0.1:5000/;"), page);
    assert.ok(page.includes("vscode.postMessage(event.data)"), page);
  });
});
