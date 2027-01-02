// Sampling and arithmetic for research/delivery-changes.md (issue #744). Run with Bun:
//   bun delivery-changes.mjs count  <books>          stretches per book and sentence band
//   bun delivery-changes.mjs sample <books>          the sample, with context, as text to read
//   bun delivery-changes.mjs ids    <books>          the number and place of each, to start a labels file
//   bun delivery-changes.mjs recheck <books>         40 of them again, in another order
//   bun delivery-changes.mjs report <books> <labels.tsv>
// <books> holds one folder per unpacked epub from tools/browse/books.
import fs from "node:fs";
import path from "node:path";

const SEED = 744, MIN_PER_CELL = 8, TARGET = 240, ONES = 60, RECHECK = 40;
const BANDS = ["2", "3-4", "5+"];

// --- the app's rules, ported -------------------------------------------------------------
// ParagraphSplitter: quotes open only in narration; the dialogue segments are the stretches.
const letter = c => c !== undefined && /\p{L}/u.test(c);
export function split(text) {
  const out = []; let pos = 0, start = 0;
  const close = { '"': '"', "“": "”", "'": "'", "‘": "’" };
  while (pos < text.length) {
    const c = text[pos];
    if (!close[c] || (c === "'" && letter(text[pos - 1]))) { pos++; continue; }
    if (pos > start) out.push({ text: text.slice(start, pos), spoken: false });
    let end = pos + 1;
    while (end < text.length && !(text[end] === close[c] && !(c === "'" && letter(text[end + 1])))) end++;
    end = Math.min(end + 1, text.length);
    out.push({ text: text.slice(pos, end), spoken: true });
    pos = start = end;
  }
  if (start < text.length) out.push({ text: text.slice(start), spoken: false });
  return out;
}
// SentenceSplitter: . ! ? then white space, guarding ellipses, decimals and abbreviations.
const ABBR = ["Mr", "Mrs", "Ms", "Dr", "Prof", "St", "Sr", "Jr", "vs", "etc", "e.g", "i.e", "Inc", "Ltd", "Co"];
export function sentences(text) {
  let t = text.replace(/\.(?:[ \u00a0]?\.)+/g, m => m.replaceAll(".", "\u0001")).replace(/(?<=\d)\.(?=\d)/g, "\u0001");
  for (const a of ABBR) t = t.replaceAll(a + ".", a + "\u0001");
  return t.split(/(?<=[.!?])\s+/).map(s => s.replaceAll("\u0001", ".")).filter(s => s.trim());
}

