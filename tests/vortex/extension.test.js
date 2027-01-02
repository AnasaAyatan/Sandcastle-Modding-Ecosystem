'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs/promises');
const path=require('node:path');
const os=require('node:os');
const crypto=require('node:crypto');
const ext=require('../../vortex/index.js');
const prefix='Sandcastle-Modding-Ecosystem/';
const sha=b=>crypto.createHash('sha256').update(b).digest('hex').toUpperCase();
const loaderFiles=['winhttp.dll','doorstop_config.ini','.doorstop_version','BepInEx/core/BepInEx.Core.dll',
  'BepInEx/core/BepInEx.Unity.IL2CPP.dll','dotnet/runtime.dll','README.md','LICENSE'];
const payload='inert fixture, not executable';
const inventory={schemaVersion:1,loaderSha256:ext.LOADER_SHA,
  files:loaderFiles.map(p=>({path:p,bytes:Buffer.byteLength(payload),sha256:sha(payload)}))};
async function fixture(t) {
  const root=await fs.mkdtemp(path.join(os.tmpdir(),'scmm-vortex-'));
  t.after(()=>fs.rm(root,{force:true,recursive:true}));
  return root;
}
async function put(root,n,bytes=payload) {
  const f=path.join(root,n);
  await fs.mkdir(path.dirname(f),{recursive:true});
  await fs.writeFile(f,bytes);
}
async function makeLoader(t) {
  const root=await fixture(t);
  for (const n of loaderFiles) await put(root,n);
  return root;
}
async function makeRelease(t,p=prefix,other=[]) {
  const root=await fixture(t);
  const paths=[...ext.REQUIRED_RELEASE.filter(n=>n!=='SHA256SUMS.txt'),...other];
  const sums=paths.map(n=>sha(payload)+'  '+n.replace(/\//g,'\\')).join('\r\n');
  for (const n of paths) await put(root,p+n);
  await put(root,p+'SHA256SUMS.txt','\uFEFF'+sums+'\r\n');
  return {root,files:[...paths,'SHA256SUMS.txt'].map(n=>p+n)};
}
function dest(result) {return result.instructions.map(i=>i.destination.replace(/\\/g,'/'))}
test('registers Steam Windows game, scoped installers, isolated fallback and root type',async()=>{
  const state={settings:{gameMode:{discovered:{sandcastle:{path:path.resolve('fixture-game')}}}}};
  const installers=[], types=[];
  let game;
  const context={registerGame:g=>{game=g},registerInstaller:(...a)=>installers.push(a),
    registerModType:(...a)=>types.push(a),api:{getState:()=>state}};
  assert.equal(ext.register(context,inventory),true);
  assert.equal(game.id,'sandcastle');
  assert.equal(game.queryArgs.steam[0].id,'3216520');
  assert.equal(game.executable(),'Sandcastle.exe');
  assert.equal(game.details.nexusPageId,'sandcastle');
  assert.equal(game.queryModPath(),'SCMM-Vortex-Inbox');
  assert.equal(installers.length,2);
  assert.equal((await installers[0][2](loaderFiles,'other-game')).supported,false);
  assert.equal((await installers[0][2](loaderFiles,'sandcastle')).supported,true);
  assert.equal((await installers[1][2]([prefix+'adapter/SCSE.BepInEx.dll'],'sandcastle')).supported,true);
  assert.equal((await installers[1][2]([prefix+'adapter/SCSE.BepInEx.dll'],'other-game')).supported,false);
  assert.equal(types[0][2]('sandcastle'),true);
  assert.equal(types[0][2]('other-game'),false);
  assert.equal(types[0][3](),state.settings.gameMode.discovered.sandcastle.path);
  assert.equal(await types[0][4]([{type:'copy',destination:'Sandcastle.exe'}]),false);
});
test('reviewed loader bytes map only approved payload and notices',async t=>{
  const root=await makeLoader(t);
  const result=await ext.installLoader(loaderFiles,root,inventory);
  assert.equal(result.instructions.length,loaderFiles.length);
  assert.ok(ext.isReviewedRoot(result.instructions,inventory));
  assert.ok(dest(result).includes('winhttp.dll'));
  assert.ok(dest(result).includes('SCMM-Vortex/Loader-notices/README.md'));
  assert.ok(!dest(result).includes('README.md'));
});
test('loader rejects modified file, missing file, extra file and plugin injection',async t=>{
  const root=await makeLoader(t);
  await fs.writeFile(path.join(root,'winhttp.dll'),'bad');
  await assert.rejects(ext.installLoader(loaderFiles,root,inventory),/size mismatch/);
  await assert.rejects(ext.installLoader(loaderFiles.slice(1),root,inventory),/file set/);
  await assert.rejects(ext.installLoader([...loaderFiles,'Sandcastle.exe'],root,inventory),/file set/);
  await assert.rejects(ext.installLoader([...loaderFiles,'BepInEx/plugins/mod.dll'],root,inventory),/file set/);
});
test('loader rejects counterfeit inventory, duplicate records and plugin paths',()=>{
  assert.throws(()=>ext.validateLoaderInventory({...inventory,loaderSha256:'0'.repeat(64)}));
  assert.throws(()=>ext.validateLoaderInventory({...inventory,files:[...inventory.files,inventory.files[0]]}));
  assert.throws(()=>ext.validateLoaderInventory({...inventory,files:[...inventory.files,{...inventory.files[0],path:'BepInEx/plugins/bad.dll'}]}));
});
for(const p of [prefix,'']) test('combined framework routes original ZIP '+(p?'with wrapper':'flat'),async t=>{
  const {root,files}=await makeRelease(t,p,['manager/SCSE.Core.dll','cli/SCMM.Cli.deps.json']);
  const result=await ext.installRelease(files,root);
  assert.ok(ext.isReviewedRoot(result.instructions,inventory));
  const targets=dest(result);
  assert.ok(targets.includes('BepInEx/plugins/SCSE/SCSE.BepInEx.dll'));
  assert.ok(targets.includes('SCMM-Vortex/Framework/manager/SCMM.Desktop.exe'));
  assert.ok(targets.includes('SCMM-Vortex/Framework/manager/compatibility/builds.json'));
  assert.ok(targets.includes('SCMM-Vortex/Framework/cli/SCMM.Cli.dll'));
  assert.ok(!targets.some(n=>n.endsWith('Install.ps1')||n.endsWith('SHA256SUMS.txt')));
});
async function makeRuntime(t,p=prefix,extra=[]) {
  const root=await fixture(t);
  const paths=[...ext.REQUIRED_RUNTIME.filter(n=>n!=='SHA256SUMS.txt'),...extra];
  for (const n of paths) await put(root,p+n);
  await put(root,p+'SHA256SUMS.txt',paths.map(n=>sha(payload)+'  '+n).join('\n')+'\n');
  return {root,files:[...paths,'SHA256SUMS.txt'].map(n=>p+n)};
}
for (const p of [prefix,'']) test('runtime-only archive maps exactly three plugins and two notices '+(p?'with wrapper':'flat'),async t=>{
  const {root,files}=await makeRuntime(t,p);
  const result=await ext.installRelease(files,root);
  assert.ok(ext.isReviewedRoot(result.instructions,inventory));
  assert.equal(result.instructions.length,5);
  assert.equal(dest(result).filter(n=>n.startsWith('BepInEx/plugins/SCSE/')).length,3);
  assert.ok(dest(result).includes('SCMM-Vortex/Runtime-notices/LICENSE'));
  assert.ok(!dest(result).some(n=>n.startsWith('SCMM-Vortex/Framework/')));
  assert.equal(ext.isReviewedRoot(result.instructions.slice(1),inventory),false);
});
test('runtime-only archive rejects additions, missing files and wrong bytes',async t=>{
  const bad=await makeRuntime(t,prefix,['manager/SCMM.Desktop.exe']);
  await assert.rejects(ext.installRelease(bad.files,bad.root),/layout/);
  const good=await makeRuntime(t);
  await assert.rejects(ext.installRelease(good.files.filter(n=>!n.endsWith('SCSE.Sdk.dll')),good.root),/layout/);
  await put(good.root,prefix+'adapter/SCSE.Sdk.dll','changed');
  await assert.rejects(ext.installRelease(good.files,good.root),/checksum mismatch/);
});
test('combined archive fails closed on extra executable or unlisted file',async t=>{
  const {root,files}=await makeRelease(t,prefix,['manager/evil.exe']);
  await assert.rejects(ext.installRelease(files,root),/layout/);
});
test('combined archive fails closed on changed file',async t=>{
  const {root,files}=await makeRelease(t);
  await put(root,prefix+'adapter/SCSE.BepInEx.dll','changed bytes');
  await assert.rejects(ext.installRelease(files,root),/checksum mismatch/);
});
test('combined archive fails closed on missing or duplicate checksum',async t=>{
  const {root,files}=await makeRelease(t);
  await put(root,prefix+'SHA256SUMS.txt',sha(payload)+'  README.md\n'+sha(payload)+'  README.md');
  await assert.rejects(ext.installRelease(files,root),/Duplicate/);
  await put(root,prefix+'SHA256SUMS.txt',sha(payload)+'  README.md');
  await assert.rejects(ext.installRelease(files,root),/differs/);
});
test('root matcher refuses partial or unexpected targets and non-copy instructions',async t=>{
  const {root,files}=await makeRelease(t);
  const good=(await ext.installRelease(files,root)).instructions;
  assert.equal(ext.isReviewedRoot(good.slice(1),inventory),false);
  assert.equal(ext.isReviewedRoot([...good,{type:'copy',destination:'Sandcastle.exe'}],inventory),false);
  assert.equal(ext.isReviewedRoot([...good,{type:'generatefile',destination:'anything'}],inventory),false);
  assert.equal(ext.isReviewedRoot([...good,good[0]],inventory),false);
});
test('rejects archive traversal, absolute path, devices, ADS, case collision and file-directory collision',()=>{
  for (const p of ['../winhttp.dll','/absolute','C:\\foo','x/../x','x:stream','x/CON.txt','x.','./x','x//x'])
    assert.throws(()=>ext.fileMap([p]),undefined,p);
  assert.throws(()=>ext.fileMap(['x/Foo.dll','x/foo.dll']));
  assert.throws(()=>ext.fileMap(['x/Foo.dll','X/bar.dll']));
  assert.throws(()=>ext.fileMap(['x','x/Foo.dll']));
  assert.throws(()=>ext.fileMap(['x/','x/']));
  assert.equal(ext.fileMap(['x/','x/Foo.dll']).size,1);
});
test('rejects linked extracted files',async t=>{
  if (process.platform==='win32') return t.skip('Symlink creation requires Windows developer mode or privilege');
  const root=await makeLoader(t);
  await fs.unlink(path.join(root,'winhttp.dll'));
  await fs.symlink(path.join(root,'dotnet/runtime.dll'),path.join(root,'winhttp.dll'));
  await assert.rejects(ext.installLoader(loaderFiles,root,inventory),/Invalid extracted file/);
});

async function makePlayer(t,p=prefix,extra=[]) {
  const root=await fixture(t);
  const paths=[...ext.REQUIRED_PLAYER.filter(n=>n!=='SHA256SUMS.txt'),...extra];
  for (const n of paths) await put(root,p+n);
  await put(root,p+'SHA256SUMS.txt',paths.map(n=>sha(payload)+'  '+n).join('\n')+'\n');
  return {root,files:[...paths,'SHA256SUMS.txt'].map(n=>p+n)};
}
for (const p of [prefix,'']) test('player archive maps adapters and desktop '+(p?'with wrapper':'flat'),async t=>{
  const {root,files}=await makePlayer(t,p);
  const result=await ext.installRelease(files,root);
  assert.equal(result.instructions.length,ext.REQUIRED_PLAYER.length-1);
  assert.ok(ext.isReviewedRoot(result.instructions,inventory));
  assert.ok(dest(result).includes('SCMM-Vortex/Framework/manager/SCMM.Desktop.exe'));
  assert.ok(dest(result).includes('SCMM-Vortex/Framework/APPHOST-NOTICES.md'));
  assert.equal(dest(result).filter(n=>n.startsWith('BepInEx/plugins/SCSE/')).length,3);
  assert.ok(!dest(result).some(n=>/\/(cli|sdk)\//.test(n)));
  assert.equal(ext.isReviewedRoot(result.instructions.slice(1),inventory),false);
  assert.equal(ext.isReviewedRoot([...result.instructions,{type:'copy',source:'evildoer.exe',destination:'Sandcastle.exe'}],inventory),false);
});
test('player archive rejects additions, omissions and modified payload',async t=>{
  const bad=await makePlayer(t,prefix,['manager/evil.exe']);
  await assert.rejects(ext.installRelease(bad.files,bad.root),/layout/);
  const good=await makePlayer(t);
  await assert.rejects(ext.installRelease(good.files.filter(n=>!n.endsWith('APPHOST-NOTICES.md')),good.root),/layout/);
  await put(good.root,prefix+'manager/SCMM.Desktop.dll','changed');
  await assert.rejects(ext.installRelease(good.files,good.root),/checksum mismatch/);
});
