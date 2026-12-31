// Compare the game preview to the named design, even with Anarchy on.
// Cities may split one declared span into several curves near a portal.
// Reassemble them in travel order and re-run the same clearance checks.
import { flip, length, measure, nearest, station, tangent } from "./curve.mjs";
import { encounters, review } from "./review.mjs";
import { resolveRoutes } from "./intent.mjs";
import { distance, round } from "./site.mjs";
import { checkLanes, laneRuns } from "./lanes.mjs";

// First undo the prefab's storage direction, then the deliberate reversal
// of an asymmetric section. Counts and geometry must change together.
function oriented(s,e) {
    const reverse=!!s.reversed!==!!e.reversed;
    const forward=(reverse?e.back:e.forward)??s.forward;
    const back=(reverse?e.forward:e.back)??s.back;
    const structure=reverse && e.structure?.startsWith("quay-") ?
        e.structure==="quay-left"?"quay-right":"quay-left" : e.structure;
    return {curve:reverse?e.curve.slice().reverse():e.curve,forward,back,width:e.width??s.width,structure};
}
function travelOrder(s,list) {
    return !!s.reversed!==!!list[0].e.reversed?list.slice().reverse():list;
}

// The game can make an internal lane steeper than either approach.
// Identify the deck by its incident sections. Older previews only have
// the native node, normally the centroid of the physical road ends.
function laneGrades(model,alignment,profiles,issues) {
    const result=[];
    const routes=new Map(model.routes.map(r=>[r.id,r]));
    for (const p of profiles) {
        if (!p.lanes || !Number.isFinite(p.peakLaneGrade)) continue;
        const names=p.sections?.map(i=>model.sections[alignment[i]?.part]?.route);
        let closest=Infinity, index;
        for (const [i,j] of model.junctions.entries()) {
            if (names && !j.approaches.every(a=>names.includes(a.route))) continue;
            const at=j.mouths.reduce((sum,m)=>({x:sum.x+m.x/j.mouths.length,z:sum.z+m.z/j.mouths.length}),{x:0,z:0});
            const d=Math.min(distance(p.at,at),distance(p.at,j.at));
            if (d<closest && d<=(names ? j.length : .25)) { closest=d; index=i; }
        }
        if (index==null) continue;
        const j=model.junctions[index];
        const limit=Math.min(...j.approaches.map(a=>routes.get(a.route)?.limit??Infinity));
        if (!Number.isFinite(limit)) continue;
        const actual=round(p.peakLaneGrade);
        result.push({index,peakLaneGrade:actual,laneGradeLimit:limit});
        if (actual>limit+.005) {
            const name=j.id??j.route;
            issues.push({number:issues.length+1,kind:"junction-grade",at:p.at,route:name,actual,limit,
                message:"An internal lane at "+name+" reaches "+actual+"%. The target is "+limit+"%. Try a flatter junction or a longer approach."});
        }
    }
    return result;
}

export async function nativeReview({model,site,spec},alignment,profiles=[]) {
    const byPart=new Map();
    const actual=new Map();
    for (const segment of alignment) {
        if (!byPart.has(segment.part)) byPart.set(segment.part,[]);
        byPart.get(segment.part).push({e:segment});
    }
    const missing=[],changed=[],laneIssues=[],measured=[];
    const planned=await resolveRoutes(spec,site);
    for (const r of model.routes) {
        const path = planned.get(r.id);
        if (r.existing) {actual.set(r.id,path); continue;}
        const pieces=[];
        for (const id of r.sections) {
            const list=byPart.get(id), expected=model.sections[id];
            if (!list) {missing.push(id);continue;}
            const spans=travelOrder(expected,list).map(({e})=>oriented(expected,e));
            for (const [k,span] of spans.entries()) {
                measured.push({...expected,...span,start:k?null:expected.start,end:k===spans.length-1?expected.end:null});
                if (expected.mode==="road" && (span.forward!==expected.forward || span.back!==expected.back))
                    laneIssues.push({kind:"lane-mismatch",route:r.id,at:span.curve[0],
                        message:r.id+" has "+span.forward+" lanes forward and "+span.back+" back here. The plan calls for "+
                            expected.forward+" forward and "+expected.back+" back."});
            }
            pieces.push({s:expected.station,curves:spans.map(a=>a.curve),widths:spans.map(a=>a.width)});
            if (spans.some(s=>s.structure!==expected.structure))
                changed.push({route:r.id,section:id,expected:expected.structure,actual:[...new Set(spans.map(s=>s.structure))]});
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
        // Retain the authored choices (including Move), but measure the
        // actual curvature, reversals and grades of the game preview.
        const widths=pieces.flatMap(p=>p.curves.map((_,k)=>({width:p.widths?.[k]??path.width})));
        actual.set(r.id,{...path,...measure(curves),pieces:widths,choice:r.alignment});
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
    const junctions=laneGrades(model,alignment,profiles,issues);
    for (const issue of laneIssues) issues.push({...issue,number:issues.length+1});
    const laneChecks=checkLanes({...model,sections:measured},site);
    return {issues,crossings,structureChanges:changed,junctions,laneChecks,
        routes:[...metrics].filter(([id])=>actual.has(id)).map(([id,stat])=>({id,...stat,length:round(actual.get(id).length)}))};
}

// Keep the authored graph immutable for later edits. Expand only the
// measured edition, restoring travel order for reversed game prefabs.
export function measuredModel(model,alignment,review,supports,stage,geometry) {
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
        const ids=[];
        let start=s.start, a=s.station;
        for (const {e,i} of travelOrder(s,pieces)) {
            const span=oriented(s,e);
            const {curve}=span;
            const last=ids.length===pieces.length-1;
            const b=last?s.endStation:a+length(curve);
            const end=last?s.end:nodes.length;
            if (!last) nodes.push({id:end,at:curve[3],degree:2});
            const id=sections.length;
            indices.set(i,id);
            sections.push({...s,...span,id,start,end,station:round(a),endStation:round(b),sourceSection:s.id});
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
            ...r.mode==="road"?{laneRuns:laneRuns(ordered.map(id=>sections[id]))}:{},
            startBearing:round(tangent(first,0).bearing),endBearing:round(tangent(last,1).bearing)};
    });
    const junctions=model.junctions.slice();
    for (const {index,...profile} of review.junctions??[]) junctions[index]={...junctions[index],...profile};
    const measured={...model,stage,nodes,sections,routes,junctions,crossings:review.crossings,
        laneChecks:review.laneChecks??model.laneChecks,
        issues:review.issues.map(i=>i.sections ? {...i,sections:remap(i.sections)} : i)};
    if (geometry) {
        // Native sections can be split or reversed. Surface caps belong
        // to physical ends. Path directions stay in vehicle travel order.
        const section=i=>indices.get(i);
        measured.laneGeometry={
            nodes:geometry.nodes.map(n=>({...n,sections:n.sections.map(section)})),
            lanes:geometry.lanes.map(l=>l.section==null?l:{...l,section:section(l.section)}),
            surfaces:geometry.surfaces.map(s=>{
                const id=section(s.section);
                return !!alignment[s.section].reversed!==!!sections[id].reversed
                    ? {...s,section:id,start:s.end,end:s.start} : {...s,section:id};
            })
        };
    }
    if (supports) {
        measured.supportStage=review.supports?.stage??stage;
        measured.supports=supports.map(({role,at,size,yaw,sections})=>({role,at,size,yaw,
            sections:sections.filter(i=>indices.has(i)).map(i=>indices.get(i))})).filter(o=>o.sections.length);
    }
    return measured;
}
