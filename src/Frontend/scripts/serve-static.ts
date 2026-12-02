// A minimal static file server for the visual tests (playwright.config.ts, "webServer"): serves the Storybook build
// (storybook-static) to Playwright inside the Playwright container. Plain Node.js, so the container needs nothing from
// node_modules beyond @playwright/test, and the host's platform-specific packages (Vite, esbuild) are never loaded.
//
//   node scripts/serve-static.ts <directory> <port>
import { createReadStream, statSync } from "node:fs";
import { createServer } from "node:http";
import { extname, join, normalize, resolve, sep } from "node:path";

const [directory = "storybook-static", portArgument = "6007"] =
  process.argv.slice(2);
const root = resolve(directory);
const port = Number(portArgument);

const contentTypes: Record<string, string> = {
  ".html": "text/html; charset=utf-8",
  ".js": "text/javascript; charset=utf-8",
  ".mjs": "text/javascript; charset=utf-8",
  ".css": "text/css; charset=utf-8",
  ".json": "application/json; charset=utf-8",
  ".svg": "image/svg+xml",
  ".png": "image/png",
  ".ico": "image/x-icon",
  ".woff2": "font/woff2",
  ".woff": "font/woff",
  ".map": "application/json; charset=utf-8",
};

function isFile(path: string): boolean {
  try {
    return statSync(path).isFile();
  } catch {
    return false;
  }
}

createServer((request, response) => {
  const pathname = decodeURIComponent(
    new URL(request.url ?? "/", "http://localhost").pathname,
  );
  const requested = normalize(join(root, pathname));
  // Never serve anything outside the directory (../ in the path).
  if (requested !== root && !requested.startsWith(root + sep)) {
    response.writeHead(403).end();
    return;
  }
  const file = isFile(requested) ? requested : join(requested, "index.html");
  if (!isFile(file)) {
    response.writeHead(404).end();
    return;
  }
  response.writeHead(200, {
    "Content-Type": contentTypes[extname(file)] ?? "application/octet-stream",
  });
  createReadStream(file).pipe(response);
}).listen(port, "127.0.0.1", () => {
  console.log(`Serving ${root} on http://127.0.0.1:${String(port)}`);
});
