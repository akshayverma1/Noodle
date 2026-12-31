import { round, sample, distance } from "./site.mjs";
import { at, tangent, portion, measure, station, cut, length, split } from "./curve.mjs";
import { resolveRoutes } from "./intent.mjs";
import { improve, review } from "./review.mjs";
import { intent } from "./design-schema.mjs";
import { decks } from "./junction.mjs";
import { corridorReport, corridorSummary } from "./corridor.mjs";
import { bindIntent } from "./bindings.mjs";
import { checkLanes, laneRuns, prepareLanes } from "./lanes.mjs";

export function flat(ground=0,leftHandTraffic=false) {
    return {flat:true,ground,leftHandTraffic,roads:[],objects:[],center:{x:0,z:0},
        radius:1000,heights:[[ground,ground],[ground,ground]]};
}

const xyz = p => ({x:p.x,z:p.z,y:p.y});
const position = p => ({x:round(p.x),z:round(p.z),y:round(p.y)});
const pointKey = p => [p.x,p.z,p.y].map(v=>Math.round(v*1000)).join(",");
export function mergeIntent(previous,patch,drop=[]) {
    const changes = previous ? intent.partial().parse(patch) : intent.parse(patch);
    const result={...previous,...changes};
    for (const key of ["routes","junctions","corridors"]) {
        if (!result[key]) continue;
        const byName=new Map(previous?.[key]?.map(r=>[r.id,r]));
        for (const id of drop) byName.delete(id);
        const edited=changes[key]??[];
        if (new Set(edited.map(r=>r.id)).size!==edited.length) throw new Error("Each route or junction needs a unique name.");
        for (const r of edited) byName.set(r.id,r);
        result[key]=[...byName.values()];
    }
    return intent.parse(result);
}

// A Super Node carries several mouths. Collapse only the stretch in which
// the two decks overlap. Each retained approach still starts on the original
// alignment and the renderer can see both physical and logical endpoints.
function junctions(routes,spec,pass) {
    const fixes = [], edits = new Map();
    function insert(id,from,to,point) {
        if (!edits.has(id)) edits.set(id,[]);
        edits.get(id).push({from:Math.min(from,to),to:Math.max(from,to),point});
    }
    for (const join of pass.joins) {
        const r = spec.routes.find(r=>r.id===join.a);
        if (r?.kind!=="ramp" || !join.separated || !join.barrier || r.junction==="standard") continue;
        const parent = routes.get(join.b), child = routes.get(join.a);
        if (!parent || parent.existing) continue;
        // End the shared deck on an existing cut if trimming it would
        // otherwise leave a tiny support span at the tip of the split.
        let reach = join.overlap+3;
        const stops = [...child.stations.map(s=>Math.abs(s-join.sa)),
            ...parent.stations.map(s=>(s-join.sb)*join.sign)].sort((a,b)=>a-b);
        for (const s of stops) if (s>reach && s-reach<8 && s<join.overlap+20) reach=s;
        const a = join.sa===0 ? reach : child.length-reach;
        const b = join.sb+join.sign*reach;
        if (Math.min(a,child.length-a,b,parent.length-b)<4) continue;
        const inside = (id,s) => id===join.b && (s-join.sb)*join.sign>=0 && (s-join.sb)*join.sign<=reach ||
            id===join.a && Math.abs(s-join.sa)<=reach;
        if (pass.joins.some(j=>j!==join && (inside(j.a,j.sa)||inside(j.b,j.sb)))) continue;
        const centre = xyz(station(parent,join.sb));
        const outer = station(child,a), through = station(parent,b);
        const rise = Math.max(Math.abs(through.y-centre.y),Math.abs(outer.y-centre.y));
        // On a consistent slope the two mouths follow the same grade.
        // Never turn a vertical split into a banked deck automatically.
        if (r.junction!=="super" && Math.abs(through.y-outer.y)>.3) continue;
        insert(child.id,join.sa,a,centre);
        insert(parent.id,join.sb,b,centre);
        join.combined=true;
        fixes.push({kind:"supernode",route:join.a,parent:join.b,at:position(centre),length:round(reach),
            changeInHeight:round(rise),mouths:[position(outer),position(through)],
            approaches:[child,parent].map((r,i)=>({route:r.id,width:r.width,mode:r.mode,
                curves:portion(r,i===0 ? join.sa : join.sb,i===0 ? a : b)}))});
    }
    return {edits,fixes};
}

