// One benchmark run through the real app: restart llama, load the model, attribute the set chapter by chapter.
//   node run.mjs --model gemma-12b --style Chapter [--thinking] [--only book:idx,book:idx] [--cold-app] [--tag x]
// Stores answers, never prints them (labels are written blind). Scoring is score.mjs.
//   --frozen frozen-full  the starting cast also holds every speaker of the set (full-cast-extra.json)
//   --cold-app  don't preload: the app's own model gate loads the model on the first enqueue (user-visible start-up)
//   --drop-caches  empty the Docker VM's page cache first, so the model is read from disk
import fs from 'node:fs'; import path from 'node:path'; import http from 'node:http';
import { spawn, execFileSync } from 'node:child_process'; import { DatabaseSync } from 'node:sqlite'; import { parseArgs } from 'node:util';
import { ROOT, open, chapters, chapterItems, isDialog } from './survey.mjs';
const { values: a } = parseArgs({ options: { model: { type: 'string' }, style: { type: 'string', default: 'Chapter' }, thinking: { type: 'boolean', default: false },
  only: { type: 'string' }, 'cold-app': { type: 'boolean', default: false }, 'drop-caches': { type: 'boolean', default: false }, tag: { type: 'string' }, frozen: { type: 'string', default: 'frozen' }, 'load-only': { type: 'boolean', default: false } } });
const LLAMA = 'http://127.0.0.1:8080', APP = 'http://127.0.0.1:5077', PROXY = 8090, BOX = 'read2me-llama';
const sleep = ms => new Promise(r => setTimeout(r, ms)), log = (...x) => console.log(new Date().toISOString().slice(11, 19), ...x);
const sh = (c, ...x) => execFileSync(c, x, { encoding: 'utf8' }).trim();
const cell = [a.model, a.style.toLowerCase(), a.thinking ? 'think' : null, a.tag].filter(Boolean).join('__');
const cellDir = `${ROOT}/runs/${cell}`; fs.mkdirSync(cellDir, { recursive: true });
const dir = `${cellDir}/r${String(fs.readdirSync(cellDir).length + 1).padStart(2, '0')}`; fs.mkdirSync(dir);
const set = JSON.parse(fs.readFileSync(new URL('./set.json', import.meta.url))); delete set._about;
let plan = Object.entries(set).flatMap(([book, s]) => [...s.prior, ...s.new].map(i => ({ book, i })));
if (a.only) { const o = a.only.split(','); plan = plan.filter(p => o.includes(`${p.book}:${p.i}`)); }
const result = { cell, model: a.model, style: a.style, thinking: a.thinking, frozen: a.frozen, coldApp: a['cold-app'], droppedCaches: a['drop-caches'], startedAt: new Date().toISOString(), chapters: [], items: [] };

// Isolation: a container restart unloads whatever model was resident.
if (a['drop-caches']) sh('wsl', '-d', 'docker-desktop', '-u', 'root', 'sh', '-c', 'sync; echo 3 > /proc/sys/vm/drop_caches');
let t = Date.now(); sh('docker', 'restart', BOX);
for (;;) { try { const m = await (await fetch(`${LLAMA}/v1/models`)).json(); result.loadedAfterRestart = m.data.filter(x => x.status.value !== 'unloaded').map(x => x.id); break; } catch { await sleep(250); } }
result.containerRestartMs = Date.now() - t;
if (result.loadedAfterRestart.length) throw new Error('a model is resident after restart');
if (a['drop-caches']) sh('wsl', '-d', 'docker-desktop', '-u', 'root', 'sh', '-c', 'sync; echo 3 > /proc/sys/vm/drop_caches');
const gpu = () => sh('nvidia-smi', '--query-gpu=memory.used', '--format=csv,noheader,nounits');
result.gpuMiBIdle = +gpu();
if (!a['cold-app']) {
  t = Date.now();
  const r = await fetch(`${LLAMA}/v1/chat/completions`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ model: a.model, messages: [{ role: 'user', content: 'hi' }], max_tokens: 1 }), signal: AbortSignal.timeout(1200000) });
  if (!r.ok) throw new Error(await r.text()); await r.text();
  result.loadMs = Date.now() - t; log(cell, 'loaded in', result.loadMs, 'ms');
}
const save = () => fs.writeFileSync(`${dir}/result.json`, JSON.stringify(result, null, 1));
if (a['load-only']) { result.gpuMiBLoaded = +gpu(); result.boxMem = sh('docker', 'stats', '--no-stream', '--format', '{{.MemUsage}}', BOX); save(); process.exit(0); }

