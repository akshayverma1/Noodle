import {at,length,measure,nearest,portion,radians,station,tangent,turn,polar} from "./curve.mjs";
import {round} from "./site.mjs";

const counts=n=>typeof n==="number" ? {forward:n,back:0} : n;
const same=(a,b)=>a.forward===b.forward && a.back===b.back;
const invert=({forward,back})=>({forward:back,back:forward});
const hand=site=>site.leftHandTraffic?-1:1;
const facing=(type,reverse)=>reverse?invert(type):type;

// The catalogue is in driver order. Put both sets of lane centres in
// one cross-section, facing along the road or track being drawn.
export function laneCentres(edge,type) {
    const forward=edge.reversed?type?.backOffsets:type?.laneOffsets;
    const back=edge.reversed?type?.laneOffsets:type?.backOffsets;
    if ((forward?.length??0)!==(edge.forward??0) || (back?.length??0)!==(edge.back??0) ||
        !(forward?.length || back?.length)) return;
    return [...(forward??[]).map(d=>({d,along:true})),...(back??[]).map(d=>({d:-d,along:false}))]
        .sort((a,b)=>a.d-b.d);
}

// Lane counts are always in design order. Prefabs can be stored in the
// other direction, including a 3+2 highway used as a 2+3.
export function catalogType(type,site,reverse=false) {
    const median=type.median??hand(site)*(type.back-type.lanes)*2;
    return {mode:"road",family:type.kind,network:type.network,width:type.width,
        bridgeSpan:type.bridgeSpan,elevationLimit:type.elevationLimit,bridgeOnly:type.bridgeOnly,
        laneOffsets:reverse?type.backOffsets:type.laneOffsets,backOffsets:reverse?type.laneOffsets:type.backOffsets,
        estimatedWidth:false,forward:reverse?(type.back??0):type.lanes,back:reverse?type.lanes:(type.back??0),
        reversed:reverse,median:type.back ? (reverse?-median:median) : 0};
}

export function variant(base,request,site,required=false) {
    const n=counts(request);
    if (base.mode!=="road") throw new Error("Choose a road to specify traffic lanes.");
    if (base.network && same(n,base)) return base;
    const fits=(t,reverse)=>t.kind===base.family &&
        t.lanes===(reverse?n.back:n.forward) && (t.back??0)===(reverse?n.forward:n.back);
    const candidates=site.catalog?.filter(t=>t.automatic!==false && (fits(t,false)||fits(t,true)))??[];
    const choices=site.catalog?.find(t=>t.network===base.network)?.variants;
    const match=candidates.find(t=>choices?.includes(t.network))??
        candidates.find(t=>t.alias || !t.custom)??candidates[0];
    if (match) return catalogType(match,site,!fits(match,false));
    const {forward,back}=n;
    if (!site.catalog && !site.city && (base.family==="highway" || required)) {
        const reversed=forward===0;
        const oneWay=!forward || !back;
        const network=oneWay && base.family==="highway" ? "highway-"+(forward+back) :
            base.family+"-"+forward+"+"+back;
        return {mode:"road",family:base.family,network,width:4*(forward+back)+6,forward,back,
            estimatedWidth:true,reversed,median:oneWay?0:hand(site)*(back-forward)*2};
    }
    if (required) throw new Error("No matching "+base.family+" with "+forward+" lanes forward and "+back+
        " back. Choose an available layout or draw each direction separately.");
}

export function laneShift(base,next,site,side) {
    // Keep opposing lanes on their median. On one-way roads keep the edge
    // away from the ramp aligned. Use actual widths for custom shoulders.
    if (base.back && base.forward && next.back && next.forward) return base.median-next.median;
    const sign=side==="left"?-1:side==="right"?1:hand(site);
    return (next.width-base.width)*.5*sign*(base.forward?1:-1);
}

export function junctionArm(source,ref,first,base,site) {
    const last=source.laneChanges?.at(-1);
    const face=!first && last ? variant(base,last.lanes,site,true) : base;
    return {ref,first,id:source.id,source,base,...face};
}

