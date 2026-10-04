import scribe from '/scribe/scribe.js';

const $ = (sel) => document.querySelector(sel);
const $$ = (sel) => [...document.querySelectorAll(sel)];

const el = {
  dropZone: $('#dropZone'),
  fileInput: $('#fileInput'),
  browseBtn: $('#browseBtn'),
  langSelect: $('#langSelect'),
  langHint: $('#langHint'),
  modeSeg: $('#modeSeg'),
  queue: $('#queue'),
  queueCount: $('#queueCount'),
  clearBtn: $('#clearBtn'),
  copyAllBtn: $('#copyAllBtn'),
  saveAllBtn: $('#saveAllBtn'),
  resultsHead: $('#resultsHead'),
  results: $('#results'),
  resultsEmpty: $('#resultsEmpty'),
  statusPill: $('#statusPill'),
  statusText: $('#statusText'),
  spinner: $('#spinner'),
  engineInfo: $('#engineInfo'),
  resultCardTpl: $('#resultCardTpl'),
};

const queue = [];
let nextId = 1;
const ACCEPTED = /\.(png|jpe?g|webp|bmp|gif|tiff?|pdf)$/i;

let currentLang = 'eng';
let currentMode = 'quality';
let processing = false;

/* Status */
function setStatus(state, text) {
  el.statusPill.dataset.state = state;
  el.statusText.textContent = text;
  el.spinner.hidden = state !== 'busy';
}

function toast(msg) {
  let t = $('.toast');
  if (!t) {
    t = document.createElement('div');
    t.className = 'toast';
    document.body.appendChild(t);
  }
  t.textContent = msg;
  t.classList.add('show');
  clearTimeout(t._tm);
  t._tm = setTimeout(() => t.classList.remove('show'), 2600);
}

