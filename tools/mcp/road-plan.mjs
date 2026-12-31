// Geometry shared by the SVG export and the raster preview. Cross-sections
// are perpendicular to travel, with offsets positive to the right.
import {at,bridge,cut,heading,measure,mix,nearest,polar,radians,station,tangent,turn} from "./curve.mjs";
import {distance} from "./site.mjs";
import {laneCentres,nodeArms,offsetCurve} from "./lanes.mjs";
import {designNodes,laneGraph,lanePaths,retainedByArm} from "./lane-paths.mjs";

const average=(a,b)=>a.map((p,i)=>mix(p,b[i],.5));
const project=(p,o,h)=>(p.x-o.x)*Math.cos(radians(h))-(p.z-o.z)*Math.sin(radians(h));
const reversed=c=>c.slice().reverse();
const point=(p,bearing)=>({...p,bearing});
const sideways=(p,d)=>point(polar(p,p.bearing+90,d),p.bearing);

function layout(e,left,catalog) {
    const centres=laneCentres(e,catalog?.get(e.network));
    if (centres) return centres;
    const f=e.forward??0, b=e.back??0, n=f+b;
    const pitch=Math.min(e.mode==="rail"?5:4,e.width/Math.max(n,1));
    return Array.from({length:n},(_,k)=>({d:(k-(n-1)/2)*pitch,along:left?k<f:k>=b}));
}

// Some lanes have an intermediate path point on the same game section.
// Keep the true junction contacts for paint instead of reverting to the
// untrimmed road. The lane-path layer still holds every original cubic.
function continuousLines(lines) {
    const next=new Map(lines.map(l=>[l.from,l]));
    const ends=new Set(lines.map(l=>l.to));
    if (next.size!==lines.length || ends.size!==lines.length) return lines;
    const result=[];
    for (const first of lines) {
        if (ends.has(first.from)) continue;
        let last=first;
        while (next.has(last.to)) last=next.get(last.to);
        if (first===last) {result.push(first);continue;}
        const [a,b]=first.curve, [,,c,d]=last.curve;
        result.push({...first,to:last.to,curve:bridge(point(a,heading(a,b)),point(d,heading(c,d)))});
    }
    return result;
}

// The game trims each edge at the start of the junction. Use the actual
// lane pairs when present, preserving the orientation of the route.
function sectionLines(e,left,catalog,graph) {
    const measured=graph?.sections.get(e.id)?.filter(l=>!l.twoWay || graph.lanes[l.index].from===l.from);
    if (measured?.length) {
        const o=at(e.curve,.5), h=tangent(e.curve,.5).bearing;
        const runs=e.mode==="road" && measured.length>e.forward+e.back?continuousLines(measured):measured;
        const lines=runs.map(l=>{
            const along=Math.abs(turn(h,heading(l.curve[0],l.curve[3])))<90;
            return {d:project(at(l.curve,.5),o,h),along,curve:along?l.curve:reversed(l.curve),index:l.index};
        }).sort((a,b)=>a.d-b.d);
        if (e.mode==="rail" || lines.length===e.forward+e.back) return lines;
    }
    return layout(e,left,catalog).map(l=>({...l,curve:offsetCurve(e.curve,l.d)}));
}

const tracks=lines=>lines.filter((l,i)=>!i || l.d!==lines[i-1].d).map(l=>l.curve);

export function dividers(lines) {
    return lines.slice(1).map((b,i)=>{
        const a=lines[i];
        return {median:a.along!==b.along,curve:average(a.curve,b.curve)};
    });
}

