// Throwaway (#676): who speaks each Q. / A. (and HE: / SHE:) line, asked line by line or once per block.
//   bun labels.mjs <anthony|savannah|ferry|paradise> <line|block> [--model gemma-12b|qwen-28b] [--roster full|import] [--open] [--nolabel] [--limit N] [--repeat a]
// A block is a run of labelled lines with no other paragraph between them. Needs llama on :8080.
//   line  = the app's Chapter prompt, with the printed label left in front of the text
//   block = one call per block: who is Q, who is A
//   full  = the app's Full batch prompt (4 paragraphs a call, 6 before and 4 after), with the label left in front; meant for qwen-28b
//   --open = the block answer may be a name that is not on the roster
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
const here = import.meta.dir, argv = process.argv.slice(2);
const opt = (n, d) => { const i = argv.indexOf("--" + n); return i < 0 ? d : argv[i + 1]; };
const has = (n) => argv.includes("--" + n);
const [book, mode] = argv, model = opt("model", "gemma-12b"), rosterKind = opt("roster", "full"), limit = +opt("limit", 1e9);

const S = "Mr. Smith", L = "Mr. Larocque", B = "Mr. Brady", C = "The Court";
// Savannah, block by block: [questioner, answerer], read off the lines around each block. null = the text does not say, not scored.
export const savannah = [[S,"Edward Werner"],[L,"Edward Werner"],[null,"William H. Marshall"],[L,"William H. Marshall"],[S,"William Powell"],[L,"William Powell"],[L,"William Powell"],[L,"William Powell"],[null,"William Powell"],[L,"James Cassidy"],
[S,"James Cassidy"],[S,"Joel W. Poor"],[L,"Joel W. Poor"],[S,"Thomas Dugan"],[S,"Thomas Dugan"],[L,"Thomas Dugan"],[null,"Thomas Dugan"],[L,"Thomas Dugan"],[null,"John Fife"],[L,"John Fife"],
[S,"Thomas Costello"],[L,"Thomas Costello"],[S,"Tuganhold Kron"],[L,"Tuganhold Kron"],[C,"Tuganhold Kron"],[S,"Tuganhold Kron"],[L,"Tuganhold Kron"],[S,"Matthew P. Bogart"],[L,"Matthew P. Bogart"],[S,"George Moeller"],
[L,"George Moeller"],[S,"Robert Taylor"],[L,"Robert Taylor"],[S,"Daniel Bixby"],[L,"Daniel Bixby"],[S,"Ira L. Cady"],[L,"Ira L. Cady"],[null,"Ira L. Cady"],[S,"Samuel Mudget"],[L,"Samuel Mudget"],
[null,"George H. Hansell"],[L,"George H. Hansell"],...Array(9).fill([S,"Albert G. Ferris"]),[L,"Albert G. Ferris"],[S,"William Habeson"],[S,"William Habeson"],[S,"George Thomas"],[S,"George H. Cables"],[S,"Thies N. Meyer"],[L,"Thies N. Meyer"],[S,"Horace W. Bridges"],[L,"Horace W. Bridges"],
[L,"Horace W. Bridges"],[L,"Horace W. Bridges"],...Array(8).fill([S,"Silas H. Stringham"]),[C,"Silas H. Stringham"],[S,"Silas H. Stringham"],["A Juror","Silas H. Stringham"],[C,"Silas H. Stringham"],[B,"Silas H. Stringham"],[null,"Silas H. Stringham"],[null,"Silas H. Stringham"],[C,"Silas H. Stringham"],[B,"Silas H. Stringham"],[null,"Silas H. Stringham"],
[S,"David C. Constable"],[S,"David C. Constable"],[S,"David C. Constable"],[B,"David C. Constable"],[null,"David C. Constable"],[S,"Daniel T. Tompkins"],[S,"J. Buchanan Henry"],[S,"J. Buchanan Henry"],[null,"J. Buchanan Henry"],[S,"Ethan Allen"],[S,"Ethan Allen"],["Mr. Sullivan","Daniel T. Tompkins"],["Mr. Sullivan","Daniel T. Tompkins"]];

const FILES = { anthony: ["anthony", "An Account of the Trial of Susan B. Anthony", "Anonymous"], savannah: ["savannah", "Trial of the Officers and Crew of the Privateer Savannah", "A. F. Warburton"],
  local: ["", "Local sample", "Unknown"], ferry: ["the-ferry-inquiry", "The Ferry Inquiry", "Test"], paradise: ["paradise-debutante", "This Side of Paradise", "F. Scott Fitzgerald"] };