function structure(route,curve,site) {
    // The game selects open decks and portals with thresholds from the
    // actual prefab. Final splits at terrain transitions come from review.
    const mid=at(curve,.5), offset=p=>p.y-sample(site,p);
    // ElevationProfile.SetQuay only acts on a raised endpoint. Preserve
    // the request even on low ground, where the survey is approximate.
    if (route.quay && Math.max(offset(curve[0]),offset(curve[3])) >= (route.elevationLimit||4))
        return "quay-"+route.quay;
    if (!(route.elevationLimit>0))
        return offset(mid)>2 ? "elevated" : offset(mid)< -4 ? "tunnel" : "surface";
    const limit=route.elevationLimit;
    const values=[curve[0],mid,curve[3]].map(offset);
    if (route.bridgeOnly || Math.max(...values)>=2*limit) return "elevated";
    if (Math.max(...values)<=-2*limit && Math.min(...values)<=-3*limit) return "tunnel";
    return "surface";
}
// Compare the shared portion of a fork with the ground before construction.
// The game can leave small patches of terrain through a long recessed node.
// Keep the measurements separate from clearance and the player's grade limits.
function groundOffset(j,site) {
    let low, min=Infinity, max=-Infinity;
    for (const arm of j.approaches) for (const c of arm.curves) {
        const n=Math.max(1,Math.ceil(length(c)/4));
        for (let i=0;i<=n;i++) {
            const p=at(c,i/n);
            if (!site.flat && (Math.abs(p.x-site.center.x)>site.radius || Math.abs(p.z-site.center.z)>site.radius))
                return;
            const offset=p.y-sample(site,p);
            if (offset<min) { min=offset; low=p; }
            max=Math.max(max,offset);
        }
    }
    if (low) return {min:round(min),max:round(max),low:position(low)};
}

function materialize(routes,site,pass,analysis,fixes,edits) {
    const nodes = [], sections = [], paths = [], index = new Map();
    function node(p,link) {
        const key = pointKey(p);
        if (!index.has(key)) {
            const n = {id:nodes.length,at:xyz(p)};
            index.set(key,n);
            nodes.push(n);
        }
        const n = index.get(key);
        if (link?.edge) {
            if (n.anchor && n.anchor.edge!==link.edge) {
                const a = site.roads.find(e=>e.edge===link.edge), b = site.roads.find(e=>e.edge===n.anchor.edge);
                if (a[link.t===0?"start":"end"] !== b[n.anchor.t===0?"start":"end"])
                    throw new Error("Two different live nodes share a point. Combine or separate the junction first.");
            }
            n.anchor={edge:link.edge,t:link.t,point:xyz(link.point)};
        }
        return n.id;
    }
    function add(route,c,s,e,from,to) {
        const shared = route.links ?? {};
        const first = s<.005 ? shared.start : undefined, last = e>route.length-.005 ? shared.end : undefined;
        // Automatic support cuts near an offset mouth can disconnect the
        // first native section. Give the game a real midpoint on the same
        // cubic, preserving both controls and the logical junction.
        const part=route.pieces ? route.stations.findIndex(v=>v>(s+e)*.5)-1 : -1;
        const layout=route.pieces?.[part]??route;
        const maxSpan=layout.bridgeSpan>1 ? .95*layout.bridgeSpan : 72;
        if ((from || to || first?.deck || last?.deck) && e-s>maxSpan) {
            const [a,b]=split(c,.5);
            const middle=s+length(a);
            add(route,a,s,middle,from);
            add(route,b,middle,e,undefined,to);
            return;
        }
        const id = sections.length;
        const a=part>=0 && Math.abs(s-route.stations[part])<.01 ? {...layout.start,y:c[0].y} : c[0];
        const b=part>=0 && Math.abs(e-route.stations[part+1])<.01 ? {...layout.end,y:c[3].y} : c[3];
        const start=node(from ?? first?.point ?? a,first?.binding ?? first);
        const end=node(to ?? last?.point ?? b,last?.binding ?? last);
        const station = round(s);
        sections.push({id,route:route.id,network:layout.network,mode:route.mode,width:layout.width,
            forward:layout.forward,back:layout.back,...layout.reversed?{reversed:true}:{},
            station,endStation:round(e),start,end,structure:structure(route,c,site),curve:c.map(xyz)});
    }
    for (const route of routes.values()) {
        const {id,network,mode,width,existing,estimatedWidth,solvers} = route;
        if (existing) {
            paths.push({id,network,mode,width,length:round(route.length),existing:true,...mode==="road"?{laneRuns:laneRuns(route.pieces)}:{},
                edges:route.pieces.map(p=>({edge:p.edge,reverse:p.reverse,width:p.width,curve:p.curve}))});
            continue;
        }
        const initial = sections.length;
        let s=0, logical;
        for (const edit of [...(edits.get(id)??[]).sort((a,b)=>a.from-b.from),{from:route.length}]) {
            if (edit.from-s>.005) {
                const intervals = portion(route,s,edit.from);
                let d=s;
                for (const [i,c] of intervals.entries()) {
                    const e = d+length(c);
                    add(route,c,d,e,i===0 ? logical : undefined,i===intervals.length-1 ? edit.point : undefined);
                    d=e;
                }
            }
            s=edit.to;
            logical=edit.point;
        }
        const built = sections.slice(initial);
        paths.push({id,network,mode,width,estimatedWidth,solvers,quay:route.quay,...mode==="road"?{laneRuns:laneRuns(built)}:{},
            length:round(route.length),start:position(route.curves[0][0]),end:position(route.curves.at(-1)[3]),
            startBearing:round(tangent(route.curves[0],0).bearing),endBearing:round(tangent(route.curves.at(-1),1).bearing),
            ...analysis.metrics.get(id),sections:built.map(x=>x.id)});
    }
    for (const {id} of nodes) {
        const count = sections.reduce((n,s)=>n+(s.start===id || s.end===id ? 1 : 0),0);
        nodes[id].degree=count;
    }
    return {schema:"noodle.network/1",units:"m",axes:{x:"east",z:"north",y:"up",bearing:"clockwise from north"},
        city:site.city,site:site.flat ? {ground:site.ground} : {center:site.center,radius:site.radius},
        leftHandTraffic:site.leftHandTraffic,routes:paths,nodes,sections,
        changes:pass.changes,junctions:fixes.map(j=>({...j,groundOffset:groundOffset(j,site)})),
        crossings:analysis.crossings,issues:analysis.issues};
}