// Recording proxy between the app and llama.
const cap = `${dir}/capture.jsonl`; fs.writeFileSync(cap, '');
const proxy = http.createServer((req, res) => {
  const inb = []; req.on('data', c => inb.push(c)); req.on('end', () => {
    const body = Buffer.concat(inb), t0 = Date.now(), chat = req.method === 'POST' && req.url.includes('chat/completions'); const out = []; let first = null, done = false;
    const rec = (status, aborted) => { if (done || !chat) return; done = true; let q = {}; try { q = JSON.parse(body); } catch {}
      let content = '', reasoning = 0, timings = null, usage = null, finish = null;
      for (const l of Buffer.concat(out).toString().split('\n')) { if (!l.startsWith('data: {')) continue; const j = JSON.parse(l.slice(6)), d = j.choices?.[0]?.delta; content += d?.content ?? ''; reasoning += (d?.reasoning_content ?? '').length; finish = j.choices?.[0]?.finish_reason ?? finish; timings = j.timings ?? timings; usage = j.usage ?? usage; }
      const { messages, ...params } = q;
      fs.appendFileSync(cap, JSON.stringify({ at: t0, wallMs: Date.now() - t0, firstByteMs: first && first - t0, status, aborted, finish, params, promptChars: messages?.reduce((n, m) => n + m.content.length, 0), promptTail: messages?.at(-1)?.content.slice(-600), content, reasoningChars: reasoning, timings, usage }) + '\n'); };
    const up = http.request({ agent: false, host: '127.0.0.1', port: 8080, path: req.url, method: req.method, headers: { ...req.headers, host: '127.0.0.1:8080' } }, ur => {
      res.writeHead(ur.statusCode, ur.headers); ur.on('data', c => { first ??= Date.now(); out.push(c); res.write(c); }); ur.on('end', () => { res.end(); rec(ur.statusCode, false); });
      res.on('close', () => { if (!ur.complete) { ur.destroy(); rec(ur.statusCode, true); } }); });
    res.on('close', () => { if (!res.writableEnded) up.destroy(); });
    up.on('error', e => { if (!res.headersSent) res.writeHead(502); res.end(String(e)); rec(502, true); }); up.end(body); }); });
await new Promise(ok => proxy.listen(PROXY, '127.0.0.1', ok));

const ws = `${dir}/ws`; fs.cpSync(`${ROOT}/${a.frozen}`, ws, { recursive: true });
{ // The LLM config: Chapter as the user's two Chapter configs; Full as the seeded qwen attribution config (Gemma: its vendor sampling).
  const db = new DatabaseSync(`${ws}/app.db`), full = a.style === 'Full', q = a.model.startsWith('qwen');
  const s = !full ? [null, null, null] : a.thinking ? (q ? [1, 0.95, 1.5] : [1, 0.95, null]) : q ? [0.7, 0.8, 1.5] : [1, 0.95, null];
  const id = Number(db.prepare(`insert into LlmServerConfigs (Name, ApiType, BaseUrl, Model, MaxTokens, AttributionBatchSize, PromptStyle, SupportsModelSwitch, Temperature, TopP, PresencePenalty) values ('bench', 0, ?, ?, ?, ?, ?, 1, ?, ?, ?)`)
    .run(`http://127.0.0.1:${PROXY}`, a.model, full ? 8192 : null, full ? 4 : 1, full ? 0 : 2, ...s).lastInsertRowid);
  db.prepare('update Settings set ActiveLlmConfigId = ?, AttributionChainIdsJson = ?, AttributionSelfConsistency = 0').run(id, JSON.stringify([{ id, thinking: a.thinking, style: a.style }])); db.close(); }
