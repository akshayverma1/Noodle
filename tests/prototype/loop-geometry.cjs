'use strict';
const fs=require('node:fs'), path=require('node:path');
const dist=path.resolve(__dirname,'../../prototype');
const flags=new Set(process.argv.slice(2));
const read=name=>fs.readFileSync(path.join(dist,name),'utf8');
const files=[...read('index.html').matchAll(/<script[^>]*\bsrc="([^"?]+\.js)/g)].map(m=>m[1]);
const scripts=files.filter(name=>!['app.js','terrain.js','instruments.js'].includes(name));
const {scene,compute,Geo}=Function(scripts.map(read).join('\n;\n')+'\n;return {scene,compute,Geo};')();
const {abs,max,min,hypot,atan2,PI}=Math, deg=180/PI;
const distance=(a,b)=>hypot(a.x-b.x,a.y-b.y);
const reverse=q=>({...q,dir:{x:-q.dir.x,y:-q.dir.y},curv:-(q.curv||0)});
const cross=(a,b,c)=>(b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);
const angle=(a,b)=>atan2(a.x*b.y-a.y*b.x,a.x*b.x+a.y*b.y);
const range=(a,b)=>Array.from({length:b-a+1},(_,j)=>a+j);
const baseline=flags.has('--baseline');

// Sweep sorted segment boxes. Test the segments themselves, including
// non-adjacent point contacts and collinear overlaps, not just the vertices.
function intersects(p) {
  const seg=[];
  for(let i=1;i<p.length;i++){
    const a=p[i-1],b=p[i];
    if(distance(a,b)<1e-9) continue;
    seg.push({a,b,i:seg.length,x0:min(a.x,b.x),x1:max(a.x,b.x),y0:min(a.y,b.y),y1:max(a.y,b.y)});
  }
  seg.sort((a,b)=>a.x0-b.x0);
  for(let i=0;i<seg.length-1;i++){
    const s=seg[i];
    for(let j=i+1;j<seg.length && seg[j].x0<=s.x1;j++){
      const t=seg[j];
      if(abs(s.i-t.i)<2||t.y0>s.y1||t.y1<s.y0)continue;
      if(cross(s.a,s.b,t.a)*cross(s.a,s.b,t.b)<=0 &&
         cross(t.a,t.b,s.a)*cross(t.a,t.b,s.b)<=0)return [s.i,t.i];
    }
  }
  return null;
}
const pointList=ps=>ps.map(([x,y])=>({x,y}));
if(!intersects(pointList([[0,0],[3,3],[0,3],[3,0]])) ||
   !intersects(pointList([[0,0],[3,0],[3,1],[2,0],[1,0]])) ||
    intersects(pointList([[0,0],[1,1],[2,1],[3,0]])))throw Error('Segment test failed');
