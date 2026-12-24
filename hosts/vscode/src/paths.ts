// The path helpers of the bridge and the editor provider that need no VS Code: the unit
// suite runs them on plain Node. This module must not import "vscode".
import { readdirSync, readFileSync } from "node:fs";
import * as path from "node:path";
import { fromHost } from "./messages";

/**
 * A file's key: its path, without case where the file system has none (Windows, macOS); on Linux Form1.cs and
 * form1.cs are two files (every comparison of paths in the extension goes through it).
 */
export function fileKey(file: string, platform: NodeJS.Platform = process.platform): string {
  const normalized = path.normalize(file);
  return platform === "win32" || platform === "darwin" ? normalized.toLowerCase() : normalized;
}

/**
 * The files of a form: its code (.cs), its design part and its .resx (the designer changes all three), found as the
 * server finds them beside each other: the .Designer.cs in any spelling; a part named otherwise that
 * declares InitializeComponent (Form1.Layout.cs, whose main part Form1.cs is the code); a form kept in one file (code and
 * design the same file). A class built by its constructor has a design part that is never written.
 */
export function formFiles(file: string): string[] {
  const [code, designer] = formParts(file);
  const stem = code.replace(/\.(cs|vb)$/i, "");
  return [code, designer, onDisk(path.dirname(code), `${path.basename(stem)}.resx`) ?? `${stem}.resx`];
}

/** The XAML file of a form whose design is in XAML (Form1.Designer.xaml, beside its designer file), whether or not it exists. */
export function xamlFileOf(file: string): string {
  const designer = formParts(file)[1];
  const stem = designer.replace(/(\.designer)?\.(cs|vb)$/i, "");
  return onDisk(path.dirname(designer), `${path.basename(stem)}.Designer.xaml`) ?? `${stem}.Designer.xaml`;
}

/** The files a form's designer changes and hears: its three files (see [formFiles]) and its XAML file. */
export function designFiles(file: string): string[] {
  return [...formFiles(file), xamlFileOf(file)];
}

/** A form's code and design part, from either file (see [formFiles]). */
export function formParts(file: string): [string, string] {
  const folder = path.dirname(file);
  // A C# form's .cs and .Designer.cs; a VB form's .vb and .Designer.vb.
  const ext = sourceExtension(file);
  if (new RegExp(`\\.designer\\${ext}$`, "i").test(file)) {
    const stem = file.slice(0, -`.designer${ext}`.length);
    return [onDisk(folder, `${path.basename(stem)}${ext}`) ?? `${stem}${ext}`, onDisk(folder, path.basename(file)) ?? `${stem}.Designer${ext}`];
  }

  const stem = file.slice(0, -ext.length);
  const name = path.basename(stem);
  const beside = onDisk(folder, `${name}.Designer${ext}`);
  if (beside) {
    return [file, beside];
  }

  if (declaresInitializeComponent(file)) {
    // Form1.Layout.cs beside Form1.cs: the main part is the code. Else the form is kept in one file.
    const dot = name.indexOf(".");
    return [(dot > 0 ? onDisk(folder, `${name.slice(0, dot)}${ext}`) : null) ?? file, file];
  }

  const prefix = `${name.toLowerCase()}.`;
  const part = list(folder)
    .filter((f) => f.toLowerCase().startsWith(prefix) && f.toLowerCase().endsWith(ext) && !f.toLowerCase().endsWith(`.designer${ext}`))
    .sort()
    .map((f) => path.join(folder, f))
    .find(declaresInitializeComponent);
  return [file, part ?? `${stem}.Designer${ext}`];
}

/** The source extension of a file: ".vb" for a VB file, else ".cs". */
export function sourceExtension(file: string): ".cs" | ".vb" {
  return file.toLowerCase().endsWith(".vb") ? ".vb" : ".cs";
}

/** Whether a file is a C# or VB source file, a form's code or design part. */
export function isSourceFile(file: string): boolean {
  return /\.(cs|vb)$/i.test(file);
}

