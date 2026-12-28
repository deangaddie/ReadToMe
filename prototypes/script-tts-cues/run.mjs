// PROTOTYPE, throwaway (#684). bun run.mjs [limit] — makes the clips, transcribes them beside, writes out/clips.json. Resumes.
import { Database } from 'bun:sqlite'; import { mkdirSync, existsSync, readFileSync, writeFileSync } from 'fs';
import { TAKES, delivery, sounds, middle, otherModels } from './cases.mjs';
const P='D:/Dev/Read/WS/pride-and-prejudice/', OUT=import.meta.dir+'/out/'; mkdirSync(OUT,{recursive:true});
const db=new Database(P+'project.db',{readonly:true});
const voice=n=>{const r=db.query('select v.AudioFileName f,v.Transcript t from Voices v join Characters c on c.Id=v.CharacterId where c.Name=?').get(n); if(!r)throw Error(n); return {data:readFileSync(P+r.f).toString('base64'),t:r.t}};
const jobs=[]; const add=(model,part,group,form,v,text,cue,takes=TAKES,listen=true)=>{for(let k=1;k<=takes;k++)jobs.push({model,part,group,form,voice:v,text,cue,seed:1000*k+7,listen})};
for(const [g,v,t,p,r] of delivery){add('breeze-q8','delivery',g,'none',v,t);add('breeze-q8','delivery',g,'printed',v,t,p);add('breeze-q8','delivery',g,'reworded',v,t,r)}
for(const [g,v,t,p,r,tag] of sounds){add('breeze-q8','sound',g,'none',v,t);add('breeze-q8','sound',g,'printed',v,t,p);add('breeze-q8','sound',g,'reworded',v,t,r);add('breeze-q8','sound',g,'tag',v,tag+' '+t);add('breeze-q8','sound',g,'tag+printed',v,tag+' '+t,p)}
for(const [g,v,s,forms] of middle)for(const [f,t] of Object.entries(forms))add('breeze-q8','middle',g,f,v,t,undefined,s?TAKES:4,!!s);
for(const m of otherModels)for(const [g,v,t,,,tag] of sounds)if(!g.includes('second'))add(m,'other',g,'tag',v,tag+' '+t,undefined,1,false);
const opts={ 'breeze-q8':j=>({guidance_scale:j.cue?'3':'1',temperature:'0.9',top_k:'50',top_p:'1',...(j.cue&&{instruction:j.cue})}) };
const limit=+(process.argv[2]??1e9); const whisper=[]; const t0=Date.now(); let n=0;
const results=[];
for(const [i,j] of jobs.entries()){ if(i>=limit)break;
  j.file=`${String(i).padStart(3,'0')}.wav`; const f=OUT+j.file, s=Date.now();
  if(!existsSync(f)){ const v=voice(j.voice);
    const r=await fetch('http://127.0.0.1:8004/v1/audio/speech',{method:'POST',headers:{'content-type':'application/json'},signal:AbortSignal.timeout(180000),
      body:JSON.stringify({model:j.model,input:j.text,voice_ref:{type:'base64',data:v.data},...(j.model!=='voxcpm2'&&{reference_text:v.t}),...(j.model==='qwen3-base'&&{language:'english'}),options:{...(opts[j.model]?.(j)??{}),seed:String(j.seed)}})});
    if(!r.ok){console.log('FAIL',j.model,j.group,r.status,(await r.text()).slice(0,200));continue}
    writeFileSync(f,Buffer.from(await r.arrayBuffer())); n++; }
  j.ms=Date.now()-s; results.push(j);
  whisper.push((whisper.at(-1)??Promise.resolve()).then(async()=>{const c=f+'.txt'; if(!existsSync(c)){const fd=new FormData(); fd.append('file',new Blob([readFileSync(f)]),'a.wav'); fd.append('response_format','json'); fd.append('temperature','0');
    const r=await fetch('http://127.0.0.1:9000/inference',{method:'POST',body:fd}); if(!r.ok){j.heard='ERR '+r.status+await r.text();return} writeFileSync(c,(await r.json()).text.trim())} j.heard=readFileSync(c,'utf8')}).catch(e=>{j.heard='ERR '+e}));
  if(i%20===0)console.log(i,'/',jobs.length,((Date.now()-t0)/1000).toFixed(0)+'s');
}
console.log('generated',n,'in',((Date.now()-t0)/1000).toFixed(0)+'s'); await Promise.all(whisper);
writeFileSync(OUT+'clips.json',JSON.stringify(results,null,1)); console.log('done',results.length,'of',jobs.length,((Date.now()-t0)/1000).toFixed(0)+'s');
for(const j of results.slice(0,limit<9?9:0))console.log(j.file,j.ms+'ms',j.heard);
