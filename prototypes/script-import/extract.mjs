// Builds expected/<book>.jsonl from the Gutenberg text files (#673), then checks each against the book's EPUB.
// Every label is listed by hand below, so nothing here guesses what a label is. That is the detector's job (#674).
//   bun prototypes/script-import/extract.mjs [--review]
import { existsSync, readFileSync, writeFileSync } from "node:fs";
import { blocks, squash } from "./blocks.mjs";

const here = import.meta.dir;
const alt = (names) => names.toSorted((a, b) => b.length - a.length).map((n) => n.replace(/[.]/g, "\\.")).join("|");
const reviewed = existsSync(`${here}/openings.json`) ? JSON.parse(readFileSync(`${here}/openings.json`, "utf8")) : {};

const books = {
  earnest: {
    text: "pg844", ranges: [[78, 3914]], epub: true, round: false,
    names: ["ALGERNON", "LANE", "JACK", "LADY BRACKNELL", "GWENDOLEN", "MISS PRISM", "CECILY", "CHASUBLE", "MERRIMAN"],
    groups: ["GWENDOLEN and CECILY", "JACK and ALGERNON"],
    label: (n, g) => new RegExp(`^(?:(?:${n})\\.(?=\\s|$)|(?:${g})(?= \\[))`),
  },
  pygmalion: {
    text: "pg3825", ranges: [[189, 3928]], epub: true, round: false,
    names: ["HIGGINS", "LIZA", "PICKERING", "DOOLITTLE", "FREDDY", "CLARA", "MRS. PEARCE", "MRS. HIGGINS", "MRS. EYNSFORD HILL",
      "MISS EYNSFORD HILL", "Miss EYNSFORD HILL", "Mrs. PEARCE", "THE FLOWER GIRL", "THE NOTE TAKER", "THE MOTHER", "THE DAUGHTER",
      "THE PARLOR-MAID", "THE GENTLEMAN", "THE BYSTANDER", "A BYSTANDER", "THE SARCASTIC BYSTANDER", "A SARCASTIC BYSTANDER",
      "THE SARCASTIC ONE", "THE JAPANESE LADY"],
    groups: ["THE GENTLEMEN", "THE BYSTANDERS GENERALLY", "SEVERAL BYSTANDERS"],
    label: (n, g) => new RegExp(`^(?:${n}|${g})(?:\\.(?=\\s|$)|(?= \\[)|(?=\\s+\\{))`),
  },
  anthony: {
    text: "pg18281", ranges: [[355, 8139]], epub: "lines", round: false,
    names: ["THE COURT", "MR. VAN VOORHIS", "MR. CROWLEY", "JUDGE HUNT", "JUDGE SELDEN", "MISS ANTHONY", "THE CLERK", "A JUROR", "THE FOREMAN", "THE WITNESS"],
    groups: [], unnamed: ["Q", "A"],
    label: (n, _, u) => new RegExp(`^(?:(?:${n})(?::|--)|(?:${u})\\.(?=\\s))`),
  },
  savannah: {
    text: "pg36306", ranges: [[700, 20651]], epub: false, round: false,
    names: ["Mr. Evarts", "The Court", "Judge Nelson", "Mr. Brady", "Mr. Larocque", "Mr. Smith", "The District Attorney", "Mr. Lord",
      "Mr. Sullivan", "Judge Shipman", "Foreman", "Mr. Daniel Lord", "District Attorney Smith", "Juror", "Mr. Blatchford", "The Foreman"],
    groups: [], unnamed: ["Q", "A"],
    label: (n, _, u) => new RegExp(`^(?:_(?:${n})(?:_:|:_)|_(?:${u})\\._)`),
  },
  "moby-dick-40": {
    text: "pg2701", ranges: [[7066, 7273]], epub: true, round: true,
    names: ["1ST NANTUCKET SAILOR", "2ND NANTUCKET SAILOR", "3D NANTUCKET SAILOR", "4TH NANTUCKET SAILOR", "5TH NANTUCKET SAILOR",
      "MATE’S VOICE FROM THE QUARTER-DECK", "DUTCH SAILOR", "FRENCH SAILOR", "PIP", "ICELAND SAILOR", "MALTESE SAILOR", "SICILIAN SAILOR",
      "LONG-ISLAND SAILOR", "AZORE SAILOR", "CHINA SAILOR", "TASHTEGO", "OLD MANX SAILOR", "LASCAR SAILOR", "TAHITAN SAILOR",
      "PORTUGUESE SAILOR", "DANISH SAILOR", "ENGLISH SAILOR", "DAGGOO", "SPANISH SAILOR", "ST. JAGO’S SAILOR", "BELFAST SAILOR"],
    groups: ["ALL"],
    label: (n, g) => new RegExp(`^(?:${n}|${g})(?:\\.(?=\\s)|(?= \\())`),
  },
  "paradise-debutante": {
    text: "pg805", ranges: [[6650, 8111]], epub: true, round: true,
    names: ["ROSALIND", "AMORY", "CECELIA", "MRS. CONNAGE", "ALEC", "GILLESPIE", "RYDER"],
    groups: [], unnamed: ["SHE", "HE"],
    label: (n, _, u) => new RegExp(`^(?:${n}|${u}):(?=\\s|$)`),
  },
};