export async function design(input,site=flat()) {
    const spec=bindIntent(intent.parse(input),site);
    const routes=await resolveRoutes(spec,site);
    for (const r of spec.routes) for (const name of [...(r.over??[]),...(r.under??[])])
        if (!routes.has(name) && !spec.junctions?.some(j=>j.id===name) && !site.roads.some(e=>e.edge===name))
            throw new Error("Unknown crossing route " + name + ".");
    prepareLanes(routes,spec,site);
    const pass=await improve(routes,site,spec);
    const {edits,fixes}=junctions(routes,spec,pass);
    const analysis=await review(routes,site,spec,pass);
    for (const fix of fixes) if (Math.abs(fix.mouths[0].y-fix.mouths[1].y)>.3)
        analysis.issues.push({kind:"junction-slope",number:analysis.issues.length+1,at:fix.at,route:fix.route,
            message:"These branches meet the deck at different heights. Check the cross slope in the preview."});
    const model=materialize(routes,site,pass,analysis,fixes.concat(decks(routes).map(r=>r.record)),edits);
    model.laneChecks=checkLanes(model,site);
    if (spec.corridors?.length) model.corridors=await corridorReport(model,spec);
    return model;
}

export function brief(model) {
    const {nodes,sections,laneGeometry,...summary}=model;
    return {...summary,corridors:corridorSummary(model.corridors),nodes:nodes.length,sections:sections.length,junctions:model.junctions.map(({approaches,axis,...j})=>j),
        routes:model.routes.map(({sections,edges,...r})=>({...r,sections:sections?.length,edges:edges?.length}))};
}
export {roadPlan as drawing} from "./road-plan.mjs";
export function operation(model,allowSideEffects) {
    if (!model.sections.length) throw new Error("The draft contains no new sections.");
    const quays=new Map(model.routes.map(r=>[r.id,r.quay]));
    return {kind:"model",allowSideEffects,nodes:model.nodes.map(({at,anchor})=>({at,anchor})),
        sections:model.sections.map(({network,start,end,curve,route,reversed})=>{
            let quay=quays.get(route);
            if (reversed) {
                [start,end]=[end,start];
                curve=curve.slice().reverse();
                if (quay) quay=quay==="left"?"right":"left";
            }
            return {network,start,end,curve,route,quay};
        })};
}
