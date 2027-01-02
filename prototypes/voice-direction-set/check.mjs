// PROTOTYPE, throwaway (#733). bun check.mjs — reads the scenes from the app, checks the labels fit, writes set.json.
import { chapters, paragraphs } from './api.mjs'; import { BOOKS, SCENES } from './scenes.mjs'; import { writeFileSync } from 'fs';
let bad = 0; const fail = m => { bad++; console.log('BAD', m); }; const out = [], chs = {};
for (const b in BOOKS) chs[b] = await chapters(b);
for (const s of SCENES) {
  const ps = await paragraphs(s.book, chs[s.book][s.chapter].id), who = new Map(s.speakers.flatMap(([n, l]) => l.map(p => [p, n])));
  const rows = []; for (let p = s.from; p <= s.to; p++) { const spoken = ps[p].items.some(i => i.itemType === 'Character');
    if (spoken && !who.has(p) && !s.skip?.includes(p)) fail(`${s.id} ${p} has no speaker`); if (!spoken && who.has(p)) fail(`${s.id} ${p} isn't spoken`);
    rows.push({ p, items: ps[p].items.map((x, i) => ({ i, speaker: x.itemType === 'Character' ? who.get(p) ?? 'Narrator' : 'Narrator', text: x.text })) }); }
  if (!rows.flatMap(r => r.items).some(i => i.text.includes(s.opens))) fail(`${s.id} doesn't hold "${s.opens}"`);
  const lines = s.lines.map(([p, i, kind, sound]) => { const x = rows.find(r => r.p === p)?.items[i]; if (!x || x.speaker === 'Narrator') fail(`${s.id} line ${p}.${i}`);
    return { p, i, kind: kind === 'E' ? 'emotional' : 'neutral', sound, speaker: x?.speaker, text: x?.text.trim() }; });
  out.push({ id: s.id, name: s.name, kind: s.kind, book: s.book, chapter: s.chapter, argument: s.argument, note: s.note, lines, paragraphs: rows });
  console.log(s.id.padEnd(9), `${s.to - s.from + 1} paragraphs, ${rows.flatMap(r => r.items).filter(i => i.speaker !== 'Narrator').length} spoken items,`, lines.filter(l => l.kind === 'emotional').length, 'emotional', lines.filter(l => l.kind === 'neutral').length, 'neutral, longest', Math.max(...lines.map(l => l.text.length)));
}
writeFileSync('set.json', JSON.stringify(out, null, 1)); console.log(bad ? `${bad} problems` : 'all labels fit'); process.exit(bad ? 1 : 0);
