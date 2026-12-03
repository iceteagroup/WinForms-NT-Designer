// Runs the extension tests in VS Code (@vscode/test-electron; headless under xvfb in CI). The workspace is a copy of
// samples/Corpus, and the designer server is the repository's build (dotnet build first).
import { cpSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { runTests } from "@vscode/test-electron";

async function main(): Promise<void> {
  const extension = resolve(__dirname, "../..");
  const repo = resolve(extension, "../..");
  const serverDll = process.env["DESIGNER_SERVER_DLL"] ?? join(repo, "src/WinFormsNT.Designer.Server/bin/Release/net10.0/winforms-nt-designer.dll");
  const workspace = mkdtempSync(join(tmpdir(), "winforms-nt-vscode-"));
  // The sample with what it needs to build: the packages and the props it imports.
  cpSync(join(repo, "samples/Corpus"), join(workspace, "samples/Corpus"), { recursive: true, filter: (p) => !/[\\/](bin|obj)([\\/]|$)/.test(p) });
  for (const file of ["Versions.props", "NuGet.config"]) {
    cpSync(join(repo, file), join(workspace, file));
  }

  cpSync(join(repo, "packages"), join(workspace, "packages"), { recursive: true });
  mkdirSync(join(workspace, ".vscode"), { recursive: true });
  writeFileSync(join(workspace, ".vscode/settings.json"), JSON.stringify({ "winformsNT.designer.serverPath": serverDll }));
  try {
    await runTests({
      extensionDevelopmentPath: extension,
      extensionTestsPath: join(__dirname, "suite/index"),
      launchArgs: [workspace, "--disable-extensions", "--disable-workspace-trust"],
      extensionTestsEnv: { DESIGNER_TEST_WORKSPACE: workspace, DESIGNER_SERVER_DLL: serverDll },
    });
  } finally {
    // The designer server's build may still be writing in it for a while after VS Code exits: retried, and a temporary
    // folder that cannot be removed yet is reported, not counted as a failure of the tests (their result is above).
    try {
      rmSync(workspace, { recursive: true, force: true, maxRetries: 50, retryDelay: 200 });
    } catch (error) {
      console.warn(`The test workspace ${workspace} was not removed: ${error instanceof Error ? error.message : String(error)}`);
    }
  }
}

main().catch((error: unknown) => {
  console.error(error);
  process.exit(1);
});
