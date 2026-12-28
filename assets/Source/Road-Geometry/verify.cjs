const {rad,plus,minus,mul,len,unit,rot,perp,reverse,join,last,shift,trans,norm,offset,cum,slice,seg,align,hit,extent,minGap}=require('./geometry.cjs');
const {turbine,trumpet,roads,g,w}=require('./alignments.cjs');
const top=turbine(),bot=trumpet(),assert=require('assert');
const main=[roads(top.X)[0],roads(top.Y)[0],roads(top.X)[1],roads(top.Y)[1]];
const axis=[top.X,top.Y,reverse(top.X),reverse(top.Y)];
const k=(p,q,r)=>{let a=minus(q,p),b=minus(r,q);return 2*(a[0]*b[1]-a[1]*b[0])/(len(a)*len(b)*len(plus(a,b)))};
const curv=p=>k(...p);
let errors=[];
function g2(a,m){
 const p=a[0];let idx=m.reduce((b,q,i)=>len(minus(q,p))<len(minus(m[b],p))?i:b,0);
 let e=unit(minus(m[idx+1],m[idx-1])),t=unit(minus(a[1],a[0])),dt=Math.acos(Math.min(1,e[0]*t[0]+e[1]*t[1]))*180/Math.PI;
 let s=[0,len(minus(a[1],a[0])),len(minus(a[1],a[0]))+len(minus(a[2],a[1]))];
 const ka=[0,1,2].map(i=>curv(a.slice(i,i+3))),k0=ka[0]*3-ka[1]*3+ka[2];
 const km=curv(m.slice(idx-1,idx+2));
 errors.push([dt,Math.abs(k0-km),len(minus(p,m[idx]))]);
}
for(let i=0;i<4;i++){
 const a=top.fly[i],b=top.direct[i];
 const c0=offset(axis[i],.973*11);
 g2(a,c0);g2(b,c0);
 g2(reverse(a),reverse(offset(axis[(i+3)%4],.973*11)));g2(reverse(b),reverse(offset(axis[(i+1)%4],.973*11)));
 const hits=main.flatMap(m=>hit(a,m)).map(o=>o.s);
 assert.equal(hits.length,4);
 assert(hits.every(s=>(s>=60&&s<=160)||(s>=191&&s<=239)));
 const f=top.fly.filter((_,k)=>i!==k).flatMap(r=>hit(a,r));
 assert(f.length===4&&f.every(o=>(o.s>=60&&o.s<=160)||(o.t>=60&&o.t<=160)));
 assert(main.every(r=>hit(b,r).length===0));
 assert(top.fly.concat(top.direct).filter(r=>r!==b).every(r=>hit(b,r).length===0));
}
let max=errors[0].map((q,i)=>Math.max(...errors.map(d=>d[i])));
console.log('16 turbine joins checked, upper bound for sampled tangent error (degrees), curvature mismatch (1/pixel) and positional mismatch (pixels)',max);
for(const a of bot.fly)for(const m of roads(bot.X)){
 const h=hit(a,m);
 assert(h.length===1&&len(minus(h[0].p,bot.f([0,0])))<16);
}
assert.equal(hit(...bot.fly).length,0);
console.log('Trumpet: all 4 carriageway crossings under the bridge, no unexpected intersections; closest ramp centres',minGap(...bot.fly));
assert(bot.direct.every(a=>bot.fly.every(b=>hit(a,b).length===0)));
console.log('all checks passed');