function matches(a,b) {
    // Ordered lane matching. When the numbers differ, leave the smallest
    // displacement on the through lanes and taper the unmatched shoulder.
    if (!a.length || !b.length) return [];
    if (a.length>b.length) return matches(b,a).map(([b,a])=>[a,b]);
    const costs=Array.from({length:a.length+1},()=>new Array(b.length+1).fill(Infinity));
    costs[0].fill(0);
    for (let i=1;i<=a.length;++i) for (let k=i;k<=b.length;++k)
        costs[i][k]=Math.min(costs[i][k-1],costs[i-1][k-1]+(a[i-1].d-b[k-1].d)**2);
    const result=[];
    for (let i=a.length,k=b.length;i>0;--k)
        if (costs[i][k]<costs[i][k-1]) result.unshift([a[--i],b[k-1]]);
    return result;
}

// EdgeNodeGeometry supplies two half strips per approach. The inner
// edges need not meet. Trace the outside boundary from one gore to the
// next, crossing each mouth exactly once, to include the central apron.
function outline(caps) {
    if (caps.length<2 || caps.some(c=>c.length!==2)) return;
    const remaining=caps.map(([a,b])=>({left:a.left,right:b.right,a:a.right[3],b:b.left[3]}));
    let arm=remaining.shift();
    const first=arm, curves=[first.left];
    const meets=s=>distance(s.b,arm.a)<.05 || distance(s.right[3],arm.left[3])<.05;
    while (remaining.length) {
        const index=remaining.findIndex(meets);
        if (index<0) return;
        arm=remaining.splice(index,1)[0];
        curves.push(reversed(arm.right),arm.left);
    }
    if (meets(first)) return [...curves,reversed(first.right)];
}

// The game supplies the two halves of a long shoulder independently.
// Their ends can be offset by a metre or so. Join the paint at a common
// tangent, leaving the measured pavement, lane paths and fork tips intact.
function shoulderLines(outline) {
    const rims=outline.slice();
    for (let i=1;i<rims.length;i+=2) {
        const a=rims[i-1], b=rims[i];
        const x=distance(a[2],a[3]), y=distance(b[0],b[1]);
        const gap=distance(a[3],b[0]);
        if (gap<.002 || gap>Math.min(2,x,y)) continue;
        const h=heading(a[2],a[3]), angle=turn(h,heading(b[0],b[1]));
        if (Math.abs(angle)>25) continue;
        const mid=mix(a[3],b[0],.5), direction=h+angle*x/(x+y);
        rims[i-1]=[a[0],a[1],polar(mid,direction,-x),mid];
        rims[i]=[mid,polar(mid,direction,y),b[2],b[3]];
    }
    return rims;
}

// Only mark a lane that actually ends. A ramp with its own continuing
// lane needs no merge arrow at the fork itself. Prefer the game's through
// movement, then the closest lane if this is still a draft.
function markMerges(pairs,links,left) {
    const feeders=new Map();
    const unsafe=new Set(links.filter(l=>l.unsafe).map(l=>l.curve[0]));
    for (const [p,q,curve] of pairs) {
        const [source,target]=p.along?[p,q]:[q,p];
        if (!feeders.has(target)) feeders.set(target,[]);
        feeders.get(target).push({source,optional:unsafe.has(curve?.[p.along?0:3])});
    }
    for (const [target,group] of feeders) {
        if (group.length<2) continue;
        const sign=target.along?1:-1;
        const cost=p=>Math.abs(target.d-p.d);
        const [keep,...end]=group.sort((a,b)=>Number(a.optional)-Number(b.optional) ||
            cost(a.source)-cost(b.source) || (a.source.d-b.source.d)*sign*(left?-1:1));
        for (const {source} of end) {
            const side=Math.sign(keep.source.d-source.d)*sign;
            if (side && source.line) source.line.merge=side;
        }
    }
}

