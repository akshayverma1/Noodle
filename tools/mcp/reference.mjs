import {distance, imageFrame, round} from "./site.mjs";
import {heading, measure, nearest, station} from "./curve.mjs";
import {closest, flatten} from "./review.mjs";

const xy = ({x,z}) => ({x,z});

// Order both directions in a common frame. Looking a little past a shared
// mark disambiguates several branches drawn from exactly the same pixel.
function orderBranches(j,back,front,routes,reference) {
    const dx=(front.x-back.x)/j.length, dz=(front.z-back.z)/j.length;
    const arms={front:[],back:[]};
    for (const [i,r] of routes.entries()) for (const end of ["from","to"]) {
        const ref=r[end];
        if (ref?.junction!==j.id) continue;
        const marks=reference[i].points;
        const points=end==="from"?marks:marks.slice().reverse();
        ref.side??=distance(points[0],front)<=distance(points[0],back)?"front":"back";
        const base=ref.side==="front"?front:back, sign=ref.side==="front"?1:-1;
        const lateral=p=>(p.x-base.x)*dz-(p.z-base.z)*dx;
        const axial=p=>sign*((p.x-base.x)*dx+(p.z-base.z)*dz);
        const reach=Math.min(25,j.length*.5);
        let value=lateral(points[0]);
        for (let k=1;k<points.length;++k) {
            const a=points[k-1], b=points[k], x=axial(a), y=axial(b);
            if (x>=reach) break;
            if (y<=x) continue;
            value=lateral(a)+(lateral(b)-lateral(a))*Math.min(1,(reach-x)/(y-x));
            if (y>=reach) break;
        }
        arms[ref.side].push({ref,value});
    }
    for (const group of Object.values(arms)) {
        group.sort((a,b)=>a.value-b.value);
        for (const [index,arm] of group.entries()) arm.ref.order??=index;
    }
}

export function registerTraces(spec,projection) {
    const {project,...scale}=projection?{project:projection}:imageFrame(spec.landmarks);
    const steps=[],routes=[],reference=[],junctions=[];
    const map=p=>xy(project(p));
    for (const {points,from,to,release,kind="connect",id="route-"+(routes.length+1),...attributes} of spec.traces) {
        const marks=points.map(map);
        reference.push({id,points:marks});
        const straight=i=>i>0 && (attributes.straight || attributes.straightSpans?.includes(i-1));
        steps.push({kind:"draw",network:attributes.network,points:marks.map((p,i)=>({
            ...p,offset:points[i].offset??0,...straight(i)?{straight:true}:{}
        }))});
        const last=marks.length-1;
        const route={kind,id,...attributes};
        routes.push(route);
        if (kind==="follow") {
            route.start=marks[route.reverse?last:0];
            route.until=marks[route.reverse?0:last];
            continue;
        }
        // Leave unspecified heights free between bridge contacts. Parent
        // references stay attached as the main line changes in later drafts.
        const pin=i=>({...marks[i],...points[i].offset!=null?{offset:points[i].offset}:{}});
        const end=(ref,i)=>{
            if (ref?.route && ref.at==null && !ref.near) return {...ref,near:marks[i]};
            if (ref) return {...ref};
            const p=pin(i);
            if (kind==="loop" || kind==="ramp")
                p.bearing=i===0?heading(marks[0],marks[1]):heading(marks[last-1],marks[last]);
            return p;
        };
        route.from=end(from,0);
        route.to=end(to,last);
        // A mark on a parametric run is a comparison point, not a guide
        // forcing the road back through that location after the taper.
        if (kind==="loop" || route.straight) continue;
        let firstGuide=1,afterGuides=last;
        if (kind==="ramp") {
            // Image spans count from the first mark. Connect only sees
            // the marks outside the part that follows the main road.
            if (route.straightSpans?.length) {
                if (release==null) throw new Error(id+" · Mark where the ramp leaves or joins the main road.");
                const start=route.entry?0:release, end=route.entry?release:last;
                if (route.straightSpans.some(i=>i<start || i>=end))
                    throw new Error(id+" · Choose a straight section outside the stretch that follows the main road.");
                route.straightSpans=route.straightSpans.map(i=>i-start);
            }
            if (release==null) continue;
            if (release>last || release===(route.entry?last:0))
                throw new Error(id+" · Mark a release farther along the parent.");
            route.until=marks[release];
            if (route.entry) {
                afterGuides=release;
                if (!release && !from) delete route.from;
            } else {
                firstGuide=release+1;
                if (release===last && !to) delete route.to;
            }
        }
        if (afterGuides>firstGuide) route.via=points.slice(firstGuide,afterGuides).map(({flex},i)=>
            ({...pin(i+firstGuide),...flex!=null?{flex}:{}}));
    }
    for (const {back,front,offset,...props} of spec.junctions??[]) {
        const a=map(back),b=map(front),length=distance(a,b);
        if (!(length>.001)) throw new Error("Mark two distinct ends for "+props.id+".");
        const j={...props,at:{x:(a.x+b.x)/2,z:(a.z+b.z)/2,...offset!=null?{offset}:{}},
            bearing:heading(a,b),length};
        orderBranches(j,a,b,routes,reference);
        junctions.push(j);
    }
    // Plain Draw cannot encode a lane schedule. Never offer an alternate
    // build that silently drops a requested count or only draws some roads.
    const lanes=routes.some(r=>r.lanes || r.laneChanges?.length || r.balanceA || r.balanceB || r.auxiliaryLength);
    const guided=spec.corridors?.length;
    return {...scale,steps:lanes || guided?[]:steps,...lanes || guided?
        {note:"Use the draft to preserve connected alignments and lane counts."}:{},
        draft:{routes,reference,...junctions.length?{junctions}:{},...guided?{corridors:spec.corridors}:{}}};
}

