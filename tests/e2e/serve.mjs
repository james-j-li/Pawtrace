// A static server for the published site, as GitHub Pages serves it: a path that is not a file gets
// 404.html (a copy of index.html), so deep links reach the router. Shared by the browser checks.
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { extname, join } from 'node:path';
import { createRequire } from 'node:module';

const types = { '.html': 'text/html', '.mjs': 'text/javascript', '.js': 'text/javascript', '.css': 'text/css', '.wasm': 'application/wasm', '.json': 'application/json', '.svg': 'image/svg+xml', '.txt': 'text/plain' };

export function serve(root) {
  const server = createServer(async (req, res) => {
    let path = decodeURIComponent(new URL(req.url, 'http://x').pathname);
    if (path.endsWith('/')) path += 'index.html';
    try {
      const body = await readFile(join(root, path));
      res.writeHead(200, { 'content-type': types[extname(path)] ?? 'application/octet-stream' }).end(body);
    } catch {
      if (!extname(path)) {
        try {
          const page = await readFile(join(root, '404.html')).catch(() => readFile(join(root, 'index.html')));
          res.writeHead(200, { 'content-type': 'text/html' }).end(page);
          return;
        } catch { /* fall through */ }
      }
      res.writeHead(404).end();
    }
  }).listen(0);
  return { server, url: `http://127.0.0.1:${server.address().port}/` };
}

export function playwright() {
  const require = createRequire(import.meta.url);
  return require('playwright');
}

// Collects failures; the script exits non-zero when there is one.
export function checker() {
  let passed = 0, failed = 0;
  const fail = (msg) => { failed++; console.error('FAIL', msg); process.exitCode = 1; };
  const check = (cond, msg) => { if (cond) passed++; else fail(msg); };
  process.on('exit', () => console.log(`${passed} checks passed, ${failed} failed`));
  return { fail, check };
}
