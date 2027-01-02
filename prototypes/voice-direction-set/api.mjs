// PROTOTYPE, throwaway (#733). Shared helpers: the app's API, and the scenes' place in each book.
export const HOST = process.env.R2M_HOST ?? 'http://localhost:5050';
export async function api(path, body, method) {
  const r = await fetch(HOST + path, { method: method ?? (body === undefined ? 'GET' : 'POST'), ...(body !== undefined && { headers: { 'content-type': 'application/json' }, body: JSON.stringify(body) }) });
  const t = await r.text(); if (!r.ok) throw new Error(`${r.status} ${path} ${t.slice(0, 400)}`);
  return t ? JSON.parse(t) : null;
}
export const command = (book, c) => api(`/api/projects/${book}/commands`, c);
/** Every chapter of a book, in order: { id, title }. */
export async function chapters(book) {
  const out = [], walk = async (level, id) => { const kids = await api(`/api/projects/${book}/nodes/${level}/${id}/children`);
    for (const k of kids.parts ?? kids.chapters ?? []) kids.chapters?.length ? out.push(k) : await walk('Part', k.id); };
  const o = await api(`/api/projects/${book}/book`);
  for (const v of o.volumes) await walk('Volume', v.id);
  return out;
}
export const paragraphs = async (book, ch) => (await api(`/api/projects/${book}/nodes/Chapter/${ch}/children`)).paragraphs;
