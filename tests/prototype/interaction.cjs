require('./harness.cjs')(function interactions(){
for(let i=0;i<8;i++){
  state=scene(i);rebuild();fit();paint();profile();assert(valid(state));
  if(i===4)continue;
  for (let k of [0,2,3]){
    sel.r.k=k;rebuild();assert(sel.L>0);assert(Math.abs(sel.gradeAt(sel.handleZ)-sel.r.grade)<1e-5);
    for(let h of sel.hs){let prev=snap();action(h,{x:h.x+18,y:h.y+14});state=JSON.parse(prev);rebuild()}
  }
  chart.onpointerdown(evt({x:530,y:50}));chart.onpointermove(evt({x:530,y:100}));chart.onpointerup();profile();assert(sel.r.grade<scene(i).roads.at(-1).grade)
  console.log(scenes[i],sel.L,sel.r.grade,'passed')
}
state=scene(4);rebuild();fit();choose('draw');for(let p of [[-240,-50],[15,-70],[200,-75]])action(point(p));finish();assert.equal(sel.r.points.length,3);let orig=sel.path;
action(sel.hs[1],{x:0,y:-112});assert.equal(sel.r.points[1].y,-112);$('undo').onclick();assert.equal(sel.r.points[1].y,-70);
choose('divide');action(at(orig,85),at(orig,255));assert.equal(sel.r.type,'divide');del();
choose('split');action(at(orig,55),at(orig,211));assert.equal(sel.r.type,'split');assert.equal(sel.r.run,156);
choose('connect');action(at(orig,134));action(at(orig,285));assert.equal(sel.r.type,'connect');assert(valid(state));
for(let shape of ['straight','loop','curve']){sel.r.shape=shape;rebuild();paint();profile();assert(sel.L>=140)}
console.log('Draw, move, undo, divide, delete, split and connect passed')
})
