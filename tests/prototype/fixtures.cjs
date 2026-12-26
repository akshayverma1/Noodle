'use strict';
const fs = require('node:fs'), path = require('node:path'), assert = require('node:assert/strict');
const root = path.resolve(__dirname, '../..');
const source = file => fs.readFileSync(path.join(root,'prototype',file),'utf8');
const scripts = [...source('index.html').matchAll(/<script[^>]*\bsrc="([^"?]+\.js)/g)]
  .map(m=>m[1]).filter(n=>!['app.js','terrain.js','instruments.js'].includes(n));
const {scene,compute,Geo} = Function(scripts.map(source).join('\n;\n')+'\n;return {scene,compute,Geo};')();
const cases = [
  ['first-connect',6,{grade:0}], ['first-straight',6,{grade:0,laneB:2,shape:'straight',comb:false}],
  ['connect',6,{}], ['connect-lanes',6,{laneA:3,laneB:2}],
  ['flyover',2,{}], ['bend',2,{bend:24,grade:-3}],
  ['loop-40',7,{}], ['loop-fixed',7,{fixedEnds:true}], ['loop-15',7,{radius:15}],
  ['loop-72',7,{radius:72}], ['loop-left',3,{}], ['loop-crossing',7,{loopSide:-1}],
  ['loop-eased',7,{k:3}], ['split',0,{}], ['split-down',0,{grade:-4}],
  ['divide',1,{}], ['through',5,{}]
];
const write = process.argv.includes('--write');
const file = name => path.join(root, 'tests', 'fixtures', name+'.json');
function compare(a, b, key) {
  if (typeof a === 'number') {
    assert.ok(Number.isFinite(a) && Number.isFinite(b) && Math.abs(a-b)<1e-5,
      key+' expected '+b+' got '+a);
  } else if (a && typeof a === 'object') {
    assert.deepEqual(Object.keys(a).sort(), Object.keys(b).sort(), key);
    for (const k of Object.keys(a)) compare(a[k], b[k], key+'.'+k);
  } else assert.equal(a,b,key);
}
function fixture(name,obj) {
  const json = JSON.stringify(obj, (k,v)=>{
    if(typeof v === 'number') assert.ok(Number.isFinite(v),name+'.'+k);
    return v;
  },2)+'\n';
  if (write) fs.writeFileSync(file(name),json);
  else compare(JSON.parse(json),JSON.parse(fs.readFileSync(file(name),'utf8')),name);
}
function pick(o,keys) {
  return o && Object.fromEntries(keys.split(' ').map(key=>[key,o[key]]));
}
function samples(p,z) {
  return Array.from({length:33},(_,i)=>{
    const d=Geo.len(p)*i/32;
    const {x,y,tx,ty}=Geo.at(p,d);
    return {d,x,y,tx,ty,curvature:Geo.curvature(p,d),z:z?.(d)};
  });
}
const expected={};
for (const [name,i,patch] of cases) {
  const s=scene(i);
  Object.assign(s.roads.find(r=>r.id===s.sel),patch);
  if (name.startsWith('first-')) {
    s.roads=s.roads.filter(r=>[1,2,s.sel].includes(r.id));
    const b=name==='first-straight'?0:-60;
    s.roads[0].points=[{x:-350,y:0},{x:0,y:0}];
    s.roads[1].points=[{x:200,y:b},{x:550,y:b}];
  }
  fixture(name,s);
  const g=compute(s.roads).get(s.sel), p=g.path;
  const anchor=q=>pick(q,'x y id d dir curv curvRate');
  expected[name]={
    selected:s.sel, ...pick(g,'L z0 z1 mark handleZ'),
    A:anchor(g.A), B:anchor(g.B),
    layout:pick(g.layout,'shiftA shiftB minRadius radius fixed fit'),
    ...pick(p,'spiral easeFallback simple'),
    circle:pick(p.circle,'x y r sweep'), crossing:pick(p.crossing,'x y from to'),
    pieces:p.pieces?.map(piece=>pick(piece,'start end length eased rate0 rate1')),
    samples:samples(p,g.z), leftSamples:g.left?samples(g.left):undefined
  };
}
fixture('expected',expected);
console.log(cases.length+' portable projects and geometry baselines '+(write?'written':'verified'));

const projects=cases.map(([name])=>JSON.parse(fs.readFileSync(file(name),'utf8')));
require('./harness.cjs')(function loading(){
  for (const project of projectFiles){
    state=JSON.parse(JSON.stringify(project));
    assert(valid(state));
    rebuild();fit();paint();profile();
    assert.equal(sel.r.id,project.sel);
  }
  console.log('All reference projects passed the prototype import and redraw checks.');
},projects);
