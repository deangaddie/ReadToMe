// Throwaway (#676): replays saved block answers and turns a name into Unknown when no word of it stands in the text the model was shown.
import { readdirSync, readFileSync } from "node:fs";
import { load, same } from "./labels.mjs";
const plain = (s) => s.toLowerCase().replace(/voorhees/g, "voorhis").replace(/[^\p{L}]+/gu, " ");
for (const f of readdirSync("out/labels").filter((f) => f.includes("_block_") && (process.env.LOCAL_ROWS || !f.startsWith("local")))) {
  const { answers, lines } = JSON.parse(readFileSync("out/labels/" + f, "utf8")), { paras, blocks } = load(f.split("_")[0]);
  const got = new Map(lines.map(([k, , g]) => [k, g])), n = { right: 0, wrong: 0, unknown: 0 }, m = { right: 0, wrong: 0, unknown: 0 };
  for (const a of answers) {
    const b = blocks[a.block], from = f.includes("blind") ? b.from : 0, to = Math.min(b.to, b.from + 11);
    let seen = paras.slice(from, to + 1).map((p) => `${p.name ?? ""} ${p.k < b.from && p.label ? got.get(p.k) ?? "" : ""} ${p.text}`).join(" ");
    seen = ` ${plain(seen.slice(-38000))} `;
    for (const p of b.lines) { if (!p.truth) continue; const g = got.get(p.k), k = g === "Unknown" ? "unknown" : same(g, p.truth) ? "right" : "wrong"; n[k]++;
      m[k !== "unknown" && !seen.includes(` ${plain(g).trim().split(" ").at(-1)} `) ? "unknown" : k]++; }
  }
  const s = (x) => `right ${x.right} wrong ${x.wrong} unknown ${x.unknown}`;
  console.log(`${f.replace(".json", "")}: ${s(n)}  ->  with the check: ${s(m)}`);
}