// A draft doesn't yet have pavement cuts at changes of width. Leave
// space for a cubic transition between the actual shoulders. Only trim
// the copies used to draw it, even on very short consecutive sections.
function draftTapers(arms,drawn) {
    const changes=new Set(), cuts=new Map();
    for (const [node,list] of arms) {
        if (list.length!==2 || list.some(a=>a.edge.mode!=="road" || a.edge.id==null || drawn.get(a.edge.id).native)) continue;
        const [a,b]=list;
        if (a.incoming===b.outgoing && a.outgoing===b.incoming ||
            Math.abs(turn(a.away,b.away))<150) continue;
        changes.add(node);
        for (const {edge,start} of list) {
            if (!cuts.has(edge)) cuts.set(edge,{});
            cuts.get(edge)[start?"start":"end"]=true;
        }
    }
    for (const [e,ends] of cuts) {
        const part=drawn.get(e.id), path=measure([e.curve]);
        if (path.length<.05) continue;
        const trim=Math.min(16,path.length*.42);
        const a=ends.start?station(path,trim).t:0,b=ends.end?station(path,-trim).t:1;
        const c=part.curve=cut(e.curve,a,b);
        for (const l of part.lines) l.curve=offsetCurve(c,l.d);
        part.dividers=dividers(part.lines);
    }
    return changes;
}

// Pair the lane ends before deriving markings. On a lane gain a vehicle
// may continue to either of two lanes. Keep both paths when that is what
// the game produced, but omit crossing turns and U-turns from the paint.
function pairPorts(a,b,links) {
    const paths=new Map();
    const closest=(list,p)=>list.find(q=>distance(q,p)<.45);
    for (const l of links) {
        const [p,,,q]=l.curve;
        const from=closest(a,p)??closest(b,p), to=closest(b,q)??closest(a,q);
        if (!from || !to || from.along!==to.along) continue;
        const [u,v]=from.along?[from,to]:[to,from];
        if (!a.includes(u) || !b.includes(v)) continue;
        if (!paths.has(u)) paths.set(u,new Map());
        paths.get(u).set(v,from.along?l.curve:reversed(l.curve));
    }
    const pairs=[];
    for (const dir of [false,true]) {
        const left=a.filter(p=>p.along===dir),right=b.filter(p=>p.along===dir);
        if (!left.length || !right.length) continue;
        const swap=left.length>right.length;
        const [narrow,wide]=swap?[right,left]:[left,right];
        const base=matches(narrow,wide);
        let last=0;
        for (const [k,y] of wide.entries()) {
            const min=Math.max(last,narrow.length-(wide.length-k));
            const max=Math.min(k,narrow.length-1,last+(k?1:0));
            const options=narrow.slice(min,max+1);
            const path=x=>swap?paths.get(y)?.get(x):paths.get(x)?.get(y);
            const preferred=base.find(p=>p[1]===y)?.[0];
            const x=options.find(q=>path(q))??(options.includes(preferred)?preferred:
                options.sort((u,v)=>Math.abs(u.d-y.d)-Math.abs(v.d-y.d))[0]);
            last=narrow.indexOf(x);
            pairs.push(swap?[y,x,path(x)]:[x,y,path(x)]);
        }
    }
    return pairs.sort(([p,q],[r,s])=>p.d-r.d || q.d-s.d);
}

// Continue the same markings onto the adjoining street from the survey.
// A native junction can extend well past its logical end, especially at
// a shallow fork. Cut the retained road at its measured pavement edge so
// its estimated centreline never doubles up over the junction.
function continuation(e,cuts,left,catalog) {
    const path=measure([e.curve]);
    const trim=p=>station(path,nearest(path,p)).t;
    const from=cuts.start?trim(cuts.start.p):0, to=cuts.end?trim(cuts.end.p):1;
    if (to-from<.001) return;
    const curve=cut(e.curve,from,to).slice();
    const place=(c,end,p)=>{
        const o=c[end], i=end===0?1:2;
        c[i]={x:c[i].x+p.x-o.x,z:c[i].z+p.z-o.z,y:c[i].y+p.y-o.y};
        c[end]=p;
    };
    const sides=[["start",0],["end",3]];
    for (const [name,k] of sides) if (cuts[name]) place(curve,k,cuts[name].p);
    const lines=sectionLines({...e,curve},left,catalog);
    const rims=[offsetCurve(curve,-e.width/2),offsetCurve(curve,e.width/2)];
    for (const [name,k] of sides) if (cuts[name]) {
        const {p,ends}=cuts[name];
        for (const l of lines) place(l.curve,k,sideways(p,l.d));
        rims.forEach((c,i)=>place(c,k,ends[i]));
    }
    return {...e,curve,rims,strips:[{left:rims[0],right:rims[1]}],lines,context:true,
        tracks:e.mode==="rail"?tracks(lines):[],dividers:dividers(lines)};
}

