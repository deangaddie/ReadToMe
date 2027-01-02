// PROTOTYPE, throwaway (#733). bun find.mjs <book> <first words> <last words> — prints a stretch with paragraph and item numbers.
import { chapters, paragraphs } from './api.mjs';
const [book, a, b] = process.argv.slice(2); const n = s => s.replace(/[‘’]/g, "'").replace(/[“”]/g, '"').replace(/\s+/g, ' ');
for (const [ci, c] of (await chapters(book)).entries()) { const ps = await paragraphs(book, c.id), t = ps.map(p => n(p.items.map(i => i.text ?? '').join('')));
  const s = t.findIndex(x => x.includes(a)); if (s < 0) continue; const e = t.findIndex((x, i) => i >= s && x.includes(b));
  console.log(`### ${book} chapter ${ci} "${c.title}" paragraphs ${s}-${e} of ${ps.length}`);
  for (let i = s; i <= e; i++) console.log(i + ' ' + ps[i].items.map((x, k) => x.itemType === 'Narration' ? x.text.trim() : `«${k}»${x.text.trim()}`).join(' ')); }
