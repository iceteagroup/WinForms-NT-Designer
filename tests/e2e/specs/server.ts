// Starts the designer server the way an IDE adapter does and reads the line it prints on stdout.
import { spawn, type ChildProcess } from "node:child_process";
import { randomBytes } from "node:crypto";
import { existsSync } from "node:fs";
import { createInterface } from "node:readline";
import { fileURLToPath } from "node:url";

export interface RunningServer {
  port: number;
  /** Everything the server wrote to stderr so far (its log). */
  log(): string;
  /** The client URL with the token in the fragment (standalone). */
  url: string;
  token: string;
  stop(): Promise<void>;
}

/** The server build to test: DESIGNER_SERVER_DLL, or the Release build of the repository. */
export function serverDll(override?: string): string {
  const dll =
    override ??
    process.env["DESIGNER_SERVER_DLL"] ??
    fileURLToPath(new URL("../../../src/WinFormsNT.Designer.Server/bin/Release/net10.0/winforms-nt-designer.dll", import.meta.url));
  if (!existsSync(dll)) {
    throw new Error(`${dll} not found: run "dotnet build -c Release" first (and "npm run build" in shared/ before it).`);
  }

  return dll;
}

/**
 * Starts a server; `dll` selects another build (the A/B comparison starts main's build too). With `host` it is
 * started as that IDE's extension starts it: the token is the host's, passed in the environment, and the host owns
 * the text (hostbridge.spec.ts plays the IDE).
 */
export async function startServer(args: string[] = [], dll?: string, host: "standalone" | "vscode" = "standalone"): Promise<RunningServer> {
  const env = { ...process.env };
  delete env["WINFORMS_NT_DESIGNER_TOKEN"];
  const hostToken = host === "standalone" ? null : randomBytes(32).toString("hex");
  if (hostToken !== null) {
    env["WINFORMS_NT_DESIGNER_TOKEN"] = hostToken;
  }

  // The specs read the code the designer writes in Visual Studio's classic style.
  const child: ChildProcess = spawn("dotnet", [serverDll(dll), "--host", host, "--port", "0", "--no-browser", "--classic-code", ...args], {
    env,
    stdio: ["ignore", "pipe", "pipe"],
  });
  let stderr = "";
  const log = () => stderr;
  child.stderr!.on("data", (chunk: Buffer) => (stderr += chunk.toString()));

  const firstLine = await new Promise<string>((resolve, reject) => {
    const lines = createInterface({ input: child.stdout! });
    const timer = setTimeout(() => reject(new Error(`The server did not start in time.\n${stderr}`)), 30_000);
    lines.once("line", (line) => {
      clearTimeout(timer);
      resolve(line);
    });
    child.once("exit", (code) => reject(new Error(`The server exited with code ${code}.\n${stderr}`)));
  });

  // A server that exits while the tests use it (a crash) leaves its log in the output, for CI.
  let stopping = false;
  child.once("exit", (code, signal) => {
    if (!stopping) {
      console.error(`The designer server exited unexpectedly (code ${code}, signal ${signal}). Its log:\n${stderr}`);
    }
  });

  const { port, url } = JSON.parse(firstLine) as { port: number; url: string };
  const token = hostToken ?? decodeURIComponent(new URL(url).hash.replace(/^#token=/, ""));
  return {
    port,
    log,
    url,
    token,
    stop: () =>
      new Promise<void>((resolve) => {
        if (child.exitCode !== null) {
          resolve();
          return;
        }

        stopping = true;
        child.once("exit", () => resolve());
        child.kill();
      }),
  };
}