// Count each direction on the branch side independently. A lane already
// provided in the common approach can serve the branch. Remove explicitly
// asks for a drop on the through road instead of a gain on the approach.
export function balanceFork(j,back,front,site) {
    const atFront=front.length===1;
    const branches=atFront?back:front;
    const common=(atFront?front:back)[0];
    if (!common || branches.length<2 || !atFront && back.length!==1 ||
        [common,...branches].some(a=>a.mode!=="road") || j.balance==="keep") return;
    const choice=a=>a.source[a.first?"balanceA":"balanceB"];
    if (choice(common)==="keep") return;
    const order=branches.slice().sort((a,b)=>(a.ref.order??0)-(b.ref.order??0));
    const through=branches.find(a=>j.through?.includes(a.id)) ??
        branches.filter(a=>!["remove","add"].includes(choice(a)))
            .sort((a,b)=>b.forward+b.back-a.forward-a.back)[0];
    function set(arm,target,others) {
        if (!target.forward && !target.back || same(target,arm) ||
            arm.source.laneChanges?.length || choice(arm)==="keep") return;
        const layout=variant(arm.base,target,site);
        if (!layout) return;
        // Lane shifts are signed relative to traffic, not the deck bearing.
        let side;
        if (others.length===1 && through) {
            const right=order.indexOf(others[0])>order.indexOf(through);
            const alongDeck=arm.first===front.includes(arm);
            const travel=arm.forward?alongDeck:!alongDeck;
            side=right===travel?"right":"left";
        }
        arm.gain={...layout,side};
        Object.assign(arm,layout);
    }
    const others=branches.filter(a=>a!==through && choice(a)!=="keep");
    const remove=others.filter(a=>choice(a)==="remove" || choice(common)==="remove");
    if (through && remove.length) {
        const target={forward:through.forward,back:through.back};
        for (const a of remove) {
            const drop=facing(a,a.first!==through.first);
            for (const key of ["forward","back"]) if (target[key]) target[key]=Math.max(1,target[key]-drop[key]);
        }
        set(through,target,remove);
    }
    if (choice(common)==="remove") return;
    const sum={forward:0,back:0};
    for (const a of branches) {
        if (a!==through && choice(a)==="keep") continue;
        const c=facing(a,a.first===common.first);
        sum.forward+=c.forward;
        sum.back+=c.back;
    }
    const target={forward:common.forward?Math.max(sum.forward,common.forward):0,
        back:common.back?Math.max(sum.back,common.back):0};
    set(common,target,others);
}

export function laneRuns(edges) {
    const runs=[];
    let cursor=0;
    for (const e of edges) {
        const start=e.station??cursor;
        cursor=e.endStation??cursor+length(e.curve);
        if (e.forward==null || e.back==null) continue;
        const last=runs.at(-1);
        if (last && same(last,e)) last.end=round(cursor);
        else runs.push({start:round(start),end:round(cursor),forward:e.forward,back:e.back});
    }
    return runs;
}

function outside(layout,reverse,right,site) {
    const offsets=reverse?layout.backOffsets:layout.laneOffsets;
    if (offsets?.length) return right?offsets.at(-1):offsets[0];
    // Old surveys and flat sketches have no measured lane centres.
    const n=reverse?layout.back:layout.forward;
    if (!layout.back || !layout.forward) return (right?1:-1)*(n-1)*2;
    const median=(reverse?-1:1)*layout.median;
    return median+hand(site)*(right===(hand(site)>0)?4*n-2:2);
}

// A physical mouth and a logical graph contact are different points.
// Compute the lane choice once, before Connect or Ramp fits the curve.
// Materialisation consumes the same choice for the parent road cut.
export function laneContact(parent,input,point,other,first,child,type,site) {
    const link=point?.link;
    if (!link?.route || parent?.mode!=="road" || parent.existing || type.mode!=="road" ||
        type.back || !["connect","loop","ramp"].includes(child.kind) ||
        link.s<.01 || parent.length-link.s<.01) return;
    const delta=turn(station(parent,link.s).bearing,point.bearing);
    if (Math.abs(Math.sin(delta*Math.PI/180))>.7) return;
    const reverse=Math.abs(delta)>90;
    const direction=reverse?-1:1;
    const key=reverse?"back":"forward";
    const ramp=child.kind==="ramp" && first!==!!child.entry;
    let right=hand(site)>0;
    if (ramp && child.side) right=child.side==="right";
    else if (!ramp && !parent.back && other) {
        const h=point.bearing*Math.PI/180;
        const lateral=(other.x-point.x)*Math.cos(h)-(other.z-point.z)*Math.sin(h);
        if (Math.abs(lateral)>.01) right=lateral>0;
    }
    const side=right?"right":"left";
    const before=direction*(first?-1:1);
    const action=child[first?"balanceA":"balanceB"]??"auto";
    let common=parent;
    if (!input?.laneChanges?.length && parent[key] && action!=="keep") {
        const n=action==="remove"?-Math.min(parent[key]-1,type.forward):type.forward;
        const target={forward:parent.forward,back:parent.back};
        target[key]+=n;
        const layout=n && variant(parent,target,site);
        if (layout) {
            link.lane={direction:before*Math.sign(n),side,delta:{forward:0,back:0,[key]:n}};
            if (n>0) common=layout;
        }
    }
    const profile=parent.sharedLanes??(input?.laneChanges?.length && laneProfile(parent,input,null,site));
    const face=profile && profile.findLast(l=>l.s<=link.s+before*.005);
    if (face) common=face.layout;
    if (!common[key]) return;
    const shift=direction*(face?face.shift:laneShift(parent,common,site,side));
    const mouth=shift+outside(common,reverse,right,site)-outside(type,false,right,site);
    if (ramp) return {mouth};
    const scale=1-mouth*point.curvature;
    return {pose:{...point,...polar(point,point.bearing+90,mouth),
        curvature:scale>.01?point.curvature/scale:point.curvature}};
}

