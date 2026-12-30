// A guide is fixed unless the author supplies a radius of freedom.
// The choices on either side of a junction are coupled by road width.
// Solve a chain of neighbours instead of enumerating whole interchanges.
import { at, flip, heading, polar, portion, tangent } from "./curve.mjs";
import { distance, obstacles } from "./site.mjs";

const xy = ({x,z}) => ({x,z});
const list = (r,first) => first ? r.curves : flip(r.curves);
const firstPoint = (r,first) => first ? r.curves[0][0] : r.curves.at(-1)[3];

// The broad-phase check is only for ranking. The final design still goes
// through the normal swept-deck, grade and terrain checks.
function spine(route,first,reach) {
    const points=[];
    let s=0;
    for (const c of list(route,first)) {
        const n=Math.max(4,Math.ceil(distance(c[0],c[3])/2));
        if (!points.length) points.push(c[0]);
        for (let i=1;i<=n;++i) {
            const q=at(c,i/n);
            s+=distance(q,points.at(-1));
            points.push(q);
            if (s>=reach) return points;
        }
    }
    return points;
}

// Prefer a free line when sliding a takeoff or fitting a loose guide.
// Keep the draft editable when every alternative meets the same building.
export function structureCost(site) {
    const objects=site.objects.filter(o=>o.kind==="building" || o.support);
    const checks=new Map();
    return route=>{
        if (!objects.length) return 0;
        if (!checks.has(route.width))
            checks.set(route.width,obstacles({objects},route.width/2,{roads:false}));
        const blocked=checks.get(route.width),hits=new Set();
        let inside=0;
        for (const p of spine(route,true,Infinity)) if (blocked(p,hits)) ++inside;
        return 40*hits.size+.1*inside;
    };
}

function separation(a,b,gap,clearance) {
    const width=(a.route.width+b.route.width)*.5;
    const reach=width+gap;
    let penalty=0;
    for (const p of a.points) {
        for (let i=1; i<b.points.length; ++i) {
            const q=b.points[i-1],r=b.points[i];
            const x=p.x-q.x,z=p.z-q.z;
            if (Math.abs(x)>reach+4 || Math.abs(z)>reach+4) continue;
            const dx=r.x-q.x,dz=r.z-q.z;
            const t=Math.min(1,Math.max(0,(x*dx+z*dz)/(dx*dx+dz*dz||1)));
            const height=Math.abs(p.y-q.y-t*(r.y-q.y));
            if (height>=clearance) continue;
            const d=(x-t*dx)**2+(z-t*dz)**2;
            if (d>=reach*reach) continue;
            const space=Math.sqrt(d)-width;
            const weight=Math.min(1,2*(1-height/clearance));
            penalty=Math.max(penalty,weight*weight*(350*Math.max(0,-space)**2+360*Math.max(0,gap-space-.001)**2));
        }
    }
    return penalty;
}

function select(rows,gap,clearance) {
    let previous;
    for (const row of rows) {
        for (const item of row) {
            item.total = previous ? Infinity : item.cost;
            for (const prev of previous??[]) {
                const floor=item.cost+prev.total;
                if (floor>=item.total) continue;
                const total=floor+separation(prev,item,gap,clearance);
                if (total < item.total) { item.total=total; item.previous=prev; }
            }
        }
        previous=row;
    }
    const picked=[];
    for (let p=previous.reduce((a,b)=>a.total<=b.total?a:b); p; p=p.previous) picked.unshift(p);
    return picked;
}

