// A junction mark locates a split along a line. It is not a steering
// instruction. Fit the whole line before laying out either side of a fork.
import {flip,heading,measure,nearest,polar,portion,station,tangent,turn} from "./curve.mjs";
import {distance,round} from "./site.mjs";
import {designNodes,laneGraph,lanePaths,retainedByArm} from "./lane-paths.mjs";
import {nodeArms,offsetCurve} from "./lanes.mjs";
import {solve} from "./solver.mjs";

const side=(ref,first)=>ref.side??(first?"front":"back");
const reversePose=p=>({...p,bearing:p.bearing==null?undefined:(p.bearing+180)%360,
    curvature:-(p.curvature??0),grade:-(p.grade??0)});

export function corridorChain(c,routes) {
    const arms=c.routes.map(id=>{
        const r=routes.get(id);
        if (r?.kind!=="connect") throw new Error(c.id+" · Choose a Connect route for "+id+".");
        return r;
    });
    const joins=arms.slice(1).map((b,i)=>{
        const a=arms[i], shared=[a.from,a.to].filter(p=>p.junction &&
            (p.junction===b.from.junction || p.junction===b.to.junction));
        if (shared.length!==1) throw new Error(c.id+" · "+a.id+" and "+b.id+" need one shared junction.");
        return shared[0].junction;
    });
    const steps=arms.map((r,i)=>{
        const reverse=i ? r.to.junction===joins[i-1] : r.from.junction===joins[0];
        const start=reverse?r.to:r.from, end=reverse?r.from:r.to;
        if (i<joins.length && end.junction!==joins[i])
            throw new Error(c.id+" · Arrange the routes in travel order.");
        return {r,reverse,start,end};
    });
    const joints=joins.map((id,i)=>{
        const a=steps[i], b=steps[i+1];
        const backward=side(a.end,a.reverse)==="front";
        if (side(b.start,!b.reverse)===(backward?"front":"back"))
            throw new Error(c.id+" · Cross "+id+" from one side to the other.");
        return {id,backward,through:[a.r.id,b.r.id]};
    });
    return {c,steps,joints};
}

export function corridors(spec) {
    const routes=new Map(spec.routes.map(r=>[r.id,r]));
    const frames=new Map(),parts=new Map(),pending=new Map();
    for (const c of spec.corridors??[]) {
        const chain=corridorChain(c,routes);
        if (pending.has(c.id) || routes.has(c.id) || spec.junctions?.some(j=>j.id===c.id))
            throw new Error("Choose a distinct name for corridor "+c.id+".");
        for (const {r} of chain.steps) {
            if (parts.has(r.id)) throw new Error(r.id+" · Choose one corridor for this route.");
            parts.set(r.id,null);
        }
        for (const joint of chain.joints) {
            joint.j=spec.junctions?.find(j=>j.id===joint.id);
            if (!joint.j || joint.j.at.edge || frames.has(joint.id))
                throw new Error(c.id+" · Choose a free junction for "+joint.id+".");
            frames.set(joint.id,null);
        }
        pending.set(c.id,chain);
    }
    return {frames,parts,pending};
}

