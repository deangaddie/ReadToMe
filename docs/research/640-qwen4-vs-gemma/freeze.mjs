// Builds <root>/frozen: the seed import plus rosters.json's starting cast (--full: frozen-full, plus full-cast-extra.json). Every run copies it.
import fs from 'node:fs'; import path from 'node:path'; import crypto from 'node:crypto';
import { DatabaseSync } from 'node:sqlite';
import { ROOT, BOOKS } from './survey.mjs';
const rosters = JSON.parse(fs.readFileSync(new URL('./rosters.json', import.meta.url)));
const full = process.argv.includes('--full'), extra = JSON.parse(fs.readFileSync(new URL('./full-cast-extra.json', import.meta.url)));
const out = `${ROOT}/${full ? 'frozen-full' : 'frozen'}`; fs.rmSync(out, { recursive: true, force: true }); fs.mkdirSync(out, { recursive: true });
const vac = (a, b) => { const d = new DatabaseSync(a, { readOnly: true }); d.exec(`VACUUM INTO '${b}'`); d.close(); };
vac(`${ROOT}/seed/app.db`, `${out}/app.db`);
for (const b of BOOKS) {
  fs.mkdirSync(`${out}/${b}`);
  for (const f of fs.readdirSync(`${ROOT}/seed/${b}`)) if (/\.(epub|jpg)$/.test(f)) fs.copyFileSync(`${ROOT}/seed/${b}/${f}`, `${out}/${b}/${f}`);
  vac(`${ROOT}/seed/${b}/project.db`, `${out}/${b}/project.db`);
  const d = new DatabaseSync(`${out}/${b}/project.db`);
  const uid = () => crypto.randomUUID().toUpperCase();
  for (const [name, ...aliases] of [...rosters[b], ...(full ? (extra[b] ?? []).map(n => [n]) : [])]) {
    const id = uid(); d.prepare('insert into Characters (Id, Name, IsNarrator) values (?, ?, 0)').run(id, name);
    for (const a of aliases) d.prepare('insert into CharacterAliases (Id, CharacterId, Name) values (?, ?, ?)').run(uid(), id, a);
  }
  d.close(); console.log(b, rosters[b].length + (full ? (extra[b] ?? []).length : 0), 'characters');
}