export async function fitGuides(spec,routes,fit,quality) {
    const edits=new Map();
    const groups=[];
    const assigned=new Set();
    for (const j of spec.junctions??[]) for (const side of ["front","back"]) {
        const group=[];
        for (const r of spec.routes) for (const first of [true,false]) {
            const ref=first?r.from:r.to;
            if (ref?.junction!==j.id || (ref.side??(first?"front":"back"))!==side) continue;
            const k=first?0:(r.via?.length??0)-1, p=r.via?.[k];
            const free=p && (p.flex??(p.y==null&&p.offset==null?j.fit:0));
            const key=JSON.stringify([r.id,k]);
            const limit=assigned.has(key)?0:free??0;
            if (limit) assigned.add(key);
            group.push({r,k,limit,first,order:ref.order??0});
        }
        if (group.some(g=>g.limit)) groups.push({gap:j.gap??1,arms:group.sort((a,b)=>a.order-b.order)});
    }
    // Independent guide points get the same curvature cost, with no
    // preferred direction other than the line of the neighbouring picks.
    for (const r of spec.routes) for (const [k,p] of (r.via??[]).entries())
        if (p.flex && !assigned.has(JSON.stringify([r.id,k])))
            groups.unshift({gap:0,arms:[{r,k,first:true,limit:p.flex,interior:true}]});

    for (const {arms,gap} of groups) {
        const choices=arms.map(arm=>{
            const {r,k,first,interior,limit}=arm;
            const base=edits.get(r.id)??r, route=routes.get(r.id);
            const start=firstPoint(route,first), p=base.via?.[k];
            const t=tangent(list(route,first)[0],0);
            const normal=interior ? heading(base.via[k-1]??firstPoint(route,true),
                base.via[k+1]??firstPoint(route,false))+90 : t.bearing+90;
            return {...arm,base,p,normal,route,run:p?distance(start,p):0,cache:new Map()};
        });
        const reach=Math.max(100,...choices.map(c=>c.run*1.15));
        async function candidate(c,d) {
            const {base,r,k,p,normal,limit,first}=c;
            if (c.cache.has(d)) return c.cache.get(d);
            let route=c.route, updated=base;
            if (d) {
                const via=base.via.slice();
                via[k]={...p,...xy(polar(p,normal,d))};
                updated={...base,via};
                try { route=await fit(updated); } catch { return; }
            }
            const q=await quality(route,r);
            let cost=q.cost+(d ? .18*(d/limit)**2 : 0);
            if (!c.interior && limit) {
                const length=Math.min(route.length,Math.max(25,c.run*1.05));
                const head=portion(route,first?0:route.length,first?length:route.length-length);
                const incoming=await quality({curves:head,mode:route.mode},r);
                const curvature=Math.abs(tangent(head[0],0).curvature);
                // At a shared junction, a turn in the wrong direction for
                // even a few metres makes every neighbouring route weave.
                cost+=.45*incoming.cost+curvature*520+5*(incoming.turn-Math.abs(incoming.sweep));
            }
            const result={d,route,updated,cost,points:arms.length>1?spine(route,first,reach):[]};
            c.cache.set(d,result);
            return result;
        }
        let selected;
        for (const step of [1/4,1/16,1/64,1/256,1/1024]) {
            const rows=[];
            for (const [i,c] of choices.entries()) {
                const centre=selected?.[i]?.d??0;
                const offsets=new Set([centre,0]);
                for (let j=-4;j<=4;++j)
                    offsets.add(Math.max(-c.limit,Math.min(c.limit,centre+c.limit*step*j)));
                const row=(await Promise.all([...offsets].map(d=>candidate(c,d)))).filter(Boolean);
                rows.push(row.sort((a,b)=>a.cost-b.cost));
            }
            const rail=choices.some(c=>c.route.mode==="rail");
            selected=select(rows,gap,rail?spec.railClearance??10:spec.clearance??8);
        }
        for (const {route,updated,d} of selected) if (d) {
            edits.set(route.id,updated);
            routes.set(route.id,route);
        }
    }
    return edits;
}

export function guideChanges(original,updated) {
    const changes=[];
    for (const [index,p] of original.via.entries()) {
        const q=updated.via[index];
        if (distance(p,q)>.0001) changes.push({index,from:xy(p),to:xy(q)});
    }
    return changes;
}
