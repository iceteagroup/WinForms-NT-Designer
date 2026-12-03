// The stand-in for the designer server in the unit suite: ServerManager starts it with
// Node in place of dotnet (this script is the "server dll"), with the server's arguments. How it behaves is the name
// of the folder of --project:
//   listen      listens on a free port and prints the server's first line ({"port": n, ...}), then a line on stdout
//               and one on stderr; runs until it is stopped
//   exit-early  writes a line on stderr and exits with code 3 before any port
//   crash       as listen; exits with code 7 once the file crash.now exists in the folder
//   hang        prints nothing and runs until it is stopped (the start timeout)
//   not-json    prints a first line that is not the server's and runs until it is stopped
//   hang-child, listen-child
//               as hang and listen, after starting a process of its own (the server's dotnet build), which writes
//               its pid in child-of-<the stand-in's pid>.json and runs until it is stopped: stopping the server
//               must stop it too
// Each start writes start-<pid>.json in that folder (the token of the environment and the arguments). It ends by
// itself when the process of --parent-pid is gone, and after ten minutes, so a failed test leaves nothing behind.
import { spawn } from "node:child_process";
import { existsSync, renameSync, writeFileSync } from "node:fs";
import { createServer } from "node:net";
import { basename, dirname, join } from "node:path";

const args = process.argv.slice(2);

function value(name: string): string | undefined {
  const index = args.indexOf(name);
  return index >= 0 ? args[index + 1] : undefined;
}

function alive(pid: number): boolean {
  try {
    process.kill(pid, 0);
    return true;
  } catch (error) {
    // EPERM: it exists and is not ours to signal.
    return (error as NodeJS.ErrnoException).code === "EPERM";
  }
}

const project = value("--project");
if (!project) {
  console.error("No --project.");
  process.exit(2);
}

const folder = dirname(project);
const mode = basename(folder);
const parent = Number(value("--parent-pid") ?? 0);

// Written under another name first: a reader never sees half a file.
const record = join(folder, `start-${process.pid}.json`);
writeFileSync(`${record}.tmp`, JSON.stringify({ pid: process.pid, token: process.env["WINFORMS_NT_DESIGNER_TOKEN"] ?? "", args }));
renameSync(`${record}.tmp`, record);

function listen(): void {
  const server = createServer((socket) => socket.end());
  server.listen(0, "127.0.0.1", () => {
    const address = server.address();
    const port = typeof address === "object" && address ? address.port : 0;
    console.log(JSON.stringify({ port, url: `http://127.0.0.1:${port}/` }));
    console.log("stand-in stdout line");
    console.error("stand-in stderr line");
  });
}

function run(exit: () => boolean, code: number): void {
  const started = Date.now();
  setInterval(() => {
    if (exit()) {
      process.exit(code);
    } else if (parent > 0 && !alive(parent)) {
      process.exit(98);
    } else if (Date.now() - started > 10 * 60 * 1000) {
      process.exit(99);
    }
  }, 50);
}

/** A process of the stand-in's own, which ends by itself as the stand-in does (the tests' process gone, ten minutes). */
function startChild(): void {
  const script = `
    const fs = require("node:fs");
    const [file, parent] = process.argv.slice(1);
    fs.writeFileSync(file + ".tmp", JSON.stringify({ pid: process.pid }));
    fs.renameSync(file + ".tmp", file);
    const started = Date.now();
    setInterval(() => {
      let alive = true;
      try { process.kill(Number(parent), 0); } catch (e) { alive = e.code === "EPERM"; }
      if ((Number(parent) > 0 && !alive) || Date.now() - started > 10 * 60 * 1000) process.exit(0);
    }, 50);`;
  const child = spawn(process.execPath, ["-e", script, join(folder, `child-of-${process.pid}.json`), String(parent)], {
    stdio: "ignore",
    // On Windows Node ends its own children with itself (a job object), which dotnet does not do for a build: detached
    // keeps this one out of that, so only stopping the tree ends it. Elsewhere it must stay in the stand-in's group.
    detached: process.platform === "win32",
    windowsHide: true,
  });
  child.unref();
}

switch (mode) {
  case "listen":
    listen();
    run(() => false, 0);
    break;
  case "exit-early":
    console.error("the stand-in fails before it listens");
    process.exitCode = 3;
    break;
  case "crash":
    listen();
    run(() => existsSync(join(folder, "crash.now")), 7);
    break;
  case "hang":
    run(() => false, 0);
    break;
  case "not-json":
    console.log("info: this is not the designer server");
    run(() => false, 0);
    break;
  case "hang-child":
    startChild();
    run(() => false, 0);
    break;
  case "listen-child":
    startChild();
    listen();
    run(() => false, 0);
    break;
  default:
    console.error(`Unknown stand-in mode '${mode}'.`);
    process.exitCode = 2;
}
