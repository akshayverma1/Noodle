// Check the standalone build against the editable sources without overwriting it.
process.chdir(require('node:path').resolve(__dirname, '../..'));
const fs=require('fs'),get=x=>fs.readFileSync(x,'utf8'),put=(x,s)=>fs.writeFileSync(x,s);
const doc=get('prototype/index.html'),css=get('prototype/style.css');
const js=['geometry','through','euler','loops','lanes','instruments','terrain','model','app'].map(x=>get('prototype/'+x+'.js')).join('\n;\n');
const code="(function(){\n'use strict';\nlet Geo,drawTerrain;\n"+js.replace('globalThis.Geo=','Geo=').replace('globalThis.Geo.directedLoop','Geo.directedLoop').replace('globalThis.drawTerrain =','drawTerrain =')+"\n})()";
const full=doc.replace('<link rel="stylesheet" href="style.css">',()=>'<style>\n'+css+'\n</style>').replace(/<script src=[\s\S]+?<\/body>/,()=>'<script>\n'+code+'\n</script>\n</body>');

const normalized=t=>t.replace(/\r\n/g,'\n')
require('node:assert/strict').ok(normalized(full)===normalized(get('prototype/Noodle.html')),'HTML and source differ');
new Function(code);
console.log('Standalone HTML matches the bundled prototype sources.');
