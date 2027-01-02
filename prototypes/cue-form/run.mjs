// PROTOTYPE, throwaway (#735). R2M_WS=<ws> bun run.mjs — every clip goes through the app, as in #733. Resumes: a clip on disk is not made again.
import { api, command, chapters, paragraphs } from '../voice-direction-set/api.mjs'; import { FORMS, WHISPER, NEUTRAL, TURNS } from './cues.mjs';
import { copyFileSync, existsSync, mkdirSync, readFileSync, writeFileSync } from 'fs';
const WS = process.env.R2M_WS, OUT = import.meta.dir + '/out/clips/'; mkdirSync(OUT, { recursive: true });
const sleep = ms => new Promise(r => setTimeout(r, ms)), t0 = Date.now(), say = (...a) => console.log(((Date.now() - t0) / 1000).toFixed(0) + 's', ...a);
const set = JSON.parse(readFileSync('../voice-direction-set/set.json', 'utf8')), items = {}, chs = {};
for (const s of set) { const ps = await paragraphs(s.book, (chs[s.book] ??= await chapters(s.book))[s.chapter].id);
  for (const l of s.lines) items[`${s.id}-${l.p}-${l.i}`] = { book: s.book, itemId: ps[l.p].items[l.i].id, speaker: l.speaker, text: l.text, sound: l.sound, kind: l.kind }; }
for (const [id, t] of Object.entries(TURNS)) if (t.text) { const ch = chs[t.book][1].id; let p = (await paragraphs(t.book, ch)).find(p => p.items.some(i => i.text === t.text));
  if (!p) { await command(t.book, { type: 'InsertNode', anchorKind: 'Chapter', anchorId: ch, placement: 'AtStart', text: t.text }); p = (await paragraphs(t.book, ch)).find(p => p.items.some(i => i.text === t.text)); }
  await command(t.book, { type: 'SetParagraphCharacter', paragraphId: p.id, characterId: (await api(`/api/projects/${t.book}/characters`)).find(c => c.name === t.speaker).id });
  items[id] = { book: t.book, itemId: p.items.find(i => i.text === t.text).id, speaker: t.speaker, text: t.text, sound: t.sound, kind: 'emotional' }; }
const jobs = [], add = (round, id, form, cue, g, seeds) => { for (const seed of seeds) jobs.push({ round, id, form, cue, g, seed }); }, S = [1007, 2007];
for (const [id, f] of Object.entries(FORMS)) { add('form', id, 'nothing', null, 1, S); for (const k in f) add('form', id, k, f[k], 3, S); }
for (const [id, f] of Object.entries(WHISPER)) for (const k in f) for (const g of [2, 3, 4]) add('whisper', id, k, f[k], g, S);
for (const [id, c] of Object.entries(NEUTRAL)) { add('neutral', id, 'nothing', null, 1, S); add('neutral', id, 'nothing', null, 0, S); add('neutral', id, 'light', c, 2, S); add('neutral', id, 'light', c, 3, S); }
for (const [id, t] of Object.entries(TURNS)) for (const k of ['one', 'turn']) add('turn', id, k, t[k], 3, S);
for (const [id, f] of Object.entries(FORMS)) for (const k of ['voice', 'asif', 'scene']) for (const g of [2, 2.5, 4]) add('guidance', id, k, f[k], g, S);
for (const [id, f] of Object.entries(FORMS)) add('guidance', id, 'sentence', f.sentence, 4, S); // added after round 1
const base = (await api('/api/settings/paragraph-tts'))[0], pin = o => api(`/api/settings/paragraph-tts/${base.id}`, { ...base, settingsJson: JSON.stringify({ ...JSON.parse(base.settingsJson), ...o }) }, 'PUT');
const done = existsSync(OUT + 'clips.json') ? JSON.parse(readFileSync(OUT + 'clips.json', 'utf8')) : [];
const batches = {}; for (const j of jobs) { j.file = `${j.id}-${j.form}-g${j.g}-${j.seed}.wav`; if (!done.some(d => d.file === j.file)) (batches[[j.round, j.form, j.g, j.seed]] ??= []).push(j); }
say(jobs.length, 'clips,', Object.values(batches).flat().length, 'to make');
for (const [k, b] of Object.entries(batches)) { await pin({ seed: b[0].seed, instructedGuidanceScale: b[0].g, plainGuidanceScale: b[0].g });
  const by = Object.groupBy(b, j => items[j.id].book);
  for (const j of b) await command(items[j.id].book, { type: 'SetItemDeliveryCue', itemId: items[j.id].itemId, cue: j.cue });
  for (const bk in by) await api(`/api/projects/${bk}/audio/enqueue-items`, { itemIds: by[bk].map(j => items[j.id].itemId) });
  for (let q; (q = await api('/api/audio/queue'), (q.queuedCount ?? 0) + (q.processingCount ?? 0) > 0); await sleep(500));
  for (const bk in by) { const rev = await api(`/api/projects/${bk}/audio/reviews`);
    for (const j of by[bk]) { const { itemId, book, ...i } = items[j.id]; copyFileSync(`${WS}/${bk}/audio/${itemId}.wav`, OUT + j.file); const r = rev[itemId]; done.push({ ...j, ...i, check: r ? { failed: true, ...r } : 'passed' }); } }
  writeFileSync(OUT + 'clips.json', JSON.stringify(done, null, 1)); say(k, b.length, 'made'); }
await pin({ seed: null, instructedGuidanceScale: 3, plainGuidanceScale: 1 }); say('done', done.length);
