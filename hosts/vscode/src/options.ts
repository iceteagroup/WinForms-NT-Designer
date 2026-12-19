// The extension's options as the designer servers and pages get them: what a
// server is started with (its file, the configuration, MCP, the log level and file), which running servers a change
// of the settings restarts, and the designer options every page is sent. The settings are read by extension.ts; this
// module must not import "vscode", so the unit suite runs it on plain Node.
import { statSync } from "node:fs";
import * as nodePath from "node:path";

/** The server's log levels (--log-level), as the setting winformsNT.designer.logLevel names them. */
export const logLevels = ["trace", "debug", "information", "warning", "error", "none"] as const;

export type LogLevel = (typeof logLevels)[number];

/** The server's own default: not passed. */
export const defaultLogLevel: LogLevel = "information";

/** What a designer server is started with: a server started with other values than the wanted ones is restarted. */
export interface StartOptions {
  /** The server's winforms-nt-designer.dll. */
  readonly dll: string;
  /** The configuration it builds the project in. */
  readonly configuration: string;
  /** Started with --mcp. */
  readonly mcp: boolean;
  readonly logLevel: LogLevel;
  /** The file the server also writes its log to (--log); null: none. */
  readonly logFile: string | null;
}

/** The log options of a start, read from the settings. */
export interface Logging {
  readonly logLevel: LogLevel;
  readonly logFile: string | null;
}

export const defaultLogging: Logging = { logLevel: defaultLogLevel, logFile: null };

/** The setting winformsNT.designer.logLevel: one of the server's levels (in any case), else the default. */
export function logLevel(value: unknown): LogLevel {
  const name = typeof value === "string" ? value.trim().toLowerCase() : "";
  return (logLevels as readonly string[]).includes(name) ? (name as LogLevel) : defaultLogLevel;
}

/** The setting winformsNT.designer.configuration: a name the server accepts, or Debug with why. */
export function configurationName(value: unknown): { name: string; problem: string | null } {
  const name = typeof value === "string" ? value.trim() : "";
  if (/^[A-Za-z0-9][A-Za-z0-9._-]*$/.test(name)) {
    return { name, problem: null };
  }

  return {
    name: "Debug",
    problem: name.length > 0 ? `winformsNT.designer.configuration '${name}' is not a configuration name (letters, digits, '.', '_' and '-'): the designer builds Debug.` : null,
  };
}

/** Says a setting's problem once per value: again only after it changed (the settings are read at every start). */
export class SaidOnce {
  private last: string | null = null;

  constructor(private readonly log: (line: string) => void) {}

  say(problem: string | null): void {
    if (problem !== this.last) {
      this.last = problem;
      if (problem !== null) {
        this.log(problem);
      }
    }
  }
}

/** Runs an action a moment after the last trigger (the Settings editor writes a text while it is typed). */
export class Delayed {
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor(
    private readonly action: () => void,
    private readonly milliseconds: number,
  ) {}

  /** Starts the wait, again from its beginning when one runs. */
  trigger(): void {
    clearTimeout(this.timer);
    this.timer = setTimeout(() => {
      this.timer = undefined;
      this.action();
    }, this.milliseconds);
  }

  /** Whether the action is still to run. */
  get pending(): boolean {
    return this.timer !== undefined;
  }

  dispose(): void {
    clearTimeout(this.timer);
    this.timer = undefined;
  }
}

/** What logFile needs of the machine (the tests give their own). */
export interface PathChecks {
  readonly platform: NodeJS.Platform;
  /** Whether a folder exists. */
  readonly folderExists: (folder: string) => boolean;
}

const machine: PathChecks = {
  platform: process.platform,
  folderExists: (folder) => {
    try {
      return statSync(folder).isDirectory();
    } catch {
      return false;
    }
  },
};

/**
 * The setting winformsNT.designer.logFile: the path to pass as --log, or why it is not passed. Empty is no file. A
 * path must be absolute (the servers run in VS Code's folder, which is nobody's choice; on Windows with its drive or
 * its share: "\logs\x.log" is another file on each drive), on one line, without a quote or a control character (the
 * same rule as in Visual Studio, where such a path cannot be put on a command line), and in a folder that exists (a
 * server whose log file cannot be created does not start: a path that is still being typed must not stop the
 * designers).
 */
