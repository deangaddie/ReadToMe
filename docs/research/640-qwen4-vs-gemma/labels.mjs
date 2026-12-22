// labels.txt + the frozen import → labels.json. Fails unless every dialog item has exactly one label.
import fs from 'node:fs'; import { open, chapters, chapterItems, isDialog, ROOT } from './survey.mjs';
const set = JSON.parse(fs.readFileSync(new URL('./set.json', import.meta.url))), rosters = JSON.parse(fs.readFileSync(new URL('./rosters.json', import.meta.url)));
const out = []; let cur = null; const chs = [];
for (const raw of fs.readFileSync(new URL('./labels.txt', import.meta.url), 'utf8').split(/\r?\n/)) {
  const l = raw.trim(); if (!l || l[0] === '#') continue;
  if (l[0] === '@') { const [, book, i] = l.split(' '); cur = { book, i: +i, map: new Map() }; chs.push(cur); continue; }
  const k = l.lastIndexOf(':'), names = l.slice(0, k).split('|').map(s => s.trim()), off = names[0][0] === '+'; if (off) names[0] = names[0].slice(1);
  for (let p of l.slice(k + 1).trim().split(/\s+/)) { const unsure = p[0] === '?'; if (unsure) p = p.slice(1); if (cur.map.has(p)) throw new Error(`${cur.book} ${cur.i} ${p} twice`); cur.map.set(p, { names, off, unsure, used: false }); }
}
for (const c of chs) {
  const db = open(c.book, `${ROOT}/frozen`), ch = chapters(db)[c.i], cast = new Set(rosters[c.book].map(r => r[0]));
  for (const r of chapterItems(db, ch.Id).filter(isDialog)) {
    const m = c.map.get(r.pos) ?? c.map.get(r.pos.split('.')[0]); if (!m) throw new Error(`${c.book} ${c.i} ${r.pos} unlabelled: ${r.Text}`); m.used = true;
    for (const [n, x] of m.names.entries()) if (x !== 'Narrator' && !cast.has(x) && !(n === 0 && m.off)) throw new Error(`${x} not on cast`);
    if (m.off && cast.has(m.names[0])) throw new Error(`${m.names[0]} is on cast`);
    out.push({ book: c.book, chapter: c.i, prior: set[c.book].prior.includes(c.i), pos: r.pos, label: m.names[0], accept: m.names, offCast: m.off, unsure: m.unsure, text: r.Text });
  }
  for (const [p, m] of c.map) if (!m.used) throw new Error(`${c.book} ${c.i} ${p}: no such dialog item`);
}
fs.writeFileSync(new URL('./labels.json', import.meta.url), JSON.stringify(out, null, 1));
console.log(out.length, 'items;', out.filter(x => x.offCast).length, 'off-cast;', out.filter(x => x.unsure).length, 'unsure;', out.filter(x => x.label === 'Narrator').length, 'narrator;', out.filter(x => !x.prior).length, 'in new chapters');
