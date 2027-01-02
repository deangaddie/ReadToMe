// PROTOTYPE, throwaway (#736). R2M_WS=<ws> bun run.mjs <round> — designs each voice and makes its clips through the app. Resumes: a clip on disk is not made again.
import { api, command, chapters, paragraphs } from '../voice-direction-set/api.mjs'; import { CAST, JAM, NEUTRAL_SAMPLE } from './voices.mjs';
import { copyFileSync, existsSync, mkdirSync, readFileSync, writeFileSync } from 'fs';
const WS = process.env.R2M_WS, OUT = import.meta.dir + '/out/clips/', round = process.argv[2]; mkdirSync(OUT, { recursive: true });
const sleep = ms => new Promise(r => setTimeout(r, ms)), t0 = Date.now(), say = (...a) => console.log(((Date.now() - t0) / 1000).toFixed(0) + 's', ...a);
const today = Object.fromEntries(JSON.parse(readFileSync('../voice-direction-set/today-voices.json', 'utf8')).map(v => [v.character, v.designPrompt]));
// arms: [description, sample, design guidance, design seed]
const ROUNDS = { made: [733, 1733].flatMap(s => ['plain', 'rich'].flatMap(d => ['neutral', 'calm', 'emotional'].map(x => [d, x, 3, s]))).concat([["today", "neutral", 3, 733]]),
  // round 2: the winner, at three design guidances and four seeds; two clips each (calm with a cue, first upset line)
  seeds: [733, 1733, 2733, 3733].flatMap(s => [2, 3, 4].map(g => ["rich", "calm", g, s])) };
const BATCHES = round === "made" ? [[false, [0]], [true, [0, 1, 2]]] : [[true, [0, 1]]], NEED = BATCHES.flatMap(b => b[1]).length;
const items = {}, chs = {}, ids = {}, wanted = new Set(Object.values(CAST).flatMap(c => c.lines.map(l => l[0])));
for (const s of JSON.parse(readFileSync('../voice-direction-set/set.json', 'utf8'))) { const hit = s.lines.filter(l => wanted.has(`${s.id}-${l.p}-${l.i}`)); if (!hit.length) continue;
  const ps = await paragraphs(s.book, (chs[s.book] ??= await chapters(s.book))[s.chapter].id); for (const l of hit) items[`${s.id}-${l.p}-${l.i}`] = { itemId: ps[l.p].items[l.i].id, text: l.text, sound: l.sound }; }
for (const ch of chs.heather) { for (const p of await paragraphs('heather', ch.id)) { const i = p.items.find(i => i.text.includes(JAM.text)); if (i) { items.jam = { itemId: i.id, text: i.text, sound: JAM.sound, p }; } } if (items.jam) break; }
for (const [n, c] of Object.entries(CAST)) { const id = (await api(`/api/projects/${c.book}/characters`)).find(x => x.name === n).id; ids[n] = { id, voice: (await api(`/api/projects/${c.book}/characters/${id}/voices`)).voices[0].id }; }
await command('heather', { type: 'SetParagraphCharacter', paragraphId: items.jam.p.id, characterId: ids.Abigail.id }); delete items.jam.p; say('jam:', items.jam.text);
const pinOf = async area => { const b = (await api(`/api/settings/${area}`))[0]; return o => api(`/api/settings/${area}/${b.id}`, { ...b, settingsJson: JSON.stringify({ ...JSON.parse(b.settingsJson), ...o }) }, 'PUT'); };
const design = await pinOf('voice-design'), tts = await pinOf('paragraph-tts'), done = existsSync(OUT + 'clips.json') ? JSON.parse(readFileSync(OUT + 'clips.json', 'utf8')) : [];
for (const [desc, sample, g, seed] of ROUNDS[round]) { const arm = `${desc}-${sample}-g${g}-${seed}`, todo = Object.keys(CAST).filter(n => done.filter(d => d.arm === arm && d.who === n).length < NEED); if (!todo.length) continue;
  await design({ guidanceScale: g, seed });
  for (const n of todo) { const c = CAST[n], file = `${arm}-${n.replace(/\W+/g, '')}`, prompt = desc === 'today' ? today[n] : c[desc], text = sample === 'neutral' ? NEUTRAL_SAMPLE : c[sample];
    await api('/api/settings/voice-design/sample-text', { text }, 'PUT'); await api(`/api/projects/${c.book}/characters/${ids[n].id}/voices/${ids[n].voice}/generate-audio`, { designPrompt: prompt });
    const v = await api(`/api/projects/${c.book}/voices/${ids[n].voice}`); if (v.transcript !== text || v.designPrompt !== prompt) throw Error('voice not as asked: ' + JSON.stringify(v)); copyFileSync(`${WS}/${c.book}/${v.audioFileName}`, `${OUT}ref-${file}.wav`); ids[n].seconds = v.referenceSeconds; }
  // calm without a cue at guidance 1 (today), then calm with a light cue and the two upset lines at 4
  for (const [cued, idx] of BATCHES) { await tts({ seed: 1007, instructedGuidanceScale: 4, plainGuidanceScale: 1 });
    const jobs = todo.flatMap(n => idx.map(i => ({ n, i, id: CAST[n].lines[i][0], cue: cued ? CAST[n].lines[i][1] : null, book: CAST[n].book })));
    for (const j of jobs) await command(j.book, { type: 'SetItemDeliveryCue', itemId: items[j.id].itemId, cue: j.cue });
    const by = Object.groupBy(jobs, j => j.book); for (const b in by) await api(`/api/projects/${b}/audio/enqueue-items`, { itemIds: by[b].map(j => items[j.id].itemId) });
    for (let q; (q = await api('/api/audio/queue'), (q.queuedCount ?? 0) + (q.processingCount ?? 0) > 0); await sleep(500));
    for (const b in by) { const rev = await api(`/api/projects/${b}/audio/reviews`); for (const j of by[b]) { const { itemId, ...x } = items[j.id], part = cued ? ['calmcue', 'upset1', 'upset2'][j.i] : 'calmplain', file = `${arm}-${j.n.replace(/\W+/g, '')}-${part}.wav`;
      copyFileSync(`${WS}/${b}/audio/${itemId}.wav`, OUT + file); const r = rev[itemId]; done.push({ round, arm, desc, sample, g, seed, who: j.n, part, id: j.id, cue: j.cue, ...x, file, refSeconds: ids[j.n].seconds, check: r ? { failed: true, ...r } : 'passed' }); } } }
  writeFileSync(OUT + 'clips.json', JSON.stringify(done, null, 1)); say(arm, 'made', todo.length); }
await tts({ seed: null, instructedGuidanceScale: 3, plainGuidanceScale: 1 }); await design({ seed: null, guidanceScale: 3 }); say('done', done.length, 'clips,', done.filter(d => d.check !== 'passed').length, 'failed the accuracy check');
