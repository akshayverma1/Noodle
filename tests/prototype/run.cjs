'use strict';
const path = require('node:path');
const {spawnSync} = require('node:child_process');
for (const [name,...args] of [
  ['standalone'], ['fixtures'], ['interaction'], ['connections'], ['eased'],
  ['loop-study'], ['loop-geometry','--all','--reverse']
]) {
  console.log('\nRunning '+name);
  const p = spawnSync(process.execPath,[path.join(__dirname,name+'.cjs'), ...args],
                      {cwd:path.resolve(__dirname,'../..'),stdio:'inherit'});
  if (p.error) throw p.error;
  if (p.status!==0) process.exit(p.status??1);
}
console.log('\nAll Noodle prototype checks passed.');
