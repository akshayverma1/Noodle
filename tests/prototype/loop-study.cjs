require('./harness.cjs')(function smallQA(){
 const click=(key,val)=>document.querySelector('aside').onclick({target:{closest:()=>({dataset:{key,val:String(val)}})}});
 const input=(key,val)=>{
   const bounds=spiralBounds(sel.layout),radius=key==='radius';
   const el={tagName:'INPUT',dataset:{key},value:''+val,min:radius?sel.layout.minRadius:bounds.lo,max:radius?150:bounds.hi,step:radius?'1':'0.1',type:'range'};
   changeInput({target:el},false);changeInput({target:el},true)
 };
 state=scene(7);rebuild();fit();
 const g=sel;assert.equal(g.r.radius,40);assert.equal(g.layout.fixed,51);
 assert(Math.abs(g.layout.shiftA-8.58697)<.0001);assert(Math.abs(g.layout.shiftB-8.53697)<.0001);
 assert(Math.abs(g.A.d-g.a.endTrim)<1e-9);assert(Math.abs(g.B.d-g.b.startTrim)<1e-9);
 assert.equal(g.path.pieces.length,3);assert(Math.abs(g.path.circle.sweep-1.5*Math.PI+.39)<1e-10);
 click('fixedEnds',true);assert.equal(sel.layout.radius,51);assert.equal(sel.layout.minRadius,51);
 assert(Math.abs(sel.A.x-5)<1e-8&&Math.abs(sel.B.y+29)<1e-8);
 click('fixedEnds',false);assert.equal(sel.layout.radius,40);
 input('radius',15);assert.equal(sel.layout.radius,15);
 let small=sel,grip=sel.hs[2];
 action(grip,{x:grip.x+17.13,y:grip.y+17.13});assert.equal(sel.layout.radius,25);
 $('undo').onclick();assert.equal(sel.layout.radius,15);$('redo').onclick();assert.equal(sel.layout.radius,25);
 input('radius',40);input('spiralLength',32);
 assert.equal(sel.layout.radius,40);assert(Math.abs(sel.path.pieces[0].length-32)<1e-8);
 input('spiralLength',15.6);
 click('loopSide',-1);assert(sel.path.circle.sweep<0);
 click('loopSide',1);assert(sel.path.circle.sweep>0);assert(dist(g.A,sel.A)+dist(g.B,sel.B)<1e-6);
 input('radius',72);assert(dist(g.layout.from,sel.A)+dist(g.layout.to,sel.B)<1e-8);
 input('radius',40);assert(dist(g.A,sel.A)+dist(g.B,sel.B)<1e-6);
 click('k',3);assert(sel.path.simple&&sel.path.pieces[0].eased);assert(valid(JSON.parse(snap())));
 console.log('40m reproduction, trim, fixed vs sliding, drag, undo, redo, spiral length and turn reversal passed');
 let maxDelta=0,err=0,n=0,arcError=0;
 const from=g.layout.from,to=g.layout.to;
 for(let k of [0,3])for(let i=1;i<=3;i++)for(let j=1;j<=2;j++){
  const A=anchor(from.g,from.d,i),B=anchor(to.g,to.d,j);
  for(let ratio of [.1,.39,.75,1.25]){
    let prev=null;
    for(let radius=15;radius<=150;radius++){
      const r={...g.r,radius,k,spiralRatio:ratio};
      const l=resolveLoop(A,B,r),path=fitBetween(l.A,l.B,r);
      assert(l.fit&&path.simple&&path.circle&&!path.crossing);
      assert.equal(l.A.id,i);assert.equal(l.B.id,j);
      const c=path.circle;
      arcError=Math.max(arcError,Math.abs(c.sweep-1.5*Math.PI+ratio));
      let peak=0,controls=0;
      for(const p of path.pieces){
        peak=Math.max(peak,p.start,p.end);
        assert(p.start>=-1e-10&&p.end>=-1e-10);
        if(Math.abs(p.start-p.end)>1e-8)controls++
      }
      assert.equal(controls,2);assert(Math.abs(peak-1/radius)<1e-9);
      for(let s=c.first;s<=c.first+c.count;s++)err=Math.max(err,Math.abs(dist(c,path[s])-radius));
      if(prev)maxDelta=Math.max(maxDelta,dist(prev,c));prev=c;n++
    }
  }
 }
 console.log({n,err,maxDelta,arcError});
 assert(err<1e-8&&maxDelta<1.55&&arcError<1e-8);
})
