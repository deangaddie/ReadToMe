// Scores an import of the script test set against expected/ (#673).
//   bun prototypes/script-import/score.mjs            # import every text now, then score it
//   bun prototypes/script-import/score.mjs --misses   # also list the first missed speeches
// "Outside" counts paragraphs that changed from today's import but belong to no expected speech. It must stay 0.
import { spawnSync } from "node:child_process";
import { existsSync, readFileSync } from "node:fs";

const here = import.meta.dir;
export const cases = [
  // round: round brackets are directions in this text.
  { id: "earnest", files: ["texts/pg844.epub", "texts/pg844.txt"] },
  { id: "pygmalion", files: ["texts/pg3825.epub", "texts/pg3825.txt"] },
  { id: "anthony", files: ["texts/pg18281.txt"] }, // its EPUB imports part of the text twice
  { id: "savannah", files: ["texts/pg36306.txt"] }, // its EPUB imports as the licence only
  { id: "moby-dick-40", files: ["texts/pg2701.epub", "texts/pg2701.txt"], round: true },
  { id: "paradise-debutante", files: ["texts/pg805.epub", "texts/pg805.txt"], round: true },
  { id: "lighthouse", files: ["written/lighthouse.txt"] },
  { id: "the-ferry-inquiry", files: ["written/the-ferry-inquiry.txt"] },
  { id: "the-last-loaf", files: ["written/the-last-loaf.fountain"], round: true },
];

const letters = (s) => s.normalize("NFKC").toLowerCase().replace(/[^\p{L}\p{N}]+/gu, "");
const strip = (s, round) => { s = s.replace(/\[[^\]]*\]/g, " "); return round ? s.replace(/\([^)]*\)/g, " ") : s; };
const base = (f) => f.split("/").at(-1);

export function paragraphs(dump) {
  return dump.split(/^P(?:\t.*)?$/m).slice(1).map((p) => p.split("\n").filter((l) => l.startsWith("\t")).map((l) => {
    const [, , speaker, text, extra = ""] = l.split("\t");
    return { speaker, text, cue: extra.match(/VoiceInstructions=([^;}]*)/)?.[1] };
  }));
}

// Longest run of expected speeches found in order, so one miss cannot shift the rest.
function align(a, b) {
  const w = b.length + 1, t = new Uint16Array((a.length + 1) * w);
  for (let i = a.length - 1; i >= 0; i--) for (let j = b.length - 1; j >= 0; j--)
    t[i * w + j] = a[i] && a[i] === b[j] ? t[(i + 1) * w + j + 1] + 1 : Math.max(t[(i + 1) * w + j], t[i * w + j + 1]);
  const pairs = new Map();
  for (let i = 0, j = 0; i < a.length && j < b.length;)
    if (a[i] && a[i] === b[j]) pairs.set(i++, j++); else if (t[(i + 1) * w + j] >= t[i * w + j + 1]) i++; else j++;
  return pairs;
}

