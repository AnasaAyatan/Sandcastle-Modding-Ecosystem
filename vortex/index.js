'use strict';

// Optional Sandcastle game extension. Vortex owns deployment; SCMM owns the
// explicit runtime approvals. No automatic execution, downloads or save writes.
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const GAME_ID = 'sandcastle';
const APP_ID = '3216520';
const MOD_TYPE = 'sandcastle-reviewed-root';
const PREFIX = 'Sandcastle-Modding-Ecosystem/';
const TOOLS = 'SCMM-Vortex/Framework/';
const ADAPTER = ['SCSE.BepInEx.dll', 'SCSE.Runtime.dll', 'SCSE.Sdk.dll'];
const LOADER_SHA = '0DB23E255F957D8C8E1EB5FA4C3A02487B14B9440EB2864ABF30E9EC76CA1F60';
const ROOT_LOADER = new Set(['winhttp.dll', 'doorstop_config.ini', '.doorstop_version',
  'changelog.txt', 'doorstop_license.txt', 'LICENSE', 'LICENSE.txt', 'README.md']);
const REQUIRED_LOADER = ['winhttp.dll', 'doorstop_config.ini', 'BepInEx/core/BepInEx.Core.dll',
  'BepInEx/core/BepInEx.Unity.IL2CPP.dll'];
const REQUIRED_RELEASE = [...ADAPTER.map(n => 'adapter/' + n),
  'manager/SCMM.Desktop.exe', 'manager/SCMM.Desktop.dll', 'manager/SCMM.Desktop.runtimeconfig.json',
  'manager/compatibility/builds.json', 'cli/SCMM.Cli.dll', 'cli/SCMM.Cli.runtimeconfig.json',
  'sdk/SCSE.Sdk.dll', 'sdk/SDK.md', 'sdk/MANAGED-MODS.md', 'sdk/ExamplePlugins.cs',
  'compatibility/builds.json', 'README.md', 'Install.ps1', 'SHA256SUMS.txt'];
const REQUIRED_RUNTIME = [...ADAPTER.map(n => 'adapter/' + n),
  'README.md', 'LICENSE', 'SHA256SUMS.txt'];
// Player package: exact game adapter and standalone desktop manager only.
const REQUIRED_PLAYER = [...REQUIRED_RUNTIME, 'APPHOST-NOTICES.md',
  ...['SCMM.Desktop.exe','SCMM.Desktop.dll','SCMM.Desktop.deps.json','SCMM.Desktop.runtimeconfig.json',
      'SCMM.Infrastructure.dll','SCSE.Core.dll','SCSE.ManagedHost.dll','SCSE.Runtime.dll','SCSE.Sdk.dll',
      'compatibility/builds.json'].map(n=>'manager/'+n)];
const HASH = /^[A-F0-9]{64}$/;

