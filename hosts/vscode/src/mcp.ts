// The MCP endpoint for Copilot: with winformsNT.designer.mcp on (the default), the designer servers start
// with --mcp, and each running one is offered to VS Code's MCP support (Copilot agent mode) with its bearer token.
// The API arrived in VS Code 1.101; on older versions the provider is not registered (the extension targets 1.90).
import * as vscode from "vscode";
import type { RunningServer, ServerManager } from "./server";

export const mcpProviderId = "winformsNT.designerMcp";

/** The MCP server definition's parts for a running server: its label, URL and headers. */
export function mcpDefinition(server: Pick<RunningServer, "project" | "port" | "token">): { label: string; url: string; headers: Record<string, string> } {
  const name = server.project.replace(/\\/g, "/").split("/").pop()!.replace(/\.(cs|vb)proj$/i, "");
  return {
    label: `WinForms NT Designer (${name})`,
    url: `http://127.0.0.1:${server.port}/mcp`,
    headers: { Authorization: `Bearer ${server.token}` },
  };
}

/** Whether the setting is on. */
export function mcpEnabled(): boolean {
  return vscode.workspace.getConfiguration("winformsNT.designer").get<boolean>("mcp") ?? true;
}

// The parts of the 1.101 API used here, typed locally (@types/vscode stays at the engine's 1.90).
interface McpApi {
  registerMcpServerDefinitionProvider(id: string, provider: {
    onDidChangeMcpServerDefinitions?: vscode.Event<void>;
    provideMcpServerDefinitions(token: vscode.CancellationToken): unknown[];
  }): vscode.Disposable;
}

type McpHttpServerDefinitionClass = new (label: string, uri: vscode.Uri, headers?: Record<string, string>, version?: string) => unknown;

/** Registers the provider when VS Code has the API; returns the disposables (none on older versions). */
export function registerMcp(servers: ServerManager, version: string): vscode.Disposable[] {
  const lm = (vscode as unknown as { lm?: Partial<McpApi> }).lm;
  const Definition = (vscode as unknown as { McpHttpServerDefinition?: McpHttpServerDefinitionClass }).McpHttpServerDefinition;
  if (!lm?.registerMcpServerDefinitionProvider || !Definition) {
    return [];
  }

  const changed = new vscode.EventEmitter<void>();
  return [
    changed,
    servers.onDidChange(() => changed.fire()),
    vscode.workspace.onDidChangeConfiguration((e) => {
      if (e.affectsConfiguration("winformsNT.designer.mcp")) {
        changed.fire();
      }
    }),
    lm.registerMcpServerDefinitionProvider(mcpProviderId, {
      onDidChangeMcpServerDefinitions: changed.event,
      provideMcpServerDefinitions: () =>
        mcpEnabled()
          ? servers.running().filter((s) => s.mcp).map((s) => {
            const d = mcpDefinition(s);
            return new Definition(d.label, vscode.Uri.parse(d.url), d.headers, version);
          })
          : [],
    }),
  ];
}
