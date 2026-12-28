import { expect, test } from "bun:test";
import { readFileSync } from "node:fs";
import { paragraphs, score } from "./score.mjs";

const read = (f) => readFileSync(`${import.meta.dir}/${f}`, "utf8");
const expected = read("expected/earnest.jsonl").trim().split("\n").map((l) => JSON.parse(l));
const today = paragraphs(read("baseline-scripts/pg844.epub.dump"));
const letters = (s) => s.toLowerCase().replace(/[^a-z]/g, "");

// What a right import of the EPUB would hold: each speech in place of its paragraph, the rest as today.
function rightImport() {
  const speeches = expected.filter((r) => r.kind === "speech"); let next = 0;
  return today.map((p) => {
    const r = speeches[next];
    if (!r || letters(p.map((i) => i.text).join("")) !== letters([r.label, r.opening ?? "", r.spoken].join(""))) return p;
    next++;
    const cue = r.openingKind === "delivery" ? r.opening.slice(1, -1) : undefined;
    return [...(r.opening && !cue ? [{ speaker: "Narrator", text: r.opening }] : []), { speaker: r.speaker ?? "?", text: r.spoken, cue }];
  });
}

test("a right import scores full marks", () => {
  const { n } = score({}, expected, rightImport(), today, false);
  expect(n).toMatchObject({ speeches: 879, found: 879, speaker: 879, whole: 879, "opening kept": 0, "cue wrong": 0, outside: 0 });
});

test("a wrong speaker, a missed speech and a change outside the script each show", () => {
  const now = rightImport();
  const at = now.findIndex((p) => p[0].speaker === "Lane");
  now[at] = [{ ...now[at][0], speaker: "Jack" }];
  const missed = now.findIndex((p) => p[0].speaker === "Cecily");
  now[missed] = today[missed];
  now[2] = [{ speaker: "?", text: now[2][0].text }];
  const { n } = score({}, expected, now, today, false);
  expect(n).toMatchObject({ found: 878, speaker: 877, outside: 1 });
});
