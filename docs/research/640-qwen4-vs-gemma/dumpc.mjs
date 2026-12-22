// Compact chapter dump for labelling: long narration keeps its start and end.  node dumpc.mjs <book> <index>
import { open, chapters, chapterItems, isDialog } from './survey.mjs';
const [, , book, idx] = process.argv, db = open(book), ch = chapters(db)[+idx];
const cut = (s, a, b) => s.length <= a + b + 5 ? s : `${s.slice(0, a)} … ${s.slice(-b)}`;
console.log('#', book, idx, ch.Title);
for (const r of chapterItems(db, ch.Id)) if (r.ItemType === 'Speech') console.log(isDialog(r) ? `${r.pos} >> ${cut(r.Text, 110, 60)}` : `    ${cut(r.Text, 90, 150)}`);
