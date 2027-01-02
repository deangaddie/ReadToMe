// PROTOTYPE, throwaway (#733). R2M_WS=<workspace> bun baseline-audio.mjs — needs audiocpp + whisper (stop llama first).
// Designs the voices and makes each listed line three times with pinned seeds, all through the app, so a clip is what the app stores.
import { api } from './api.mjs'; import { chapters, paragraphs } from './api.mjs'; import { copyFileSync, mkdirSync, writeFileSync, readFileSync } from 'fs';
const WS = process.env.R2M_WS, OUT = import.meta.dir + '/out/today/', VOICE_SEED = 733, SEEDS = [1007, 2007, 3007]; mkdirSync(OUT + 'voices', { recursive: true });
const sleep = ms => new Promise(r => setTimeout(r, ms)), t0 = Date.now(), say = (...a) => console.log(((Date.now() - t0) / 1000).toFixed(0) + 's', ...a);
const set = JSON.parse(readFileSync('set.json', 'utf8')), books = [...new Set(set.map(s => s.book))];
const pin = async (area, seed) => { const c = (await api(`/api/settings/${area}`))[0]; await api(`/api/settings/${area}/${c.id}`, { ...c, settingsJson: JSON.stringify({ ...JSON.parse(c.settingsJson), seed }) }, 'PUT'); };
await pin('voice-design', VOICE_SEED);
const wanted = new Set(set.flatMap(s => s.lines.map(l => l.speaker))), voices = [];
for (const b of books) for (const c of await api(`/api/projects/${b}/characters`)) { if (!wanted.has(c.name)) continue;
  for (const v of (await api(`/api/projects/${b}/characters/${c.id}/voices`)).voices) { let d = v;
    if (!d.audioFileName) d = await api(`/api/projects/${b}/characters/${c.id}/voices/${v.id}/generate-audio`, {}).then(() => api(`/api/projects/${b}/voices/${v.id}`));
    const f = `voices/${c.name.replace(/\W+/g, '-')}-${v.name.replace(/\W+/g, '-')}.wav`; copyFileSync(`${WS}/${b}/${d.audioFileName}`, OUT + f);
    voices.push({ book: b, character: c.name, voice: v.name, description: d.description, designPrompt: d.designPrompt, seconds: d.referenceSeconds, seed: VOICE_SEED, file: f }); say('voice', c.name, v.name, d.referenceSeconds); } }
writeFileSync('today-voices.json', JSON.stringify(voices, null, 1));
const jobs = []; const chs = {}; for (const s of set) { const ps = await paragraphs(s.book, (chs[s.book] ??= await chapters(s.book))[s.chapter].id);
  for (const l of s.lines) { const x = ps[l.p].items[l.i]; jobs.push({ id: `${s.id}-${l.p}-${l.i}`, scene: s.id, book: s.book, itemId: x.id, kind: l.kind, sound: l.sound, speaker: l.speaker, text: l.text, cue: x.voiceInstructions ?? null, asked: x.cueAsked }); } }
const ONLY = process.env.ONLY; if (ONLY) jobs.splice(0, jobs.length, ...jobs.filter(j => j.id === ONLY)); // one line, added to the clips already made
const clips = ONLY ? JSON.parse(readFileSync('today-clips.json', 'utf8')).filter(c => c.id !== ONLY) : [];
for (const seed of SEEDS) { await pin('paragraph-tts', seed);
  for (const b of books) await api(`/api/projects/${b}/audio/enqueue-items`, { itemIds: jobs.filter(j => j.book === b).map(j => j.itemId) });
  for (let q; (q = await api('/api/audio/queue'), (q.queuedCount ?? 0) + (q.processingCount ?? 0) > 0); await sleep(1000));
  const rev = {}; for (const b of books) rev[b] = await api(`/api/projects/${b}/audio/reviews`);
  for (const { itemId, book, ...j } of jobs) { const file = `${j.id}-${seed}.wav`; copyFileSync(`${WS}/${book}/audio/${itemId}.wav`, OUT + file);
    const r = rev[book][itemId]; clips.push({ ...j, form: 'today', seed, file, check: r ? { failed: true, ...r } : 'passed' }); }
  say('seed', seed, 'done,', clips.filter(c => c.seed === seed && c.check !== 'passed').length, 'failed the accuracy check'); }
await pin('paragraph-tts', null); await pin('voice-design', null);
writeFileSync('today-clips.json', JSON.stringify(clips, null, 1)); writeFileSync(OUT + 'clips.json', JSON.stringify(clips, null, 1)); say('done', clips.length, 'clips');
