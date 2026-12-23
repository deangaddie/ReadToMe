// node survey.mjs                       dialog items per chapter
// node survey.mjs dump <book> <index>   one chapter, dialog marked >>
import { DatabaseSync } from 'node:sqlite';
import { pathToFileURL } from 'node:url';
export const ROOT = process.env.BENCH_ROOT ?? 'D:/Dev/Read/bench-640';
export const NARR = '00000000-0000-0000-0000-000000000001';
export const BOOKS = ['pride-and-prejudice', 'sherlock-holmes', 'dracula', 'frankenstein', 'two-cities'];
const byOrder = (a, b) => (a.Order < b.Order ? -1 : a.Order > b.Order ? 1 : 0);
export const open = (book, ws = `${ROOT}/seed`) => new DatabaseSync(`${ws}/${book}/project.db`, { readOnly: true });
export function chapters(db) {
  const out = [];
  for (const v of db.prepare('select Id, "Order" from Volumes').all().sort(byOrder))
    for (const p of db.prepare('select Id, "Order" from Parts where VolumeId = ?').all(v.Id).sort(byOrder))
      out.push(...db.prepare('select Id, Title, "Order" from Chapters where PartId = ?').all(p.Id).sort(byOrder));
  return out;
}
export function chapterItems(db, chId) {
  const q = db.prepare('select Id, "Order", ItemType, CharacterId, Text, ParagraphId from ParagraphItems where ParagraphId = ?');
  return db.prepare('select Id, "Order" from Paragraphs where ChapterId = ?').all(chId).sort(byOrder)
    .flatMap((p, pi) => q.all(p.Id).sort(byOrder).map((r, ii) => ({ ...r, pos: `${pi}.${ii}` })));
}
export const isDialog = r => r.ItemType === 'Speech' && r.CharacterId !== NARR;
if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const [, , cmd, book, idx] = process.argv;
  if (cmd === 'dump') {
    const db = open(book), ch = chapters(db)[+idx];
    console.log('#', book, idx, ch.Title);
    for (const r of chapterItems(db, ch.Id)) if (r.ItemType === 'Speech') console.log(`${r.pos}${isDialog(r) ? ' >>' : ''} ${r.Text}`);
  } else for (const b of BOOKS) {
    const db = open(b);
    chapters(db).forEach((c, i) => { const x = chapterItems(db, c.Id); console.log(b, i, '|', c.Title, '|', x.filter(isDialog).length, 'dialog |', x.reduce((n, r) => n + (r.Text?.length ?? 0), 0), 'chars'); });
  }
}
