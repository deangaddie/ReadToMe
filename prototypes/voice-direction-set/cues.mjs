// PROTOTYPE, throwaway (#733). bun cues.mjs — writes today-cues.json: today's cue for every spoken item of the scenes.
import { chapters, paragraphs } from './api.mjs'; import { readFileSync, writeFileSync } from 'fs';
const set = JSON.parse(readFileSync('set.json', 'utf8')), chs = {}, out = []; let bad = 0;
for (const s of set) { const ps = await paragraphs(s.book, (chs[s.book] ??= await chapters(s.book))[s.chapter].id);
  for (const r of s.paragraphs) for (const i of r.items) if (i.speaker !== 'Narrator') { const x = ps[r.p].items[i.i]; if (x.text !== i.text) bad++; out.push({ id: `${s.id}-${r.p}-${i.i}`, speaker: i.speaker, cue: x.voiceInstructions, asked: x.cueAsked, text: i.text.trim() }); } }
writeFileSync('today-cues.json', JSON.stringify(out, null, 1)); const l = new Map(set.flatMap(s => s.lines.map(l => [`${s.id}-${l.p}-${l.i}`, l])));
console.log(out.length, 'spoken', out.filter(x => !x.asked).length, 'never asked', out.filter(x => x.asked && !x.cue).length, 'plain', bad, 'text mismatches');
for (const x of out) if (l.has(x.id)) console.log(x.id.padEnd(16), l.get(x.id).kind[0], (x.cue ?? (x.asked ? 'plain' : 'NOT ASKED')).padEnd(34), '| want:', l.get(x.id).sound);
