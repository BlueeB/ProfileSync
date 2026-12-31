const key = 'profilesync.device.7';
// File contents stay on this PC until chosen() is called after an explicit review click.
const saveFile = /^[0-9a-f]{24}\.json$/i;
const limit = 12 * 1024 * 1024;
const memoryKey = 'profile-folder';
let selected = [];
export function remember(value) { localStorage.setItem(key, value); }
export function restore() { return localStorage.getItem(key) || ''; }

// Directory input returns the selected root as the first path segment.
// Never search by suffix: a backup or another installation could have the same tree.
export function matchesFile(file) {
  if (!saveFile.test(file.name) || !file.size || file.size > limit) return false;
  const path = file.webkitRelativePath.toLowerCase().split('/');
  if (path.pop() !== file.name.toLowerCase()) return false;
  const top = path.shift();
  if (!top || top==='.' || top==='..') return false;
  if (top==='profiles' && !path.length) return true;
  if (top==='spt_runtime' && path.join('/')==='user/profiles') return true;
  return path.join('/')==='spt_runtime/user/profiles';
}
export async function resolveProfiles(root) {
  const name = root.name.toLowerCase();
  if (name==='profiles') return root;
  const runtime = name==='spt_runtime' ? root : await root.getDirectoryHandle('SPT_Runtime');
  return (await runtime.getDirectoryHandle('user')).getDirectoryHandle('profiles');
}

export async function describe(file) {
  if (!saveFile.test(file.name) || !file.size || file.size > limit) return null;
  try {
    const data=JSON.parse(await file.text());
    const {info,characters:{pmc,scav}}=data;
    const id=info.id, nick=pmc.Info.Nickname, level=pmc.Info.Level, xp=pmc.Info.Experience;
    const loc=data.inraid?.location;
    if (file.name.toLowerCase()!==id+'.json'||info.wipe!==false||pmc._id!==id||
        !/^[0-9a-f]{24}$/.test(info.scavId)||info.scavId===id||pmc.savage!==info.scavId||
        scav._id!==info.scavId||!Number.isSafeInteger(info.aid)||info.aid<=0||
        pmc.aid!==info.aid||scav.aid!==info.aid||typeof info.username!=='string'||
        !info.username.trim()||/^headless_/i.test(info.username)||typeof nick!=='string'||
        !nick.trim()||!Number.isInteger(level)||!Number.isInteger(xp)||
        !Array.isArray(pmc.Inventory?.items)||!Array.isArray(pmc.Quests)||
        !data.spt||typeof data.spt!=='object'||(loc && loc!=='none')) return null;
    return {file,id,text:nick.slice(0,40)+' · Level '+level+' · '+xp+' XP · …'+id.slice(-6)};
  } catch { return null; }
}

// Store only a handle to user/profiles, never to the installation root or individual saves.
async function savedFolder(action, handle) {
  const db=await new Promise((ok,fail)=>{
    const req=indexedDB.open('ProfileSyncFolders',1);
    req.onupgradeneeded=()=>req.result.createObjectStore('folders');
    req.onsuccess=()=>ok(req.result);
    req.onerror=()=>fail(req.error);
  });
  try {
    return await new Promise((ok,fail)=>{
      const tx=db.transaction('folders',action==='get'?'readonly':'readwrite');
      const table=tx.objectStore('folders');
      const req=action==='save'?table.put(handle,memoryKey):
        action==='forget'?table.delete(memoryKey):table.get(memoryKey);
      tx.oncomplete=()=>ok(req.result);
      tx.onabort=()=>fail(tx.error);
    });
  } finally {db.close();}
}

