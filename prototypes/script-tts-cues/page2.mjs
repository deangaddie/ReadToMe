// PROTOTYPE, throwaway (#684). bun page.mjs — writes out/listen.html, a blind page: forms are shuffled and not shown.
import { readFileSync, writeFileSync } from 'fs';
const OUT=import.meta.dir+'/out2/'; const clips=JSON.parse(readFileSync(OUT+'clips.json','utf8')).filter(c=>c.listen);
let s=684; const rnd=()=>(s=(s*1103515245+12345)%2147483648)/2147483648;
const groups=[]; for(const c of clips){const id=c.part+'|'+c.group; let g=groups.find(g=>g.id===id); if(!g)groups.push(g={id,part:c.part,name:c.group,text:c.text.replace(/ [([][^)\]]*[)\]]/,''),files:[]}); g.files.push(c.file)}
for(const g of groups)for(let i=g.files.length-1;i>0;i--){const j=Math.floor(rnd()*(i+1));[g.files[i],g.files[j]]=[g.files[j],g.files[i]]}
const Q={delivery:[['m','How much does it sound like the direction?',['Not at all','A little','Clearly']]],
 sound:[['m','Do you hear the sound?',['No','Only in the voice','A separate sound']],['q','Does it sound natural?',['Yes','Odd','Spoils the line']]]}; Q.middle=Q.sound;
writeFileSync(OUT+'listen.html',`<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Blind listening</title>
<style>:root{color-scheme:light dark}body{font:16px/1.5 system-ui;max-width:900px;margin:0 auto;padding:16px 16px 90px}section{border-top:1px solid #8886;padding:12px 0}h2{margin:.2em 0;font-size:1.15em}.clip{display:flex;flex-wrap:wrap;gap:8px 18px;align-items:center;padding:8px 0}.clip audio{height:34px;width:240px}fieldset{border:0;padding:0;margin:0}legend{font-size:.8em;opacity:.75}label{margin-right:10px;white-space:nowrap}.done{opacity:.55}footer{position:fixed;bottom:0;left:0;right:0;padding:12px 16px;background:Canvas;border-top:1px solid #8886}button{font:inherit;padding:6px 14px}textarea{width:100%;height:80px}</style>
<h1>Blind listening, round 2</h1><p>The sound belongs in the middle of the line. Each group is one line, made several ways in a random order. Rate each clip on its own. "Only in the voice" means the speaker sounds as if laughing, crying and so on, with no separate laugh or sob. Answers are kept in this browser, so you can stop and come back.</p><main></main>
<footer><button id="copy">Copy results</button> <span id="n" role="status"></span><div id="out"></div></footer>
<script>const G=${JSON.stringify(groups)},Q=${JSON.stringify(Q)};let A={};try{A=JSON.parse(localStorage.r684b||'{}')}catch{}
const total=G.reduce((a,g)=>a+g.files.length*Q[g.part].length,0);const main=document.querySelector('main');
const cnt=()=>{n.textContent=Object.keys(A).length+' of '+total+' answers'};
for(const g of G){const e=document.createElement('section');e.innerHTML='<h2>'+(g.part==='delivery'?'Direction: ':'Sound: ')+g.name+'</h2><p>“'+g.text+'”</p>';
g.files.forEach((f,i)=>{const d=document.createElement('div');d.className='clip';d.innerHTML='<b>'+(i+1)+'</b><audio controls preload="none" src="'+f+'"></audio>'+Q[g.part].map(([k,q,o])=>'<fieldset><legend>'+q+'</legend>'+o.map((t,v)=>'<label><input type="radio" name="'+f+k+'" value="'+v+'"'+(A[f+k]==v?' checked':'')+'> '+t+'</label>').join('')+'</fieldset>').join('');
d.onchange=x=>{A[x.target.name]=+x.target.value;try{localStorage.r684b=JSON.stringify(A)}catch{};cnt()};e.append(d)});main.append(e)}
document.addEventListener('play',e=>document.querySelectorAll('audio').forEach(a=>a!==e.target&&a.pause()),true);cnt();
copy.onclick=async()=>{const t=JSON.stringify(A);out.innerHTML='<textarea readonly></textarea>';out.firstChild.value=t;out.firstChild.select();try{await navigator.clipboard.writeText(t);n.textContent='Copied. Paste it into the chat.'}catch{n.textContent='Copy the text below and paste it into the chat.'}}</script></html>`);
console.log(groups.length,'groups',clips.length,'clips');
