import scribe from './vendor/scribe.js';

scribe.opt.langPath = './tessdata';
scribe.opt.workerN = 2;

function postProgress(summary) {
  try {
    window.chrome?.webview?.postMessage({ type: 'progress', ...summary });
  } catch {
    // host not listening (or not WebView2); progress is best-effort
  }
}

// Scribe's progress messages vary by stage; extract only plain JSON-safe bits.
scribe.opt.progressHandler = (msg) => {
  try {
    if (typeof msg === 'number' && Number.isFinite(msg)) {
      postProgress({ progress: msg });
      return;
    }
    if (msg && typeof msg === 'object') {
      const out = {};
      for (const key of ['progress', 'status', 'message', 'page', 'pages']) {
        const v = msg[key];
        if (typeof v === 'number' && Number.isFinite(v)) out[key] = v;
        else if (typeof v === 'string' && v.length > 0) out[key] = v.slice(0, 200);
      }
      if (Object.keys(out).length > 0) postProgress(out);
    } else if (typeof msg === 'string' && msg.length > 0) {
      postProgress({ message: msg.slice(0, 200) });
    }
  } catch {
    // never let progress reporting break recognition
  }
};

let readyError = null;
const readyPromise = scribe.init({ ocr: true }).catch((err) => {
  readyError = err?.message || String(err);
  throw err;
});

function pageCountOf(doc) {
  try {
    const n = doc?.inputData?.pageCount ?? doc?.pages?.length;
    if (Number.isInteger(n) && n > 0) return n;
  } catch {
    // fall through
  }
  return 1;
}

async function ocrFile(url, fileName, lang, mode) {
  await readyPromise;
  const res = await fetch(url);
  if (!res.ok) return { ok: false, error: `Could not read staged file (HTTP ${res.status}).` };
  const blob = await res.blob();
  const file = new File([blob], fileName || 'document', { type: blob.type || 'application/octet-stream' });
  const doc = await scribe.openDocument([file]);
  try {
    await doc.recognize({ langs: [lang || 'eng'], mode: mode === 'speed' ? 'speed' : 'quality' });
    const text = await doc.exportData('txt');
    return { ok: true, text: (text || '').trim(), pages: pageCountOf(doc) };
  } finally {
    try {
      await doc.close();
    } catch {
      // ignore cleanup failures
    }
  }
}

window.scribeBridge = {
  isReady() {
    return readyError ? { ready: false, error: readyError } : { ready: true };
  },
  async ocr(args) {
    try {
      return await ocrFile(args?.url, args?.fileName, args?.lang, args?.mode);
    } catch (err) {
      return { ok: false, error: err?.message || String(err) };
    }
  },
};