export function init() {
  const options=document.getElementById('ps-local');
  if (!options || options.dataset.bound) return;
  options.dataset.bound='1';
  const input=document.getElementById('ps-folder');
  const pick=document.getElementById('ps-pick');
  const label=document.getElementById('ps-files-info');
  const recall=document.getElementById('ps-recall');
  const forget=document.getElementById('ps-forget');
  const rememberBox=document.getElementById('ps-remember');
  const send=document.getElementById('ps-review');
  const native=typeof window.showDirectoryPicker==='function';
  let saved=null,current=null,busy=false;
  function reset(){
    selected=[];
    options.replaceChildren(new Option('Choose a local character',''));
    options.disabled=true;
    send.hidden=true;
  }
  function controls(){
    pick.disabled=busy;
    recall.disabled=forget.disabled=rememberBox.disabled=busy;
    recall.hidden=forget.hidden=!saved;
    document.getElementById('ps-remember-label').hidden=!native;
    document.getElementById('ps-compat').hidden=native;
    if(saved)recall.textContent=current===saved?'Rescan folder':'Reconnect folder';
    send.hidden=busy||!options.value;
    options.disabled=busy||!selected.length;
  }
  options.onchange=controls;
  function start(){
    busy=true;current=null;reset();controls();
    label.textContent='Checking local characters…';
  }
  async function populate(files){
    const rows=[];
    for (const file of files) {
      if(!options.isConnected)return;
      const row=await describe(file);
      if(row)rows.push(row);
    }
    const ids=new Set();
    for(const row of rows.sort((a,b)=>a.text.localeCompare(b.text))){
      if(ids.has(row.id))continue;
      ids.add(row.id);
      selected.push(row.file);
      options.add(new Option(row.text,String(selected.length-1)));
    }
    if(selected.length===1)options.selectedIndex=1;
    label.textContent=selected.length?
      selected.length+' playable '+(selected.length===1?'character':'characters')+' found. Nothing uploaded.':
      'No playable characters found. Choose SPT_Runtime or its user/profiles folder. Finish character setup and exit any raid first.';
  }
  async function useHandle(dir){
    if(dir.name.toLowerCase()!=='profiles')throw Error('Wrong directory');
    const files=[];
    for await(const entry of dir.values()) {
      if(entry.kind==='file'&&saveFile.test(entry.name)){
        try{files.push(await entry.getFile());}catch{}
      }
    }
    await populate(files);
    current=dir;
  }
  async function scan(action) {
    if(busy)return;
    start();
    try {await action();}
    catch(e){
      reset();
      label.textContent=e.name==='NotAllowedError'?'Folder access was not granted. Choose the folder again.':
        'Could not find user/profiles. Choose the game folder, SPT_Runtime or profiles.';
    } finally {busy=false;controls();}
  }
  async function persist(){
    const keep=rememberBox.checked&&current;
    try{
      await savedFolder(keep?'save':'forget',current);
      saved=keep||null;
    }catch{
      rememberBox.checked=!!saved;
      label.textContent='Browser storage unavailable. Check your site permissions or choose the folder again next time.';
    }
    controls();
  }
  input.onchange=()=>{
    if(!input.files.length)return;
    const list=Array.from(input.files).filter(matchesFile);
    input.value='';
    return scan(()=>populate(list));
  };
  pick.onclick=async()=>{
    if(!native){input.click();return;}
    let dir;
    try{dir=await window.showDirectoryPicker({id:'spt-profiles',mode:'read'});}
    catch(e){if(e.name!=='AbortError')input.click();return;}
    await scan(async()=>{
      await useHandle(await resolveProfiles(dir));
      if(rememberBox.checked && selected.length)await persist();
    });
  };
  rememberBox.onchange=async()=>{
    if(current||!rememberBox.checked)await persist();
  };
  forget.onclick=async()=>{
    rememberBox.checked=false;await persist();
    if(!saved){reset();current=null;label.textContent='Folder forgotten. Your files are unchanged.';controls();}
  };
  recall.onclick=()=>scan(async()=>{
    if(await saved.requestPermission({mode:'read'})!=='granted')throw new DOMException('Denied','NotAllowedError');
    await useHandle(saved);
  });
  reset();controls();
  if(native)scan(async()=>{
    try{saved=await savedFolder('get');}catch{saved=null;}
    rememberBox.checked=!!saved;
    if(!saved){label.textContent='';return;}
    if(await saved.queryPermission({mode:'read'})==='granted')await useHandle(saved);
    else label.textContent='Reconnect to allow read access to the saved profiles folder.';
  });
}
export function chosen(copyName) {
  const val=document.getElementById('ps-local').value;
  if (!val || !selected[val]) throw Error('Select a character first');
  return copyName ? branch(selected[val], copyName) : selected[val];
}
export async function copy(value) {
  try { await navigator.clipboard.writeText(value); return true; }
  catch {
    const field = document.createElement('textarea');
    field.style.position='fixed'; field.style.opacity='0'; field.value=value;
    document.body.append(field);
    try {field.select();return document.execCommand('copy');}
    finally {field.remove();}
  }
}

export function online(){ return true; }
async function branch(file, name) {
  // Fork on the sender so that the solo identity and original file are never uploaded.
  const source = JSON.parse(await file.text(), (k,v) => {
    if (typeof v==='number' && Number.isInteger(v) && !Number.isSafeInteger(v))
      throw Error('This profile contains a number too large to copy safely');
    return v;
  });
  const old=source.info, own=old.id, oldScav=old.scavId, aid=old.aid;
  if (source.characters.pmc._id!==own || source.characters.scav._id!==oldScav ||
      !Number.isSafeInteger(aid) || old.wipe) throw Error('Invalid character');
  function id() {
    return Math.floor(Date.now()/1000).toString(16)+
      Array.from(crypto.getRandomValues(new Uint8Array(8)),n=>n.toString(16).padStart(2,'0')).join('');
  }
  const main=id(), scav=id();
  let account;
  do { account=1000000+crypto.getRandomValues(new Uint32Array(1))[0]%1000000; } while(account===aid);
  const clone=JSON.parse(JSON.stringify(source,(k,v)=>{
    if(v===own)return main;
    if(v===oldScav)return scav;
    if (['aid','KillerAccountId','accountId'].includes(k) && String(v)===String(aid))
      return typeof v==='number'?account:String(account);
    return v;
  }));
  clone.info.username=name;
  clone.characters.pmc.Info.Nickname=name;
  clone.characters.pmc.Info.LowerNickname=name.toLowerCase();
  if (clone.characters.scav.Info && 'MainProfileNickname' in clone.characters.scav.Info)
    clone.characters.scav.Info.MainProfileNickname=name;
  return new Blob([JSON.stringify(clone)],{type:'application/json'});
}