// Who really asks (Q.) and answers (A.) in the Anthony trial, by the line where it changes. For #676.
const examinations = [
  [411, "Mr. Crowley", "Beverly W. Jones"], [498, "Judge Selden", "Beverly W. Jones"], [589, "Mr. Crowley", "Beverly W. Jones"],
  [744, "Mr. Crowley", "John E. Pound"], [817, "Mr. Van Voorhis", "John E. Pound"],
  [3622, "Mr. Crowley", "William F. Morrison"],
  [3723, "Mr. Crowley", "Sylvester Lewis"], [3797, "Mr. Van Voorhis", "Sylvester Lewis"], [3812, "Mr. Crowley", "Sylvester Lewis"], [3902, "Mr. Van Voorhis", "Sylvester Lewis"],
  [4135, "Mr. Crowley", "William F. Morrison"], [4269, "The Court", "William F. Morrison"], [4281, "Mr. Crowley", "William F. Morrison"], [4304, "Mr. Van Voorhis", "William F. Morrison"],
  [4331, "Mr. Crowley", "Margaret Leyden"], [4371, "Mr. Van Voorhis", "Margaret Leyden"], [4423, "Mr. Crowley", "Margaret Leyden"], [4451, "Mr. Van Voorhis", "Margaret Leyden"],
  [4464, "Mr. Van Voorhis", "Beverly W. Jones"], [4665, "Mr. Crowley", "Beverly W. Jones"], [4672, "Mr. Van Voorhis", "Beverly W. Jones"], [4708, "Mr. Crowley", "Beverly W. Jones"],
  [4724, "Mr. Van Voorhis", "Beverly W. Jones"], [4731, "Mr. Crowley", "Beverly W. Jones"], [4755, "The Court", "Beverly W. Jones"], [4770, "Mr. Crowley", "Beverly W. Jones"],
  [4793, "Mr. Van Voorhis", "Edwin T. Marsh"], [4838, "Mr. Van Voorhis", "William C. Storrs"],
  [4875, "Mr. Van Voorhis", "Miss Anthony"], [4919, "The Court", "Miss Anthony"],
];

