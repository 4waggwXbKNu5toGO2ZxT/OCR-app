import http from 'node:http';
import { createReadStream } from 'node:fs';
import { readdirSync, statSync, existsSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

function parsePort(value, fallback) {
  const n = Number(value);
  return Number.isInteger(n) && n > 0 && n < 65536 ? n : fallback;
}
const PORT = parsePort(process.env.PORT, 3000);
const HOST = process.env.HOST || 'localhost';

const PUBLIC_DIR = path.join(__dirname, 'public');
// scribe.js checkout location. Overridable via SCRIBE_DIR env var so the app
// works on machines other than the original author's. Candidates are probed
// in order; the first existing directory wins.
const SCRIBE_CANDIDATES = [
  process.env.SCRIBE_DIR,
  'C:/bs/scribeocr/scribeocr/scribe.js',
  path.join(__dirname, 'public', 'scribe'),
  path.join(__dirname, 'vendor', 'scribe'),
].filter(Boolean);
const SCRIBE_DIR = SCRIBE_CANDIDATES.find((d) => {
  try {
    return existsSync(d) && statSync(d).isDirectory();
  } catch {
    return false;
  }
}) || SCRIBE_CANDIDATES[0];

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg',
  '.gif': 'image/gif',
  '.svg': 'image/svg+xml',
  '.webp': 'image/webp',
  '.woff': 'font/woff',
  '.woff2': 'font/woff2',
  '.ttf': 'font/ttf',
  '.wasm': 'application/wasm',
  '.traineddata': 'application/octet-stream',
  '.gz': 'application/gzip',
  '.ico': 'image/x-icon',
  '.map': 'application/json',
};

function guessMime(filePath) {
  const ext = path.extname(filePath).toLowerCase();
  if (ext === '.gz' && filePath.endsWith('.traineddata.gz')) return 'application/octet-stream';
  return MIME[ext] || 'application/octet-stream';
}

function listTessdata() {
  const dir = path.join(PUBLIC_DIR, 'tessdata');
  if (!existsSync(dir)) return [];
  return readdirSync(dir)
    .filter((f) => /\.traineddata(\.gz)?$/.test(f))
    .map((f) => {
      const base = f.replace(/\.traineddata(\.gz)?$/, '');
      return { file: f, lang: base, size: statSync(path.join(dir, f)).size };
    });
}

const server = http.createServer((req, res) => {
  const url = new URL(req.url, `http://${req.headers.host || 'localhost'}`);
  const pathname = decodeURIComponent(url.pathname);
  const isHead = req.method === 'HEAD';

  const send = (code, headers, body) => {
    res.writeHead(code, { 'x-content-type-options': 'nosniff', ...headers });
    if (isHead) {
      res.end();
    } else {
      res.end(body);
    }
  };

  try {
    let logicalPath = pathname;
    if (logicalPath === '/' || logicalPath === '') logicalPath = '/index.html';

    if (logicalPath === '/api/tessdata') {
      send(200, { 'content-type': 'application/json' }, JSON.stringify(listTessdata()));
      return;
    }

    if (logicalPath === '/api/health') {
      send(
        200,
        { 'content-type': 'application/json' },
        JSON.stringify({ ok: true, scribeDir: SCRIBE_DIR, scribeAvailable: existsSync(SCRIBE_DIR) }),
      );
      return;
    }

    let filePath;
    let contentEncoding;
    if (logicalPath.startsWith('/scribe/')) {
      if (!existsSync(SCRIBE_DIR)) {
        send(
          500,
          { 'content-type': 'text/plain; charset=utf-8' },
          `Scribe.js directory not found: ${SCRIBE_DIR}\n` +
            'Set the SCRIBE_DIR environment variable to your scribe.js checkout,\n' +
            'or copy it to public/scribe/ (or vendor/scribe/).',
        );
        return;
      }
      filePath = path.join(SCRIBE_DIR, logicalPath.slice('/scribe/'.length));
    } else {
      filePath = path.join(PUBLIC_DIR, logicalPath);
      // .traineddata <-> .traineddata.gz fallback. The Content-Type always
      // describes the LOGICAL (requested) file; when we serve gzipped bytes
      // for a plain request we advertise Content-Encoding so fetch() gunzips.
      if (!existsSync(filePath) && logicalPath.endsWith('.traineddata')) {
        const alt = path.join(PUBLIC_DIR, `${logicalPath}.gz`);
        if (existsSync(alt)) {
          filePath = alt;
          contentEncoding = 'gzip';
        }
      } else if (!existsSync(filePath) && logicalPath.endsWith('.traineddata.gz')) {
        const alt = path.join(PUBLIC_DIR, logicalPath.replace(/\.gz$/, ''));
        if (existsSync(alt)) filePath = alt;
      }
    }

    let stat;
    try {
      stat = statSync(filePath);
    } catch {
      send(404, { 'content-type': 'text/plain; charset=utf-8' }, 'Not found');
      return;
    }
    if (stat.isDirectory()) {
      send(404, { 'content-type': 'text/plain; charset=utf-8' }, 'Not found');
      return;
    }

    const norm = (p) => path.resolve(p).replaceAll('\\', '/');
    const fileNorm = norm(filePath);
    const scribeNorm = SCRIBE_DIR ? norm(SCRIBE_DIR) : null;
    const allowed =
      (scribeNorm && (fileNorm === scribeNorm || fileNorm.startsWith(`${scribeNorm}/`))) ||
      fileNorm.startsWith(`${norm(PUBLIC_DIR)}/`);
    if (!allowed) {
      send(403, { 'content-type': 'text/plain; charset=utf-8' }, 'Forbidden');
      return;
    }

    const headers = {
      // MIME follows the logical request path so a .traineddata request
      // served from a .gz file still looks like traineddata to the client.
      'content-type': guessMime(logicalPath),
      'cache-control': 'no-cache',
      'content-length': stat.size,
      'x-content-type-options': 'nosniff',
    };
    if (contentEncoding) headers['content-encoding'] = contentEncoding;
    res.writeHead(200, headers);
    if (isHead) {
      res.end();
      return;
    }
    const stream = createReadStream(filePath);
    stream.on('error', (err) => {
      if (!res.headersSent) {
        res.writeHead(500, { 'content-type': 'text/plain; charset=utf-8' });
        res.end(`Server error: ${err.message}`);
      } else {
        res.destroy(err);
      }
    });
    stream.pipe(res);
  } catch (err) {
    if (!res.headersSent) {
      res.writeHead(500, { 'content-type': 'text/plain; charset=utf-8' });
      res.end(`Server error: ${err.message}`);
    } else {
      res.destroy(err);
    }
  }
});

server.listen(PORT, HOST, () => {
  console.log(`OCR app running at http://${HOST}:${PORT}/`);
  console.log(`Serving scribe.js from ${SCRIBE_DIR}`);
  if (!existsSync(SCRIBE_DIR)) {
    console.warn(
      `WARNING: scribe.js directory not found. Set SCRIBE_DIR or copy scribe.js into public/scribe/.`,
    );
  }
});