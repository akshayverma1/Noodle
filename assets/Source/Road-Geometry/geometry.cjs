const {cos,sin,atan2,abs,PI,hypot}=Math, rad=a=>a*PI/180;
const plus=([x,y],[a,b])=>[x+a,y+b],minus=([x,y],[a,b])=>[x-a,y-b],mul=([x,y],a)=>[a*x,a*y],len=([x,y])=>hypot(x,y),unit=p=>mul(p,1/(len(p)||1));
const rot=([x,y],a)=>[x*cos(a)-y*sin(a),x*sin(a)+y*cos(a)],perp=([x,y])=>[-y,x];
const reverse=a=>[...a].reverse(),join=(...a)=>a.flatMap((b,i)=>i?b.slice(1):b),last=a=>a[a.length-1];
const shift=(a,p)=>a.map(q=>plus(q,p)),trans=(origin,angle,scale=1)=>p=>plus(origin,mul(rot(p,rad(angle)),scale));
const norm=(a,i)=>perp(unit(minus(a[Math.min(i+1,a.length-1)],a[Math.max(i-1,0)]))),offset=(a,g)=>a.map((p,i)=>plus(p,mul(norm(a,i),g)));
const cum=a=>{let d=[0];for(let i=1;i<a.length;i++)d.push(last(d)+len(minus(a[i],a[i-1])));return d};
const slice=(a,x,y)=>{let d=cum(a);return a.filter((p,i)=>d[i]>=x&&d[i]<=y)};
const seg=(p,q)=>{const v=minus(q,p),k=Math.ceil(len(v)*2);return Array.from({length:k+1},(_,i)=>plus(p,mul(v,i/k)))};
// Integrate an alignment by station. [change of heading in degrees, total length, spiral length, optional trailing spiral length].
// A zero angle is tangent track. A nonzero bend is a linear curvature ramp, a circular arc and a linear ramp back to 0.
function align(origin,initial,parts,ds=.46){
 let p=origin,phi=rad(initial),a=[p];for(let [delta,L,u=0,v=u] of parts){
 const k=rad(delta)/(L-(u+v)*.5);
 if(L<u+v-1e-6||!isFinite(k))throw Error('bad sweep');
 for (const [l,k0,k1]of[[u,0,k],[L-u-v,k,k],[v,k,0]]){
  if(l<1e-7)continue;
  const n=Math.ceil(l/ds),h=l/n;
  for(let i=0;i<n;i++){
   const theta=t=>phi+k0*t+.5*(k1-k0)/l*t*t;
   const t=i*h,head1=theta(t+h*.21132486540518713),head2=theta(t+h*.7886751345948129);
   p=plus(p,[h*.5*(cos(head1)+cos(head2)),h*.5*(sin(head1)+sin(head2))]); a.push(p);
  }
  phi+=l*(k0+k1)*.5;
 }
 }return a;
}
const cross=(p,q)=>p[0]*q[1]-p[1]*q[0];
function hit(a,b){
 const d=cum(a),e=cum(b),out=[];
 for(let i=1;i<a.length;i++){
  const v=minus(a[i],a[i-1]);
  for(let j=1;j<b.length;j++){
   const w=minus(b[j],b[j-1]),delta=minus(b[j-1],a[i-1]),c=cross(v,w);
   if(Math.abs(c)<1e-11)continue;const t=cross(delta,w)/c,u=cross(delta,v)/c;
   if(t>=0&&t<1&&u>=0&&u<1)out.push({p:plus(a[i-1],mul(v,t)),s:d[i-1]+t*len(v),t:e[j-1]+u*len(w)});
  }
 }return out
}
const extent=a=>[Math.min(...a.map(p=>p[0])),Math.max(...a.map(p=>p[0])),Math.min(...a.map(p=>p[1])),Math.max(...a.map(p=>p[1]))];
const minGap=(a,b)=>{let best=1e16;for (let [x,y] of a)for(const [s,t] of b)best=Math.min(best,(x-s)**2+(y-t)**2);return Math.sqrt(best)};
module.exports={rad,plus,minus,mul,len,unit,rot,perp,reverse,join,last,shift,trans,norm,offset,cum,slice,seg,align,hit,extent,minGap};