// Find the approach to a split or the departure from a merge. Both
// choices add to the common side. Remove is an explicit through-lane drop.
function pockets(routes,spec) {
    const plans=new Map();
    const inputs=new Map(spec.routes.map(r=>[r.id,r]));
    function add(parent,s,sign,delta,arm,side) {
        if (parent.existing || inputs.get(parent.id).laneChanges?.length) return;
        const reach=arm.auxiliaryLength??inputs.get(parent.id).auxiliaryLength??90;
        const stop=Math.min(parent.length,Math.max(0,s+sign*reach));
        const nearby=parent.stations.filter(x=>(x-s)*sign>5)
            .sort((a,b)=>Math.abs(a-stop)-Math.abs(b-stop))[0];
        const snap=arm.auxiliaryLength==null && inputs.get(parent.id).auxiliaryLength==null;
        // A wide merge can consume a short section in the junction trim.
        // Reuse an existing cut when the auxiliary length was automatic.
        const end=snap && Math.abs(nearby-stop)<Math.max(15,parent.width)?nearby:stop;
        if (Math.abs(end-s)<.01) return;
        if (!plans.has(parent)) plans.set(parent,[]);
        plans.get(parent).push({start:Math.min(s,end),end:Math.max(s,end),sign,...delta,side});
    }
    for (const r of routes.values()) {
        if (r.existing || r.mode!=="road") continue;
        const child=inputs.get(r.id);
        for (const first of [true,false]) {
            const link=r.links[first?"start":"end"];
            if (!link) continue;
            if (link.gain) {
                add(r,first?0:r.length,first?1:-1,
                    {forward:link.gain.forward-r.forward,back:link.gain.back-r.back},child,link.gain.side);
                continue;
            }
            const parent=routes.get(link.route), lane=link.lane;
            if (parent && lane) add(parent,link.s,lane.direction,lane.delta,child,lane.side);
        }
    }
    // Pair each arriving lane with the next departure it can reach. If
    // those ends are closer than the normal widening length, stop exactly
    // at the other fork. Extending beyond it would steal a through lane.
    for (const [parent,items] of plans) {
        const joined=[];
        const sorted=items.slice().sort((a,b)=>a.end-b.end);
        for (const k of ["forward","back"]) {
            const before=sorted.filter(p=>p.sign<0 && p[k]>0);
            for (const a of sorted) {
                if (a.sign<0 || a[k]<=0) continue;
                for (const b of before) {
                    if (b[k]<=0 || b.end<=a.start+.01 || b.start>a.end ||
                        a.side && b.side && a.side!==b.side) continue;
                    const n=Math.min(a[k],b[k]);
                    joined.push({start:a.start,end:b.end,forward:0,back:0,[k]:n,side:a.side??b.side,sign:0});
                    a[k]-=n;
                    b[k]-=n;
                    if (!a[k]) break;
                }
            }
        }
        plans.set(parent,[...items.filter(p=>p.forward || p.back),...joined]);
    }
    return plans;
}

