// Builds the web client into web-client/dist (served by the designer server).
import { build } from "esbuild";
import { copyFileSync, mkdirSync, rmSync } from "node:fs";
import { fileURLToPath } from "node:url";

const here = fileURLToPath(new URL(".", import.meta.url));
const dist = here + "dist/";
rmSync(dist, { recursive: true, force: true });
mkdirSync(dist, { recursive: true });

await build({
  entryPoints: [here + "src/main.ts"],
  outfile: dist + "app.js",
  bundle: true,
  format: "esm",
  target: "es2022",
  sourcemap: true,
  legalComments: "none",
  logLevel: "warning",
});

for (const file of ["index.html", "styles.css"]) {
  copyFileSync(here + file, dist + file);
}

console.log("web-client/dist built.");
