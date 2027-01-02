// PROTOTYPE, throwaway (#733). bun baseline-llm.mjs — needs llama. Today's app writes the voice descriptions and the cues:
// the cast and the scenes' speakers are set by hand, then the app plans voices and attributes each chapter up to the scene's end.
import { api, command, chapters, paragraphs } from './api.mjs'; import { BOOKS, SCENES } from './scenes.mjs';
const sleep = ms => new Promise(r => setTimeout(r, ms)), t0 = Date.now(), say = (...a) => console.log(((Date.now() - t0) / 1000).toFixed(0) + 's', ...a);
const ids = {};
for (const [b, k] of Object.entries(BOOKS)) { ids[b] = {};
  for (const c of k.cast) { const [name, al] = c.split('='); const id = (await command(b, { type: 'CreateCharacter', name })).newEntityId ?? (await api(`/api/projects/${b}/characters`)).find(x => x.name === name).id; ids[b][name] = id;
    for (const a of al?.split(',') ?? []) await command(b, { type: 'AddCharacterAlias', characterId: id, name: a }).catch(e => say(String(e))); }
  if (k.narrator) await command(b, { type: 'SetNarratorCharacter', characterId: ids[b][k.narrator] });
  await api(`/api/projects/${b}/voice-batch/prompts`, { regenerateAll: false }); await sleep(500);
  while ((await api('/api/voice-batch/status')).isRunning) await sleep(1000); say(b, 'voices planned'); }
for (const s of SCENES) { const ch = (await chapters(s.book))[s.chapter], ps = await paragraphs(s.book, ch.id);
  for (const [n, l] of s.speakers) for (const p of l) await command(s.book, { type: 'SetParagraphCharacter', paragraphId: ps[p].id, characterId: ids[s.book][n] });
  const r = await api(`/api/projects/${s.book}/attribution/enqueue-paragraphs`, { paragraphIds: ps.slice(0, s.to + 5).map(p => p.id) }); say(s.id, 'queued', JSON.stringify(r)); }
for (let last = -1, q; (q = await api('/api/attribution/queue'), q.queuedCount + q.processingCount); await sleep(3000)) { const n = q.queuedCount + q.processingCount; if (Math.abs(last - n) >= 20) say('left', last = n); }
say('done');