export async function fitCorridor({c,steps,joints},{frames,parts},resolve,type,options) {
    const first=steps[0], last=steps.at(-1);
    const start=resolve(first.start,!first.reverse), end=resolve(last.end,last.reverse);
    const points=[first.reverse?reversePose(start):start];
    const straights=[];
    for (const [i,{r,reverse}] of steps.entries()) {
        const guides=(r.via??[]).map(p=>resolve(p,true));
        if (reverse) guides.reverse();
        const base=points.length-1;
        points.push(...guides);
        // A forced straight that reaches a junction needs a fixed end.
        const next=steps[i+1];
        if (next && (r.straight || next.r.straight || r.straightSpans?.includes(reverse?0:guides.length) ||
            next.r.straightSpans?.includes(next.reverse?next.r.via?.length??0:0)))
            points.push(resolve(joints[i].j.at,true));
        for (let k=0;k<=guides.length;++k)
            if (r.straight || r.straightSpans?.includes(reverse?guides.length-k:k)) straights[base+k]=true;
    }
    points.push(last.reverse?reversePose(end):end);
    const a=points[0], b=points.at(-1);
    if (c.runIn) {
        points.splice(1,0,polar(a,a.bearing??heading(a,points[1]),c.runIn));
        straights.unshift(true);
    }
    if (c.runOut) {
        points.splice(-1,0,polar(b,b.bearing??heading(points.at(-2),b),-c.runOut));
        straights[points.length-2]=true;
    }
    const {mode,width}=type(first.r);
    const result=await solve({kind:"connect",auto:true,allowLoop:false,points,width,rail:mode==="rail",foot:mode==="path",
        straightSpans:straights.length?Array.from({length:points.length-1},(_,i)=>!!straights[i]):undefined,
        preferredRadius:c.preferredRadius,eased:c.eased??options.eased});
    const axis=measure(result.curves);
    let cursor=0;
    for (const [i,step] of steps.entries()) {
        const joint=joints[i];
        const s=joint?nearest(axis,joint.j.at):axis.length;
        const half=joint?(joint.j.length??60)/2:0;
        if (s-half<=cursor+.01 || s+half>axis.length+.005)
            throw new Error(c.id+" · Move the junctions further apart or shorten their lengths near "+step.r.id+".");
        let curves=portion(axis,cursor,s-half);
        const section=measure(curves), span=type(step.r).width;
        const trim=path=>Math.min(path.stations[1],path.length-path.stations.at(-2));
        if (curves.length>1 && trim(section)<span) {
            const candidate=await solve({kind:"repartition",curves,width:span});
            if (trim(measure(candidate.curves))>trim(section)+.1) curves=candidate.curves;
        }
        parts.set(step.r.id,{curves:step.reverse?flip(curves):curves,solver:result.solver});
        if (joint) {
            const {id,through,backward}=joint;
            const p=station(axis,s);
            const span=portion(axis,s-half,s+half);
            frames.set(id,{id:c.id,through,mode,center:backward?reversePose(p):p,
                curves:backward?flip(span):span});
        }
        cursor=s+half;
    }
}

// A pair of tracks can continue along one side of a quad track. Preserve
// its actual lateral offset. If the two offsets differ, Connect fits the
// change using the bearings and curvature inherited at both cuts.
export function continueLine(part,from,to) {
    const c=part.curves;
    const start=c[0][0], end=c.at(-1)[3];
    const t=tangent(c[0],0);
    const h=t.bearing*Math.PI/180;
    const offset=(from.x-start.x)*Math.cos(h)-(from.z-start.z)*Math.sin(h);
    const shifted=c.map(q=>offsetCurve(q,offset));
    if (distance(shifted[0][0],from)>.005 || distance(shifted.at(-1)[3],to)>.005 ||
        from.bearing!=null && Math.abs(turn(t.bearing,from.bearing))>.01 ||
        to.bearing!=null && Math.abs(turn(tangent(c.at(-1),1).bearing,to.bearing))>.01) return;
    return shifted;
}

async function steering(curves) {
    const q=await solve({kind:"quality",curves});
    return {minRadius:q.radius==null || q.radius>1e6?null:round(q.radius),
        counterTurn:round(q.counterTurn),reversals:q.reversals};
}

