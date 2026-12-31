import {measure, mix, polar, tangent, turn} from "./curve.mjs";
import {sample} from "./site.mjs";
import {balanceFork,catalogType,junctionArm,laneShift} from "./lanes.mjs";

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
    // A retained asymmetric road is anchored at its physical centre. Align
    // the continuing median in the direction entering the junction. A fan
    // of multiple retained roads has no single median to inherit.
    const type=sides.length===1 && e.mode==="road" && site.catalog?.find(t=>t.network===e.network);
    const median=type ? catalogType(type,site,ref.t===0).median : 0;
    return {binding,at,logical:(ref.t?e.endNode:e.startNode)??at,width,sides,median};
}

// The branch can already be turning at the junction edge. Compare the
// inherited direction with angles up to a tangent circular arc. Use the
// nearest part of a wider approach so the branch needn't cross its median.
function branchTurn(deck,arm,forward,offset) {
    const {first,source,width,ref}=arm;
    const free=source.kind==="connect" || source.kind==="ramp" && first===!!source.entry;
    if (!free || !source.auto || ref.bearing!=null || source.straight) return;
    const {left,right}=deck.bounds[forward?0:1];
    const centre=(right-left)/2, room=Math.max(0,(left+right-width)/2);
    const across=Math.max(centre-room,Math.min(centre+room,offset));
    const angle=(forward?1:-1)*2*Math.atan2(offset-across,deck.record.length)*180/Math.PI;
    if (Math.abs(angle)<=.01) return;
    const c=forward?deck.curves[0]:deck.curves.at(-1);
    const h=tangent(c,forward?0:1).bearing;
    const p=polar(c[forward?0:3],h+90,across);
    return {angle,start:{...p,bearing:h+(first===forward?0:180)}};
}

// One logical graph node, several real mouths. Work in the junction's
// frame so a route running the other way doesn't reverse its lane order.
export function placeJunctions(spec,site,networkType,bearing,frames=new Map(),positions=new Map()) {
    const groups=new Map();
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
        const frame=frames.get(j.id);
        if (frame===null || positions.has(front[0]?.ref)) continue;
        const live=existingMouth(j.at,site);
        if (live && back.length) throw new Error(j.id+" · The back is anchored. Join the front side.");
        if (!front.length || (!back.length&&!live)) throw new Error(j.id+" · Include an approach on each side of the junction.");
        const {x,z}=frame?.center??j.at;
        const at=live?.at??{x,z,y:j.at.y??(j.at.offset==null?frame?.center.y:undefined)??(sample(site,{x,z})+(j.at.offset??0))};
        if (!frame && j.bearing==null) throw new Error(j.id+" · Choose a bearing or link the approaches in a corridor.");
        const h=frame?.center.bearing??bearing(j.bearing), grade=j.grade??frame?.center.grade??0, length=j.length??60, gap=j.gap;
        const axial=d=>({...polar(at,h,d),y:at.y+grade*d/100});
        let from=axial(live?0:-length/2), to=axial(live?length:length/2);
        let axis;
        if (frame) {
            const path=measure(frame.curves);
            axis=frame.curves.map((c,i)=>c.map(({x,z},k)=>({x,z,y:axial(path.stations[i]+
                (path.stations[i+1]-path.stations[i])*k/3-length/2).y})));
            from=axis[0][0];
            to=axis.at(-1)[3];
        } else axis=[[from,mix(from,to,1/3),mix(from,to,2/3),to]];
        // A pair leaving a quad track needs the same continuous axis as
        // a through road. Centring the entire fan creates two hidden S bends.
        const through=j.through??frame?.through;
        balanceFork({...j,through},back,front,site);
        const span=arms=>arms.reduce((n,r)=>n+r.width,0)+gap*(arms.length-1);
        // Keep the selected median continuous through a skewed fan. The
        // geometric centre of all mouths can drift several metres sideways.
        const origins=new Map();
        const aligned=arms=>{
            arms.sort((a,b)=>(a.ref.order??0)-(b.ref.order??0));
            const width=span(arms);
            let pivot=width/2;
            if (through) {
                const hits=arms.filter(a=>through.includes(a.id));
                if (hits.length!==1) throw new Error(j.id+" · Choose one through route on each side.");
                const main=hits[0], sign=main.first===(arms===front)?1:-1;
                const shift=laneShift(main.base,main,site,main.gain?.side);
                pivot=span(arms.slice(0,arms.indexOf(main)))+gap+main.width/2+sign*((main.base.median??0)-shift);
                if (live && main.mode==="road" && main.forward && main.back) pivot-=live.median;
            }
            origins.set(arms,-pivot);
            return {left:pivot,right:width-pivot};
        };
        const bounds=[live?{left:live.width/2,right:live.width/2}:aligned(back),aligned(front)];
        // Keep a conservative search radius, but test the real asymmetric
        // envelope. A turnout adds width only on the turnout side.
        const width=2*Math.max(...bounds.flatMap(b=>[b.left,b.right]));
        const types=front.concat(back).map(a=>a.mode);
        const mode=types.includes("rail")?"rail":types.includes("road")?"road":"path";
        const logical=live?.logical??at;
        const record={kind:"junction",id:j.id,at:logical,bearing:h,width,length,grade,changeInHeight:grade*length/100,
            mouths:[],approaches:[],...frame?{axis}:{}};
        // A proxy checks the entire shared deck against crossings. It is
        // neither an extra game section nor a connection between all lanes.
        const deck={id:j.id,width,bounds,mode,links:{start:live?.binding},live:live?.sides,record,limit:spec[mode+"Grade"]??(mode==="rail"?1.5:6),
            ...measure(axis)};
        for (const side of [back,front]) {
            const forward=side===front, base=forward?to:from;
            const pose=forward?tangent(axis.at(-1),1):tangent(axis[0],0);
            let offset=origins.get(side);
            for (const arm of side) {
                const {id,ref,first,width,mode}=arm;
                const mouth=polar(base,pose.bearing+90,offset+width/2);
                const sign=first===forward?1:-1;
                const inherit=ref.bearing==null || frame?.through.includes(id);
                const direction=inherit?(pose.bearing+(sign<0?180:0))%360:bearing(ref.bearing);
                const shift=laneShift(arm.base,arm,site,arm.gain?.side);
                const axis=shift?polar(mouth,direction+90,-shift):mouth;
                const curvature=frame && inherit ? sign*pose.curvature/(1-pose.curvature*(offset+width/2-sign*shift)):0;
                const endpoint={...axis,bearing:direction,grade:sign*grade,curvature,width,
                    link:{deck,point:logical,binding:live?.binding,s:forward?length:0,gain:arm.gain}};
                positions.set(ref,endpoint);
                // Only an estimate for drawing. Cities generates the lanes
                // between the exact, physically offset approach sections.
                record.mouths.push(mouth);
                const handle=polar(mouth,direction,(first?-1:1)*length/(live?3:6));
                handle.y=mix(mouth,at,1/3).y;
                const curve=[mouth,handle,mix(base,at,2/3),at];
                record.approaches.push({route:id,width,mode,curves:[curve]});
                const other=forward?back:front;
                if (side.length>1 && !shift && !through?.includes(id) &&
                    (live?live.sides.length===1:other.length===1 && other[0].mode===mode)) {
                    const branch=branchTurn(deck,arm,forward,offset+width/2);
                    if (branch && Math.abs(turn(branch.start.bearing,direction+branch.angle))<90)
                        endpoint.branch={...branch,curve};
                }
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
