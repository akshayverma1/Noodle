require('./harness.cjs')(function verify(){
 let maxError=0,maxPosition=0,maxHeading=0,maxJoin=0,count=0,n=0;
 function check(A,B,p){
   assert(p.spiral&&p.pieces.length);
   maxPosition=Math.max(maxPosition,dist(p[0],A),dist(p.at(-1),B));
   let d=0,u=at(p,d),prev=A.curv,rate=A.curvRate||0;
   maxHeading=Math.max(maxHeading,Math.hypot(u.tx-A.dir.x,u.ty-A.dir.y));
   for(let span of p.pieces){
     let ds=span.length/span.count;
     assert(Math.abs(rate-(span.rate0||0))<1e-9);
     rate=span.rate1||0;
     assert(Math.abs(span.start-span.end)<1e-10||span.eased);

     maxJoin=Math.max(maxJoin,Math.abs(span.start-prev));
     for(let i=0;i<span.count;i++){
       let j=i+span.first;
       d+=dist(p[j],p[j+1]); let v=at(p,d);
       let observed=Math.atan2(u.tx*v.ty-u.ty*v.tx,u.tx*v.tx+u.ty*v.ty)/ds;
       let target=(Geo.pieceValue(span,i/span.count)+4*Geo.pieceValue(span,(i+.5)/span.count)+Geo.pieceValue(span,(i+1)/span.count))/6;
       maxError=Math.max(maxError,Math.abs(observed-target));u=v;count++;
     }
     prev=span.end;
   }
   assert(Math.abs(rate-(B.curvRate||0))<1e-9);maxJoin=Math.max(maxJoin,Math.abs(prev-B.curv));
   maxHeading=Math.max(maxHeading,Math.hypot(u.tx-B.dir.x,u.ty-B.dir.y));n++;
 }
 function end(x,i,k){let t=i*Math.PI/12;return{x,y:0,dir:{x:Math.cos(t),y:Math.sin(t)},curv:k/175}}
 for(let i=-6;i<=6;i++)for(let j=-6;j<=6;j++)for(let k of [-1,0,1])for(let l of [-1,0,1]){
  const A=end(0,i,k),B=end(175,j,l);A.curvRate=i*1e-6;B.curvRate=-j*1e-6;check(A,B,Geo.eulerFit(A,B,.26,true));
 }
 for(let preset of [2,3,6]){
  state=scene(preset);for(let r of state.roads)if(r.type==="connect")r.k=3;rebuild();fit();for(let g of data.values())if(g.r.type==='connect')check(g.A,g.B,g.path);
 }
 for(let bend of [-125,-60,-5,5,60,125]){sel.r.bend=bend;rebuild();check(sel.A,sel.B,sel.path)}
 state=scene(6);state.roads.at(-1).k=3;rebuild();fit();let g=sel;
 let other=anchor(sel.a,sel.a.L,3);
 action(sel.hs[0],other);assert.equal(sel.A.id,3);assert(dist(other,sel.A)<1e-6);
 assert.equal(sel.B.id,1);check(sel.A,sel.B,sel.path);
 $('undo').onclick();assert.equal(sel.A.id,2);$('redo').onclick();assert.equal(sel.A.id,3);
 changeInput({target:{dataset:{lane:'B'},value:'2'}},true);assert.equal(sel.B.id,2);check(sel.A,sel.B,sel.path);
 choose('connect');action(anchor(g.a,g.a.L,1));action(anchor(g.b,0,3));sel.r.k=3;rebuild();assert.equal(sel.A.id,1);assert.equal(sel.B.id,3);
 assert(valid(JSON.parse(snap())));check(sel.A,sel.B,sel.path);
 state=scene(2);rebuild();fit();
 changeInput({target:{dataset:{lane:'A'},value:'-2'}},true);assert.equal(sel.A.id,-2);assert(sel.A.dir.x<0);
 state=scene(3);state.roads.at(-1).k=3;rebuild();fit();let A=sel.A,B=sel.B;
 let midLeft=at(sel.path,sel.L*.5);
 document.querySelector('aside').onclick({target:{closest:()=>({dataset:{key:'loopSide',val:'1'}})}});
 assert.equal(sel.r.loopSide,1);assert(dist(A,sel.A)+dist(B,sel.B)<1e-7);assert(dist(midLeft,at(sel.path,sel.L*.5))>90);
 check(sel.A,sel.B,sel.path);
 let road=makeRoad(1,[[0,0],[500,0]],3,false),ramp={type:'split',t:.3,id:2,side:1,parent:1,gap:9,forward:108,out:89,grade:4,k:0,run:110};
 let gs=compute([road,ramp,{...ramp,id:3,t:.6,side:-1}]);
 assert.equal(lanesAt(gs.get(1),30).length,3);assert.equal(lanesAt(gs.get(1),190).length,2);assert.equal(lanesAt(gs.get(1),350).length,1);
 assert.equal(lanesAt(gs.get(1),350)[0].id,2);
 state=scene(7);rebuild();fit();
 function click(key,val){document.querySelector('aside').onclick({target:{closest:()=>({dataset:{key,val}})}})}
 assert($('inspector').innerHTML.includes('Clothoid · G2'));assert(!$('inspector').innerHTML.includes('G2 spline'));
 const h=sel.path.circle;
 assert(!sel.path.crossing&&Math.abs(h.r-40)<1e-9);const g2=sel.path;
 click('k','3');assert.equal(sel.r.k,3);assert(sel.path.pieces.some(p=>p.eased));
 check(sel.A,sel.B,sel.path);
 assert.equal(Geo.rate(sel.path,Geo.stationAt(sel.path,sel.path.circle.first)),0);
 assert(Geo.rate(g2,Geo.stationAt(g2,h.first))>.0001);
 const grip=sel.hs[2];action(grip,{x:grip.x+14,y:grip.y+14});assert(sel.r.radius>40);
 assert(Math.abs(sel.path.circle.r-sel.r.radius)<1e-8);
 $('combplot').getBoundingClientRect=()=>({left:0,width:220});
 $('combplot').onpointermove({clientX:110});paint();profile();assert($('kvalue').textContent.includes('R '+sel.r.radius+'.0'));
 $('combplot').onpointerleave();assert(station==null);
 click('loopSide','-1');assert(sel.path.circle.sweep<0);
 if(sel.path.crossing)assert(!$('fitnote').hidden&&$('fitnote').textContent.includes('crosses'));
 console.log({n,count,maxError,maxJoin,maxHeading,maxPosition});
 assert(maxJoin<1e-9&&maxError<1e-9&&maxHeading<1e-9&&maxPosition<1e-9);
 console.log('Lane-specific picks, dragging, numeric changes, lane drops, loop reversal, bent ramp joins, undo and redo passed.')
})