/** Whether a file is a form's design part: Form1.Designer.cs or Form1.Designer.vb, in any spelling. */
export function isDesignerFile(file: string): boolean {
  return /\.designer\.(cs|vb)$/i.test(file);
}

/** A form's design part named after its code file: Form1.cs gives Form1.Designer.cs, Form1.vb Form1.Designer.vb. */
export function designerFileOf(file: string): string {
  if (isDesignerFile(file)) {
    return file;
  }

  const ext = sourceExtension(file);
  return `${file.slice(0, -ext.length)}.Designer${ext}`;
}

function list(folder: string): string[] {
  try {
    return readdirSync(folder);
  } catch {
    return [];
  }
}

/** A file of the folder by its name, as the folder spells it (any case), or null. */
function onDisk(folder: string, name: string): string | null {
  const wanted = name.toLowerCase();
  const found = list(folder).find((f) => f.toLowerCase() === wanted);
  return found === undefined ? null : path.join(folder, found);
}

function declaresInitializeComponent(file: string): boolean {
  try {
    const text = readFileSync(file, "utf8");
    return sourceExtension(file) === ".vb" ? /\bSub\s+InitializeComponent\s*\(\s*\)/i.test(text) : /\bvoid\s+InitializeComponent\s*\(\s*\)/.test(text);
  } catch {
    return false;
  }
}

/** The file, resolved, when it is inside the project's folder (the only files the client may ask to open); else null. */
export function projectFile(projectDirectory: string, file: string): string | null {
  const resolved = path.resolve(projectDirectory, file);
  const relative = path.relative(projectDirectory, resolved);
  return relative.length > 0 && !relative.startsWith("..") && !path.isAbsolute(relative) ? resolved : null;
}

/** Whether a path is one of a form's files (compared as paths, without case, as the documents of a form are). */
export function isFormFile(file: string, candidate: string): boolean {
  return designFiles(file).map((f) => fileKey(f)).includes(fileKey(candidate));
}

/**
 * Whether a path is named as a culture's resource file of the form is (Form1.it.resx, Form1.pt-BR.resx beside
 * Form1.resx): the form's name, a culture name's shape (a language of two or three letters, then its subtags) and
 * .resx, in the form's folder. The shape is all that is asked here: the server knows which names are cultures, and
 * takes nothing from a file that only looks like one (Form1.old.resx).
 */
export function isCultureFile(file: string, candidate: string): boolean {
  const neutral = fileKey(formFiles(file)[2]!);
  const prefix = neutral.slice(0, -".resx".length) + ".";
  const other = fileKey(candidate);
  // The culture and the extension are matched without case (Form1.pt-BR.resx); the form's name as the file system does.
  return other.startsWith(prefix) && other.toLowerCase().endsWith(".resx") && /^[a-z]{2,3}(-[a-z0-9]{1,8})*$/i.test(other.slice(prefix.length, -".resx".length));
}

/**
 * Whether the extension follows a document for a form's designer: the form's files, its XAML file and its culture files. What is typed in one goes to the designer as a reload, its save tells the designer, and a designer change
 * of it is applied as a change of the form's own files is.
 */
export function isFollowed(file: string, candidate: string): boolean {
  return isFormFile(file, candidate) || isCultureFile(file, candidate);
}

/** A document the editor has open: its file, its text, and whether the text differs from the file on disk. */
export interface OpenDocument {
  readonly path: string;
  readonly text: string;
  readonly dirty: boolean;
}

/**
 * The reloads a designer page gets when it is ready: each of the form's files, its culture files included,
 * whose editor text differs from the file on disk, which is what the server read. A page that starts, or starts again
 * after its server stopped, so shows the unsaved form.
 */
export function unsavedReloads(file: string, documents: readonly OpenDocument[]): { type: "reload"; path: string; text: string }[] {
  return documents.filter((d) => d.dirty && isFollowed(file, d.path)).map((d) => fromHost.reload(d.path, d.text));
}