// --- epub to paragraphs, close to ChapterHtml, without Gutenberg's header, licence and contents list ---
const NAMED = { amp: "&", lt: "<", gt: ">", quot: '"', apos: "'", nbsp: " ", ldquo: "“", rdquo: "”", lsquo: "‘", rsquo: "’", mdash: "—", ndash: "–", hellip: "…" };
const decode = s => s.replace(/&(#x?[\da-f]+|\w+);/gi, (m, e) => e[0] !== "#" ? NAMED[e] ?? m
  : String.fromCodePoint(/^#x/i.test(e) ? parseInt(e.slice(2), 16) : +e.slice(1)));
const BLOCK = "address|article|aside|blockquote|body|caption|center|dd|div|dl|dt|figcaption|figure|footer|h[1-6]|header|hr|li|nav|ol|p|pre|section|table|tbody|tfoot|thead|tr|ul";
function paragraphs(dir) {
  const files = fs.readdirSync(dir, { recursive: true }).map(f => path.join(dir, f));
  const opf = files.find(f => f.endsWith(".opf")), x = fs.readFileSync(opf, "utf8");
  const items = Object.fromEntries([...x.matchAll(/<item\s[^>]*>/g)].map(([t]) => [/\sid="([^"]+)"/.exec(t)[1], /href="([^"]+)"/.exec(t)[1]]));
  return [...x.matchAll(/<itemref[^>]*idref="([^"]+)"/g)].map(m => items[m[1]]).filter(h => !/^(wrap|toc)/.test(h)).flatMap(h => {
    const html = fs.readFileSync(path.join(path.dirname(opf), h), "utf8")
      .replace(/<head[\s>][\s\S]*?<\/head>|<style[\s\S]*?<\/style>/g, "")
      .replace(/<(header|section|footer|div)\b[^>]*id="pg-(header|footer)"[\s\S]*?<\/\1>\s*(?=<\/?body|<div|<section|<h|<p|$)/g, "\n\n")
      .replace(/<span[^>]*class="[^"]*\bcaption\b[^"]*"[^>]*>[\s\S]*?<\/span>/g, "");
    return html.replace(new RegExp(`</?(?:${BLOCK})(?=[\\s/>])[^>]*>`, "gi"), "\u0002").replace(/<br[^>]*>|<\/?t[dh][^>]*>/gi, " ")
      .replace(/<[^>]+>/g, "").split("\u0002").map(p => decode(p).replace(/\s+/g, " ").trim())
      .filter(p => p && !/Project Gutenberg/i.test(p));
  });
}

// --- load, sample ------------------------------------------------------------------------
function load(root) {
  const all = [];
  for (const book of fs.readdirSync(root).sort()) {
    const paras = paragraphs(path.join(root, book));
    paras.forEach((p, para) => split(p).forEach((s, seg, segs) => {
      if (!s.spoken || !/\p{L}/u.test(s.text)) return;
      const n = sentences(s.text).length;
      all.push({ id: `${book}:${para}:${seg}`, book, para, seg, segs, paras, text: s.text, n, band: n < 2 ? "1" : n < 3 ? "2" : n < 5 ? "3-4" : "5+" });
    }));
  }
  return all;
}
function rng(a) { return () => { a = a + 0x6d2b79f5 | 0; let t = Math.imul(a ^ a >>> 15, 1 | a); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 2 ** 32; }; }
function shuffle(list, r) { const a = [...list]; for (let i = a.length - 1; i > 0; i--) { const j = Math.floor(r() * (i + 1)); [a[i], a[j]] = [a[j], a[i]]; } return a; }
function draw(all) {
  const r = rng(SEED), books = [...new Set(all.map(s => s.book))], picked = [];
  const cells = books.flatMap(b => BANDS.map(k => all.filter(s => s.book === b && s.band === k)));
  const rest = TARGET - cells.reduce((t, c) => t + Math.min(MIN_PER_CELL, c.length), 0);
  const spare = cells.reduce((t, c) => t + Math.max(0, c.length - MIN_PER_CELL), 0);
  for (const c of cells) picked.push(...shuffle(c, r).slice(0, Math.min(c.length, MIN_PER_CELL + Math.round(rest * Math.max(0, c.length - MIN_PER_CELL) / spare))));
  const main = shuffle(picked, r).map((s, i) => ({ ...s, no: `${i + 1}` }));
  const ones = shuffle(all.filter(s => s.band === "1"), r).slice(0, ONES).map((s, i) => ({ ...s, no: `s${i + 1}` }));
  return { main, ones, again: shuffle(main, r).slice(0, RECHECK) };
}
function show(s, no = s.no) {
  const cut = (t, n, end) => t.length <= n ? t : end ? "…" + t.slice(-n) : t.slice(0, n) + "…";
  const before = [s.paras[s.para - 2], s.paras[s.para - 1]].filter(Boolean).map(p => "  " + cut(p, 220, true));
  const here = s.segs.map((g, i) => i === s.seg ? `>>>${g.text}<<<` : i < s.seg ? cut(g.text, 250, true) : cut(g.text, 200)).join("");
  return [`#${no} ${s.book} [${s.n}]`, ...before, here, "  " + cut(s.paras[s.para + 1] ?? "", 160)].join("\n");
}

// Each part's length in words, and where each change falls: after a sentence the app's splitter would end there,
// after a sentence it misses because no space follows, or inside a sentence.
function cut(text, starts) {
  const parts = [], at = []; let from = 0;
  for (const s of starts) {
    const i = text.indexOf(s, from); if (i < 0) throw new Error(`"${s}" is not in ${text.slice(0, 40)}`);
    const before = text.slice(0, i);
    parts.push(text.slice(from, i)); from = i;
    at.push(/[.!?]\s+$/.test(before) ? "sentence end" : /[.!?][—\s’]*$/.test(before) ? "sentence end the splitter misses" : "inside a sentence");
  }
  parts.push(text.slice(from));
  return { at, parts: parts.map(p => p.split(/[\s—]+/).filter(w => /[\p{L}\d]/u.test(w)).length) };
}

// --- report ------------------------------------------------------------------------------
const pct = x => (100 * x).toFixed(1) + "%";
function table(all, main, label) {
  // Share of every stretch in `scope` whose label passes `test`, weighted by cell, with a 95% bootstrap range.
  const r = rng(SEED + 1);
  const share = (test, scope, base = () => true) => {
    const cells = [...new Set(scope.map(s => s.book + s.band))].map(k => ({
      N: scope.filter(s => s.book + s.band === k).length, got: main.filter(s => s.book + s.band === k).map(s => label[s.no]) }));
    const once = pick => { let a = 0, b = 0; for (const c of cells) { const g = pick(c.got); a += c.N * g.filter(test).length / g.length; b += c.N * g.filter(base).length / g.length; } return a / b; };
    const sims = Array.from({ length: 4000 }, () => once(g => g.map(() => g[Math.floor(r() * g.length)]))).sort((x, y) => x - y);
    return [once(g => g), sims[100], sims[3899]];
  };
  return share;
}
function report(all, { main, ones, again }, file) {
  const rows = fs.readFileSync(file, "utf8").trim().split(/\r?\n/).slice(1).map(l => l.split("\t"));
  const label = {}, second = {}, where = {}, close = {};
  for (const [pass, no, id, code, unsure, at] of rows) {
    const s = [...main, ...ones].find(x => x.no === no);
    if (s?.id !== id) throw new Error(`label ${no} is for ${id}, sample has ${s?.id}`);
    if (pass === "2") second[no] = code; else { label[no] = code; close[no] = unsure === "?"; if (at) where[no] = cut(s.text, at.split(" | ")); }
  }
  const clear = c => c === "F" || c === "W" || c === "FW", speech = c => c !== "N";
  const multi = all.filter(s => s.band !== "1"), share = table(all, main, label), f = ([a, l, h]) => `${pct(a)} (${pct(l)} to ${pct(h)})`;
  console.log("sample", main.length, "unlabelled", main.filter(s => !label[s.no]).length);
  const codes = ["O", "M", "F", "W", "FW", "V", "N"];
  console.log("raw", codes.map(c => `${c} ${main.filter(s => label[s.no] === c).length}`).join(", "));
  for (const c of codes.slice(0, 6)) console.log("of multi-sentence speech,", c, f(share(x => x === c, multi, speech)));
  console.log("of multi-sentence speech, clear", f(share(clear, multi, speech)), " not speech", f(share(c => c === "N", multi)));
  const firm = Object.fromEntries(Object.entries(label).map(([n, c]) => [n, clear(c) && close[n] ? "M" : c]));
  const wide = Object.fromEntries(Object.entries(label).map(([n, c]) => [n, c === "M" && close[n] ? "F" : c]));
  for (const [name, l] of [["without the doubtful clear ones", firm], ["with the doubtful mild ones", wide]]) console.log("clear", name, main.filter(s => clear(l[s.no])).length, f(table(all, main, l)(clear, multi, speech)));
  for (const k of BANDS) console.log("band", k, f(share(clear, multi.filter(s => s.band === k), speech)));
  const singles = ones.map(s => label[s.no]), sSpeech = singles.filter(speech).length / singles.length;
  console.log("one-sentence sample:", codes.map(c => `${c} ${singles.filter(x => x === c).length}`).join(", "));
  for (const b of [null, ...new Set(all.map(s => s.book))]) {
    const mine = b ? multi.filter(s => s.book === b) : multi, n1 = all.filter(s => s.band === "1" && (!b || s.book === b)).length;
    const got = main.filter(s => !b || s.book === b), sp = share(speech, mine)[0];
    const c = share(clear, mine, speech), m = mine.length * sp / (mine.length * sp + n1 * sSpeech);
    const none = 1 - 0.05 ** (1 / got.filter(s => speech(label[s.no])).length); // none found: 95% sure it is below this
    if (!c[0]) { console.log(b, `| multi ${mine.length}, one ${n1}, read ${got.length}, none clear | of multi under ${pct(none)} | of all speech under ${pct(none * m)}`); continue; }
    if (!b) console.log("ALL with the doubtful mild ones, of all speech", f(table(all, main, wide)(clear, mine, speech).map(v => v * m)));
    console.log(b ?? "ALL", `| multi ${mine.length}, one ${n1}, read ${got.length}, clear ${got.filter(s => clear(label[s.no])).length} | of multi ${f(c)} | of all speech ${f(c.map(v => v * m))}`);
  }
  const ch = main.filter(s => clear(label[s.no])), at = {}, lens = [];
  for (const s of ch) { const w = where[s.no]; for (const a of w.at) at[a] = (at[a] ?? 0) + 1; lens.push(...w.parts); console.log("  ", s.no, s.book, label[s.no], w.parts.join("+"), `${s.text.length} characters`, w.at.join(", ")); }
  lens.sort((a, b) => a - b);
  console.log("change falls", at, "| parts", lens.length, "median", lens[lens.length >> 1], "under 4 words", lens.filter(x => x < 4).length, "under 6", lens.filter(x => x < 6).length,
    "| items with a part under 4:", ch.filter(s => where[s.no].parts.some(x => x < 4)).length, "| more than two parts:", ch.filter(s => where[s.no].parts.length > 2).length);
  const pairs = again.map(s => [label[s.no], second[s.no]]), same = p => p.filter(([a, b]) => a === b).length;
  const bin = pairs.map(([a, b]) => [clear(a), clear(b)]), po = same(bin) / bin.length, pa = bin.filter(p => p[0]).length / bin.length, pb = bin.filter(p => p[1]).length / bin.length;
  console.log(`recheck: same category ${same(pairs)}/${pairs.length}; clear or not ${same(bin)}/${bin.length}, kappa ${((po - (pa * pb + (1 - pa) * (1 - pb))) / (1 - (pa * pb + (1 - pa) * (1 - pb)))).toFixed(2)}`);
  for (const s of again) if (label[s.no] !== second[s.no]) console.log("  ", s.no, label[s.no], "->", second[s.no]);
}

if (import.meta.main) {
  const [cmd, root, file] = process.argv.slice(2), all = load(root), picks = draw(all);
  if (cmd === "count") {
    const c = {};
    for (const s of all) for (const k of [s.book, "ALL"]) { c[k] ??= { all: 0, 1: 0, 2: 0, "3-4": 0, "5+": 0, "200+ chars": 0, "500+ chars": 0 }; c[k].all++; c[k][s.band]++; if (s.text.length > 200) c[k]["200+ chars"]++; if (s.text.length > 500) c[k]["500+ chars"]++; }
    console.table(c);
  } else if (cmd === "sample") console.log([...picks.main, ...picks.ones].map(s => show(s)).join("\n\n"));
  else if (cmd === "ids") console.log([...picks.main, ...picks.ones].map(s => `${s.no}\t${s.id}`).join("\n"));
  else if (cmd === "recheck") console.log(picks.again.map(s => show(s)).join("\n\n"));
  else report(all, picks, file);
}
