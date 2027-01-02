// PROTOTYPE, throwaway (#733). bun page.mjs <title> <clips.json>... — writes out/listen.html, a blind page (after #684's).
// Each clips.json row needs id, form, file (beside it), text, speaker, cue. Clips of one line are shuffled; the form and the cue are never shown.
import { readFileSync, writeFileSync } from 'fs'; import { dirname, relative, resolve } from 'path';
const OUT = import.meta.dir + '/out/', [title, ...files] = process.argv.slice(2), labels = {};
for (const s of JSON.parse(readFileSync(import.meta.dir + '/set.json', 'utf8'))) for (const l of s.lines) labels[`${s.id}-${l.p}-${l.i}`] = { scene: s.name, before: s.paragraphs.filter(r => r.p < l.p).slice(-3).map(r => r.items.map(i => i.text).join('').trim()) };
const clips = files.flatMap(f => JSON.parse(readFileSync(f, 'utf8')).map(c => ({ ...c, src: relative(OUT, resolve(dirname(f), c.file)).replaceAll('\\', '/') })));
let s = 733; const rnd = () => (s = (s * 1103515245 + 12345) % 2147483648) / 2147483648, shuffle = a => { for (let i = a.length - 1; i > 0; i--) { const j = Math.floor(rnd() * (i + 1)); [a[i], a[j]] = [a[j], a[i]]; } return a; };
const groups = [], key = {}; for (const c of clips) { let g = groups.find(g => g.id === c.id); if (!g) groups.push(g = { id: c.id, ...labels[c.id], speaker: c.speaker, text: c.text, files: [] }); g.files.push(c); }
groups.forEach((g, gi) => g.files = shuffle(g.files).map((c, i) => { const k = `g${gi}c${i}`; key[k] = { id: c.id, form: c.form, seed: c.seed, file: c.src }; return [k, c.src]; }));
writeFileSync(OUT + 'key.json', JSON.stringify(key, null, 1));
const store = 'r733' + title.replace(/\W/g, '');
writeFileSync(OUT + 'listen.html', `<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>${title}</title>
<style>:root{color-scheme:light dark}body{font:16px/1.5 system-ui;max-width:860px;margin:0 auto;padding:16px 16px 90px}section{border-top:1px solid #8886;padding:14px 0}h2{margin:.2em 0;font-size:1.1em}.before{opacity:.7;font-size:.9em}.clip{display:flex;flex-wrap:wrap;gap:8px 18px;align-items:center;padding:8px 0}audio{height:34px;width:240px}fieldset{border:0;padding:0;margin:0}legend{font-size:.8em;opacity:.75}label{margin-right:10px;white-space:nowrap}footer{position:fixed;bottom:0;left:0;right:0;padding:12px 16px;background:Canvas;border-top:1px solid #8886}button{font:inherit;padding:6px 14px}textarea{width:100%;height:80px}</style>
<h1>${title}</h1><p>Each group is one line of a book, spoken several ways in a random order. Rate each clip on its own. Answers stay in this browser, so you can stop and come back.</p><main></main>
<footer><button id="copy">Copy results</button> <span id="n" role="status"></span><div id="out"></div></footer>
<script>const G=${JSON.stringify(groups).replace(/</g, '\\u003c')};const Q=[['f','Does it fit the scene?',['No','Partly','Yes']],['q','Does it sound natural?',['Yes','Odd','Spoils the line']]];let A={};try{A=JSON.parse(localStorage.${store}||'{}')}catch{}
const total=G.reduce((a,g)=>a+g.files.length*Q.length,0),main=document.querySelector('main'),el=(t,x,c)=>{const e=document.createElement(t);if(x!=null)e.textContent=x;if(c)e.className=c;return e},cnt=()=>{n.textContent=Object.keys(A).length+' of '+total+' answers'};
for(const g of G){const e=el('section');e.append(el('h2',g.scene+': '+g.speaker));for(const b of g.before)e.append(el('p',b,'before'));e.append(el('p',g.text));
g.files.forEach(([k,src],i)=>{const d=el('div',null,'clip');d.append(el('b',i+1));const a=el('audio');a.controls=true;a.preload='none';a.src=src;d.append(a);for(const[q,t,o]of Q){const f=el('fieldset');f.append(el('legend',t));o.forEach((x,v)=>{const l=el('label'),r=el('input');r.type='radio';r.name=k+q;r.value=v;r.checked=A[k+q]===v;l.append(r,' '+x);f.append(l)});d.append(f)}
d.onchange=x=>{A[x.target.name]=+x.target.value;try{localStorage.${store}=JSON.stringify(A)}catch{}cnt()};e.append(d)});main.append(e)}
document.addEventListener('play',e=>document.querySelectorAll('audio').forEach(a=>a!==e.target&&a.pause()),true);cnt();
copy.onclick=async()=>{const t=JSON.stringify(A);out.innerHTML='<textarea readonly></textarea>';out.firstChild.value=t;out.firstChild.select();try{await navigator.clipboard.writeText(t);n.textContent='Copied. Paste it into the chat.'}catch{n.textContent='Copy the text below and paste it into the chat.'}}</script></html>`);
console.log(groups.length, 'lines', clips.length, 'clips');
