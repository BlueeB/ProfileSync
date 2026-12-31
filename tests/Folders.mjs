// Run with Node 22+ from any working directory. Uses no real files or network.
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
const js=await readFile(new URL('../Browser.js',import.meta.url));
const {describe,matchesFile,resolveProfiles}=await import('data:text/javascript;base64,'+js.toString('base64'));
const id='a'.repeat(24), scavId='b'.repeat(24), aid=321;
const fixture={info:{id,scavId,aid,username:'Lab',wipe:false},spt:{},characters:{
  pmc:{_id:id,aid,savage:scavId,Info:{Nickname:'Lab',Level:8,Experience:42000},Inventory:{items:[]},Quests:[]},
  scav:{_id:scavId,aid}}};
const name=id+'.json';
function file(obj=fixture){return new File([JSON.stringify(obj)],name);}
const candidate=dir=>matchesFile({name,size:32,webkitRelativePath:dir+'/'+name});
for(const dir of ['My Game/SPT_Runtime/user/profiles','SPT_Runtime/user/profiles','profiles']) assert(candidate(dir));
for(const dir of ['My Game/backup/SPT_Runtime/user/profiles','SPT_Runtime/user/credentials','profiles/backups','SPT_Runtime/user/ProfileSync/Backups']) assert(!candidate(dir));
assert.equal((await describe(file())).id,id);
assert.equal(await describe(file({...fixture,info:{...fixture.info,username:'headless_test'}})),null);
assert.equal(await describe(file({...fixture,inraid:{location:'raid'}})),null);
const handle=(name,child)=>({name,getDirectoryHandle:async expected=>{assert.equal(expected,child.name);return child;}});
const profiles=handle('profiles'), runtime=handle('SPT_Runtime',handle('user',profiles)),game=handle('My game',runtime);
for(const root of [profiles,runtime,game]) assert.equal(await resolveProfiles(root),profiles);
console.log('PASS folder boundaries, profile eligibility and all three entry points');