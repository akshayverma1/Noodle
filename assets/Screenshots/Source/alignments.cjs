const {rad,plus,minus,mul,len,unit,rot,perp,reverse,join,last,shift,trans,norm,offset,cum,slice,seg,align,hit,extent,minGap}=require('./geometry.cjs');

const angles=[0,90,180,270];
const g=7.8,w=12.6;
// Carry every joining lane into the moving tangent-normal frame. The first 93 units remain affine.
// Use a clamped smooth transition where curved approach lanes also carry ramps.
// Its angular integral is quartic. The normal frame has continuous second derivative.
function bend(straight,heading,parts){
 const cache=[];
 let phi=rad(heading),pos=mul([Math.cos(phi),Math.sin(phi)],straight),u0=straight;
 const axis=phi,c=Math.cos(axis),s=Math.sin(axis);
 const advance=(p,a,b,angle)=>{
   const t=b-a,q=angle(a+t*.21132486540518713),r=angle(a+t*.7886751345948129);
   return plus(p,[t*.5*(Math.cos(q)+Math.cos(r)),t*.5*(Math.sin(q)+Math.sin(r))]);
 };
 const F=t=>t*t*t*(1-t/2);
 for(let [delta,L,U=0,V=U]of parts){
  const start=phi,end=phi+rad(delta),km=rad(delta)/(L-(U+V)*.5);
  const angle=t=>t<U ? start+U*km*F(t/U) : t>L-V ? end-V*km*F((L-t)/V) : start+km*(t-U*.5);
  const l=[pos],n=Math.ceil(L);
  for(let i=0;i<n;i++)l.push(advance(l[i],i*L/n,(i+1)*L/n,angle));
  cache.push({lo:u0,hi:u0+L,angle,l,n,L});pos=last(l);u0+=L;phi=end;
 }
 return ([x,y])=>{
  const u=x*c+y*s,v=-x*s+y*c;
  if(u<=straight)return [x,y];
  const {lo,angle,l,n,L}=cache.find(a=>a.hi>=u);
  const t=u-lo,j=Math.floor(t*n/L),base=advance(l[j],j*L/n,t,angle),a=angle(t);
  return [base[0]-v*Math.sin(a),base[1]+v*Math.cos(a)];
 };
}
function spline(P,p,n){
 const spans=P.length-p,knots=Array.from({length:P.length+p+1},(_,i)=>Math.max(0,Math.min(i-p,spans)));
 return Array.from({length:n+1},(_,i)=>{
  const t=i*spans/n,k=Math.min(p+Math.floor(t),P.length-1),d=P.slice(k-p,k+1);
  for(let r=1;r<=p;r++)for(let j=p;j>=r;j--){
    let t0=knots[j+k-p],a=(t-t0)/(knots[j+1+k-r]-t0);d[j]=plus(mul(d[j-1],1-a),mul(d[j],a));
  }
  return d[p];
 });
}
const innerSweep=spline([[-136,11],[-130.16,11],[-120.41,11],[-99.79,11],[-71.49,22.93],[-46.64,32.94],[-15.03,41.35],[17.79,41.97],[48.49,32.25],[70.11,7.32],[70.77,-27.75],[50.03,-55.84],[32.65,-72.24],[11,-98.65],[11,-122.24],[11,-131.29],[11,-136]],5,860);
const outerSweep=spline([[-208,11],[-173,11],[-90,11],[-11,90],[-11,173],[-11,208]],5,704);
function turbine(){
 const scale=.973,theta=22,origin=[232,134],f=trans(origin,theta);
 const E=bend(95,0,[[-48,391,95],[13,270,84],[-24,360,114]]);
 const S=bend(108,90,[[70,234,70],[0,150]]);
 const W=bend(134,180,[[-16,200,84],[0,50]]);
 const place=p=>f(E(S(W(p))));
 const east=align([0,0],0,[[0,1112]]).map(place);
 const west=align([0,0],180,[[0,350]]).map(place);
 const south=align([0,0],90,[[0,419]]).map(place);
 const north=align([0,0],-90,[[0,235]]).map(place);
 const X=join(reverse(west),east),Y=join(reverse(north),south);
 const direct=angles.map(t=>outerSweep.map(trans([0,0],t,scale)).map(place));
 const fly=angles.map(t=>innerSweep.map(trans([0,0],t,scale)).map(place));
 return {X,Y,fly,direct,scale,origin,f,arms:[east,west,south,north]};
}
function trumpet(){
 const f=trans([552,831],4.2);
 const X=join(reverse(align([0,0],180,[[0,375],[29,240,96],[0,79]])),align([0,0],0,[[0,203],[1.9,300,104],[-31,826,249,224]])).map(f);
 let outer=align([0,-9.6],0,[[-50,241,78],[140,259,49,38]]);
 outer=shift(outer,[6.8-last(outer)[0],0]);outer=join(outer,seg(last(outer),[6.8,180]));
 let inner=align([0,-9.6],180,[[270,Math.PI*56.8*1.5+30,30]]);
 inner=shift(inner,[-6.8-last(inner)[0],0]);inner=join(inner,seg(last(inner),[-6.8,180]));
 let right=align([0,0],0,[[90,161,36,29]]);
 const end=last(right),d1=right.map(([x,y])=>[-7.8+(x-end[0])*1.83,10.2+y*1.02]),d2=reverse(d1.map(([x,y])=>[-x,y]));
 const fly=[reverse(outer).map(f),inner.map(f)],direct=[d1.map(f),d2.map(f)];
 return {X,fly,direct,f,outer,inner};
}
const roads=a=>[offset(a,g),reverse(offset(a,-g))];
module.exports={turbine,trumpet,roads,g,w};
module.exports.sweeps={innerSweep,outerSweep};