function laneProfile(r,input,additions,site) {
    const stops=[{s:0,layout:r,shift:0}];
    if (input.laneChanges?.length) {
        for (const change of input.laneChanges) {
            const s=station(r,change.at).s;
            if (s<=stops.at(-1).s+.01 || s>=r.length-.01)
                throw new Error(r.id+" · Give lane changes in travel order between the two ends.");
            const layout=variant(r,change.lanes,site,true);
            stops.push({s,layout,shift:laneShift(r,layout,site)});
        }
    } else if (additions) {
        const cuts=[...new Set([0,...additions.flatMap(a=>[a.start,a.end])])].sort((a,b)=>a-b);
        for (const s of cuts) {
            if (s>=r.length-.01) continue;
            const active=additions.filter(a=>s>=a.start && s<a.end);
            const gain=k=>active.reduce((sum,a)=>sum+a[k],0);
            const forward=r.forward+gain("forward"), back=r.back+gain("back");
            const layout=forward>=0 && back>=0 && forward+back && variant(r,{forward,back},site) || r;
            // Two exits can overlap on opposite shoulders. Divide the
            // extra width between the two sides before moving the axis.
            let shift=laneShift(r,layout,site,active[0]?.side);
            if (active.length>1 && (!r.forward || !r.back) && layout!==r) {
                const left=active.reduce((n,a)=>n+((a.side??(site.leftHandTraffic?"left":"right"))==="left"
                    ? a.forward+a.back : 0),0);
                shift=laneShift(r,layout,site,"right")*(1-2*left/(gain("forward")+gain("back")));
            }
            const previous=stops.at(-1);
            if (same(previous.layout,layout) && previous.shift===shift) continue;
            if (!s) stops.length=0;
            stops.push({s,layout,shift});
        }
    }
    return stops;
}

// Only after all ramps have chosen their stations do we know if they
// share a lane, need two adjacent lanes, or widen opposite shoulders.
export function sharedLanes(routes,spec,site) {
    const inputs=new Map(spec.routes.map(r=>[r.id,r]));
    const profiles=new Map();
    for (const [r,items] of pockets(routes,spec)) {
        const profile=laneProfile(r,inputs.get(r.id),items,site);
        // On an unchanged shoulder use the original curve. Re-fitting it
        // through cuts on the other carriageway introduces small wiggles.
        const moved=s=>{
            if (s.kind!=="follow" || s.along!==r.id) return false;
            const locate=p=>typeof p==="object"?nearest(r,p):station(r,p).s;
            const start=locate(s.start??"start"), end=locate(s.until??"end");
            const side=(s.side==="left"?-1:1)*(start>end?-1:1);
            return profile.some(f=>Math.abs(f.shift+side*(f.layout.width-r.width)/2)>.001);
        };
        if (items.length>1 || items.some(a=>!a.sign) || spec.routes.some(moved))
            profiles.set(r.id,profile);
    }
    return profiles;
}

export function offsetCurve(c,d) {
    if (!d) return c;
    const h0=tangent(c,0).bearing+90,h1=tangent(c,1).bearing+90;
    return c.map((p,k)=>polar(p,k<2?h0:h1,d));
}

// Follow uses the physical shoulders, while station picks and named
// junctions remain on the design axis until the whole graph is known.
export function shoulderGuide(parent,input,site) {
    if (!parent.sharedLanes && !input?.laneChanges?.length && !parent.links?.start?.gain && !parent.links?.end?.gain) return parent;
    const guide={...parent};
    prepareLanes(new Map([[parent.id,guide]]),{routes:[input]},site,parent.sharedLanes);
    return guide;
}

// Cut at the actual attachment stations before choosing variants. Preserve
// a common logical node at the seam, but move both physical mouths by the
// prefab's median offset. This keeps the through lanes on the same curve.
export function prepareLanes(routes,spec,site,guideProfile) {
    const contacts=new Map(), plans=pockets(routes,spec);
    for (const r of routes.values()) for (const link of Object.values(r.links??{})) {
        if (!link?.route || link.edge) continue;
        if (!contacts.has(link.route)) contacts.set(link.route,[]);
        contacts.get(link.route).push(link);
    }
    for (const input of spec.routes) {
        const r=routes.get(input.id);
        if (r.existing) continue;
        const links=contacts.get(input.id)??[];
        const profile=guideProfile??laneProfile(r,input,plans.get(r),site);
        const varied=profile.length>1 || profile[0].layout!==r;
        const cuts=[...links.map(l=>l.s),...profile.slice(1).map(c=>c.s)]
            .filter(s=>s>.01 && s<r.length-.01).sort((a,b)=>a-b);
        if (!cuts.length && !varied) continue;
        const curves=[],pieces=[],marks=[];
        let start=0;
        for (const end of [...cuts,r.length]) {
            if (end-start<.01) continue;
            const {layout,shift}=profile.findLast(p=>p.s<=start+.01);
            for (const c of portion(r,start,end)) {
                curves.push(offsetCurve(c,shift));
                if (varied) pieces.push({width:layout.width,network:layout.network,
                    forward:layout.forward,back:layout.back,reversed:layout.reversed,
                    bridgeSpan:layout.bridgeSpan,start:c[0],end:c[3]});
            }
            marks.push({s:end,index:curves.length});
            start=end;
        }
        Object.assign(r,measure(curves));
        if (varied) r.pieces=pieces;
        for (const link of links) {
            const cut=marks.find(m=>Math.abs(m.s-link.s)<=.01);
            if (cut) link.s=r.stations[cut.index];
        }
    }
}