export function score({ round }, expected, now, today, joinsLines) {
  const speeches = expected.filter((r) => r.kind === "speech");
  const flat = (p) => p.map((i) => `${i.speaker}\t${i.text}\t${i.cue ?? ""}`).join("\n");
  const old = new Map();
  for (const p of today) old.set(flat(p), (old.get(flat(p)) ?? 0) + 1);
  // A paragraph today's import already makes is not a script line, however well its words match.
  const isNew = (p) => { const c = old.get(flat(p)) ?? 0; if (c) old.set(flat(p), c - 1); return !c; };
  const inDump = now.map((p) => !isNew(p) ? "" : letters(strip(p.filter((i) => i.speaker !== "Narrator").map((i) => i.text).join(" "), round)));
  const pairs = align(speeches.map((r) => letters(strip(r.spoken, round))), inDump);
  const n = { speeches: speeches.length, found: pairs.size, speaker: 0, whole: 0, "opening->cue": 0, "opening->narrator": 0, "opening kept": 0, "cue wrong": 0 };
  const misses = [];
  // Speeches with a named speaker that nothing expected: a false match.
  const used = new Set(pairs.values());
  n.extra = 0;
  now.forEach((p, j) => { if (!inDump[j] || used.has(j)) return; const s = p.find((i) => i.speaker !== "Narrator"); if (s && s.speaker !== "?") { n.extra++; misses.push(`extra: ${s.speaker}: ${s.text.slice(0, 70)}`); } });
  speeches.forEach((r, i) => {
    if (!pairs.has(i)) return misses.push(`missed: ${r.label} ${r.spoken.slice(0, 70)}`);
    const p = now[pairs.get(i)], spoken = p.filter((x) => x.speaker !== "Narrator");
    const speaker = r.speaker?.toLowerCase() ?? "?";
    if (spoken.every((x) => x.speaker.toLowerCase() === speaker)) n.speaker++;
    else misses.push(`speaker: ${r.label} got ${spoken.map((x) => x.speaker)}`);
    if (spoken.length <= 1 + (r.later?.length ?? 0)) n.whole++;
    if (!r.opening) return;
    const o = letters(r.opening), where = p.some((x) => x.cue && letters(x.cue) === o) ? "opening->cue"
      : p.some((x) => x.speaker === "Narrator" && letters(x.text).includes(o)) ? "opening->narrator" : "opening kept";
    n[where]++;
    if ((where === "opening->cue") !== (r.openingKind === "delivery") && r.openingKind !== "both") n["cue wrong"]++;
  });
  // What today's import had and this one lacks, unless it was part of an expected speech.
  const mine = letters(expected.filter((r) => r.kind === "speech" || joinsLines)
    .map((r) => (r.kind === "speech" ? [r.label, r.opening ?? "", r.spoken].join(" ") : r.text)).join(" "));
  const left = new Map();
  for (const p of now) left.set(flat(p), (left.get(flat(p)) ?? 0) + 1);
  n.outside = 0;
  for (const p of today) {
    const c = left.get(flat(p)) ?? 0;
    if (c) { left.set(flat(p), c - 1); continue; }
    const text = p.map((i) => i.text).join(" ");
    if (mine.includes(letters(text))) continue;
    n.outside++; misses.push(`outside: ${text.slice(0, 90)}`);
  }
  return { n, misses };
}

if (import.meta.main) {
  const files = cases.flatMap((c) => c.files), dll = `${here}/ImportDump/bin/Debug/net11.0/ImportDump.dll`;
  const run = (...a) => { const r = spawnSync(a[0], a.slice(1), { cwd: here, encoding: "utf8" }); if (r.status) { console.error(r.stdout, r.stderr); process.exit(2); } };
  if (!process.argv.includes("--no-build")) run("dotnet", "build", "-v", "q", "--nologo", "ImportDump");
  { const r = spawnSync("dotnet", [dll, "out/scripts", ...files], { cwd: here, encoding: "utf8" }); console.log(r.stdout, r.stderr); if (r.status) process.exit(2); }
  const table = {}; let outside = 0;
  for (const c of cases) for (const f of c.files) {
    const expected = readFileSync(`${here}/expected/${c.id}.jsonl`, "utf8").trim().split("\n").map((l) => JSON.parse(l));
    const read = (dir) => paragraphs(readFileSync(`${here}/${dir}/${base(f)}.dump`, "utf8"));
    const { n, misses } = score(c, expected, read("out/scripts"), read("baseline-scripts"), !f.endsWith(".epub"));
    table[`${c.id} ${f.split(".").at(-1)}`] = n; outside += n.outside;
    if (process.argv.includes("--misses")) misses.slice(0, 15).forEach((m) => console.log(`${c.id} ${base(f)} ${m}`));
  }
  console.table(table);
  process.exit(outside ? 1 : 0);
}
