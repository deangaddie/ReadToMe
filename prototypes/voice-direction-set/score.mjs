// PROTOTYPE, throwaway (#733). bun score.mjs <answers.json> — unblinds the pasted answers: f 0-2 fits the scene, q 0 natural, 1 odd, 2 spoils.
import { readFileSync } from 'fs';
const key = JSON.parse(readFileSync(import.meta.dir + '/out/key.json', 'utf8')), A = JSON.parse(readFileSync(process.argv[2], 'utf8')), by = {};
const kind = Object.fromEntries(JSON.parse(readFileSync(import.meta.dir + '/set.json', 'utf8')).flatMap(s => s.lines.map(l => [`${s.id}-${l.p}-${l.i}`, l.kind])));
for (const k in key) for (const g of [`ALL ${kind[key[k].id]} | ${key[k].form}`, `${key[k].id} | ${key[k].form}`]) (by[g] ??= []).push([A[k + 'f'], A[k + 'q']]);
const mean = a => { const b = a.filter(x => x != null); return b.length ? (b.reduce((x, y) => x + y, 0) / b.length).toFixed(2) : '-'; };
for (const g of Object.keys(by).sort()) console.log(g.padEnd(44), 'fits', mean(by[g].map(x => x[0])), ' unnatural', mean(by[g].map(x => x[1])), ' n', by[g].length);
