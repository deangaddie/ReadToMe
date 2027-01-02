// PROTOTYPE, throwaway (#735). bun stats.mjs <name> <answers.json> — mean difference between forms with a 95% range, resampling lines.
import { readFileSync } from 'fs'; const [n, f] = process.argv.slice(2), K = JSON.parse(readFileSync(`out/${n}-key.json`)), A = JSON.parse(readFileSync(f)), L = {};
for (const k in K) if (K[k].person) delete K[k];
for (const k in K) { const c = K[k]; if (A[k + 'f'] != null) ((L[c.id] ??= {})[`${c.form} g${c.g}`] ??= []).push(A[k + 'f']); }
const m = a => a.reduce((x, y) => x + y, 0) / a.length, ids = Object.keys(L), fs = [...new Set(ids.flatMap(i => Object.keys(L[i])))];
for (let a = 0; a < fs.length; a++) for (let b = a + 1; b < fs.length; b++) { const d = ids.filter(i => L[i][fs[a]] && L[i][fs[b]]).map(i => m(L[i][fs[b]]) - m(L[i][fs[a]])); if (!d.length) continue;
  const r = Array.from({ length: 4000 }, () => m(d.map(() => d[Math.floor(Math.random() * d.length)]))).sort((x, y) => x - y);
  console.log(`${fs[b]} minus ${fs[a]}`.padEnd(32), m(d).toFixed(2), `(${r[100].toFixed(2)} to ${r[3899].toFixed(2)})`, 'lines better/same/worse', d.filter(x => x > 0).length, d.filter(x => x === 0).length, d.filter(x => x < 0).length); }
const g = {}; for (const k in K) if (A[k + 'f'] != null) (g[`${K[k].form} g${K[k].g}`] ??= []).push(A[k + 'f']); for (const k in g) console.log(k.padEnd(16), 'No/A little/Mostly/Fully', [0, 1, 2, 3].map(v => g[k].filter(x => x === v).length).join(' '));
