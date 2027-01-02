'use strict';
// Exercise the same install mapping as Vortex against a real extracted package.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const extension = require('../../vortex/index.js');
const root = path.resolve(process.argv[2]);
const files = fs.readdirSync(root, {recursive:true})
  .filter(name => fs.lstatSync(path.join(root, name)).isFile());
extension.installRelease(files, root).then(({instructions}) => {
  const runtimeOnly = !files.some(n=>n.endsWith('Install.ps1'));
  assert.equal(instructions.length, files.length - (runtimeOnly ? 1 : 2));
  assert.equal(instructions.filter(i => i.destination.replaceAll('\\','/').startsWith('BepInEx/plugins/SCSE/')).length, 3);
  const {validateLoaderInventory,isReviewedRoot} = extension;
  // The installer must also map this archive through the reviewed root type.
  const loader = {schemaVersion:1,loaderSha256:extension.LOADER_SHA,files:
    ['winhttp.dll','doorstop_config.ini','BepInEx/core/BepInEx.Core.dll','BepInEx/core/BepInEx.Unity.IL2CPP.dll']
    .map(path=>({path,sha256:'0'.repeat(64),bytes:0}))};
  validateLoaderInventory(loader);
  assert.ok(isReviewedRoot(instructions,loader));
  console.log('Verified Vortex mappings:', instructions.length);
}).catch(error => { console.error(error); process.exitCode = 1; });
