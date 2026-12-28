// PROTOTYPE, throwaway (#684). bun score.mjs <answers.json> — unblinds the pasted answers. Without a file: transcripts only.
import { readFileSync } from 'fs';
const clips=JSON.parse(readFileSync(import.meta.dir+(process.argv[3]==='2'?'/out2/':'/out/')+'clips.json','utf8')); const A=process.argv[2]?JSON.parse(readFileSync(process.argv[2],'utf8')):null;
if(!A){for(const c of clips)if(c.form!=='none'&&(c.part!=='delivery'))console.log([c.model,c.group,c.form,c.heard?.replace(/\s+/g,' ')].join(' | '));process.exit()}
const by={}; for(const c of clips)if(c.listen)for(const key of [c.part+' | ALL | '+c.form,c.part+' | '+c.group+' | '+c.form])(by[key]??=[]).push([A[c.file+'m'],A[c.file+'q']]);
for(const k of Object.keys(by).sort())console.log(k.padEnd(50),'heard/obeyed',by[k].map(x=>x[0]??'-').join(' '),' natural',by[k].map(x=>x[1]??'-').join(' '));