function fmtSize(bytes) {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

/* Language list */
async function loadLanguages() {
  try {
    const res = await fetch('/api/tessdata');
    const langs = await res.json();
    const LANG_NAMES = {
      eng: 'English', deu: 'German', fra: 'French', spa: 'Spanish', ita: 'Italian',
      por: 'Portuguese', nld: 'Dutch', pol: 'Polish', rus: 'Russian', ukr: 'Ukrainian',
      tur: 'Turkish', chi_sim: 'Chinese (Simplified)', chi_tra: 'Chinese (Traditional)',
      jpn: 'Japanese', kor: 'Korean', ara: 'Arabic', hin: 'Hindi', vie: 'Vietnamese',
      ces: 'Czech', ell: 'Greek', swe: 'Swedish', fin: 'Finnish', dan: 'Danish',
      nor: 'Norwegian', hun: 'Hungarian', ron: 'Romanian', heb: 'Hebrew', tha: 'Thai',
      ind: 'Indonesian', bul: 'Bulgarian', slv: 'Slovenian', lit: 'Lithuanian', lav: 'Latvian',
      est: 'Estonian', hrv: 'Croatian', srp: 'Serbian', slk: 'Slovak', sqi: 'Albanian',
      mkd: 'Macedonian', isl: 'Icelandic', afr: 'Afrikaans', swa: 'Swahili',
    };
    el.langSelect.innerHTML = '';
    const opt = document.createElement('option');
    opt.value = 'eng';
    opt.textContent = 'English';
    el.langSelect.appendChild(opt);
    for (const l of langs) {
      if (l.lang === 'eng') continue;
      const o = document.createElement('option');
      o.value = l.lang;
      o.textContent = LANG_NAMES[l.lang] || l.lang;
      el.langSelect.appendChild(o);
    }
    el.langHint.textContent = langs.length
      ? `${langs.length} language pack${langs.length > 1 ? 's' : ''} available · drop more in public/tessdata/`
      : 'No language packs found. Add .traineddata files to public/tessdata/';
  } catch {
    el.langHint.textContent = 'Could not load language list.';
  }
}

/* Queue */
function addFiles(fileList) {
  const incoming = [...fileList];
  const files = incoming.filter((f) => f && (ACCEPTED.test(f.name || '') || (f.type || '').startsWith('image/')));
  if (files.length !== incoming.length) toast('Some files were skipped (unsupported type)');
  for (const file of files) {
    const item = { id: nextId++, file, state: 'pending', error: null, text: null, objectUrl: null };
    queue.push(item);
    renderQueueItem(item);
  }
  el.clearBtn.hidden = queue.length === 0;
  updateBulkButtons();
  processQueue();
}

function findItemEl(item) {
  return el.queue.querySelector(`[data-id="${item.id}"]`);
}

function renderQueueItem(item) {
  const li = document.createElement('li');
  li.className = 'queue-item';
  li.dataset.id = item.id;

  if ((item.file.type || '').startsWith('image/')) {
    const img = document.createElement('img');
    img.className = 'thumb';
    img.alt = '';
    item.objectUrl = URL.createObjectURL(item.file);
    img.src = item.objectUrl;
    img.addEventListener('load', () => {
      if (item.objectUrl) {
        URL.revokeObjectURL(item.objectUrl);
        item.objectUrl = null;
      }
    }, { once: true });
    li.appendChild(img);
  } else {
    const ph = document.createElement('div');
    ph.className = 'thumb-ph';
    ph.textContent = 'PDF';
    li.appendChild(ph);
  }

  const info = document.createElement('div');
  info.className = 'q-info';
  const name = document.createElement('div');
  name.className = 'q-name';
  name.textContent = item.file.name;
  name.title = item.file.name;
  const size = document.createElement('div');
  size.className = 'q-size';
  size.textContent = fmtSize(item.file.size);
  info.append(name, size);

  const state = document.createElement('div');
  state.className = 'q-state';
  li.append(info, state);

  const remove = document.createElement('button');
  remove.className = 'q-remove';
  remove.type = 'button';
  remove.textContent = '✕';
  remove.title = 'Remove from queue';
  remove.setAttribute('aria-label', `Remove ${item.file.name}`);
  remove.addEventListener('click', () => removeItem(item));
  li.appendChild(remove);

  updateQueueItem(item, state);
  el.queue.appendChild(li);
}

function removeItem(item) {
  if (item.state === 'running') {
    toast('Wait for the current file to finish first');
    return;
  }
  const idx = queue.indexOf(item);
  if (idx >= 0) queue.splice(idx, 1);
  if (item.objectUrl) {
    URL.revokeObjectURL(item.objectUrl);
    item.objectUrl = null;
  }
  findItemEl(item)?.remove();
  el.queueCount.textContent = queue.length;
  el.clearBtn.hidden = queue.length === 0;
  updateBulkButtons();
}

function updateQueueItem(item, stateEl) {
  const elState = stateEl || findItemEl(item)?.querySelector('.q-state');
  if (!elState) return;
  elState.className = 'q-state';
  elState.textContent = '';
  if (item.state === 'pending') {
    elState.textContent = 'Queued';
  } else if (item.state === 'running') {
    const spin = document.createElement('span');
    spin.className = 'mini-spin';
    elState.append(spin, document.createTextNode(' OCR…'));
  } else if (item.state === 'done') {
    elState.textContent = '✓ Done';
  } else if (item.state === 'error') {
    const label = document.createElement('span');
    label.textContent = `✕ ${(item.error || 'failed').slice(0, 40)}`;
    label.title = item.error || 'OCR failed';
    elState.appendChild(label);
  }
  el.queueCount.textContent = queue.length;
}

/* Processing */
async function processQueue() {
  if (processing) return;
  processing = true;
  try {
    for (const item of queue) {
      if (item.state === 'done' || item.state === 'error' || item.state === 'running') continue;
      item.state = 'running';
      updateQueueItem(item);
      setStatus('busy', `Recognizing ${item.file.name}…`);
      try {
        const { text, lang, mode } = await runOcr(item.file);
        item.text = text;
        item.lang = lang;
        item.mode = mode;
        item.state = 'done';
        addResultCard(item);
        setStatus('done', 'Done');
      } catch (err) {
        item.state = 'error';
        item.error = err?.message || String(err);
        addResultCard(item, true);
        setStatus('error', 'Failed');
        console.error(item.file.name, err);
      } finally {
        updateQueueItem(item);
        updateBulkButtons();
      }
    }
    if (queue.every((i) => i.state === 'done' || i.state === 'error')) {
      const done = queue.filter((i) => i.state === 'done').length;
      const failed = queue.filter((i) => i.state === 'error').length;
      setStatus(failed > 0 ? 'error' : 'done', failed > 0 ? `${done} done · ${failed} failed` : 'Done');
      updateBulkButtons();
    }
  } finally {
    processing = false;
  }
}

function finishedItems() {
  return queue.filter((i) => i.state === 'done' && (i.text || '').length > 0);
}

function updateBulkButtons() {
  const has = finishedItems().length > 0;
  if (el.resultsHead) el.resultsHead.hidden = !has && el.results.children.length === 0;
  if (el.copyAllBtn) el.copyAllBtn.hidden = !has;
  if (el.saveAllBtn) el.saveAllBtn.hidden = !has;
}

function buildExport(items) {
  return items.map((i) => `===== ${i.file.name} =====\n\n${i.text}`).join('\n\n\n');
}

let scribeReady = null;
let scribeFailed = false;
function ensureScribe() {
  if (!scribeReady && !scribeFailed) {
    scribe.opt.langPath = '/tessdata';
    scribe.opt.workerN = 2;
    scribe.opt.skipFontOpt = true;
    scribeReady = scribe.init({ ocr: true, font: true }).catch((err) => {
      scribeFailed = true;
      scribeReady = null;
      throw new Error(
        `OCR engine failed to load (${err?.message || err}). ` +
          'If /scribe/scribe.js is missing, set SCRIBE_DIR on the server.',
      );
    });
  }
  return scribeReady;
}

async function runOcr(file) {
  setStatus('busy', 'Loading OCR engine…');
  await ensureScribe();
  const lang = currentLang;
  const mode = currentMode;
  setStatus('busy', `Recognizing ${file.name}…`);
  await scribe.clear();
  await scribe.importFiles([file]);
  await scribe.recognize({ langs: [lang], mode });
  const txt = await scribe.exportData('txt');
  return { text: (txt || '').trim(), lang, mode };
}

/* Results */
function addResultCard(item, isError) {
  el.resultsEmpty.hidden = true;
  el.results.hidden = false;

  const node = el.resultCardTpl.content.cloneNode(true);
  const card = node.querySelector('.result-card');

  const badge = node.querySelector('.file-badge');
  badge.textContent = item.file.name.match(/\.pdf$/i) ? 'PDF' : 'IMG';

  node.querySelector('.file-name').textContent = item.file.name;
  node.querySelector('.file-meta').textContent = `${fmtSize(item.file.size)} · ${item.state === 'error' ? 'failed' : currentMode} mode`;

  const pre = node.querySelector('.result-text');
  if (isError) {
    pre.textContent = `OCR failed: ${item.error}`;
    pre.style.color = 'var(--bad)';
  } else {
    pre.textContent = item.text;
    const words = item.text.split(/\s+/).filter(Boolean).length;
    node.querySelector('.result-stats').textContent = `${item.text.length.toLocaleString()} chars · ${words.toLocaleString()} words · ${(item.lang || 'eng').toUpperCase()}`;
  }

  const copyBtn = node.querySelector('[data-act="copy"]');
  copyBtn.addEventListener('click', async () => {
    try {
      await navigator.clipboard.writeText(item.text || item.error);
      toast('Copied to clipboard');
    } catch {
      toast('Copy failed');
    }
  });

  const saveBtn = node.querySelector('[data-act="save"]');
  saveBtn.addEventListener('click', () => {
    const base = (item.file.name || 'ocr').replace(/\.[^.]+$/, '') || 'ocr';
    const blob = new Blob([item.text || ''], { type: 'text/plain;charset=utf-8' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = `${base}.txt`;
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(a.href), 5000);
    toast('Saved');
  });

  el.results.prepend(node);
  updateBulkButtons();
}

/* Events */
el.dropZone.addEventListener('click', (e) => {
  if (e.target.closest('button') || e.target.closest('kbd') || e.target.id === 'browseBtn') return;
  el.fileInput.click();
});
el.dropZone.addEventListener('keydown', (e) => {
  if (e.key === 'Enter' || e.key === ' ') {
    e.preventDefault();
    el.fileInput.click();
  }
});
el.browseBtn.addEventListener('click', (e) => { e.stopPropagation(); el.fileInput.click(); });
el.fileInput.addEventListener('change', () => {
  addFiles(el.fileInput.files);
  el.fileInput.value = '';
});

['dragenter', 'dragover'].forEach((ev) =>
  el.dropZone.addEventListener(ev, (e) => { e.preventDefault(); el.dropZone.classList.add('dragover'); }));
['dragleave', 'drop'].forEach((ev) =>
  el.dropZone.addEventListener(ev, (e) => { e.preventDefault(); el.dropZone.classList.remove('dragover'); }));
el.dropZone.addEventListener('drop', (e) => {
  const files = e.dataTransfer?.files;
  if (files && files.length) addFiles(files);
});

document.addEventListener('paste', (e) => {
  const filesFromInput = [...(e.clipboardData?.files || [])];
  if (filesFromInput.length) {
    e.preventDefault();
    addFiles(filesFromInput);
    return;
  }
  const items = [...(e.clipboardData?.items || [])];
  const files = items
    .filter((i) => i.kind === 'file')
    .map((i) => i.getAsFile())
    .filter(Boolean);
  if (files.length) {
    e.preventDefault();
    addFiles(files);
  }
});

el.langSelect.addEventListener('change', () => { currentLang = el.langSelect.value; });
el.modeSeg.addEventListener('click', (e) => {
  const btn = e.target.closest('button');
  if (!btn) return;
  $$('#modeSeg button').forEach((b) => b.classList.remove('active'));
  btn.classList.add('active');
  currentMode = btn.dataset.mode;
});

el.clearBtn.addEventListener('click', () => {
  for (const item of queue) {
    if (item.objectUrl) {
      URL.revokeObjectURL(item.objectUrl);
      item.objectUrl = null;
    }
  }
  queue.length = 0;
  el.queue.innerHTML = '';
  el.queueCount.textContent = 0;
  el.clearBtn.hidden = true;
  el.results.innerHTML = '';
  el.results.hidden = true;
  el.resultsEmpty.hidden = false;
  updateBulkButtons();
});

el.copyAllBtn?.addEventListener('click', async () => {
  const finished = finishedItems();
  if (finished.length === 0) {
    toast('No finished results to copy yet');
    return;
  }
  try {
    await navigator.clipboard.writeText(buildExport(finished));
    toast(`Copied ${finished.length} result${finished.length === 1 ? '' : 's'}`);
  } catch {
    toast('Copy failed');
  }
});

el.saveAllBtn?.addEventListener('click', () => {
  const finished = finishedItems();
  if (finished.length === 0) {
    toast('No finished results to save yet');
    return;
  }
  const blob = new Blob([buildExport(finished)], { type: 'text/plain;charset=utf-8' });
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob);
  a.download = 'scribelite-export.txt';
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(a.href), 5000);
  toast('Saved');
});

/* Init */
loadLanguages();
el.engineInfo.textContent = 'Scribe.js 0.11.5 · Tesseract LSTM · runs 100% locally';