// Gives the line-by-line prompt the same transcript advice the block prompt has.
const HINTS = `- Lines marked "Q." or "A." are a transcript: Q. is whoever is asking at this point, A. is whoever is being asked. Use the lines before them: who was called or sworn, "Examined by X", "Cross-examined by X", "By X:". The latest of these wins. An objection, a ruling or a stage direction does not change who is speaking.\n`;
const isLabel = (l) => l && /^(?:[QA][.:]|HE:|SHE:)$/.test(l.replace(/_/g, ""));

export function load(book) {
  const rows = readFileSync(book === "local" ? process.env.LOCAL_ROWS : `${here}/expected/${FILES[book][0]}.jsonl`, "utf8").trim().split("\n").map(JSON.parse);
  const blocks = []; let cur = null;
  const paras = rows.map((r, k) => {
    const text = [r.opening && (r.opening.match(/^[[(]/) ? r.opening : `(${r.opening})`), r.kind === "speech" ? r.spoken : r.text ?? r.spoken].filter(Boolean).join(" ").replace(/_/g, "");
    const p = { k, text, name: null, label: null, truth: undefined };
    if (r.kind === "speech" && isLabel(r.label)) {
      p.label = r.label.replace(/[_.:]/g, "");
      if (!cur) blocks.push(cur = { n: blocks.length, from: k, lines: [] });
      cur.lines.push(p); cur.to = k; p.block = cur;
      p.truth = r.is ?? { HE: "Amory", SHE: "Rosalind" }[p.label];
    } else { cur = null; if (r.kind === "speech") p.name = r.speaker ? title(r.speaker) : null; else if (r.label) p.text = `${r.label} ${p.text}`; }
    return p;
  });
  if (book === "savannah") {
    if (blocks.length !== savannah.length) throw new Error(`${blocks.length} blocks, ${savannah.length} answers`);
    for (const b of blocks) for (const p of b.lines) p.truth = savannah[b.n][p.label === "Q" ? 0 : 1] ?? undefined;
  }
  return { paras, blocks };
}
const title = (s) => s === s.toUpperCase() ? s.toLowerCase().replace(/(^|[\s.'-])\p{L}/gu, (m) => m.toUpperCase()) : s;
export const same = (a, b) => { const n = (s) => s.toLowerCase().replace(/voorhees/g, "voorhis").replace(/[^\p{L} ]/gu, "").trim(); a = n(a); b = n(b); return a === b || (a.split(" ").at(-1) === b.split(" ").at(-1)); };

if (import.meta.main) {
  const { paras, blocks } = load(book);
  const named = [...new Set(paras.map((p) => p.name).filter(Boolean))];
  const roster = [...new Set(rosterKind === "import" ? named : [...named, ...paras.map((p) => p.truth).filter(Boolean)])].sort();
  if (rosterKind === "full" && book === "ferry") roster.push("A. J. Finch"); // a decoy the text names
  if (rosterKind === "full" && process.env.DECOYS) roster.push(...process.env.DECOYS.split("|"));
  const lit = (s) => JSON.stringify(s), nameRule = `name ::= ${[...roster, "Unknown"].map(lit).join(" | ")}${has("open") ? ' | [A-Z] [A-Za-z.\' -]{1,40}' : ""}\n`;
  const [, bt, author] = FILES[book];
  const common = `Choices (the whole book's cast, NOT a list of who is present):\n${roster.map((r) => `- ${r}\n`).join("")}Unknown: not identified — the visible text has not yet named or uniquely described the speaker`;
  const lineSystem = readFileSync(`${here}/../../src/Read2Me.Services/Characters/ChapterPass/ChapterPassPrompt.cs`, "utf8").replace(/\r/g, "").match(/return \$"""\n([\s\S]*?)\n\s*""";?\.?/)?.[1]
    ?? readFileSync(`${here}/../../src/Read2Me.Services/Characters/ChapterPass/ChapterPassPrompt.cs`, "utf8").replace(/\r/g, "").match(/return \$"""\n([\s\S]*?)\n\s*"""/)[1];
  const system = mode === "line"
    ? lineSystem.replace(/^ {16}/gm, "").replace("{bookTitle}", bt).replace("{author}", author).replace('{"{"}', "{").replace('{"}"}', "}").replace("Rules:\n", has("hints") ? "Rules:\n" + HINTS : "Rules:\n").replace("{choices}", roster.map((r) => `- ${r}\n`).join(""))
    : `You identify who speaks in a transcript or script inside the book "${bt}" by ${author}.

Some lines carry a label that is not a name, such as "Q." and "A." (question and answer) or "HE:" and "SHE:". In a run of such lines with nothing between them, each label stands for one person. The same label may stand for someone else in another run. Lines already worked out show the speaker as {Name}.

${common}

Rules:
- Use the lines before the run: who was called or sworn, "Examined by X", "Cross-examined by X", "By X:". The latest of these wins. When nothing has changed since the previous run, the same people go on speaking.
- An objection, a ruling or a stage direction between two runs does not change who is speaking.
- Also use who is addressed by name inside the run (the other person, not the speaker).
- ${has("open") ? "If the person is not in the choices but the text names them, answer with the name as the text gives it." : "Answer only with a name exactly as listed, or Unknown."}
- Never pick a name by elimination or plausibility. A wrong name is worse than Unknown.`;
  if (/\{choices\}|\{bookTitle\}/.test(system) || system.length < 500) throw new Error("prompt not rendered");

  if (has("show")) console.log(system);
  let promptTokens = 0, calls = 0; const answers = [];
  async function ask(user, grammar, max) {
    calls++;
    const r = await fetch("http://localhost:8080/v1/chat/completions", { method: "POST", signal: AbortSignal.timeout(300000), body: JSON.stringify({ model, temperature: 0, max_tokens: max, grammar, chat_template_kwargs: { enable_thinking: false }, messages: [{ role: "system", content: system }, { role: "user", content: user }] }) });
    if (!r.ok) throw new Error(await r.text());
    const j = await r.json(); promptTokens += j.timings?.prompt_n ?? 0;
    return j.choices[0].message.content;
  }
  const cs = readFileSync(`${here}/../../src/Read2Me.Services/Llm/PromptTemplates.cs`, "utf8").replace(/\r/g, "");
  const example = '[ { "index": 0, "reasoning": "brief note on the attribution tag(s) you found, or that there are none", "items": [ { "index": 0, "speaker": "Alice", "voice_instructions": "warm" }, { "index": 2, "speaker": "unknown", "voice_instructions": "" } ] } ]';
  const FULL = cs.match(/DefaultBatchCharacterPrompt =\s*"""\n([\s\S]*?)\n\s*""";/)[1].replace(/^ {8}/gm, "").replace("{{book_title}}", bt).replace("{{book_author}}", author)
    .replace("{{response_format}}", example).replace("{{narrator_identity}}", "").replace("{{known_characters}}", JSON.stringify([...roster, "Narrator"].map((name) => ({ name, aliases: [] }))));
  const schema = JSON.parse(readFileSync(`${here}/../../src/Read2Me.Services/Llm/ItemAttributionResult.cs`, "utf8").match(/class ItemBatchAttributionSchema[\s\S]*?JsonSchema = """([\s\S]*?)"""/)[1]);
  async function askFull(user) {
    calls++;
    const r = await fetch("http://localhost:8080/v1/chat/completions", { method: "POST", signal: AbortSignal.timeout(300000), body: JSON.stringify({ model, temperature: 0.7, top_p: 0.8, presence_penalty: 1.5, max_tokens: 8192, seed: 1, chat_template_kwargs: { enable_thinking: false }, response_format: { type: "json_schema", json_schema: { name: "a", schema } }, messages: [{ role: "user", content: user }] }) });
    if (!r.ok) throw new Error(await r.text());
    const j = await r.json(); promptTokens += j.timings?.prompt_n ?? 0;
    return j.choices[0].message.content;
  }
  const render = (p) => `[${p.k}] ${p.name || p.label ? `${p.name ? `{${p.name}} ` : ""}${mode === "line" ? `⟦${p.k}.0⟧` : ""}` : ""}${p.label && !has("nolabel") ? `${p.label}. ` : ""}${p.text}`;
  let trim = 0;
  const passage = (last, reserve, at, from) => {
    if (has("blind")) return "Passage:\n" + paras.slice(from, Math.min(last, blocks.find((b) => b.from === from).to) + 1).map(render).join("\n") + "\n\n"; // same budget and halving as ChapterPassBudget
    for (;;) { const t = "Passage:\n" + paras.slice(trim, last + 1).map(render).join("\n") + "\n\n"; if (system.length + t.length + reserve <= 40000 || at <= trim) return t; trim += Math.floor((at - trim + 1) / 2); }
  };
  if (model !== "gemma-12b") await ask("hi", undefined, 1), calls = 0, promptTokens = 0; // load it before the clock starts
  const t0 = performance.now(), chosen = blocks.slice(0, limit);
  for (const b of chosen) {
    if (mode === "full") for (let i = 0; i < b.lines.length; i += 4) {
      const chunk = b.lines.slice(i, i + 4), first = chunk[0].k, last = chunk.at(-1).k;
      // The app never shows an unanswered paragraph as context on this path.
      const ctx = (ps) => ps.filter((q) => !q.label || q.name).map((q) => ({ segments: [{ text: (q.label ? q.label + ". " : "") + q.text, type: q.label || q.name ? "dialog" : "narration", speaker: q.name ?? "Narrator" }] }));
      const json = { paragraphs: [...ctx(paras.slice(Math.max(0, first - 6), first)), ...chunk.map((q, index) => ({ index, items: [{ index: 0, type: "dialog", text: q.label + ". " + q.text }] })), ...ctx(paras.slice(last + 1, last + 5))] };
      const prompt = FULL.replace("{{context_json}}", () => JSON.stringify(json, null, 1));
      let raw = "";
      try { raw = await askFull(prompt); for (const e of JSON.parse(raw)) { const q = chunk[e.index]; if (q) q.got = e.items[0]?.speaker ?? "Unknown"; } } catch (e) { console.log("   unparsed:", String(e).slice(0, 80)); }
      for (const q of chunk) { if (!q.got || /^(unknown|narrator)$/i.test(q.got)) q.got = "Unknown"; else q.name = q.got; }
    } else if (mode === "line") for (const p of b.lines) {
      const raw = await ask(passage(Math.min(p.k + 4, paras.length - 1), 100, p.k, b.from) + `Who speaks ⟦${p.k}.0⟧, and how is it delivered? Answer as Name | delivery.`, `root ::= name " |" voice\n${nameRule}voice ::= ( " " [^\\n|]{1,40} )?`, 48);
      const n = raw.split(" |")[0].trim(); p.got = n; if (n !== "Unknown") p.name = n;
    } else {
      const labels = [...new Set(b.lines.map((p) => p.label))];
      const raw = await ask(passage(Math.min(b.to, b.from + 11), 300, b.from, b.from) + `In the run of lines from [${b.from}] to [${b.to}], who is ${labels.map((l) => `"${l}."`).join(" and who is ")}? Answer one line per label, as Label = Name.`,
        `root ::= ${labels.map((l) => `${lit(l + " = ")} name`).join(' "\\n" ')}\n${nameRule}`, 60);
      const got = Object.fromEntries(raw.split("\n").map((l) => l.split(" = ").map((s) => s.trim())));
      for (const p of b.lines) { p.got = got[p.label] ?? "Unknown"; if (p.got !== "Unknown") p.name = p.got; }
    }
    answers.push({ block: b.n, from: b.from, lines: b.lines.length, got: [...new Set(b.lines.map((p) => `${p.label}=${p.got}`))].join(" "), want: [...new Set(b.lines.map((p) => `${p.label}=${p.truth ?? "-"}`))].join(" ") });
  }
  const secs = (performance.now() - t0) / 1000, all = chosen.flatMap((b) => b.lines), scored = all.filter((p) => p.truth);
  const right = scored.filter((p) => p.got !== "Unknown" && same(p.got, p.truth)).length, unknown = scored.filter((p) => p.got === "Unknown").length;
  const wrongBlocks = answers.filter((a) => chosen[a.block].lines.some((p) => p.truth && p.got !== "Unknown" && !same(p.got, p.truth)));
  const tag = [book, mode, model, rosterKind, has("open") && "open", has("nolabel") && "nolabel", has("hints") && "hints", has("blind") && "blind", has("limit") && limit].filter(Boolean).join("_");
  mkdirSync(`${here}/out/labels`, { recursive: true });
  writeFileSync(`${here}/out/labels/${tag}.json`, JSON.stringify({ tag, answers, lines: all.map((p) => [p.k, p.label, p.got, p.truth]) }, null, 1));
  console.log(`${tag}: ${scored.length} scored, right ${right}, wrong ${scored.length - right - unknown}, unknown ${unknown}, not scored ${all.length - scored.length}, calls ${calls}, ${secs.toFixed(0)} s, ${promptTokens} prompt tokens`);
  for (const a of wrongBlocks.slice(0, 14)) console.log(`   wrong in block ${a.block} @${a.from} (${a.lines}): got ${a.got} | want ${a.want}`);
}
