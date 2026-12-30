// Compare the game preview to the named design, even with Anarchy on.
// Cities may split one declared span into several curves near a portal.
// Reassemble them in travel order and re-run the same clearance checks.
import { flip, measure, nearest, station } from "./curve.mjs";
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
        routes:[...metrics].map(([id,stat])=>({id,...stat,length:round(actual.get(id).length)}))};
}
