// Blank-line-separated blocks of a Gutenberg text file, with their line numbers.
import { readFileSync } from "node:fs";
export function blocks(file, from = 1, to = Infinity) {
  const out = []; let cur = null;
  readFileSync(file, "utf8").replace(/\r/g, "").split("\n").forEach((line, i) => {
    const n = i + 1;
    if (n < from || n > to || !line.trim()) { cur = null; return; }
    if (!cur) out.push((cur = { line: n, lines: [] }));
    cur.lines.push(line.trim());
  });
  return out;
}
export const squash = (s) => s.replace(/_/g, "").replace(/\s+/g, " ").trim();