const small = new Set(["the", "from", "and", "of"]);
// ALGERNON. -> Algernon. Compare speakers without regard to case; only the words matter.
const speakerOf = (label) => label.replace(/_/g, "").replace(/(?:[.:]|--|—)$/, "").toLowerCase()
  .replace(/[a-z’']+/g, (w, i) => (i && small.has(w) ? w : w[0].toUpperCase() + w.slice(1))).replace(/(\d)(St|Nd|D|Th)\b/g, (_, d, s) => d + s.toLowerCase());

function bracket(s, at) {
  const close = { "[": "]", "(": ")" }[s[at]];
  if (!close) return null;
  let depth = 0;
  for (let i = at; i < s.length; i++) {
    if (s[i] === s[at]) depth++;
    else if (s[i] === close && --depth === 0) return s.slice(at, i + 1);
  }
  return null;
}

export function parse(raw, book, n, g, u) {
  const m = raw.match(book.label(n, g, u));
  if (!m) return { kind: "other", text: squash(raw) };
  let rest = squash(raw.slice(m[0].length));
  let label = squash(m[0]);
  const bare = label.replace(/(?:[.:]|--|—)$/, "");
  const r = { kind: "speech", label, speaker: speakerOf(label) };
  if ((book.unnamed ?? []).includes(bare)) { r.speaker = null; r.why = "not a name"; }
  if (book.groups.includes(bare)) { r.speaker = null; r.why = "group"; }
  const opening = bracket(rest, 0);
  if (opening) {
    r.opening = opening;
    r.openingKind = reviewed[opening] ?? null;
    rest = rest.slice(opening.length).replace(/^[.,]\s+/, "").trim();
  }
  r.spoken = rest;
  const later = [];
  for (let i = 0; i < rest.length; i++) {
    if (rest[i] !== "[" && !(book.round && rest[i] === "(")) continue;
    const b = bracket(rest, i);
    if (!b) { r.unclosed = true; break; }
    later.push(b); i += b.length - 1;
  }
  if (later.length) r.later = later;
  if ((book.unnamed ?? []).includes("Q") && /[?.] A\. /.test(rest)) r.twoSpeakers = true;
  return r;
}

const canon = (s) => s?.replace(/[“”]/g, '"').replace(/[‘’]/g, "'").replace(/—/g, "--").replace(/\s+/g, " ").replace(/ ([,.;:!?])/g, "$1").trim();
const key = (r) => canon(r.kind === "speech" ? [r.label.toUpperCase(), r.opening ?? "", r.spoken].join(" | ") : r.text);

if (import.meta.main) for (const [id, book] of Object.entries(books)) {
  const [n, g, u] = [alt(book.names), alt(book.groups), alt(book.unnamed ?? [])];
  const records = [];
  for (const [from, to] of book.ranges)
    for (const b of blocks(`${here}/texts/${book.text}.txt`, from, to)) {
      // A new label on a later line of the same block starts a new speech; other lines are wrapping.
      const parts = [];
      b.lines.forEach((l, i) => { if (!i || book.label(n, g, u).test(l)) parts.push({ line: b.line + i, raw: l }); else parts.at(-1).raw += ` ${l}`; });
      if (parts.length > 1) console.log(`  ${id}: block at line ${b.line} holds ${parts.length} speeches`);
      for (const p of parts) records.push({ line: p.line, ...parse(p.raw, book, n, g, u) });
    }
  for (const r of records) {
    // Braces in Pygmalion's one three-speaker block spell "exclaiming simultaneously", split over its lines.
    if (id === "pygmalion" && r.spoken?.startsWith("{")) r.spoken = r.spoken.replace(/^\{\S+\s+/, "");
    if (id === "pygmalion" && r.line >= 1746 && r.line <= 1748 || id === "pygmalion" && r.line >= 2514 && r.line <= 2528) r.simultaneous = true;
    // "The Court:" alone on its line says who asks the next questions, as "By the Court:" does.
    if (id === "savannah" && r.line === 4803) { for (const k in r) if (k !== "line") delete r[k]; r.kind = "other"; r.text = "The Court:"; }
    // "By Mr. Evarts: Is not the hospital...?" names the questioner and asks. No settled rule covers it, so nothing scores it.
    if (id === "savannah" && /^By .{4,14}: \S/.test(r.text ?? "")) r.debatable = true;
    if (id === "anthony" && r.why) {
      const [, asks, answers] = examinations.findLast(([line]) => line <= r.line);
      r.is = r.opening?.startsWith("(By the Court") ? "The Court" : r.label === "Q." ? asks : answers;
    }
  }
  writeFileSync(`${here}/expected/${id}.jsonl`, records.map((r) => JSON.stringify(r)).join("\n") + "\n");
  const speech = records.filter((r) => r.kind === "speech");
  console.log(`${id}: ${speech.length} speeches (${speech.filter((r) => r.speaker).length} named), ${records.length - speech.length} other, ${speech.filter((r) => r.opening).length} opening directions (${speech.filter((r) => r.opening && !r.openingKind).length} not reviewed), ${speech.reduce((a, r) => a + (r.later?.length ?? 0), 0)} later`);
  for (const r of speech) if (!r.spoken || r.unclosed) console.log(`  odd: ${JSON.stringify(r).slice(0, 220)}`);

  if (book.epub === true) {
    const dump = readFileSync(`${here}/out/scripts/${book.text}.epub.dump`, "utf8").split(/^P$/m).slice(1)
      .map((p) => p.split("\n").filter((l) => l.startsWith("\t")).map((l) => l.split("\t")[3]).join(""));
    const epub = dump.map((t) => parse(t, book, n, g, u)).filter((r) => r.kind === "speech").map(key);
    const mine = speech.map(key);
    const inEpub = new Set(epub), inMine = new Set(mine);
    const a = mine.filter((k) => !inEpub.has(k)), b = epub.filter((k) => !inMine.has(k));
    const same = mine.filter((k) => inEpub.has(k)), order = epub.filter((k) => inMine.has(k));
    console.log(`  EPUB: ${epub.length} speeches, ${a.length} only in the text, ${b.length} only in the EPUB, order ${same.join("\n") === order.join("\n") ? "same" : "DIFFERENT"}`);
    if (process.argv.includes("--review")) { a.slice(0, 40).forEach((k) => console.log("    text:", k.slice(0, 230))); b.slice(0, 40).forEach((k) => console.log("    epub:", k.slice(0, 230))); }
  }
}