function canonical(source, directory = false) {
  if (typeof source !== 'string' || source.length > 512) throw Error('Unsafe archive path');
  const n = source.replace(/\\/g, '/').replace(directory ? /\/$/ : /$^/, '');
  const segments = n.split('/');
  if (segments.some(s => !/^[A-Za-z0-9._+-]{1,120}$/.test(s) ||
      s === '.' || s === '..' || s.endsWith('.') ||
      /^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)/i.test(s))) throw Error('Unsafe archive path: ' + n);
  return n;
}
function fileMap(files) {
  if (!Array.isArray(files) || files.length > 5000) throw Error('Invalid archive file count');
  const all = new Map(), names = new Map(), result = new Map();
  for (const raw of files) {
    const directory = /[\\/]$/.test(raw);
    const n = canonical(raw, directory);
    if (all.has(n.toLowerCase())) throw Error('Duplicate archive entry: ' + n);
    all.set(n.toLowerCase(), n);
    const parts = n.split('/');
    for (let i = 1; i <= parts.length; i++) {
      const p = parts.slice(0, i).join('/'), isDir = i < parts.length || directory, key = p.toLowerCase();
      const prev = names.get(key);
      if (prev && (prev.path !== p || prev.directory !== isDir)) throw Error('Case or file/directory collision: ' + p);
      names.set(key, {path:p, directory:isDir});
    }
    if (!directory) result.set(n, raw);
  }
  return result;
}
function loaderAllowed(n) {
  const parts = n.split('/');
  return parts.length === 1 ? ROOT_LOADER.has(n) :
    parts[0] === 'dotnet' || (parts[0] === 'BepInEx' && parts[1].toLowerCase() !== 'plugins');
}
function loaderDestination(n) {
  // Keep descriptive files away from possibly-owned root README/LICENSE names.
  return ROOT_LOADER.has(n) && !['winhttp.dll','doorstop_config.ini','.doorstop_version'].includes(n)
    ? 'SCMM-Vortex/Loader-notices/' + n : n;
}
function releaseAllowed(n) {
  if (REQUIRED_RELEASE.includes(n)) return true;
  // Framework-dependent publish: original assemblies and debug symbols only.
  return /^(manager|cli)\/(?:SCMM\.(?:Cli|Desktop|Infrastructure)|SCSE\.(?:Core|Sdk|Runtime|ManagedHost))\.(?:dll|exe|pdb|deps\.json|runtimeconfig\.json)$/.test(n);
}
function releaseDestination(n) {
  if (n.startsWith('adapter/')) return 'BepInEx/plugins/SCSE/' + n.slice(8);
  // Neither the manual installer nor its relative-path checksum list is useful
  // after Vortex has mapped the archive. Never offer two install owners.
  if (n === 'Install.ps1' || n === 'SHA256SUMS.txt') return null;
  return TOOLS + n;
}
function runtimeDestination(n) {
  if (ADAPTER.some(a=>n==='adapter/'+a)) return releaseDestination(n);
  // Keep runtime notices separate from the combined tool tree.
  if (n==='README.md' || n==='LICENSE') return 'SCMM-Vortex/Runtime-notices/' + n;
  return null;
}
function exactSet(a, b) {
  return a.length === b.length && a.every(x => b.includes(x));
}
function validateLoaderInventory(doc) {
  if (!doc || doc.schemaVersion !== 1 || doc.loaderSha256 !== LOADER_SHA ||
      !Array.isArray(doc.files) || doc.files.length > 4096) throw Error('Invalid reviewed loader inventory');
  const map = new Map();
  for (const f of doc.files) {
    if (canonical(f.path) !== f.path || !loaderAllowed(f.path) || !HASH.test(f.sha256) ||
        !Number.isSafeInteger(f.bytes) || f.bytes < 0 || f.bytes > 128*1024*1024)
      throw Error('Invalid loader inventory entry');
    if (map.has(f.path.toLowerCase())) throw Error('Duplicate loader inventory entry');
    map.set(f.path.toLowerCase(), f);
  }
  if (!REQUIRED_LOADER.every(n => map.get(n.toLowerCase())?.path === n)) throw Error('Incomplete loader inventory');
  fileMap(doc.files.map(f=>f.path));
  return doc.files;
}
async function regular(root, rel) {
  // Vortex supplies the extraction directory. Refuse links in the extracted
  // tree and never follow archive paths outside that directory.
  let current = root;
  const rootInfo = await fs.promises.lstat(current);
  if (!rootInfo.isDirectory() || rootInfo.isSymbolicLink()) throw Error('Invalid extraction root');
  const parts = rel.split('/');
  for (let i=0;i<parts.length;i++) {
    current = path.join(current, parts[i]);
    const stat = await fs.promises.lstat(current);
    if (stat.isSymbolicLink() || (i === parts.length-1 ? !stat.isFile() : !stat.isDirectory()))
      throw Error('Invalid extracted file: ' + rel);
  }
  return current;
}
async function digest(root, rel, expectedBytes) {
  const file = await regular(root, rel);
  const info = await fs.promises.stat(file);
  if (info.size > 128*1024*1024 || (expectedBytes !== undefined && info.size !== expectedBytes))
    throw Error('Extracted file size mismatch: ' + rel);
  const hash = crypto.createHash('sha256');
  for await (const chunk of fs.createReadStream(file)) hash.update(chunk);
  return hash.digest('hex').toUpperCase();
}
function copy(source, destination) {
  return { type: 'copy', source, destination: destination.split('/').join(path.sep) };
}
async function installLoader(files, root, inventory) {
  const listing = fileMap(files), expected = validateLoaderInventory(inventory);
  if (!exactSet([...listing.keys()], expected.map(f=>f.path))) throw Error('Not the reviewed BepInEx 794 file set');
  for (const f of expected) if (await digest(root, f.path, f.bytes) !== f.sha256)
    throw Error('Not the reviewed BepInEx 794 bytes: ' + f.path);
  return {instructions: expected.map(f=>copy(listing.get(f.path), loaderDestination(f.path)))};
}
async function installRelease(files, root) {
  const listing = fileMap(files);
  // Existing candidate has one top-level folder. Allow Vortex to provide
  // the same contents flat, but never accept arbitrary outer prefixes.
  const prefixed = listing.has(PREFIX + 'SHA256SUMS.txt');
  const prefix = prefixed ? PREFIX : '';
  const relatives = [...listing.keys()].map(n=>{
    if (!n.startsWith(prefix)) throw Error('Mixed archive roots');
    return n.slice(prefix.length);
  });
  const runtime = exactSet(relatives, REQUIRED_RUNTIME);
  const player = exactSet(relatives, REQUIRED_PLAYER);
  if (!runtime && !player && (!REQUIRED_RELEASE.every(n=>relatives.includes(n)) || relatives.some(n=>!releaseAllowed(n))))
    throw Error('Unrecognized SCSE/SCMM release layout');
  const checksumFile = await regular(root, prefix + 'SHA256SUMS.txt');
  if ((await fs.promises.stat(checksumFile)).size > 65536) throw Error('Invalid checksum list size');
  const lines = (await fs.promises.readFile(checksumFile,'utf8')).replace(/^\uFEFF/,'').split(/\r?\n/).filter(Boolean);
  const expected = new Map();
  for (const line of lines) {
    const m = /^([A-F0-9]{64})  (.+)$/.exec(line);
    if (!m) throw Error('Invalid release checksum record');
    const n = canonical(m[2]);
    if (expected.has(n) || n === 'SHA256SUMS.txt') throw Error('Duplicate or self checksum');
    expected.set(n,m[1]);
  }
  if (!exactSet([...expected.keys()], relatives.filter(n=>n!=='SHA256SUMS.txt'))) throw Error('Release checksum list differs from archive');
  for (const [n,hash] of expected) if (await digest(root,prefix+n)!==hash) throw Error('Release checksum mismatch: '+n);
  const destination = runtime ? runtimeDestination : releaseDestination;
  return {instructions: relatives.filter(n=>destination(n)!==null)
    .map(n=>copy(listing.get(prefix+n),destination(n)))};
}
function isReviewedRoot(instructions, inventory) {
  try {
    if (!Array.isArray(instructions) || !instructions.length || instructions.some(i=>i.type!=='copy')) return false;
    const destinations = [...fileMap(instructions.map(i=>i.destination)).keys()];
    if (destinations.length!==instructions.length) return false;
    if (exactSet(destinations,validateLoaderInventory(inventory).map(f=>loaderDestination(f.path)))) {
      return instructions.every(i=>loaderAllowed(canonical(i.source)) &&
        loaderDestination(canonical(i.source))===canonical(i.destination));
    }
    const runtimeRequired = REQUIRED_RUNTIME.map(runtimeDestination).filter(Boolean);
    if (exactSet(destinations, runtimeRequired)) {
      return instructions.every(i=>{
        const source=canonical(i.source);
        const n=source.startsWith(PREFIX)?source.slice(PREFIX.length):source;
        return REQUIRED_RUNTIME.includes(n) && runtimeDestination(n)===canonical(i.destination);
      });
    }
    const playerRequired = REQUIRED_PLAYER.map(releaseDestination).filter(Boolean);
    if (exactSet(destinations, playerRequired)) {
      return instructions.every(i=>{
        const source=canonical(i.source);
        const n=source.startsWith(PREFIX)?source.slice(PREFIX.length):source;
        return REQUIRED_PLAYER.includes(n) && releaseDestination(n)===canonical(i.destination);
      });
    }
    const releaseRequired = REQUIRED_RELEASE.map(releaseDestination).filter(Boolean);
    return releaseRequired.every(n=>destinations.includes(n)) && instructions.every(i=>{
      const source=canonical(i.source);
      const n=source.startsWith(PREFIX)?source.slice(PREFIX.length):source;
      return releaseAllowed(n) && releaseDestination(n)===canonical(i.destination);
    }) && destinations.every(n=>
      ADAPTER.some(a=>n==='BepInEx/plugins/SCSE/'+a) ||
      (n.startsWith(TOOLS) && releaseAllowed(n.slice(TOOLS.length)) && releaseDestination(n.slice(TOOLS.length))===n));
  } catch (_) { return false; }
}
function register(context, inventory) {
  validateLoaderInventory(inventory);
  context.registerGame({
    id: GAME_ID, name: 'Sandcastle', mergeMods: true, logo:'gameart.png',
    executable:()=> 'Sandcastle.exe',
    requiredFiles:['Sandcastle.exe','GameAssembly.dll','UnityPlayer.dll',
      path.join('Sandcastle_Data','il2cpp_data','Metadata','global-metadata.dat')],
    queryArgs:{steam:[{id:APP_ID}]},
    // All unknown archives land in a non-executable inbox, not the game root
    // or plugins. Import native SCSE mod packages using SCMM, not Vortex.
    queryModPath:()=> 'SCMM-Vortex-Inbox',
    setup: async discovery => {
      if (!discovery || !discovery.path || !path.isAbsolute(discovery.path))
        throw Error('Discover Sandcastle in Vortex first');
      const inbox=path.join(discovery.path,'SCMM-Vortex-Inbox');
      await fs.promises.mkdir(inbox,{recursive:true});
      const info=await fs.promises.lstat(inbox);
      if (!info.isDirectory() || info.isSymbolicLink()) throw Error('Invalid Vortex inbox directory');
    },
    environment:{SteamAPPId:APP_ID},
    details:{steamAppId:Number(APP_ID),nexusPageId:GAME_ID,
      hashFiles:['Sandcastle.exe','GameAssembly.dll','UnityPlayer.dll',
        path.join('Sandcastle_Data','il2cpp_data','Metadata','global-metadata.dat')]}
  });
  context.registerInstaller('sandcastle-reviewed-loader', 20,
    async (files,gameId)=>({supported:gameId===GAME_ID && files.some(f=>f.toLowerCase()==='winhttp.dll' ||
      /(?:^|[\\/])bepinex\.unity\.il2cpp\.dll$/i.test(f)),requiredFiles:[]}),
    (files,destinationPath)=>installLoader(files,destinationPath,inventory));
  context.registerInstaller('sandcastle-combined-framework', 21,
    async (files,gameId)=>({supported:gameId===GAME_ID && files.some(f=>
      /(?:^|[\\/])adapter[\\/]SCSE\.BepInEx\.dll$/i.test(f)),requiredFiles:[]}),
    installRelease);
  context.registerModType(MOD_TYPE, 20, gameId=>gameId===GAME_ID, ()=>{
    const discovered = context.api.getState().settings.gameMode.discovered[GAME_ID];
    if (!discovered || !discovered.path || !path.isAbsolute(discovered.path)) throw Error('Discover Sandcastle in Vortex first');
    return discovered.path;
  },async instructions=>isReviewedRoot(instructions,inventory),{name:'Sandcastle reviewed framework / loader'});
  return true;
}
function init(context) { return register(context, require('./loader-inventory.json')); }
module.exports = {default:init, register, installLoader, installRelease, fileMap, isReviewedRoot,
  validateLoaderInventory, loaderDestination, releaseDestination, LOADER_SHA, REQUIRED_RELEASE, REQUIRED_RUNTIME, REQUIRED_PLAYER};