const api = async (m, u, b) => { const r = await fetch(APP + u, { method: m, headers: b ? { 'content-type': 'application/json' } : {}, body: b && JSON.stringify(b) }); const x = await r.text(); if (!r.ok) throw new Error(`${m} ${u} ${r.status} ${x.slice(0, 300)}`); return x ? JSON.parse(x) : null; };
const lf = fs.openSync(`${dir}/app.log`, 'a');
const app = spawn('dotnet', ['Read2Me.App.dll', '--urls', APP], { cwd: `${ROOT}/bin`, stdio: ['ignore', lf, lf], env: { ...process.env, Workspace__FolderPath: ws, ASPNETCORE_ENVIRONMENT: 'Production', AiWatchdog__ModelLoadBudgetSeconds: '900' } });
try {
  for (let i = 0; ; i++) { try { await api('GET', '/api/projects'); break; } catch (e) { if (i > 90 || app.exitCode != null) throw e; await sleep(1000); } }
  const chain = await api('GET', '/api/settings/llm/attribution-chain'); if (chain.resolved?.length !== 1) throw new Error('chain: ' + JSON.stringify(chain));
  result.chain = chain.resolved;
  for (const { book, i } of plan) {
    const db = open(book, ws), ch = chapters(db)[i]; db.close();
    const from = Date.now();
    const { enqueued } = await api('POST', `/api/projects/${book}/attribution/enqueue`, { level: 'Chapter', nodeId: ch.Id, unprocessedOnly: true });
    for (let zero = 0; zero < 2;) { await sleep(500); const q = await api('GET', '/api/attribution/queue'); zero = q.queuedCount + q.processingCount ? 0 : zero + 1; }
    const to = Date.now(), d2 = open(book, ws), names = new Map(d2.prepare('select Id, Name from Characters').all().map(r => [r.Id, r.Name]));
    const labelled = open(book, `${ROOT}/${a.frozen}`); const ids = chapterItems(labelled, ch.Id).filter(isDialog); labelled.close();
    const now = new Map(chapterItems(d2, ch.Id).map(r => [r.Id, r]));
    const failed = new Map();
    for (const p of new Set(ids.filter(x => !now.get(x.Id).CharacterId).map(x => x.ParagraphId))) { const s = await api('GET', `/api/projects/${book}/attribution/paragraphs/${p}`); if (s.outcome?.kind === 'Failed') failed.set(p, s.outcome.reason); }
    for (const x of ids) { const n = now.get(x.Id); result.items.push({ book, chapter: i, pos: x.pos, itemId: x.Id, answer: n.CharacterId ? names.get(n.CharacterId) : null, ...(failed.has(x.ParagraphId) ? { failed: failed.get(x.ParagraphId) } : {}) }); }
    const caps = fs.readFileSync(cap, 'utf8').split('\n').filter(Boolean).map(l => JSON.parse(l)).filter(c => c.at >= from && c.at <= to);
    const real = caps.filter(c => c.timings && c.params?.max_tokens !== 1);
    result.chapters.push({ book, i, title: ch.Title, items: ids.length, enqueued, from, to, wallMs: to - from, requests: real.length, firstResultMs: real.length ? real[0].at + real[0].wallMs - from : null, failedItems: ids.filter(x => failed.has(x.ParagraphId)).length,
      promptN: real.reduce((n, c) => n + c.timings.prompt_n, 0), promptMs: real.reduce((n, c) => n + c.timings.prompt_ms, 0), predN: real.reduce((n, c) => n + c.timings.predicted_n, 0), predMs: real.reduce((n, c) => n + c.timings.predicted_ms, 0), non200: caps.filter(c => c.status !== 200).length, capHits: real.filter(c => c.finish === 'length').length });
    d2.close();
    result.gpuMiBLoaded ??= +gpu(); result.boxMem ??= sh('docker', 'stats', '--no-stream', '--format', '{{.MemUsage}}', BOX);
    const c = result.chapters.at(-1); log(`${cell} ${book} ${i}: ${c.items} items ${(c.wallMs / 1000).toFixed(0)} s, ${c.requests} req, failed ${c.failedItems}, non200 ${c.non200}, pp ${(c.promptN / c.promptMs * 1000).toFixed(0)} tg ${(c.predN / c.predMs * 1000).toFixed(1)} prompt/req ${(c.promptN / c.requests).toFixed(0)}`); save();
  }
  result.created = {}; for (const b of new Set(plan.map(p => p.book))) { const x = open(b, `${ROOT}/${a.frozen}`), y = open(b, ws), s = new Set(x.prepare('select Name from Characters').all().map(r => r.Name)); result.created[b] = y.prepare('select Name from Characters').all().map(r => r.Name).filter(n => !s.has(n)); x.close(); y.close(); }
  result.finishedAt = new Date().toISOString(); save(); log(cell, 'DONE', `${(result.chapters.reduce((n, c) => n + c.wallMs, 0) / 1000).toFixed(0)} s`);
} finally { app.kill(); proxy.close(); proxy.closeAllConnections(); }
process.exit(0);