// Compare plan crossings separately from clearance checks. Even a safe
// overpass can be the wrong road layout. Ignore touches at a common end.
function crossings(left,right) {
    const result=[];
    for (const l of left.spans) for (const r of right.spans) {
        // Compare a loop with itself once, excluding consecutive chords.
        if (left===right && l.index+1>=r.index) continue;
        if (l.maxX<r.minX || r.maxX<l.minX || l.maxZ<r.minZ || r.maxZ<l.minZ) continue;
        const cross=(l.b.x-l.a.x)*(r.b.z-r.a.z)-(l.b.z-l.a.z)*(r.b.x-r.a.x);
        if (Math.abs(cross)<1e-9*l.length*r.length) continue;
        const [a,b,s,t]=closest(l,r);
        if (distance(a,b)>.001 || Math.min(s,t,left.length-s,right.length-t)<.05 ||
            result.some(p=>distance(a,p)<.05)) continue;
        result.push({x:round(a.x),z:round(a.z)});
    }
    return result;
}

function lines(path,marks) {
    const spans=[];
    const add=({a,b,s,length})=>spans.push({a,b,s,length,index:spans.length,minX:Math.min(a.x,b.x),maxX:Math.max(a.x,b.x),
        minZ:Math.min(a.z,b.z),maxZ:Math.max(a.z,b.z)});
    if (path) {
        flatten(path,add);
        return {spans,length:path.length};
    }
    let s=0;
    for (let i=1;i<marks.length;++i) {
        const a=marks[i-1],b=marks[i],length=distance(a,b);
        if (length>.001) add({a,b,s,length});
        s+=length;
    }
    return {spans,length:s};
}

export function referenceFit(model,reference) {
    const routes=[],missing=[],pairs=[],changes=[];
    for (const {id,points} of reference) {
        const route=model.routes.find(r=>r.id===id);
        if (!route) { missing.push(id); continue; }
        const path=measure(route.existing?route.edges.map(e=>e.curve):route.sections.map(i=>model.sections[i].curve));
        const errors=points.map((p,i)=>{
            const s=i===0?0:i===points.length-1?path.length:nearest(path,p);
            return {index:i,station:round(s),error:distance(p,station(path,s))};
        });
        const peak=errors.reduce((a,b)=>a.error>b.error?a:b);
        routes.push({id,maxError:round(peak.error),mark:peak.index,station:peak.station,
            rms:round(Math.sqrt(errors.reduce((sum,p)=>sum+p.error**2,0)/errors.length))});
        const marked=lines(null,points),solved=lines(path);
        pairs.push({id,marked,solved});
        for (const other of pairs) {
            const before=crossings(other.marked,marked),after=crossings(other.solved,solved);
            if (before.length || after.length) changes.push({a:other.id,b:id,marked:before,solved:after,
                extra:after.length-before.length,
                ...before.length===1 && after.length===1?{shift:round(distance(before[0],after[0]))}:{}});
        }
    }
    return {units:"m",routes,missing,crossings:changes};
}
