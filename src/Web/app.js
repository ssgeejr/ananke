'use strict';
const $=s=>document.querySelector(s),main=$('main'),dialog=$('dialog'),token=$('meta[name=ananke-token]').content;
const esc=v=>String(v??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const icons={
 refresh:'M20 10a8 8 0 1 0-1 7M20 4v6h-6',add:'M12 5v14M5 12h14',close:'m6 6 12 12M18 6 6 18',
 folder:'M3 19V5q0-1 2-1h5l2 3h8q1 0 1 2v10q0 1-2 1H5q-2 0-2-1ZM3 10h18',
 copy:'M8 8h12v13H8zM15 5V3H4v12h1',start:'M6 4v16l13-8Z', stop:'M5 5h14v14H5Z'
};
const icon=k=>`<svg viewBox="0 0 24 24" aria-hidden="true"><path d="${icons[k]}"/></svg>`;
const btn=(text,act,cls='',i='',key='')=>`<button type="button" class="${cls}" data-act="${act}" data-key="${esc(key)}" aria-label="${esc(text)}">${i?icon(i):''}${cls.includes('icon')?'':esc(text)}</button>`;
const input=(label,key,value='',opts='',cls='')=>`<label class="${cls}">${esc(label)}<input name="${key}" value="${esc(value)}" ${opts}></label>`;
const select=(label,key,choices,value='',cls='')=>`<label class="${cls}">${esc(label)}<select aria-label="${esc(label||key)}" name="${key}">${choices.map(c=>{let [v,t]=Array.isArray(c)?c:[c,c];return `<option value="${esc(v)}" ${v===value?'selected':''}>${esc(t)}</option>`}).join('')}</select></label>`;
const pathInput=(label,key,value,kind)=>`<div class="wide file-field"><label for="field-${key}">${label}</label><div class="row"><input id="field-${key}" name="${key}" value="${esc(value)}" placeholder="${kind==='directory'?'Enter a local folder':'Choose a local file or enter its full path'}">${btn('Browse','browse','','',key+'|'+kind)}</div></div>`;
const gib=n=>n==null?'Unavailable':(n/1073741824).toFixed(1)+' GiB';
const copyLine=(label,v)=>`<div class="copy"><div><small>${label}</small><div class="path">${esc(v)}</div></div>${btn('Copy','copy','icon text','copy',v)}</div>`;
const illustration=`<svg class="graphic" viewBox="0 0 168 116" fill="none" aria-hidden="true">
<ellipse cx="84" cy="104" rx="65" ry="7" fill="#eaf3f4"/><circle cx="84" cy="56" r="53" fill="#edf8f6"/>
<path d="M14 50h14m-7-7v14m119-33h10m-5-5v10" stroke="#74bcad" stroke-width="2.5" stroke-linecap="round"/>
<circle cx="36" cy="22" r="3" fill="#99d7c6"/><circle cx="148" cy="80" r="3" fill="#a8c3d1"/>
<g stroke="#225369" stroke-width="2.5"><rect x="37" y="30" width="94" height="31" rx="9" fill="white"/><rect x="37" y="67" width="94" height="31" rx="9" fill="white"/>
<path d="M76 46h34M76 83h18" stroke="#90aeba" stroke-linecap="round" stroke-width="4"/>
<circle cx="53" cy="46" r="4.5" fill="#74dec1"/><circle cx="53" cy="83" r="4.5" fill="#74dec1"/></g>
<circle cx="122" cy="86" r="20" stroke="white" stroke-width="4" fill="#007467"/><path d="M115 86h14m-7-7v14" stroke="white" stroke-width="2.6" stroke-linecap="round"/></svg>`;
let state,page,current,pending=false,stopped=false,sequence=0,toastTimer,confirmation,filters=['','',''],modalKind='',latestPreview=null;
async function api(action,body,signal){
 const res=await fetch('/api/'+action,{signal,method:body===undefined?'GET':'POST',headers:{'X-Ananke':token,'Content-Type':'application/json'},body:JSON.stringify(body)});
 if(res.status===403)throw Error('Session changed. Reload the page to reconnect.');
 const json=await res.json();
 if(!res.ok)throw Error(json.error||'Request failed.');
 return json;
}
function toast(message){clearTimeout(toastTimer);$('#toast').textContent=message;$('#toast').hidden=false;toastTimer=setTimeout(()=>$('#toast').hidden=true,3800)}
function error(err){
 const message=err.message==='Failed to fetch'?'Ananke is offline. Open Ananke again to reconnect.':err.message;
 if(dialog.open)$('#err').textContent=message;else toast(message);
}
function modal(title,content,actions,kind='',compact=false){
 modalKind=kind;dialog.className=compact?'compact':'';
 dialog.innerHTML=`<div class="head"><h2 id="dt">${esc(title)}</h2>${btn('Close','close','text icon','close')}</div><div class="contents"><div class="stack">${content}</div></div><div id="err" role="alert"></div><div class="actions">${actions}</div>`;
 dialog.setAttribute('aria-labelledby','dt');
 if(!dialog.open)dialog.showModal();
}
function confirmAction(title,msg,action,fn,danger=false){
 confirmation=fn;modal(title,msg,btn('Cancel','close')+btn(action,'confirm',danger?'danger':'primary'),'confirm',true);
}
function lock(value){
 pending=value;
 dialog.querySelectorAll('button,input,textarea,select').forEach(el=>{
  if(value){el.dataset.was=el.disabled?'1':'0';el.disabled=true}
  else if(el.dataset.was!=null){el.disabled=el.dataset.was==='1';delete el.dataset.was}
 });
}
dialog.addEventListener('cancel',e=>{if(pending)e.preventDefault()});
const target=e=>({name:e.name,revision:e.revision});
const get=name=>state.items.find(i=>i.entry.name===name);
const running=i=>i?.live.installed && !['Stopped','Failed'].includes(i.live.status);
const profile=i=>i.entry.deployed;
const pill=s=>`<span class="pill ${['Ready','Verified','Running'].includes(s)?'green':['Unknown','Failed','Incomplete','Re-Install Required'].includes(s)?'amber':''}">${esc(s)}</span>`;
function status(i){
 if(i.entry.issue)return 'Incomplete';
 if(i.reinstall)return 'Re-Install Required';
 if(running(i))return i.live.status==='Ready'?'Running':i.live.status;
 if(i.live.status==='Failed')return 'Failed';
 if(!i.live.installed)return 'Not installed';
 return i.verified?'Verified':'Untested';
}
const folderFooter=()=>`<div class="foot"><div class="row">${icon('folder')}<span class="path">${esc(state.folder)}</span>${btn('Copy configuration folder','copy','icon text','copy',state.folder)}</div><span>Last checked ${new Date(state.time).toLocaleTimeString()}</span></div>`;
function empty(library){
 return `<section class="box empty">${illustration}<h2>${library?'No saved models':'No services configured'}</h2>
 <p>${library?'Save your first model to create its service files.':'Add your first model to configure a local service.'}</p>
 ${btn('Add new model','add','primary','add')}</section>`;
}
function toolbar(title,add){
 return `<div class="toolbar"><h1>${title}</h1><div class="row">${btn('Refresh','refresh','','refresh')}${add?btn('Add new model','add','primary','add'):''}</div></div>`;
}
function vram(m){
 if(!m?.vramTotal)return 'VRAM unavailable';
 return m.vramFree==null?'VRAM · '+gib(m.vramTotal)+' total · free space unavailable':
  'VRAM · '+gib(m.vramFree)+' free of '+gib(m.vramTotal);
}
function memory(m){
 return m?`<div class="memory"><div><b>${esc(vram(m))}</b><small>${esc(m.adapter||'GPU unavailable')}</small></div>
 <div>Dedicated in use<small>${gib(m.dedicated)}</small></div><div>Shared in use<small>${gib(m.shared)}</small></div>
 <div>Windows RAM<small>${gib(m.available)} available</small></div></div>`:'';
}
function serviceActions(i){
 const {entry:e,live:l,busy:b,reinstall}=i,name=e.name;
 if(b)return esc(b.step)+' · '+Math.max(0,Math.floor((Date.now()-new Date(b.since))/1000))+'s';
 if(e.issue||!e.managed)return '';
 if(!l.installed)return btn('Install','install','primary','',name);
 if(['Starting','Stopping'].includes(l.status))return '';
 const actions=btn('Uninstall','uninstall','danger','',name)+btn('Re-Install','reinstall',reinstall?'primary':'','',name);
 if(running(i))return actions+(reinstall?'':btn('Restart','restart','','',name))+btn('Stop','stop','','stop',name);
 return actions+(reinstall||state.occupied.includes(e.deployed.port)?'':btn('Start','start','primary','start',name));
}
function renderRunning(){
 if(!state.items.length){main.innerHTML=toolbar('Running',false)+empty(false)+folderFooter();return}
 const cards=state.items.slice().sort((a,b)=>(profile(a)?.port||0)-(profile(b)?.port||0)||Number(running(b))-Number(running(a)));
 main.innerHTML=toolbar('Running',true)+memory(state.memory)+cards.map(i=>{
  const {entry:e,live:l}=i,p=e.deployed,name=e.name;
  const alternatives=running(i)&&!i.busy&&switchChoices(i).length;
  const inUse=p&&state.occupied.includes(p.port)&&!l.owned;
  return `<section class="box card"><div class="between"><div>
  <div class="row muted">${esc(p?.engine)} ${p?.port?'Port '+esc(p.port):''} ${pill(e.issue?'Incomplete':l.status)}
  ${i.reinstall?pill('Re-Install Required'):''}</div>
  <h2>${esc(name)}</h2><p class="break">${esc(p?.label)}${l.actual?' · Serving '+esc(l.actual):''}</p>
  ${description(name)?`<p class="model-description">${esc(description(name))}</p>`:''}</div>
  <div class="row">${serviceActions(i)}</div></div>
  ${l.note||e.issue||inUse?`<div class="warning space">${esc(l.note||e.issue||'Port occupied. Start is unavailable.')}</div>`:''}
  <div class="between line"><span class="break">${p?esc(p.context.toLocaleString())+' context · '+esc(p.sessions)+' session'+(p.sessions===1?'':'s')+' · '+esc(p.model.split('\\').pop()):''}</span>
  <div class="row">${alternatives?btn('Switch model','switch','','',name):''}${e.managed?btn('Logs','logs','text','',name):''}${btn('Manage','details','','',name)}</div></div></section>`;
 }).join('')+folderFooter();
}
function switchChoices(i){
 return state.items.filter(x=>x!==i&&x.entry.deployed?.port===i.entry.deployed.port&&x.live.installed&&!running(x)&&!x.reinstall&&x.entry.managed&&!x.entry.issue);
}
function renderLibrary(){
 main.innerHTML=toolbar('Model library',!!state.items.length)+(state.items.length?
 `<div class="filters"><input type="search" id="search" aria-label="Search" placeholder="Search by model, file or profile" value="${esc(filters[0])}">
 ${select('','engineFilter',[['','All runtimes'],...new Set(state.items.map(i=>profile(i)?.engine).filter(Boolean))],filters[1])}
 ${select('','statusFilter',[['','All statuses'],...new Set(state.items.map(status))],filters[2])}</div><div id="rows"></div>`:empty(true))+folderFooter();
 if(state.items.length){
  const controls=main.querySelectorAll('.filters input,.filters select');
  controls.forEach((el,i)=>el.oninput=()=>{filters[i]=el.value;rows()});rows();
 }
}
const description=name=>state.settings.descriptions?.[name]||'';
function rows(){
 const shown=state.items.filter(i=>{
  const p=profile(i)||{};
  return [i.entry.name,p.alias,p.label,p.model,description(i.entry.name)].join(' ').toLowerCase().includes(filters[0].toLowerCase())&&(!filters[1]||filters[1]===p.engine)&&(!filters[2]||filters[2]===status(i));
 });
 $('#rows').innerHTML=`<div class="box table"><div class="tabrow tablehead"><div>Model</div><div>Profile</div><div>Status</div><span></span></div>`+
 (shown.map(i=>{const e=i.entry,p=profile(i);return `<div class="tabrow"><div><b>${esc(e.name)}</b><small>${esc(p?.alias||'Review configuration')}</small>${description(e.name)?`<small class="model-description">${esc(description(e.name))}</small>`:''}</div><div>${esc(p?.label)}<small>${esc(p?.engine)} ${p?.port?' / '+esc(p.port):''}</small></div><div>${pill(status(i))}<small>${esc(i.live.status)}</small></div>${btn('Manage','details','','',e.name)}</div>`}).join('')||'<p class="panel">No matching profiles.</p>')+`</div><p class="space">${shown.length} of ${state.items.length} configurations</p>`;
}
function settings(){
 const s=state.settings;
 const engines=Object.entries(s.engines||{});
 const canAdd=Object.keys(state.presets).some(name=>!s.engines?.[name]);
 main.innerHTML=`<div class="toolbar"><h1>Settings</h1></div>
 <section class="box panel"><h2>Configuration folder</h2><p>This is the only folder Ananke reads for WinSW service definitions.</p>${copyLine('Model service folder',state.folder)}${copyLine('Settings file',state.configFile)}</section>
 <section class="box panel"><div class="between"><h2>Engine configurations</h2>${btn('Add engine','addEngine','primary','add')}</div>
 ${engines.length?engines.map(([name,paths])=>`<div class="line stack"><div class="between"><b>${esc(name)}</b><div class="row">${btn('Edit','editEngine','','',name)}${btn('Delete','deleteEngine','danger','',name)}</div></div>${copyLine('Executable',paths.executable)}${copyLine('Working directory',paths.workingDirectory)}</div>`).join(''):'<p>No engines configured. Select Add engine to configure your first engine.</p>'}
 ${canAdd?'':'<small>All supported engine types are configured.</small>'}</section>
 <section class="box panel"><h2>New model defaults</h2>
 <form id="settings" class="grid">${pathInput('Starting folder for the file picker','modelFolder',s.modelFolder,'directory')}
 ${input('Gufo context length','gufoContext',s.gufoContext,'type="number" placeholder="Use standard template"')}
 ${input('llama.cpp context length','llamaContext',s.llamaContext,'type="number" placeholder="Use standard template"')}</form>
 <div class="between section"><small>Set the port and engine version in each profile.</small>${btn('Save defaults','saveSettings','primary')}</div></section>
 <section class="box panel between"><div><h3>Local controller</h3><small>Closing Ananke leaves model services running.</small></div>${btn('Shut down Ananke','shutdown','danger')}</section>`;
}
function engineEditor(name='',adding=true){
 const choices=Object.keys(state.presets).filter(n=>adding?!state.settings.engines?.[n]:n===name);
 name=name||choices[0];if(!name){toast('All supported engine types are configured. Edit or delete an existing engine.');return}
 const paths=state.settings.engines?.[name]||{};
 const kind=name==='llama.cpp'?'llama':name==='Gufo (Gemma-4)'?'gemma':'gufo';
 modal(adding?'Add engine':'Edit engine',`<form id="engineSettings" class="grid">
 ${select('Engine','engine',choices,name,'wide')}
 ${pathInput('Executable','executable',paths.executable,kind)}
 ${pathInput('Working directory','workingDirectory',paths.workingDirectory,'directory')}
 </form>`,btn('Cancel','close','start')+btn('Save engine','saveEngine','primary'),'engineSettings');
 const f=$('#engineSettings').elements;
 f.engine.onchange=()=>engineEditor(f.engine.value,adding);
 let previous=f.executable.value;
 f.executable.oninput=()=>{if(!f.workingDirectory.value||f.workingDirectory.value===parentFolder(previous))f.workingDirectory.value=parentFolder(f.executable.value);previous=f.executable.value};
}
function render(){
 page=location.hash.slice(1);if(!['library','settings'].includes(page))page='running';
 document.querySelectorAll('nav a').forEach(a=>a.classList.toggle('current',a.hash==='#'+page));
 if(page==='library')renderLibrary();else if(page==='settings')settings();else renderRunning();
}
async function refresh(auto=false){
 const request=++sequence;
 const next=await api('state');
 if(request!==sequence||stopped)return;
 if(auto&&(page!=='running'||dialog.open))return;
 state=next;render();
}


function values(form){
 const o={};
 for(const el of form.elements){
  if(!el.name||el.type==='file')continue;
  o[el.name]=el.type==='number'?(el.value===''?null:Number(el.value)):el.type==='checkbox'?el.checked:el.value;
 }
 return o;
}
const parentFolder=file=>file.slice(0,Math.max(0,file.lastIndexOf('\\'))).replace(/^([a-z]:)$/i,'$1\\');
function bindEnginePaths(el,p){
 const preset=state.presets[p.engine];
 const directory=p.workingDirectory??parentFolder(p.executable||'');
 const custom=p.executable&&(p.executable!==preset.executable||directory!==preset.workingDirectory);
 el.pathMode.value=custom||!preset.executable?'manual':p.pathMode??'default';
 let manual={executable:p.executable||preset.executable,workingDirectory:directory||preset.workingDirectory};
 function showPaths(){
  const editable=el.pathMode.value==='manual';
  const paths=editable?manual:preset;
  for(const key of ['executable','workingDirectory']){
   const field=el[key];
   field.readOnly=!editable;
   field.value=paths[key];
   field.parentElement.querySelector('button').hidden=!editable;
  }
 }
 el.pathMode.onchange=showPaths;
 el.executable.oninput=()=>{
  if(el.pathMode.value!=='manual')return;
  const next=el.executable.value;
  if(!manual.workingDirectory || manual.workingDirectory===parentFolder(manual.executable)){
   manual.workingDirectory=el.workingDirectory.value=parentFolder(next);
  }
  manual.executable=next;
 };
 el.workingDirectory.oninput=()=>{manual.workingDirectory=el.workingDirectory.value};
 showPaths();
}
function editor(p={},entry=null,notice=''){
 current=entry;latestPreview=null;
 const gufo=['Gufo','Gufo (Gemma-4)'].includes(p.engine),llama=p.engine==='llama.cpp';
 const numeric=(title,key,v,min=0,step=1)=>input(title,key,p[key]??v,`type="number" min="${min}" step="${step}" placeholder="Engine default"`);
 const options=state.items.filter(i=>profile(i)).map(i=>[i.entry.name,i.entry.name+' / '+profile(i).label]);
 const extra=gufo?'--max-tokens, --max-pending, --max-pending-per-client, --cache-ram-bytes, --repeat-last-n, --reasoning-budget, --prefill-weights':'--threads-batch, --ubatch-size, --flash-attn, --load-mode, --reasoning-format, --keep, --repeat-last-n, --cache-prompt, --cont-batching';
 const form=`${notice?'<div class="warning">'+esc(notice)+'</div>':''}
 <form id="editor" class="grid">
 ${input('Model Name','name',p.name,entry?'readonly':'maxlength="100" placeholder="Name for the service files"','wide')}
 <label class="wide">Description (optional)<textarea name="description" maxlength="4000" rows="4" placeholder="Purpose, capabilities and notes">${esc(p.description??(entry?description(entry.name):''))}</textarea></label>
 ${select('Define Engine','engine',[['','Choose an engine'],['Gufo','GUFO'],['Gufo (Gemma-4)','GUFO (Gemma-4)'],['llama.cpp','LLAMA.CPP']],p.engine)}
 ${gufo||llama?select('Engine paths','pathMode',state.presets[p.engine].executable?[['default','Saved defaults'],['manual','Manual']]:[['manual','Choose paths']]):''}
 ${gufo||llama?pathInput(gufo?'Gufo executable':'llama.cpp executable','executable','',p.engine==='Gufo (Gemma-4)'?'gemma':gufo?'gufo':'llama')+
 pathInput('Working directory','workingDirectory','','directory')+
 `<label class="wide row"><input type="checkbox" name="rememberEngine">Remember these engine paths for new models</label>`:''}
 ${select('Configuration Template','template',[['','Standard'],...options.map(([v,t])=>['copy/'+v,'Copy from '+t]),['import','Import settings…']],'',gufo||llama?'wide':'')}
 <input type="file" accept=".xml,.json" id="file" hidden>
 ${gufo||llama?`
 ${pathInput('Find Model (.gguf)','model',p.model,'model')}
 <small class="wide break" id="parts">Select the model weights. Numbered parts stay together.</small>
 ${input('Profile name','label',p.label??'Default') }${input('Served model ID','alias',p.alias??p.name)}
 ${numeric('Endpoint port','port','',1)}${select('Thinking','think',['auto','on','off'],p.think)}
 ${numeric('Context length (tokens)','context',32768,128)}${numeric('Sessions','sessions',1,1)}
 <small class="wide">Choose an available port. Port 8090 belongs to Ananke.</small>
 <details class="wide"><summary>Advanced configuration</summary><div class="grid">
 ${input('Runtime version label (optional)','version',p.version)}${select('Bind address','host',[['127.0.0.1','127.0.0.1 · Local only'],['0.0.0.0','0.0.0.0 · All interfaces']],p.host)}
 ${pathInput('Vision projector (optional)','projector',p.projector,'companion')}
 ${gufo?pathInput('MTP weights (optional)','mtp',p.mtp,'companion')+numeric('Disk cache (GiB, 0 disables)','diskGiB',0):
 input('GPU layers (auto, all or number)','gpu',p.gpu??'auto')+select('KV cache type','cache',['f16','q8_0','q4_0','bf16'],p.cache)+numeric('Threads (0 uses default)','threads',0)+numeric('Batch size (0 uses default)','batch',0)}
 ${numeric('Temperature','temperature','',0,'any')}${numeric('Top K','topK','')}
 ${numeric('Top P','topP','',0,'any')}${numeric('Min P','minP','',0,'any')}
 ${numeric('Repeat penalty','repeat','',0,'any')}${numeric('Presence penalty','presence','',-2,'any')}
 ${numeric('Stop timeout (seconds)','stopSeconds',60,5)}${numeric('Log files to keep','logFiles',10,1)}
 <label class="wide row"><input type="checkbox" name="recovery" ${p.recovery?'checked':''}>Retry once after a service failure</label>
 <label class="wide">Extra engine arguments (one option per line)<textarea name="extra" spellcheck="false">${esc(p.extra)}</textarea></label>
 <small class="wide">Allowed options include ${extra}. Only use flags supported by your chosen executable.</small>
 </div></details>`:'<p class="wide">Choose an engine to set the executable, model file and launch settings.</p>'}
 </form>${p.engine?'<small>Save writes the WinSW executable and XML. Installation and start are separate actions.</small>':''}<div id="review" class="stack" hidden></div>`;
 modal(entry?'Configure model':'Add new model',form,btn('Cancel','close','start')+(p.engine?btn('Run checks','check')+btn('Preview XML','preview')+btn(entry?'Save changes':'Save model','save','primary'):'') ,'editor');
 const f=$('#editor'),el=f.elements;
 if(gufo||llama)bindEnginePaths(el,p);
 if(!p.engine)el.name.focus();
 f.oninput=()=>{latestPreview=null;$('#review').hidden=true;$('#err').textContent=''};
 el.engine.onchange=()=>{
  const g=['Gufo','Gufo (Gemma-4)'].includes(el.engine.value),s=state.settings;
  editor({name:el.name.value,description:el.description.value,engine:el.engine.value,model:el.model?.value,label:el.label?.value,alias:el.alias?.value||el.name.value,
   pathMode:'default',context:g?s.gufoContext:s.llamaContext,port:el.port?.value?Number(el.port.value):g?8080:8081},entry);
 };
 const inherit=(q,message)=>{
  const name=el.name.value||(!entry?q.name:'');
  editor({...q,name,description:el.description.value,alias:el.alias?.value||name||q.alias,model:el.model?.value||q.model},entry,message);
 };
 el.template.onchange=()=>{
  const id=el.template.value;el.template.value='';
  if(id==='import')$('#file').click();
  else if(id.startsWith('copy/'))inherit(profile(get(id.slice(5))),'Review the copied paths, endpoint, model ID and flags before saving.');
 };
 $('#file').onchange=async ev=>{
  try{
   const file=ev.target.files[0];if(!file)return;
   if(file.size>524288)throw Error('Select a settings file under 512 KiB.');
   const q=await api('import',{text:await file.text()});
   inherit(q,'Imported recognized fields only. Review paths, ID, port, sampling and advanced settings. Service hooks and unsupported flags are excluded.');
  }catch(ex){error(ex)}
 };
 if(el.model)el.model.onchange=async()=>{
  const area=$('#parts'),path=el.model.value;
  if(!path){area.textContent='Select the model weights. Numbered parts stay together.';return}
  area.textContent='Checking model files…';
  try{
   const w=await api('inspect',{path});
   if(el.model.value!==path)return;
   el.model.value=w.first;area.textContent=w.parts.length+' file(s) · '+gib(w.size)+' on disk · '+w.first;
  }catch(ex){if(el.model.value===path)area.textContent=ex.message}
 };
}
function change(){
 const f=$('#editor');
 for(const i of f.querySelectorAll('input:invalid')){if(i.closest('details'))i.closest('details').open=true;i.reportValidity();throw Error('Review the highlighted field.')}
 const p=values(f),rememberEngine=p.rememberEngine,description=p.description;delete p.template;delete p.rememberEngine;delete p.description;
 if(!p.port)throw Error('Enter the endpoint port.');
 return {profile:p,revision:current?.revision,preview:latestPreview,rememberEngine,description};
}
async function review(xml){
 const c=change();lock(true);
 try{
 const r=await api('preview',c);
 const area=$('#review');area.hidden=false;
 area.innerHTML=`<div class="note"><b>Static checks passed</b><br>${r.weights.parts.length} file(s) · ${gib(r.weights.size)} on disk · ${esc(vram(r.mem))}.<br>File size excludes cache and runtime overhead. Engine compatibility and memory fit require a successful load.</div>
 ${r.warnings.map(w=>`<div class="warning">${esc(w)}</div>`).join('')}
 ${r.weights.parts.length>1?'<details><summary>Model parts</summary><pre>'+esc(r.weights.parts.join('\n'))+'</pre></details>':''}
 ${xml?`<h3>Service definition</h3><div class="path">${esc(r.wrapper)}<br>${esc(r.destination)}</div>
 <pre>${esc(r.xml)}</pre><small>Automatic startup under LocalService once installed. Saving leaves Windows services unchanged.</small>`:''}`;
 latestPreview=xml?r.preview:null;
 area.scrollIntoView({block:'start'});
 }finally{lock(false)}
}
function details(name){
 const i=get(name),{entry:e,live:l}=i,p=e.deployed;
 const tools=e.managed?btn('Logs','logs','','',name)+btn('View XML','xml','','',name):'';
 modal(name,`<div class="between">${pill(l.status)}<span class="muted">${esc(e.service)}</span></div>
 <section><div class="between"><h3>Description</h3>${btn('Edit description','editDescription','','',name)}</div><p class="model-description">${esc(description(name)||'No description added.')}</p></section>
 ${e.issue?'<div class="warning">'+esc(e.issue)+'</div>':''}
 <div class="row">${serviceActions(i)}</div>
 ${i.reinstall?'<div class="warning">Re-Install Required. Apply the current XML to the Windows service.</div>':''}
 <small>XML startup · ${e.automatic?'Automatic':'Manual'}${l.installed?' &nbsp; / &nbsp; Windows startup · '+(i.automatic?'Automatic':'Manual or disabled'):''}</small>
 ${p?`<div class="break">${esc(p.engine)} ${esc(p.version)} · ${esc(p.label)} · ${esc(p.context)} context · ${esc(p.sessions)} session(s)</div>
 ${copyLine('API address','http://127.0.0.1:'+p.port+'/v1') }${copyLine('Model ID',l.actual||p.alias)}
 ${copyLine('Model weights',p.model)}${copyLine('Engine',p.executable)}${copyLine('Working directory',p.workingDirectory??parentFolder(p.executable))}`:''}
 <div class="row">${tools}</div>`,
 btn('Close','close','start')+(!e.issue&&e.managed&&!i.busy?btn('Delete','delete','danger','',name):'')+(p?btn('Clone','clone','','',name):'')+
 (!e.issue&&e.managed?btn('Edit configuration','edit','primary','',name):''));
}

async function operation(action,i,previous=null){
 const e=i.entry,p=e.deployed,old=previous||(running(i)?i:null);
 const a=old?.live.activity,interrupt=!!old&&['stop','restart','switch','reinstall','uninstall'].includes(action);
 const reinstall=action==='reinstall',load=['start','switch','restart'].includes(action);
 const conflict=(reinstall||action==='install')&&state.items.some(x=>x!==i&&x.live.installed&&x.entry.deployed?.port===p.port);
 const title=reinstall?'Re-Install':action[0].toUpperCase()+action.slice(1);
 const info={install:'Install the WinSW service with Automatic startup. It will stay stopped until you start it or Windows restarts.',
 reinstall:(old?'Stop the service, uninstall it and install it again':'Uninstall and install the service again')+' using the saved XML and Automatic startup.',
 uninstall:(old?'Stop the service and remove':'Remove')+' the Windows registration. Keep the EXE, XML and model weights.',
 start:'Start the service and verify the model ID and readiness.',
 restart:'The endpoint will be unavailable while the model reloads.',
 switch:'The endpoint will go offline during the switch. Ananke will try to restart the previous service if loading fails.',
 stop:'The endpoint will go offline. Other services are left alone.'}[action];
 confirmAction(title+' service',`<div><b>${esc(previous?previous.entry.name+' → ':'')}${esc(e.name)}</b><p>${esc(p.engine)} · Port ${p.port}</p></div>
 <p>${info}</p>
 ${conflict?'<div class="warning">Another installed service uses this port. If both start at boot, only one can bind to it.</div>':''}
 ${reinstall?'<label class="row"><input type="checkbox" id="startAfter">Start service after re-installation</label>':''}
 ${p.host!=='127.0.0.1'&&(load||reinstall||action==='install')?'<div class="warning">The inference API will bind to all IPv4 interfaces on startup.</div>':''}
 ${interrupt?`<div class="note">${a?a.active+' active · '+a.queued+' queued':'Activity is unknown. Requests could be interrupted.'}</div>
 ${select('Before interruption','activity',[['idle','Proceed only if idle'],['wait','Wait up to 2 minutes for idle'],['force','Proceed even if busy or unknown']])}`:''}
 ${load||reinstall?`<div id="loadCheck" class="stack" ${reinstall?'hidden':''}><div class="note" id="vram">${esc(vram(state.memory))}</div>
 <label class="row"><input type="checkbox" id="over">Allow loading if weights exceed free VRAM</label></div>`:''}
 <small>Windows may request administrator approval for each service change. Installation grants LocalService access to the service files, engine, weights, logs and cache as needed for automatic startup.</small>`,title,async()=>{
  const mode=$('[name=activity]')?.value;
  const op={target:target(e),previous:previous?target(previous.entry):null,action,wait:mode==='wait',override:mode==='force',startAfter:!!$('#startAfter')?.checked,allowMemory:!!$('#over')?.checked};
  const message=$('#err');message.textContent='Checking service…';
  const timer=setInterval(async()=>{try{
   const snapshot=await api('state'),b=snapshot.items.find(x=>x.entry.name===e.name)?.busy;
   if(b)message.textContent=b.step+' · '+Math.floor((Date.now()-new Date(b.since))/1000)+'s';
  }catch{}},2000);
  try{const result=await api('service',op);dialog.close();toast(result.message)}
  catch(ex){message.textContent=ex.message;if(e.managed&&!$('[data-act="logs"]'))$('.actions').insertAdjacentHTML('afterbegin',btn('Logs','logs','start','',e.name))}
  finally{clearInterval(timer);await refresh()}
 },action==='uninstall');
 if(reinstall)$('#startAfter').onchange=ev=>{$('#loadCheck').hidden=!ev.target.checked};
 const reading=$('#vram');
 if(reading){
  try{reading.textContent=vram(await api('memory'))}
  catch{reading.textContent='Live VRAM reading unavailable.'}
 }

}
function openPicker(button,key){
 const [name,kind]=key.split('|');
 const form=button.form,field=form.elements[name];
 const title={model:'Choose model weights',companion:'Choose a companion file',directory:'Choose folder',gufo:'Choose gufo.exe',gemma:'Choose gufo.exe (Gemma-4)',llama:'Choose llama-server.exe'}[kind];
 const picker=document.createElement('dialog');
 picker.className='picker';
 picker.setAttribute('aria-labelledby','picker-title');
 picker.innerHTML=`<div class="head"><h2 id="picker-title">${title}</h2><button type="button" class="icon text dismiss" aria-label="Close file picker">${icon('close')}</button></div>
 <div class="picker-tools stack">
  <form class="picker-nav"><button type="button" class="up" disabled>Up</button><input class="path" aria-label="Folder path" placeholder="Enter a local folder" autocomplete="off"><button>Go</button></form>
  <input type="search" placeholder="Filter this folder" aria-label="Filter this folder" autocomplete="off" autofocus>
 </div>
 <div class="picker-list" aria-label="Folder contents"></div>
 <div class="actions"><small role="status" class="start"></small><button class="dismiss">Cancel</button>
 ${kind==='directory'?'<button class="primary choose-dir" disabled>Select folder</button>':''}</div>`;
 document.body.append(picker);
 const part=s=>picker.querySelector(s);
 const pathBox=part('.path'),up=part('.up'),search=part('input[type=search]'),list=part('.picker-list'),status=part('[role=status]'),chooseDir=part('.choose-dir');
 let listing,request;
 function choose(path){
  if(!field.isConnected||field.readOnly){picker.close();return}
  field.value=path;
  field.dispatchEvent(new Event('input',{bubbles:true}));
  field.dispatchEvent(new Event('change',{bubbles:true}));
  picker.close();
 }
 function renderFiles(){
  if(!listing)return;
  const term=search.value.trim().toLowerCase();
  const shown=listing.items.filter(i=>i.name.toLowerCase().includes(term));
  list.replaceChildren();
  for(const file of shown){
   const row=document.createElement('button');
   row.type='button';
   row.className='picker-item';
   row.innerHTML=`${file.folder?icon('folder'):'<span class="file-type">GGUF</span>'}<span class="break">${esc(file.name)}</span><small>${file.folder?'›':gib(file.bytes)}</small>`;
   if(!file.folder&&kind!=='model'&&kind!=='companion')row.querySelector('.file-type').textContent='EXE';
   row.onclick=()=>file.folder?load(file.path):choose(file.path);
   list.append(row);
  }
  if(!shown.length)list.textContent=term?'No matches in this folder.':'No matching files or subfolders here.';
  list.scrollTop=0;
  status.textContent=shown.length+' item'+(shown.length===1?'':'s');
 }
 async function load(directory){
  request?.abort();
  const controller=new AbortController();
  request=controller;
  pathBox.value=directory;search.value='';listing=null;
  up.disabled=true;if(chooseDir)chooseDir.disabled=true;
  status.textContent='';list.textContent='Opening folder…';
  try{
   const response=await api('browse',{kind,directory},AbortSignal.any([controller.signal,AbortSignal.timeout(10000)]));
   if(controller.signal.aborted)return;
   listing=response;
   pathBox.value=listing.directory;up.disabled=!listing.parent;
   if(chooseDir)chooseDir.disabled=false;
   renderFiles();
  }catch(ex){
   if(controller.signal.aborted)return;
   const msg=document.createElement('div');msg.className='error';
   msg.textContent=ex.name==='TimeoutError'?'Folder took too long to open. Try another path.':ex.message;
   const retry=document.createElement('button');retry.textContent='Open starting folder';retry.className='space';retry.onclick=()=>load('');
   list.replaceChildren(msg,retry);
  }
 }
 part('.picker-nav').onsubmit=ev=>{ev.preventDefault();load(pathBox.value.trim())};
 search.oninput=renderFiles;
 up.onclick=()=>load(listing.parent);
 if(chooseDir)chooseDir.onclick=()=>choose(listing.directory);
 pathBox.oninput=()=>{if(chooseDir)chooseDir.disabled=true};
 for(const b of picker.querySelectorAll('.dismiss'))b.onclick=()=>picker.close();
 const dismiss=()=>picker.close();
 dialog.addEventListener('close',dismiss);
 picker.onclose=()=>{
  request?.abort();dialog.removeEventListener('close',dismiss);picker.remove();
  if(button.isConnected)button.focus({preventScroll:true});
 };
 picker.showModal();
 const existing=field.value.trim();
 const source=existing||(kind==='companion'?form.elements.model.value:'');
 load(kind==='directory'?existing:parentFolder(source));
}

async function act(action,key,b){
 const item=get(key);
 if(dialog.open)$('#err').textContent='';
 if(action==='close'){dialog.close();return}
 if(action==='refresh'){await refresh();toast('Configuration folder refreshed');return}
 if(action==='copy'){await navigator.clipboard.writeText(key);b.textContent='✓';setTimeout(()=>b.innerHTML=icon('copy'),1200);return}
 if(action==='add'){editor();return}
 if(action==='saveSettings'){
  const v=values($('#settings')),engines=state.settings.engines||{};
  await api('settings',{modelFolder:v.modelFolder,gufoContext:v.gufoContext,llamaContext:v.llamaContext,engines});await refresh();toast('Defaults saved');return
 }
 if(action==='addEngine'){engineEditor();return}
 if(action==='editEngine'){engineEditor(key,false);return}
 if(action==='saveEngine'){
  const v=values($('#engineSettings'));
  if(!v.executable.trim()||!v.workingDirectory.trim())throw Error('Choose an executable and working directory.');
  const engines={...state.settings.engines,[v.engine]:{executable:v.executable,workingDirectory:v.workingDirectory}};
  await api('settings',{...state.settings,engines});dialog.close();await refresh();toast('Engine saved');return
 }
 if(action==='deleteEngine'){
  confirmAction('Delete engine configuration?',`<p>Remove the saved paths for <b>${esc(key)}</b>? Existing model services retain their own XML settings.</p>`,'Delete',async()=>{
   const engines={...state.settings.engines};delete engines[key];
   await api('settings',{...state.settings,engines});dialog.close();await refresh();toast('Engine configuration deleted');
  },true);return
 }
 if(action==='browse'){openPicker(b,key);return}
 if(action==='details'){details(key);return}
 if(action==='editDescription'){
  modal('Edit description',`<label>${esc(key)}<textarea id="descriptionText" maxlength="4000" rows="6">${esc(description(key))}</textarea></label>`,btn('Cancel','details','start','',key)+btn('Save description','saveDescription','primary','',key),'description');return
 }
 if(action==='saveDescription'){
  await api('description',{target:target(item.entry),description:$('#descriptionText').value});await refresh();details(key);toast('Description saved');return
 }
 if(action==='delete'){
  if(item.live.installed)throw Error('Uninstall this service before deleting its configuration.');
  confirmAction('Delete model configuration?',`<p>Remove <b>${esc(key)}</b> from Ananke? Its EXE and XML will be moved to backups. The GGUF weights and logs will remain on disk.</p>`,'Delete',async()=>{
   await api('delete',target(item.entry));
   dialog.close();
   await refresh();
   toast('Model configuration deleted. Backup retained.');
  },true);return;
 }
 if(action==='edit'){editor(profile(item),item.entry);return}
 if(action==='clone'){editor({...profile(item),name:'',alias:''},null,'Give this profile a unique model name for its own service pair. The weights are shared.');return}
 if(action==='check'||action==='preview'){await review(action==='preview');return}
 if(action==='save'){
  const c=change();lock(true);
  try{
   await api(action,c);dialog.close();filters=['','',''];
   await refresh();
   toast(get(c.profile.name)?.reinstall?'XML saved. Re-Install to apply changes.':current?'Configuration saved.':'EXE and XML saved. Select Install when ready.');
  }
  finally{lock(false)}return;
 }
 if(action==='confirm'){const fn=confirmation;lock(true);try{await fn()}finally{lock(false)}return}
 if(action==='logs'||action==='xml'){
  const r=await api(action,target(item.entry));
  modal(action==='logs'?'Recent logs':'Deployed XML',`<pre>${esc(r.xml||r.text||'No logs yet.')}</pre>`,btn('Back to details','details','','',key)+btn('Close','close'));return;
 }
 if(action==='switch'){
  const choices=switchChoices(item);
  confirmAction('Choose a model',select('Installed profiles','replacement',choices.map(i=>[i.entry.name,i.entry.name+' · '+status(i)])),'Review',()=>{
   return operation(running(item)?'switch':'start',get($('[name=replacement]').value),running(item)?item:null);
  });return;
 }
 if(['start','install','restart','uninstall','reinstall','stop'].includes(action)){await operation(action,item);return}
 if(action==='shutdown'){
  confirmAction('Shut down Ananke?', '<p>Only the local controller will close. Running model services will continue independently.</p>','Shut down',async()=>{
   await api('shutdown',{});stopped=true;dialog.close();main.innerHTML='<section class="box empty"><h2>Ananke has closed</h2><p>You can close this tab.</p></section>';
  });return;
 }
}
document.addEventListener('click',e=>{
 const b=e.target.closest('button[data-act]');if(!b||pending||stopped)return;
 act(b.dataset.act,b.dataset.key,b).catch(error);
});
document.addEventListener('submit',e=>e.preventDefault());
window.onhashchange=()=>{if(!stopped){if(dialog.open&&!pending)dialog.close();filters=['','',''];refresh().catch(error)}};
refresh().catch(e=>{main.textContent=e.message});
setInterval(()=>{if(!document.hidden&&page==='running'&&!dialog.open&&!stopped&&!pending&&state.items.length)refresh(true).catch(error)},6000);