// A smooth through line can still have a crooked branch. Check the
// actual movements even when the design names no through routes.
export async function junctionSteering(model,site) {
    const geometry=model.laneGeometry;
    if (!geometry) return;
    const arms=nodeArms(model,site), indices=designNodes(model,arms);
    const lanes=geometry.lanes.slice(), groups=[];
    for (const [i,n] of geometry.nodes.entries()) {
        const node=indices[i], entries=arms.get(node);
        if (!entries || entries.length<3) continue;
        const ends=[], retained=retainedByArm(entries,n.retained);
        for (const a of entries) {
            if (a.edge.id!=null) {
                ends.push({...a,id:a.edge.id});
                continue;
            }
            const cap=retained.get(a);
            if (!cap?.lanes?.length) continue;
            const id="retained/"+i+"/"+ends.length;
            lanes.push(...cap.lanes.map(l=>({...l,section:id})));
            ends.push({...a,id});
        }
        groups.push({i,node,ends});
    }
    const graph=laneGraph({lanes}), result=[];
    for (const {i,node,ends} of groups) {
        const at=model.nodes[node].at;
        const mark=model.junctions.find(j=>distance(j.at,at)<.025 && Math.abs(j.at.y-at.y)<.025);
        const junction=mark?.id??mark?.route??model.laneChecks?.find(c=>c.node===node)?.junction??"Node "+node;
        const movements=[];
        for (const a of ends) for (const b of ends) {
            if (a===b || Math.abs(turn(a.away,b.away))<90) continue;
            const paths=new Map();
            for (const path of lanePaths(graph,[a.id,b.id])) {
                const middle=path.filter(l=>l.node===i && distance(l.curve[0],l.curve[3])>.01);
                if (!middle.length) continue;
                const key=middle[0].from+"/"+middle.at(-1).to;
                if (paths.has(key)) continue;
                const curves=middle.map(l=>l.curve);
                if (curves.some(c=>distance(c[0],c[1])<1e-6 || distance(c[2],c[3])<1e-6)) continue;
                paths.set(key,{...await steering(curves),unsafe:middle.some(l=>l.unsafe)});
            }
            if (!paths.size) continue;
            const stats=[...paths.values()], angles=stats.map(s=>s.counterTurn);
            const radii=stats.map(s=>s.minRadius).filter(r=>r!=null);
            movements.push({from:a.route,to:b.route,paths:stats.length,unsafe:stats.filter(s=>s.unsafe).length,
                minRadius:radii.length?Math.min(...radii):null,minCounterTurn:Math.min(...angles),
                maxCounterTurn:Math.max(...angles),reversals:Math.max(...stats.map(s=>s.reversals))});
        }
        if (movements.length) result.push({junction,node,movements});
    }
    return result;
}

// Compute steering in travel order. Measuring each arm separately misses
// a reversal at a junction, even when all its tangents agree perfectly.
export async function corridorReport(model,spec) {
    if (!spec.corridors?.length) return;
    const graph=model.laneGeometry && laneGraph(model.laneGeometry);
    const inputs=new Map(spec.routes.map(r=>[r.id,r]));
    const routes=new Map(model.routes.map(r=>[r.id,r]));
    const report=[];
    for (const c of spec.corridors) {
        const {steps,joints}=corridorChain(c,inputs);
        const curves=[],order=[];
        for (const [i,{r,reverse}] of steps.entries()) {
            const ids=routes.get(r.id).sections;
            const arm=ids.map(id=>model.sections[id].curve);
            curves.push(...(reverse?flip(arm):arm));
            order.push(...(reverse?ids.slice().reverse():ids));
            if (i<joints.length) {
                const {id,backward}=joints[i];
                const axis=model.junctions.find(j=>j.id===id).axis;
                curves.push(...(backward?flip(axis):axis));
            }
        }
        const line={id:c.id,routes:c.routes,junctions:joints.map(j=>j.id),...await steering(curves)};
        if (graph) {
            line.paths=[];
            for (const reverse of [false,true]) for (const path of lanePaths(graph,reverse?order.slice().reverse():order)) {
                const trajectory=path.map(l=>l.curve).filter(c=>distance(c[0],c[3])>.01);
                if (!trajectory.length) continue;
                const metrics=await steering(trajectory);
                line.paths.push({reverse,lanes:path.map(l=>l.index),...metrics});
            }
        }
        report.push(line);
    }
    return report;
}

export const corridorSummary=report=>report?.map(({paths,...line})=>paths?
    {...line,paths:paths.map(({lanes,...stats})=>stats)}:line);
