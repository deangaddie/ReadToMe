// PROTOTYPE, throwaway (#735). bun score.mjs <name> <answers.json> — unblinds: fits 0-3, natural 0 yes, 1 odd, 2 spoils, cut off. bun score.mjs — accuracy check alone.
import { readFileSync } from 'fs';
const OUT = import.meta.dir + '/out/', [name, file] = process.argv.slice(2), rows = {};
const mean = a => { const b = a.filter(x => x != null); return b.length ? (b.reduce((x, y) => x + y, 0) / b.length).toFixed(2) : '-'; };
if (!name) { for (const c of JSON.parse(readFileSync(OUT + 'clips/clips.json', 'utf8'))) (rows[`${c.round} ${c.form} g${c.g}`] ??= []).push(c.check !== 'passed'); for (const k in rows) console.log(k.padEnd(28), 'failed', rows[k].filter(Boolean).length, 'of', rows[k].length); process.exit(); }
const key = JSON.parse(readFileSync(`${OUT}${name}-key.json`, 'utf8')), A = JSON.parse(readFileSync(file, 'utf8'));
for (const k in key) { const c = key[k]; if (c.person) { for (const g of ['PERSON ALL', 'PERSON ' + c.id]) (rows[`${g} | g${c.g} (0 yes, 2 no)`] ??= []).push([A[k + 'f'], null, 0]); continue; } const r = [A[k + 'f'], A[k + 'q'], A[k + 'x'] ?? 0]; for (const g of [`ALL | ${c.form} g${c.g}`, `${c.id} | ${c.form} g${c.g}`]) (rows[g] ??= []).push(r); }
for (const g of Object.keys(rows).sort()) console.log(g.padEnd(40), 'fits', mean(rows[g].map(x => x[0])), ' unnatural', mean(rows[g].map(x => x[1])), ' cut', rows[g].filter(x => x[2]).length, ' n', rows[g].length, ' takes', rows[g].length < 5 ? rows[g].map(x => x[0]).join(',') : '');
