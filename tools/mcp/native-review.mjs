// Compare the game preview to the named design, even with Anarchy on.
// Cities may split one declared span into several curves near a portal.
// Reassemble them in travel order and re-run the same clearance checks.
import { flip, length, measure, nearest, station, tangent } from "./curve.mjs";
import { encounters, review } from "./review.mjs";
import { resolveRoutes } from "./intent.mjs";
import { round } from "./site.mjs";

export async function nativeReview({model,site,spec},alignment) {
    const byPart=new Map();
    const actual=new Map();
    for (const segment of alignment) {
        if (!byPart.has(segment.part)) byPart.set(segment.part,[]);
        byPart.get(segment.part).push(segment);
    }
    const missing=[],changed=[];
    const planned=await resolveRoutes(spec,site);
    for (const r of model.routes) {
        const path = planned.get(r.id);
        if (r.existing) {actual.set(r.id,path); continue;}
        const pieces=[];
        for (const id of r.sections) {
            const list=byPart.get(id), expected=model.sections[id];
            if (!list) {missing.push(id);continue;}
            const curves=list.map(s=>s.curve);
            const made=list[0].reversed ? flip(curves) : curves;
            pieces.push({s:expected.station,curves:made});
            if (list.some(s=>s.structure!==expected.structure))
                changed.push({route:r.id,section:id,expected:expected.structure,actual:[...new Set(list.map(s=>s.structure))]});
        }
        for (const j of model.junctions) {
            if (j.kind==="junction") continue;
            const approach=j.approaches.find(a=>a.route===r.id);
            if (!approach) continue;
            let curves=approach.curves;
            const a=nearest(path,curves[0][0]), b=nearest(path,curves.at(-1)[3]);
            if (a>b) curves=flip(curves);
            pieces.push({s:Math.min(a,b),curves});
        }
        if (!pieces.length) continue;
        const curves=pieces.sort((a,b)=>a.s-b.s).flatMap(x=>x.curves);
        actual.set(r.id,{...path,...measure(curves)});
    }
    if (missing.length) return {missing,warning:"Unmatched preview sections. Inspect the game view."};
    // Keep junction distances aligned with the actual native cuts.
    for (const r of actual.values()) for (const link of Object.values(r.links??{})) {
        const parent=actual.get(link?.route);
        if (parent) link.s=nearest(parent,link.point);
    }
    const pass=encounters(actual,site,spec);
    for (const j of pass.joins) j.combined=model.junctions.some(f=>f.route===j.a && f.parent===j.b);
    const {issues,crossings,metrics}=await review(actual,site,spec,pass);
    for (const issue of model.issues) if (issue.kind==="junction-slope") issues.push({...issue,number:issues.length+1});
    return {issues,crossings,structureChanges:changed,
        routes:[...metrics].filter(([id])=>actual.has(id)).map(([id,stat])=>({id,...stat,length:round(actual.get(id).length)}))};
}

// Keep the authored graph immutable for later edits. Expand only the
// measured edition, restoring travel order for reversed game prefabs.
export function measuredModel(model,alignment,review,supports,stage) {
    if (!review.routes || review.missing?.length) return;
    const byPart=new Map(), mapped=new Map(), indices=new Map();
    for (const [i,e] of alignment.entries()) {
        if (!byPart.has(e.part)) byPart.set(e.part,[]);
        byPart.get(e.part).push({e,i});
    }
    const nodes=model.nodes.slice(), sections=[];
    for (const s of model.sections) {
        const pieces=byPart.get(s.id);
        if (!pieces?.length) return;
        if (pieces[0].e.reversed) pieces.reverse();
        const ids=[];
        let start=s.start, a=s.station;
        for (const {e,i} of pieces) {
            const curve=e.reversed ? e.curve.slice().reverse() : e.curve;
            const last=ids.length===pieces.length-1;
            const b=last?s.endStation:a+length(curve);
            const end=last?s.end:nodes.length;
            if (!last) nodes.push({id:end,at:curve[3],degree:2});
            const id=sections.length;
            indices.set(i,id);
            sections.push({...s,id,curve,start,end,station:round(a),endStation:round(b),
                width:e.width,structure:e.structure,sourceSection:s.id});
            ids.push(id);
            start=end;
            a=b;
        }
        mapped.set(s.id,ids);
    }
    const remap=ids=>ids.flatMap(i=>mapped.get(i)??[]);
    const stats=new Map(review.routes.map(({id,...values})=>[id,values]));
    const routes=model.routes.map(r=>{
        if (r.existing || !r.sections.length) return r;
        const ordered=remap(r.sections);
        const first=sections[ordered[0]].curve, last=sections[ordered.at(-1)].curve;
        return {...r,...stats.get(r.id),sections:ordered,start:first[0],end:last[3],
            startBearing:round(tangent(first,0).bearing),endBearing:round(tangent(last,1).bearing)};
    });
    const measured={...model,stage,nodes,sections,routes,crossings:review.crossings,
        issues:review.issues.map(i=>i.sections ? {...i,sections:remap(i.sections)} : i)};
    if (supports) {
        measured.supportStage=review.supports?.stage??stage;
        measured.supports=supports.map(({role,at,size,yaw,sections})=>({role,at,size,yaw,
            sections:sections.filter(i=>indices.has(i)).map(i=>indices.get(i))})).filter(o=>o.sections.length);
    }
    return measured;
}
