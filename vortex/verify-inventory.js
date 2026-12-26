'use strict';
const path=require('path');
const root=path.resolve(process.argv[2]);
require(path.join(root,'index.js')).validateLoaderInventory(require(path.join(root,'loader-inventory.json')));
console.log('Reviewed loader inventory validated.');
