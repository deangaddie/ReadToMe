// PROTOTYPE (#678): makes the sample projects the UI prototype shows, on the tool workspace host. Safe to run again.
const HOST = 'http://localhost:5000';
const here = new URL('.', import.meta.url);
const BOOKS = [
  ['Proto Earnest', 'texts/pg844.epub', 'Oscar Wilde', true],
  ['Proto Paradise', 'texts/pg805.epub', 'F. Scott Fitzgerald', true],
  ['Proto Ferry', 'written/the-ferry-inquiry.txt', 'Written for this test', true],
  ['Proto ordinary book', '../../tools/browse/books/the-call-of-the-wild.epub', 'Jack London', true],
  ['Proto not read yet', 'texts/pg844.epub', 'Oscar Wilde', false],
];
const existing = await (await fetch(`${HOST}/api/projects`)).json();
for (const [title, file, author, read] of BOOKS) {
  if (existing.some((p) => p.title === title)) { console.log(`${title}: already there`); continue; }
  const form = new FormData();
  form.set('title', title); form.set('bookTitle', title.replace('Proto ', '')); form.set('author', author);
  form.set('file', new Blob([await Bun.file(new URL(file, here)).arrayBuffer()]), file.split('/').at(-1));
  const r = await fetch(`${HOST}/api/projects`, { method: 'POST', body: form });
  if (!r.ok) throw new Error(`${title}: ${r.status} ${await r.text()}`);
  const { folderName } = await r.json();
  if (read) {
    const i = await fetch(`${HOST}/api/projects/${encodeURIComponent(folderName)}/import`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: '{"reread":false}' });
    if (!i.ok) throw new Error(`${title}: import ${i.status} ${await i.text()}`);
  }
  console.log(`${title}: http://localhost:4300/app/projects/${encodeURIComponent(folderName)}`);
}