function junctionLine(j,arms,drawn,graph,caps,links,left,catalog,retained,cuts) {
    const h=j.bearing??(() => {
        const a=j.approaches[0].curves;
        return heading(a[0][0],a.at(-1)[3]);
    })();
    const sides=[[],[]], externalCaps=retainedByArm(arms,retained);
    for (const arm of arms) {
        const {edge:e,start,t,away}=arm;
        const front=Math.abs(turn(h,away))<90;
        const same=start===front;
        const part=drawn.get(e.id), c=part?.curve??e.curve;
        const origin=at(c,t), bearing=c===e.curve?away+(front?0:180):tangent(c,t).bearing+(same?0:180);
        const external=externalCaps.get(arm);
        const cap=external?.strips??drawn.get(e.id)?.caps?.[start?"start":"end"];
        // A retained approach can be trimmed beyond its saved centre.
        const p=point(cap?.length ? mix(cap[0].left[0],cap.at(-1).right[0],.5) : origin,bearing);
        if (external && cap.length && (t===0 || t===1)) {
            const ends=[cap[0].left[0],cap.at(-1).right[0]];
            if (!cuts.has(e)) cuts.set(e,{});
            cuts.get(e)[start?"start":"end"]={p:point(p,bearing+(same?0:180)),ends:start?ends.reverse():ends};
        }
        const lines=part?.lines??sectionLines(e,left,catalog);
        const ports=lines.map(l=>{
            const a=external?sideways(p,l.d*(same?1:-1)):point(at(l.curve,t),p.bearing);
            return {...a,edge:e,line:l,d:project(a,j.at,h),along:l.along===same,index:l.index};
        });
        sides[+front].push({p,ports,width:e.width,d:project(p,j.at,h)});
    }
    const [back,front]=sides.map(items=>items.sort((a,b)=>a.d-b.d));
    const mode=arms[0].edge.mode;
    const structure=arms.find(a=>a.edge.id!=null)?.edge.structure??"surface";
    const all=caps.concat((retained??[]).map(r=>r.strips)), perimeter=outline(all);
    const result={junction:true,route:j.id??j.route,mode,structure,width:j.width??arms[0].edge.width,
        bearing:h,mark:j.kind?j:undefined,
        strips:all.flat(),perimeter,rims:perimeter??[],dividers:[],tracks:[],movements:links,level:j.at.y,
        curve:j.axis?.[0]??j.approaches[0].curves[0],native:!!caps.length};
    if (mode==="road" && perimeter) result.rims=shoulderLines(perimeter);
    if (mode==="rail" && links.length) result.tracks=links.filter(l=>l.mode==="rail").map(l=>l.curve);
    if (!back.length || !front.length) return result;
    const edge=(list,right)=>{
        const outer=right?list.at(-1):list[0];
        return sideways(outer.p,(right?1:-1)*outer.width/2);
    };
    const a=back.flatMap(x=>x.ports).sort((a,b)=>a.d-b.d);
    const b=front.flatMap(x=>x.ports).sort((a,b)=>a.d-b.d);
    const pairs=pairPorts(a,b,links);
    if (mode==="road") markMerges(pairs,links,left);
    const mapped=pairs.map(([p,q,direct])=>{
        if (direct) return direct;
        if (p.index!=null && q.index!=null && p.along===q.along) {
            const [first,last]=p.along?[p,q]:[q,p];
            const path=lanePaths(graph,[first.edge.id,last.edge.id])
                .find(r=>r[0].index===first.index && r.at(-1).index===last.index);
            if (path?.length===3) return p.along?path[1].curve:reversed(path[1].curve);
        }
        return bridge(p,q);
    });
    if (!perimeter) {
        const left=bridge(edge(back,false),edge(front,false)), right=bridge(edge(back,true),edge(front,true));
        if (distance(left[0],left[3])+distance(right[0],right[3])>.01) {
            result.strips.unshift({left,right});
            result.rims=[left,right];
        }
    }
    if (mode==="rail" && !result.tracks.length) result.tracks=mapped;
    if (mode==="road") for (let k=1;k<pairs.length;k++) {
        const [p,q]=pairs[k-1], [r,s]=pairs[k];
        if (a.indexOf(r)>a.indexOf(p)+1 || b.indexOf(s)>b.indexOf(q)+1) continue;
        const split=p.edge!==r.edge || q.edge!==s.edge;
        const center=average(mapped[k-1],mapped[k]);
        // Start a new divider a little way into the widening, clear of
        // the centre of the single lane feeding both destinations.
        result.dividers.push({curve:p===r?cut(center,.32,1):q===s?cut(center,0,.68):center,
            median:p.along!==r.along,split});
    }
    return result;
}

