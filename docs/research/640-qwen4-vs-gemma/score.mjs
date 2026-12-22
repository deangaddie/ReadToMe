// Scores every run under <root>/runs against labels.json.  node score.mjs [cell …]  → results/summary.json + items.csv + table
import fs from 'node:fs'; import { ROOT } from './survey.mjs';
const here = p => new URL(p, import.meta.url), J = p => JSON.parse(fs.readFileSync(p));
const labels = J(here('./labels.json')), rosters = J(here('./rosters.json')), L = new Map(labels.map(x => [`${x.book}|${x.chapter}|${x.pos}`, x]));
const extra = fs.existsSync(here('./created-aliases.json')) ? J(here('./created-aliases.json')) : {}; // names a run created → the label they mean, reviewed by hand
const canon = {}; for (const [b, r] of Object.entries(rosters)) if (b[0] !== '_') { canon[b] = new Map(r.flatMap(([n, ...a]) => [n, ...a].map(x => [x.toLowerCase(), n]))); for (const [k, v] of Object.entries(extra[b] ?? {})) canon[b].set(k.toLowerCase(), v); }
for (const l of labels) if (l.offCast) canon[l.book].set(l.label.toLowerCase(), l.label);
export function scoreRun(res, caps) {
  // Chapter style asks once per item, in order: a grammar with one possible name means a rule fixed the speaker, not the model.
  const ruled = new Set();
  if (res.style === 'Chapter') for (const c of res.chapters) { const q = caps.filter(x => x.at >= c.from && x.at <= c.to && x.params.grammar), its = res.items.filter(i => i.book === c.book && i.chapter === c.i); if (q.length === its.length) q.forEach((x, k) => { if (!/Unknown/.test(x.params.grammar)) ruled.add(its[k]); }); else console.warn('cannot map requests to items', res.cell, c.book, c.i, q.length, its.length); }
  return res.items.map(i => { const l = L.get(`${i.book}|${i.chapter}|${i.pos}`), a = i.answer == null ? null : i.answer === 'Narrator' ? 'Narrator' : canon[i.book].get(i.answer.toLowerCase()) ?? i.answer;
    return { ...i, canon: a, label: l.label, accept: l.accept, offCast: l.offCast, unsure: l.unsure, prior: l.prior, rule: ruled.has(i), outcome: a == null ? (i.failed ? 'failed' : 'unknown') : l.accept.includes(a) ? 'correct' : 'wrong' }; });
}
export const tally = xs => { const t = { n: xs.length, correct: 0, wrong: 0, unknown: 0, failed: 0 }; for (const x of xs) t[x.outcome]++; return t; };
export function loadRuns(cells) { const out = [];
  for (const c of fs.readdirSync(`${ROOT}/runs`)) { if (cells?.length ? !cells.includes(c) : /__(smoke|coldstart|load)/.test(c)) continue;
    for (const r of fs.readdirSync(`${ROOT}/runs/${c}`)) { const d = `${ROOT}/runs/${c}/${r}`; if (!fs.existsSync(`${d}/result.json`)) continue; const res = J(`${d}/result.json`); if (!res.finishedAt) continue;
      const caps = fs.readFileSync(`${d}/capture.jsonl`, 'utf8').split('\n').filter(Boolean).map(l => JSON.parse(l)); out.push({ cell: c, run: r, res, caps, items: scoreRun(res, caps) }); } } return out; }
if (process.argv[1].endsWith('score.mjs')) {
  const runs = loadRuns(process.argv.slice(2)), rows = {}, summary = []; const pct = (a, b) => +(a / b * 100).toFixed(1);
  for (const r of runs) { const t = tally(r.items), C = r.res.chapters, s = k => C.reduce((n, c) => n + c[k], 0);
    const row = { ...t, correctPct: pct(t.correct, t.n), wrongPct: pct(t.wrong, t.n), unknownPct: pct(t.unknown, t.n), wallS: Math.round(s('wallMs') / 1000), sPerItem: +(s('wallMs') / 1000 / t.n).toFixed(2), requests: s('requests'), promptTps: Math.round(s('promptN') / s('promptMs') * 1000), genTps: +(s('predN') / s('predMs') * 1000).toFixed(1), promptPerReq: Math.round(s('promptN') / s('requests')), genPerReq: +(s('predN') / s('requests')).toFixed(1), loadS: r.res.loadMs && +(r.res.loadMs / 1000).toFixed(1) };
    rows[`${r.cell} ${r.run}`] = row; const by = (f, xs = r.items) => Object.fromEntries([...Map.groupBy(xs, f)].map(([k, v]) => [k, tally(v)]));
    summary.push({ cell: r.cell, run: r.run, ...row, gpuMiBIdle: r.res.gpuMiBIdle, gpuMiBLoaded: r.res.gpuMiBLoaded, boxMem: r.res.boxMem, startedAt: r.res.startedAt, chapters: C.map(c => ({ ...c, ...tally(r.items.filter(i => i.book === c.book && i.chapter === c.i)) })), byBook: by(i => i.book), byPrior: by(i => i.prior ? 'prior' : 'new'), byCast: by(i => i.offCast ? 'speaker missing from cast' : 'speaker on cast'), byRule: by(i => i.rule ? 'rule' : 'model'), sureOnly: tally(r.items.filter(i => !i.unsure)), created: r.res.created }); }
  console.table(rows); fs.mkdirSync(here('./results'), { recursive: true }); fs.writeFileSync(here('./results/summary.json'), JSON.stringify(summary, null, 1));
  const q = s => `"${String(s ?? '').replace(/"/g, '""')}"`;
  fs.writeFileSync(here('./results/items.csv'), ['cell,run,book,chapter,pos,label,accepted,answer,outcome,ruleTagged,offCast,unsure', ...runs.flatMap(r => r.items.map(i => [r.cell, r.run, i.book, i.chapter, i.pos, q(i.label), q(i.accept.join(' | ')), q(i.answer), i.outcome, i.rule, i.offCast, i.unsure].join(',')))].join('\n'));
}
