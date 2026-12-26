require('./harness.cjs')(function verify(){
 let maxError=0,maxPosition=0,maxHeading=0,maxJoin=0,count=0,n=0;
 function check(A,B,p){
   assert(p.spiral&&p.pieces.length);
   maxPosition=Math.max(maxPosition,dist(p[0],A),dist(p.at(-1),B));
   let d=0,u=at(p,d),prev=A.curv;
   maxHeading=Math.max(maxHeading,Math.hypot(u.tx-A.dir.x,u.ty-A.dir.y));
   for(let span of p.pieces){
     let ds=span.length/span.count;
     maxJoin=Math.max(maxJoin,Math.abs(span.start-prev));
     for(let i=0;i<span.count;i++){
       let j=i+span.first;
       d+=dist(p[j],p[j+1]); let v=at(p,d);
       let observed=Math.atan2(u.tx*v.ty-u.ty*v.tx,u.tx*v.tx+u.ty*v.ty)/ds;
       let target=span.start+(span.end-span.start)*(i+.5)/span.count;
       maxError=Math.max(maxError,Math.abs(observed-target));u=v;count++;
     }
     prev=span.end;
   }
   maxJoin=Math.max(maxJoin,Math.abs(prev-B.curv));
   maxHeading=Math.max(maxHeading,Math.hypot(u.tx-B.dir.x,u.ty-B.dir.y));n++;
 }
 function end(x,i,k){let t=i*Math.PI/12;return{x,y:0,dir:{x:Math.cos(t),y:Math.sin(t)},curv:k/175}}
 for(let i=-6;i<=6;i++)for(let j=-6;j<=6;j++)for(let k of [-1,0,1])for(let l of [-1,0,1]){
  const A=end(0,i,k),B=end(175,j,l);check(A,B,Geo.eulerFit(A,B));
 }
 for(let preset of [2,3,6]){
  state=scene(preset);rebuild();fit();for(let g of data.values())if(g.r.type==='connect')check(g.A,g.B,g.path);
 }
 for(let bend of [-125,-60,-5,5,60,125]){sel.r.bend=bend;rebuild();check(sel.A,sel.B,sel.path)}
 state=scene(6);rebuild();fit();let g=sel;
 let other=anchor(sel.a,sel.a.L,3);
 action(sel.hs[0],other);assert.equal(sel.A.id,3);assert(dist(other,sel.A)<1e-6);
 assert.equal(sel.B.id,1);check(sel.A,sel.B,sel.path);
 $('undo').onclick();assert.equal(sel.A.id,2);$('redo').onclick();assert.equal(sel.A.id,3);
 changeInput({target:{dataset:{lane:'B'},value:'2'}},true);assert.equal(sel.B.id,2);check(sel.A,sel.B,sel.path);
 choose('connect');action(anchor(g.a,g.a.L,1));action(anchor(g.b,0,3));assert.equal(sel.A.id,1);assert.equal(sel.B.id,3);
 assert(valid(JSON.parse(snap())));check(sel.A,sel.B,sel.path);
 state=scene(2);rebuild();fit();
 changeInput({target:{dataset:{lane:'A'},value:'-2'}},true);assert.equal(sel.A.id,-2);assert(sel.A.dir.x<0);
 state=scene(3);rebuild();fit();let A=sel.A,B=sel.B;
 let midLeft=at(sel.path,sel.L*.5);
 document.querySelector('aside').onclick({target:{closest:()=>({dataset:{key:'loopSide',val:'1'}})}});
 assert.equal(sel.r.loopSide,1);assert(dist(A,sel.A)+dist(B,sel.B)<1e-7);assert(dist(midLeft,at(sel.path,sel.L*.5))>90);
 check(sel.A,sel.B,sel.path);
 let road=makeRoad(1,[[0,0],[500,0]],3,false),ramp={type:'split',t:.3,id:2,side:1,parent:1,gap:9,forward:108,out:89,grade:4,k:0,run:110};
 let gs=compute([road,ramp,{...ramp,id:3,t:.6,side:-1}]);
 assert.equal(lanesAt(gs.get(1),30).length,3);assert.equal(lanesAt(gs.get(1),190).length,2);assert.equal(lanesAt(gs.get(1),350).length,1);
 assert.equal(lanesAt(gs.get(1),350)[0].id,2);
 console.log({n,count,maxError,maxJoin,maxHeading,maxPosition});
 assert(maxJoin<1e-9&&maxError<1e-9&&maxHeading<1e-9&&maxPosition<1e-9);
 console.log('Lane-specific picks, dragging, numeric changes, lane drops, loop reversal, bent ramp joins, undo and redo passed.')
})