export function logFile(value: unknown, checks: PathChecks = machine): { path: string | null; problem: string | null } {
  const { isAbsolute, dirname } = checks.platform === "win32" ? nodePath.win32 : nodePath.posix;
  const text = typeof value === "string" ? value : "";
  const path = text.trim();
  if (path.length === 0) {
    return { path: null, problem: null };
  }

  // The text as it is: a line break at its end is not trimmed away.
  if (/["\u0000-\u001f\u007f]/.test(text)) {
    return { path: null, problem: "winformsNT.designer.logFile has a quote or a control character: the designer servers write no log file." };
  }

  if (!isAbsolute(path) || (checks.platform === "win32" && !/^([A-Za-z]:[\\/]|[\\/]{2}[^\\/]+[\\/]+[^\\/]+)/.test(path))) {
    return { path: null, problem: `winformsNT.designer.logFile '${path}' is not an absolute path: the designer servers write no log file.` };
  }

  if (!checks.folderExists(dirname(path))) {
    return { path: null, problem: `winformsNT.designer.logFile '${path}': its folder does not exist. The designer servers write no log file.` };
  }

  return { path, problem: null };
}

/** The server's command line after the program: the dll and its options. The session token is never among them. */
/**
 * nativeDialogs: the server runs on the user's desktop (a local workspace, not Remote, WSL or a container), so editor
 * dialogs open as windows of the system (--dialogs native).
 */
export function startArguments(options: StartOptions, project: string, parentPid: number, nativeDialogs = false): string[] {
  return [
    options.dll,
    "--host",
    "vscode",
    "--port",
    "0",
    "--project",
    project,
    "--configuration",
    options.configuration,
    "--parent-pid",
    String(parentPid),
    ...(nativeDialogs ? ["--dialogs", "native"] : []),
    ...(options.mcp ? ["--mcp"] : []),
    ...(options.logLevel !== defaultLogLevel ? ["--log-level", options.logLevel] : []),
    ...(options.logFile !== null ? ["--log", options.logFile] : []),
  ];
}

/** Whether two starts are the same server: every option equal (configuration names compare without case). */
export function sameStart(a: StartOptions, b: StartOptions): boolean {
  return a.dll === b.dll && a.configuration.toLowerCase() === b.configuration.toLowerCase() && a.mcp === b.mcp && a.logLevel === b.logLevel && a.logFile === b.logFile;
}

/**
 * The projects whose server is restarted when the settings change: those running, or still starting, with other
 * options than the wanted ones. A change that concerns no server (the start timeout, which only a later start reads;
 * the designer options, which the pages are sent) restarts none.
 */
export function restartPlan(servers: readonly { readonly project: string; readonly options: StartOptions }[], wanted: StartOptions): string[] {
  return servers.filter((server) => !sameStart(server.options, wanted)).map((server) => server.project);
}

/** The designer options a page is sent (the bridge's settings message; settings/changed on the server). */
export interface DesignerSettings {
  /** The grid's cell, in pixels: the step of a snapped move, resize and nudge. */
  readonly gridSize: number;
  readonly snapToGrid: boolean;
  /** Write modern C#: target-typed new(), method group event handlers and collection expressions in .Designer.cs files. */
  readonly modernCode: boolean;
}

/** The server's own defaults. */
export const defaultDesignerSettings: DesignerSettings = { gridSize: 8, snapToGrid: false, modernCode: true };

/**
 * The settings winformsNT.designer.gridSize, snapToGrid and modernCode as the pages get them: a grid size that is no
 * number is the default, and it is a whole number from 2 to 200 (the bridge refuses one that is not above zero).
 */
export function designerSettings(gridSize: unknown, snapToGrid: unknown, modernCode: unknown = undefined): DesignerSettings {
  return {
    gridSize: typeof gridSize === "number" && Number.isFinite(gridSize) ? Math.min(200, Math.max(2, Math.round(gridSize))) : defaultDesignerSettings.gridSize,
    snapToGrid: typeof snapToGrid === "boolean" ? snapToGrid : defaultDesignerSettings.snapToGrid,
    modernCode: typeof modernCode === "boolean" ? modernCode : defaultDesignerSettings.modernCode,
  };
}

/** A server's start, for the log: from the process's start to its port line. */
export function startedText(projectName: string, milliseconds: number, port: number, options: StartOptions): string {
  return `The designer server for ${projectName} started in ${Math.round(milliseconds)} ms (port ${port}, ${options.configuration}${options.logLevel !== defaultLogLevel ? `, log level ${options.logLevel}` : ""}).`;
}

/** A page's timings (the bridge's timings message), for the log: no path, only the form's file name. */
export function timingsText(fileName: string, openMs: number, firstFrameMs: number, protocolVersion?: number, serverVersion?: string): string {
  // With the page's connection, when the page says it (its status line did).
  const connection = protocolVersion !== undefined && serverVersion !== undefined ? ` Connected: protocol v${protocolVersion}, server ${serverVersion.replace(/[^\w.+-]/g, "?").slice(0, 40)}.` : "";
  return `${fileName}: opened in ${openMs} ms, first frame after ${firstFrameMs} ms.${connection}`;
}
