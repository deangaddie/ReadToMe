// PROTOTYPE, throwaway (#736). bun score2.mjs — unblinds round 2: keep yes / if I had to / no, and how often each was the best of three.
import { readFileSync } from 'fs'; const K = JSON.parse(readFileSync('keys/seeds-key.json')), A = JSON.parse(readFileSync('answers-seeds.json')), R = {};
for (const k in K) K[k].g.forEach((g, i) => { for (const q of [`guidance ${g}`, K[k].who, `${K[k].who} g${g}`, `slot ${'ABC'[i]}`, 'all']) { const r = (R[q] ??= [0, 0, 0, 0]); r[A[`${k}v${i}`]]++; if (A[k + 'b'] === i) r[3]++; } });
for (const q of Object.keys(R).sort()) console.log(q.padEnd(22), 'yes/hadto/no', R[q].slice(0, 3).join(' '), ' best', R[q][3]);
for (const k in K) console.log(K[k].who, K[k].seed, K[k].g.map((g, i) => `g${g}:${'YHN'[A[`${k}v${i}`]]}${A[k + 'b'] === i ? '*' : ''}`).sort().join(' '));