// The drawing and the lane arithmetic must see the same mouths,
// including every retained approach at an existing node.
export function nodeArms(model,site) {
    const nodes=new Map();
    function arm(id,edge,start,t=start?0:1) {
        if (id==null) return;
        const away=tangent(edge.curve,t).bearing+(start?0:180);
        if (!nodes.has(id)) nodes.set(id,[]);
        nodes.get(id).push({edge,start,t,route:edge.route??edge.name??edge.edge,away,
            incoming:start?edge.back:edge.forward,outgoing:start?edge.forward:edge.back});
    }
    for (const e of model.sections) {
        arm(e.start,e,true);
        arm(e.end,e,false);
    }
    for (const id of nodes.keys()) {
        const {anchor}=model.nodes[id];
        if (anchor) {
            const live=site.roads.find(e=>e.edge===anchor.edge);
            if (live && (anchor.t===0 || anchor.t===1)) {
                const here=anchor.t?live.end:live.start;
                for (const e of site.roads) {
                    if (here==null) {
                        if (e===live) arm(id,e,anchor.t===0);
                        continue;
                    }
                    if (here===e.start) arm(id,e,true);
                    if (here===e.end) arm(id,e,false);
                }
            } else if (live) for (const first of [true,false]) arm(id,live,first,anchor.t);
        }
    }
    return nodes;
}

// Measure the fitted mouths, including any change of prefab or width in
// the native preview. A gap farther along the ramp is a different choice.
function shoulderGaps(j,arms) {
    if (j?.kind!=="junction") return [];
    const gaps=[];
    for (const front of [false,true]) {
        const end=front?j.axis?.at(-1):j.axis?.[0];
        const h=radians(end?tangent(end,front?1:0).bearing:j.bearing);
        const list=arms.filter(a=>a.edge.id!=null && (Math.abs(turn(j.bearing,a.away))<90)===front)
            .map(({edge,route,t})=>{
                const p=at(edge.curve,t);
                return {route,width:edge.width,d:p.x*Math.cos(h)-p.z*Math.sin(h)};
            }).sort((a,b)=>a.d-b.d);
        for (let i=1;i<list.length;i++) {
            const a=list[i-1],b=list[i];
            gaps.push({left:a.route,right:b.route,metres:round(b.d-a.d-(a.width+b.width)/2)});
        }
    }
    return gaps;
}

// A node can balance in total while still losing one lane each way.
export function checkLanes(model,site) {
    const checks=[];
    for (const [id,items] of nodeArms(model,site)) {
        const arms=items.filter(a=>a.edge.mode==="road" && a.incoming!=null && a.outgoing!=null);
        const {at}=model.nodes[id];
        if (arms.length<3) continue;
        const junction=model.junctions.find(j=>Math.hypot(at.x-j.at.x,at.z-j.at.z,at.y-j.at.y)<.02);
        const axis=arms.reduce((a,b)=>a.incoming+a.outgoing>=b.incoming+b.outgoing?a:b);
        const bearing=junction?.bearing??(axis.away+(axis.incoming>axis.outgoing?180:0))%360;
        // A street crossing calls for turn counts, not motorway arithmetic.
        if (junction?.bearing==null && arms.some(a=>Math.abs(Math.sin(turn(bearing,a.away)*Math.PI/180))>.8)) continue;
        const forward={incoming:0,outgoing:0}, back={incoming:0,outgoing:0};
        const roads=arms.map(({edge,away,route,incoming,outgoing})=>{
            const a={route,incoming,outgoing};
            const front=Math.abs(turn(bearing,away))<90;
            (front?back:forward).incoming+=a.incoming;
            (front?forward:back).outgoing+=a.outgoing;
            return {...a,side:front?"front":"back",...edge.edge!=null?{retained:true}:{}};
        });
        const balanced=[forward,back].every(d=>d.incoming===d.outgoing);
        const gaps=shoulderGaps(junction,arms);
        checks.push({node:id,junction:junction?.id??junction?.route??"Node "+id,
            bearing:round(bearing),balanced,forward,back,roads,...gaps.length?{shoulderGaps:gaps}:{}});
    }
    return checks;
}
