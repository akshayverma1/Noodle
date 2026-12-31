import {distance,lerp} from "./site.mjs";
import {mix} from "./curve.mjs";

// A short slice of the swept deck. End faces stop on the cross section,
// not a width-sized radius beyond the end. Adjacent chords share corners.
export function deckSlice(span,margin) {
    const {route,a,b,da,db,s,length}=span;
    function ends(p,d,station) {
        const f=Math.min(1,station/route.length);
        const reach=side=>route.bounds ? lerp(route.bounds[0][side],route.bounds[1][side],f*f*(3-2*f))
            : (span.width??route.width)*.5;
        const norm=Math.hypot(d.x,d.z);
        const shift=s=>({x:p.x+s*(norm ? d.z : b.z-a.z)/(norm||length),
            z:p.z-s*(norm ? d.x : b.x-a.x)/(norm||length)});
        return [shift(-reach("left")-margin*.5),shift(reach("right")+margin*.5)];
    }
    const [l0,r0]=ends(a,da,s), [l1,r1]=ends(b,db,s+length);
    return [l0,r0,r1,l1];
}

function clip(vertices,a,b) {
    const signed=p=>(b.x-a.x)*(p.z-a.z)-(b.z-a.z)*(p.x-a.x);
    const out=[];
    let prev=vertices.at(-1), d=signed(prev);
    for (const p of vertices) {
        const f=signed(p);
        if ((d<0)!==(f<0)) {
            const t=d/(d-f);
            out.push({x:lerp(prev.x,p.x,t),z:lerp(prev.z,p.z,t)});
        }
        if (f>=0) out.push(p);
        prev=p; d=f;
    }
    return out;
}

function project({a,b,s,length},pt) {
    const d=((pt.x-a.x)*(b.x-a.x)+(pt.z-a.z)*(b.z-a.z))/length;
    const t=Math.max(0,Math.min(1,d/length));
    return {p:mix(a,b,t),station:s+t*length};
}

// Find the lowest separation within the overlap, not just where the two
// centrelines happen to meet. A change of vertical order is a true hit.
export function contact(l,r,near) {
    let vertices=l.corners;
    for (let i=0;i<4 && vertices.length;i++) vertices=clip(vertices,r.corners[i],r.corners[(i+1)%4]);
    if (vertices.length<3) return;
    const area=vertices.reduce((sum,p,i)=>{
        const q=vertices[(i+1)%vertices.length];
        return sum+(p.x-q.x)*(p.z+q.z);
    },0);
    if (Math.abs(area)<1e-5) return;
    const evaluate=v=>{
        const {p,station:sa}=project(l,v), {p:q,station:sb}=project(r,v);
        return {sa,sb,yA:p.y,yB:q.y,delta:p.y-q.y,actual:Math.abs(p.y-q.y),
            gap:distance(p,q),at:{...v,y:(p.y+q.y)/2}};
    };
    let best=near, low, high;
    for (const v of vertices) {
        const hit=evaluate(v);
        if (!low || hit.delta<low.delta) low=hit;
        if (!high || hit.delta>high.delta) high=hit;
        if (!best || hit.actual<best.actual-1e-6) best=hit;
    }
    if (low.delta<0 && high.delta>0)
        return evaluate(mix(low.at,high.at,-low.delta/(high.delta-low.delta)));
    return best;
}
