// Wrong answers side by side.  node diff.mjs <cellA> <cellB>  (first run of each)
import { loadRuns } from './score.mjs';
const [a, b] = process.argv.slice(2).map(c => loadRuns([c])[0]); const n = o => o.outcome === 'unknown' ? '-' : o.canon + (o.outcome === 'wrong' ? ' X' : '');
const m = { }; a.items.forEach((x, i) => { const y = b.items[i], k = `${x.outcome}/${y.outcome}`; m[k] = (m[k] ?? 0) + 1; if (x.outcome === 'wrong' || y.outcome === 'wrong') console.log(`${x.book} ${x.chapter} ${x.pos}${x.rule ? ' [rule]' : ''}${x.offCast ? ' [off]' : ''}${x.unsure ? ' [?]' : ''} | ${x.accept.join('/')} | ${n(x)} | ${n(y)}`); }); console.log(m);
