import {measure, mix, polar} from "./curve.mjs";
import {sample} from "./site.mjs";
import {balanceFork,junctionArm,laneShift} from "./lanes.mjs";

function existingMouth(ref,site) {
    if (!ref.edge) return;
    const e=site.roads.find(r=>r.edge===ref.edge);
    if (!e) throw new Error("Survey approach "+ref.edge+" first.");
    const node=ref.t?e.end:e.start;
    const binding={...ref,point:e.curve[ref.t*3]};
    const sides=site.roads.filter(r=>r.start===node||r.end===node).map(r=>({
        point:r.curve[r.start===node?0:3],width:r.width,edge:r.edge,t:r.start===node?0:1
    }));
    const width=sides.reduce((sum,r)=>sum+r.width,0);
    const mean=k=>sides.reduce((sum,r)=>sum+r.point[k]*r.width,0)/width;
    const at={x:mean("x"),z:mean("z"),y:mean("y")};
    return {binding,at,logical:(ref.t?e.endNode:e.startNode)??at,width,sides};
}

// One logical graph node, several real mouths. Work in the junction's
// frame so a route running the other way doesn't reverse its lane order.
export function placeJunctions(spec,site,networkType,bearing) {
    const positions=new Map(), groups=new Map();
    for (const j of spec.junctions??[]) {
        if (groups.has(j.id) || spec.routes.some(r=>r.id===j.id))
            throw new Error("Use a distinct name for junction "+j.id+".");
        groups.set(j.id,{j,front:[],back:[]});
    }
    for (const route of spec.routes) for (const first of [true,false]) {
        const ref=first ? route.from : route.to;
        if (!ref?.junction) continue;
        const group=groups.get(ref.junction);
        if (!group) throw new Error(route.id+" · Unknown junction "+ref.junction+".");
        const side=ref.side??(first?"front":"back");
        group[side].push(junctionArm(route,ref,first,networkType(route,site),site));
    }
    for (const {j,front,back} of groups.values()) {
        const live=existingMouth(j.at,site);
        if (live && back.length) throw new Error(j.id+" · The back is anchored. Join the front side.");
        if (!front.length || (!back.length&&!live)) throw new Error(j.id+" · Include an approach on each side of the junction.");
        const {x,z}=j.at;
        const at=live?.at??{x,z,y:j.at.y??sample(site,j.at)+(j.at.offset??0)};
        const h=bearing(j.bearing), grade=j.grade??0, length=j.length??60, gap=j.gap??1;
        const axial=d=>({...polar(at,h,d),y:at.y+grade*d/100});
        const from=axial(live?0:-length/2), to=axial(live?length:length/2);
        balanceFork(j,back,front,site);
        const span=arms=>arms.reduce((n,r)=>n+r.width,0)+gap*(arms.length-1);
        // Keep the selected median continuous through a skewed fan. The
        // geometric centre of all mouths can drift several metres sideways.
        const origins=new Map();
        const aligned=arms=>{
            arms.sort((a,b)=>(a.ref.order??0)-(b.ref.order??0));
            const width=span(arms);
            let pivot=width/2;
            if (j.through) {
                const hits=arms.filter(a=>j.through.includes(a.id));
                if (hits.length!==1) throw new Error(j.id+" · Choose one through route on each side.");
                const main=hits[0], sign=main.first===(arms===front)?1:-1;
                const shift=laneShift(main.base,main,site,main.gain?.side);
                pivot=span(arms.slice(0,arms.indexOf(main)))+gap+main.width/2+sign*((main.base.median??0)-shift);
            }
            origins.set(arms,-pivot);
            return 2*Math.max(pivot,width-pivot);
        };
        const widths=[live?.width??aligned(back),aligned(front)];
        const width=Math.max(...widths);
        const types=front.concat(back).map(a=>a.mode);
        const mode=types.includes("rail")?"rail":types.includes("road")?"road":"path";
        const logical=live?.logical??at;
        const record={kind:"junction",id:j.id,at:logical,bearing:h,width,length,grade,changeInHeight:grade*length/100,
            mouths:[],approaches:[]};
        // A proxy checks the entire shared deck against crossings. It is
        // neither an extra game section nor a connection between all lanes.
        const deck={id:j.id,width,widths,mode,links:{start:live?.binding},live:live?.sides,record,limit:spec[mode+"Grade"]??(mode==="rail"?1.5:6),
            ...measure([[from,mix(from,to,1/3),mix(from,to,2/3),to]])};
        for (const side of [back,front]) {
            const forward=side===front, base=forward?to:from;
            let offset=origins.get(side);
            for (const arm of side) {
                const {id,ref,first,width,mode}=arm;
                const mouth=polar(base,h+90,offset+width/2);
                const sign=first===forward?1:-1;
                const direction=ref.bearing==null?(h+(sign<0?180:0))%360:bearing(ref.bearing);
                const shift=laneShift(arm.base,arm,site,arm.gain?.side);
                const axis=shift?polar(mouth,direction+90,-shift):mouth;
                positions.set(ref,{...axis,bearing:direction,grade:sign*grade,curvature:0,width,
                    link:{deck,point:logical,binding:live?.binding,s:forward?length:0,gain:arm.gain}});
                // Only an estimate for drawing. Cities generates the lanes
                // between the exact, physically offset approach sections.
                record.mouths.push(mouth);
                const handle=polar(mouth,direction,(first?-1:1)*length/(live?3:6));
                handle.y=mix(mouth,at,1/3).y;
                record.approaches.push({route:id,width,mode,curves:[[mouth,handle,mix(base,at,2/3),at]]});
                offset+=width+gap;
            }
        }
    }
    return positions;
}

export function decks(routes) {
    const items=new Set();
    for (const r of routes.values()) for (const link of Object.values(r.links??{}))
        if (link?.deck) items.add(link.deck);
    return [...items];
}