export function roadPlan(model,site={roads:[]}) {
    const geometry=model.laneGeometry;
    const graph=geometry && {...laneGraph(geometry),lanes:geometry.lanes};
    const surfaces=new Map(geometry?.surfaces.map(s=>[s.section,s]));
    const catalog=new Map(site.catalog?.map(t=>[t.network,t]));
    const drawn=new Map(), caps=new Map(), groups=new Map(), retained=new Map();
    const left=model.leftHandTraffic;
    for (const e of model.sections) {
        const lines=sectionLines(e,left,catalog,graph);
        const native=surfaces.get(e.id);
        const item={...e,lines,dividers:e.mode==="road"?dividers(lines):[],
            tracks:e.mode==="rail"?tracks(lines):[],native:!!native,strips:native?.body,caps:native};
        drawn.set(e.id,item);
        if (!native) continue;
        for (const end of ["start","end"]) {
            const id=e[end];
            if (!caps.has(id)) caps.set(id,[]);
            if (native[end]?.length) caps.get(id).push(native[end]);
        }
    }
    const arms=nodeArms(model,site);
    const tapers=draftTapers(arms,drawn);
    if (geometry) {
        const indexed=designNodes(model,arms);
        geometry.nodes.forEach((n,i)=>{
            if (n.retained && indexed[i]!=null) retained.set(indexed[i],n.retained);
        });
        for (const l of geometry.lanes) if (l.node!=null) {
            const id=indexed[l.node];
            if (id==null) continue;
            if (!groups.has(id)) groups.set(id,[]);
            groups.get(id).push(l);
        }
    }
    const result=[...drawn.values()], cuts=new Map();
    for (const [id,items] of arms) {
        const {at:p}=model.nodes[id], strips=caps.get(id)??[], links=groups.get(id)??[];
        let j=model.junctions.find(j=>distance(p,j.at)<.025 && Math.abs(p.y-j.at.y)<.025);
        if (!j && !strips.length && !links.length && !tapers.has(id)) continue;
        if (!j) {
            const e=items[0].edge;
            j={id:e.route,at:p,bearing:tangent(e.curve,items[0].t).bearing,approaches:[{curves:[e.curve]}]};
        }
        const item=junctionLine(j,items,drawn,graph,strips,links,left,catalog,retained.get(id),cuts);
        item.node=id;
        if (items.length===2 && item.mode==="road" &&
            (items[0].incoming!==items[1].outgoing || items[0].outgoing!==items[1].incoming))
            item.transition=true;
        result.push(item);
    }
    for (const [edge,ends] of cuts) {
        const e=continuation(edge,ends,left,catalog);
        if (e) result.push(e);
    }
    return result;
}