// Exact integrated heading for a linear or cubic Hermite curvature law.
function heading(piece,t){
  const {start:a,end:b,length:L,eased,rate0=0,rate1=0}=piece;
  const shape=eased?t**3*(1-t/2):t*t/2;
  return L*(a*t+(b-a)*shape+(eased?L*(
    rate0*(t*t/2-2*t**3/3+t**4/4)+rate1*(t**4/4-t**3/3)):0));
}
function check(a,b,r,k,side){
  const p=Geo.directedLoop(a,b,r,k,side), failures=new Set();
  const fail=s=>failures.add(s);
  const pieces=p.pieces||[],c=p.circle;
  if(!p.length||!p.every(q=>Number.isFinite(q.x)&&Number.isFinite(q.y))) throw Error('Invalid vertices');
  const ds=[0];
  for(let j=1;j<p.length;j++)ds.push(ds[j-1]+distance(p[j],p[j-1]));
  const dirs=ds.map(d=>{const q=Geo.at(p,d);return {x:q.tx,y:q.ty}});
  const pos=max(distance(a,p[0]),distance(b,p.at(-1)));
  const tangent=max(distance(a.dir,dirs[0]),distance(b.dir,dirs.at(-1)));
  if(!(pos<1e-5))fail('position');
  if(!(tangent<1e-5))fail('tangent');
  const crossing=intersects(p);
  if(!!crossing!==!!p.crossing)fail('unreported or spurious crossing');
  if(!pieces.length||p.spiral===false)fail('missing pieces');
  let cursor=0,prev=a.curv||0,maxHeading=0,maxChord=0,maxCurve=0,
      lastRate=undefined,main=[],posErr=0;
  for(const piece of pieces){
    const {first,count,length:L,start,end,eased,rate0=0,rate1=0}=piece;
    if(!Number.isInteger(first)||first!==cursor||!Number.isInteger(count)||count<1||
       first+count>=p.length||!(L>0))throw Error('Piece range');
    maxCurve=max(maxCurve,abs(start-prev));prev=end;
    if(k===3&&lastRate!==undefined&&abs(rate0-lastRate)>1e-8) fail('rate jump');
    lastRate=rate1;
    if(abs(end-start)>1e-8 && !!eased!==(k===3))fail('transition mode');
    if(abs(start-end)<1e-10&&abs(start*r-side)<1e-7) main.push(piece);
    // Compare all recorded headings with the exact piece profile. Independently
    // check the sampled centreline to catch a forced final vertex or chord kink.
    let actual=0;
    for(let j=1;j<=count;j++){
      const i=first+j,v0=dirs[i-1],v1=dirs[i],d=L/count;
      const delta=angle(v0,v1);
      actual+=delta;
      maxHeading=max(maxHeading,abs(actual-heading(piece,j/count)));
      const chord={x:p[i].x-p[i-1].x,y:p[i].y-p[i-1].y};
      maxChord=max(maxChord,abs(angle(v0,chord)-delta/2));
      posErr=max(posErr,abs(hypot(chord.x,chord.y)-d));
    }
    cursor+=count;
  }
  if(cursor!==p.length-1)fail('coverage');
  maxCurve=max(maxCurve,abs(prev-(b.curv||0)));
  if(!(maxCurve<1e-7))fail('curvature jump');
  if(!(maxHeading<1e-5))fail('heading law');
  if(!(maxChord<.012&&posErr<.005))fail('chord kink');
  let sweep=0,radial=0;
  if(!c) {
    fail('no circle');
    sweep=side*max(0,...main.map(q=>q.length/r));
  } else {
    if(!Number.isInteger(c.first)||!Number.isInteger(c.count)||c.first<0||c.count<3||
       c.first+c.count>=p.length)throw Error('Circle range');
    if(!(abs(c.r-r)<1e-5))fail('requested radius');
    let last;
    for(let i=c.first;i<=c.first+c.count;i++){
      const v={x:p[i].x-c.x,y:p[i].y-c.y};
      radial=max(radial,abs(hypot(v.x,v.y)-r));
      if(last){
        const turn=angle(last,v);
        if(side*turn<=0)fail('wrong side');
        sweep+=turn;
      }
      if(abs(angle({x:-v.y*side,y:v.x*side},dirs[i]))>1e-5)fail('circle tangency');
      last=v;
    }
    if(!(abs(abs(sweep)-abs(c.sweep))<1e-5))fail('reported sweep');
    if(!(radial<1e-4))fail('radius drift');
    if(!main.some(q=>q.first===c.first&&q.count===c.count))fail('discontinuous crown');
  }
  if(!(side*sweep>=PI-1e-6&&side*sweep<2*PI))fail('main sweep');
  return {metres:ds.at(-1),span:side*sweep*deg,radial,pos,tangent,maxCurve,maxHeading,maxChord,
    crossing,arcs:main.map(q=>(q.length*deg/r).toFixed(1)).join('+'),failures:[...failures]};
}

const results=[];
for(const [preset,id] of [[3,3],[6,5],[7,3]]){
  const s=scene(preset), road=s.roads.find(q=>q.id===id);
  road.shape='loop';
  const {A,B}=compute(s.roads).get(id);
  const radii=flags.has('--all')?range(15,150):[...new Set([15,25,40,road.radius,60,75,90,105,125,150])];
  for(const reversed of (flags.has('--reverse')?[false,true]:[false])){
    const [a,b]=reversed?[reverse(B),reverse(A)]:[A,B];
    for(const side of [-1,1])for(const k of (baseline?[2]:[2,3]))for(const r of radii){
      const row={preset,id,reversed,side,k,r};
      try{ Object.assign(row,check(a,b,r,k,side)); }
      catch(e){row.failures=[e.message];}
      results.push(row);
      if(flags.has('--verbose')||(!reversed&&road.radius===r))
        console.log('scene %d, id %d, side %d, G%d, %d m: length %s m, arc(s) %s°, crossings %s',
          preset,id,side,k,r,row.metres?.toFixed(1),row.arcs||'none',row.crossing||'none');
    }
  }
}
const broken=results.filter(q=>q.failures.length),valid=results.filter(q=>q.span!==undefined);
const maxima=Object.fromEntries(['radial','pos','tangent','maxCurve','maxHeading','maxChord'].map(
  key=>[key,max(...valid.map(q=>q[key])).toExponential(2)]));
console.log('%d cases, %d self-intersections, uninterrupted arc %s° to %s°',
  results.length,results.filter(q=>q.crossing).length,
  min(...valid.map(q=>q.span)).toFixed(1),max(...valid.map(q=>q.span)).toFixed(1));
console.log('Maximum errors',maxima);
if(broken.length){
  const counts={};
  for(const q of broken)for(const f of q.failures)counts[f]=(counts[f]||0)+1;
  console.log('Failed checks',counts);
  if(!baseline){
    console.log('First failing case',broken[0]);
    process.exitCode=1;
  }
}else console.log('All checks passed.');
