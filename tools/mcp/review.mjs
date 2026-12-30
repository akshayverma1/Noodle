import { distance, obstacles, round, sample, depth } from "./site.mjs";
import { at, length, measure, mix, nearest, split, station, tangent, turn } from "./curve.mjs";
import { profile } from "./intent.mjs";
import { solve } from "./solver.mjs";

const point = p => ({x:round(p.x),z:round(p.z),y:round(p.y)});
const clamp = x => Math.max(0, Math.min(1,x));
const product = (a,b) => a.x*b.x+a.z*b.z;
const difference = (a,b) => ({x:a.x-b.x,z:a.z-b.z});
const level = (r,p,site) => r.quay || r.structure==="elevated" || r.structure?.startsWith("quay") || p.y-sample(site,p)>2;

// Horizontal nearest points on two *finite* segments. Intersections are
// exact on the chords, including oblique crossings between sample points.
function closest(l,r) {
    const u = difference(l.b,l.a), v = difference(r.b,r.a), w = difference(l.a,r.a);
    const a = product(u,u), b = product(u,v), c = product(v,v), d = product(u,w), e = product(v,w);
    const denominator = a*c-b*b;
    let s = denominator>1e-12 ? clamp((b*e-c*d)/denominator) : 0;
    const t = clamp((b*s+e)/c);
    s = clamp((b*t-d)/a);
    return [mix(l.a,l.b,s),mix(r.a,r.b,t),l.s+s*l.length,r.s+t*r.length];
}

function flatten(route,fn) {
    function span(c,s) {
        const chord = distance(c[0],c[3]);
        if (chord<.0001 && distance(c[0],c[1])+distance(c[0],c[2])<.001) return s;
        // Control points bound the curve. Keep the centreline within 3 cm
        // of each chord even for a tight turn or a crest between nodes.
        const close = (p,t) => {
            const q = mix(c[0],c[3],t);
            return distance(q,p)<=.03 && Math.abs(p.y-q.y)<=.03;
        };
        if (chord>7 || !close(c[1],1/3) || !close(c[2],2/3)) {
            const [a,b] = split(c,.5);
            return span(b,span(a,s));
        }
        if (chord>.0001) fn({route,a:c[0],b:c[3],s,length:chord});
        return s+chord;
    }
    for (let i=0;i<route.curves.length;i++) span(route.curves[i],route.stations[i]);
}

function targets(routes,site) {
    const result = [...routes.values()].filter(r=>!r.existing);
    const used = new Set();
    for (const r of routes.values()) if (r.existing) {
        for (const p of r.pieces) used.add(p.edge);
        result.push(r);
    }
    for (const e of site.roads) if (!used.has(e.edge))
        result.push({id:e.edge,existing:true,...e,...measure([e.curve])});
    return result;
}

function endpoint(r,last) {
    return last ? r.curves.at(-1)[3] : r.curves[0][0];
}
function attachments(routes,site) {
    const out = [];
    for (const route of routes.values()) {
        if (route.existing) continue;
        for (const [end,link] of Object.entries(route.links)) {
            if (!link) continue;
            const edge = link.edge && site.roads.find(e=>e.edge===link.edge);
            const parent = routes.get(link.route) ?? {...edge,id:link.edge,...measure([edge.curve])};
            const s = link.s ?? length(split(edge.curve,link.t)[0]);
            const atEnd = end==="end";
            const child = atEnd ? route.length : 0;
            const radius = (parent.width+route.width)*.5;
            const junction = {a:route.id,b:parent.id,sa:child,sb:s,reach:radius+3};
            out.push(junction);
            if (route.solvers.includes("ParallelFork")) {
                const p = station(parent,s);
                const a = station(route,child);
                const sign = (atEnd ? -1 : 1)*(Math.abs(turn(a.bearing,p.bearing))<90 ? 1 : -1);
                let separated = false;
                // Follow the actual alignment until the two deck edges clear.
                // Stop there so a second, unintended crossing still reports.
                for (let d=1;d<route.length && d<parent.length;d+=2) {
                    const v = s+sign*d;
                    if (v<0 || v>parent.length) break;
                    const r = station(route,atEnd ? route.length-d : d), q = station(parent,v);
                    if (distance(r,q) >= radius+.6) { separated = true; break; }
                    junction.reach = Math.max(junction.reach,d+radius+2);
                    junction.overlap = d;
                    junction.rise = Math.max(Math.abs(a.y-r.y),Math.abs(q.y-p.y));
                }
                junction.sign=sign;
                if (parent.mode==="road" && route.mode==="road" && junction.overlap>radius+3 &&
                    (level(parent,p,site) || level(route,a,site))) {
                    junction.barrier = true;
                    junction.separated = separated;
                    junction.position = point(p);
                }
            }
        }
    }
    return out;
}

function adjacent(a,b,sa,sb,joins) {
    const margin = (a.width+b.width)/2+2;
    if (a===b) return Math.abs(sa-sb)<margin*1.6;
    for (const j of joins) {
        if (a.id===j.a && b.id===j.b && Math.abs(sa-j.sa)<j.reach && Math.abs(sb-j.sb)<j.reach) return true;
        if (a.id===j.b && b.id===j.a && Math.abs(sb-j.sa)<j.reach && Math.abs(sa-j.sb)<j.reach) return true;
    }
    if (a.mode!==b.mode) return false;
    // Other approaches to an existing node share the same local clearance.
    const lastA = sa>a.length/2, lastB = sb>b.length/2;
    if (Math.min(sa,a.length-sa)>margin || Math.min(sb,b.length-sb)>margin) return false;
    const p = endpoint(a,lastA), q = endpoint(b,lastB);
    return distance(p,q)<.025 && Math.abs(p.y-q.y)<.025;
}

export function encounters(routes,site,options,joins = attachments(routes,site)) {
    const grid = new Map(), contacts = new Map(), existing = new Set();
    const key = (a,b) => JSON.stringify([a,b]);
    const clearance = (a,b) => a.mode==="rail" || b.mode==="rail" ?
        options.railClearance ?? 10 : options.clearance ?? 8;
    function test(l,r) {
        const a = l.route, b = r.route;
        if (a.existing && b.existing) return;
        if (a===b && Math.abs(l.s-r.s)<a.width) return;
        const limit = (a.width+b.width)/2+(options.margin ?? 0);
        if (distance(l.a,r.a)>limit+l.length+r.length+.06) return;
        const [p,q,sa,sb] = closest(l,r);
        const gap = distance(p,q);
        if (gap>=limit+.055 || adjacent(a,b,sa,sb,joins)) return;
        const required = clearance(a,b);
        const delta = p.y-q.y, actual = Math.abs(delta);
        const id = key(a.id,b.id);
        if (!contacts.has(id)) contacts.set(id,[]);
        const found = contacts.get(id);
        const pos = {a:a.id,b:b.id,sa,sb,yA:p.y,yB:q.y,delta,actual,required,gap,at:point(mix(p,q,.5))};
        // Several grid cells can discover the edges of the same crossing
        // in a different order. Coalesce touching station intervals on
        // both paths, keeping the least clearance across their full width.
        const contact = {closest:pos,worst:pos,minA:sa,maxA:sa,minB:sb,maxB:sb};
        const reach = Math.max(10,limit);
        for (let i=found.length-1;i>=0;i--) {
            const other = found[i];
            if (sa<other.minA-reach || sa>other.maxA+reach ||
                sb<other.minB-reach || sb>other.maxB+reach) continue;
            contact.minA=Math.min(contact.minA,other.minA);
            contact.maxA=Math.max(contact.maxA,other.maxA);
            contact.minB=Math.min(contact.minB,other.minB);
            contact.maxB=Math.max(contact.maxB,other.maxB);
            if (other.closest.gap<contact.closest.gap) contact.closest=other.closest;
            const l=other.worst, r=contact.worst;
            if (l.actual<r.actual-.00001 || l.actual<=r.actual && l.gap<r.gap) contact.worst=l;
            found.splice(i,1);
        }
        found.push(contact);
    }
    // Index only proposed routes. Dense cities can have many thousands of
    // existing sections but those are never tested against one another.
    for (const route of targets(routes,site)) {
        if (route.existing) existing.add(route.id);
        flatten(route,span=>{
            const pad = route.width/2+(options.margin ?? 0)+.06;
            const low = axis=>Math.floor((Math.min(span.a[axis],span.b[axis])-pad)/48);
            const high = axis=>Math.floor((Math.max(span.a[axis],span.b[axis])+pad)/48);
            const seen = new Set();
            for (let x=low("x");x<=high("x");x++)
            for (let z=low("z");z<=high("z");z++) {
                const k = x+","+z;
                const earlier = grid.get(k) ?? [];
                for (const other of earlier) if (!seen.has(other)) {
                    seen.add(other);
                    test(other,span);
                }
                if (!route.existing) { earlier.push(span); grid.set(k,earlier); }
            }
        });
    }
    const pairs = [...contacts.values()].flat().map(({closest,worst}) => ({
        ...worst, crosses:closest.gap<.07, centre:closest.at, existing:existing.has(worst.b)
    }));
    return {pairs,joins};
}

function orderFor(spec,pair) {
    for (const r of spec.routes) {
        const a = pair.a===r.id, b = pair.b===r.id;
        if (!a && !b) continue;
        const other = a ? pair.b : pair.a;
        const direction = r.over?.includes(other) ? 1 : r.under?.includes(other) ? -1 : 0;
        if (direction) return direction*(a ? 1 : -1);
    }
    return 0;
}
function deficit(spec,pair) {
    const direction = orderFor(spec,pair);
    return pair.required - (direction ? pair.delta*direction : pair.actual);
}

// Only vary the vertical profile. Stations at joined routes and both ends
// are fixed. An explicit layer order outranks the current vertical order.
export async function improve(routes,site,spec) {
    let pass = encounters(routes,site,spec);
    const changes = [];
    if (spec.resolve===false) return {...pass,changes};
    const specs = new Map(spec.routes.map(r=>[r.id,r]));
    function error(pairs) { return pairs.reduce((s,p)=>s+Math.max(0,deficit(spec,p))**2,0); }
    const original = new Map([...routes].map(([name,r])=>[name,r.curves]));
    const accepted = new Map();
    for (let i=0;i<6;i++) {
        const score = error(pass.pairs);
        if (score<.0001) break;
        const tasks = pass.pairs.filter(p=>deficit(spec,p)>.01).sort((a,b)=>deficit(spec,b)-deficit(spec,a));
        let changed = false;
        for (const pair of tasks) {
            if (pair.a===pair.b) continue;
            let best;
            for (const [name,s,otherY,side] of [[pair.a,pair.sa,pair.yB,1],[pair.b,pair.sb,pair.yA,-1]]) {
                const r = routes.get(name), intent = specs.get(name);
                if (!r || r.existing || intent.lockHeight || intent.grade!=null || intent.rise!=null ||
                    intent.kind==="loop" || intent.via?.some(p=>p.y!=null || p.offset!=null)) continue;
                const order = orderFor(spec,pair)*side;
                if (!order && !spec.resolve) continue;
                const fixed = [0,r.length,...pass.joins.filter(j=>j.b===name).map(j=>j.sb)];
                // Moving the lightest route by default keeps rail grades low.
                const bias = r.mode==="rail" ? 12 : 1;
                for (const sign of order ? [order] : [1,-1]) {
                    if (fixed.some(k=>Math.abs(k-s)<5)) continue;
                    const target = otherY+sign*(pair.required+.45);
                    const pins = fixed.map(k=>({s:k,y:station(r,k).y}));
                    const earlier = (accepted.get(name)??[]).filter(p=>Math.abs(p.s-s)>16);
                    pins.push(...earlier,{s,y:target});
                    pins.sort((a,b)=>a.s-b.s);
                    const unique = pins.filter((p,i)=>!i || p.s-pins[i-1].s>.01);
                    if (unique.some((p,i)=>i && Math.abs(p.y-unique[i-1].y)*100/(p.s-unique[i-1].s)>r.limit+.005)) continue;
                    const curves = await profile(r,unique,r.links.start ? tangent(original.get(name)[0],0).grade : undefined,
                        r.links.end ? tangent(original.get(name).at(-1),1).grade : undefined);
                    const {grades} = await solve({kind:"grades",curves});
                    const maxGrade = Math.max(...grades.map(g=>Math.abs(g.grade ?? Infinity)));
                    if (maxGrade>r.limit+.005) continue;
                    const proposed = new Map(routes);
                    proposed.set(name,{...r,curves});
                    const next = encounters(proposed,site,spec);
                    const gain = score-error(next.pairs);
                    if (gain<.001) continue;
                    const merit = gain/(bias*(1+maxGrade/r.limit));
                    if (!best || merit>best.merit) best = {name,curves,merit,next,earlier,s,target,maxGrade};
                }
            }
            if (!best) continue;
            routes.get(best.name).curves=best.curves;
            accepted.set(best.name,[...best.earlier,{s:best.s,y:best.target}]);
            pass=best.next;
            changes.push({route:best.name,station:round(best.s),target:round(best.target),peakGrade:round(best.maxGrade)});
            changed = true;
            break;
        }
        if (!changed) break;
    }
    return {...pass,changes};
}

export async function review(routes,site,spec,pass) {
    const issues = [], crossings = [], metrics = new Map();
    function flag(kind,at,message,data) {
        issues.push({number:issues.length+1,kind,at:point(at),message,...data});
    }
    for (const p of pass.pairs) {
        const record = {a:p.a,b:p.b,at:p.at,stationA:round(p.sa),stationB:round(p.sb),existing:p.existing,
            above:p.actual<.0005 ? null : p.delta>0 ? p.a : p.b,actual:round(p.actual),required:p.required,centreDistance:round(p.gap)};
        if (p.crosses || deficit(spec,p)>.01) crossings.push(record);
        if (deficit(spec,p)>.01) {
            const wrong = p.delta*orderFor(spec,p)<0;
            flag(wrong ? "layer-order" : "clearance",p.at,
                p.a+" and "+p.b+" have "+round(p.actual)+" m of vertical separation. "+
                (wrong ? "Reverse their vertical order." : "Allow "+p.required+" m."),record);
        }
    }
    for (const j of pass.joins) if (j.barrier && !j.combined) {
        flag("barriers",j.position,"The inside barriers may overlap for "+round(j.overlap)+" m. "+
            (j.separated ? "Preview a Super Node here." : "Give the branch more room to clear the deck."),
            {a:j.a,b:j.b,overlap:round(j.overlap),heightChange:round(j.rise),suggest:j.separated ? "supernode" : "increase-run"});
    }
    const planned = [...routes.values()].filter(r=>!r.existing);
    const {grades} = await solve({kind:"grades",curves:planned.flatMap(r=>r.curves)});
    let atGrade=0;
    const items = new Map(site.objects.map(o=>[o.object,o]));
    const edges = new Map(site.roads.map(e=>[e.edge,e]));
    for (const route of planned) {
        const {id,curves,limit} = route;
        let max = 0, peak = null, outside = false, buried = false, wet = false;
        const blocked = obstacles(site,route.width/2,{roads:false}), hits = new Set();
        const joined = [];
        for (const [end,link] of Object.entries(route.links)) {
            const e = edges.get(link?.edge);
            if (!e) continue;
            const node = link.t===0 ? e.start : link.t===1 ? e.end : null;
            if (node) joined.push({node,s:end==="end" ? route.length : 0});
        }
        for (const [i,c] of curves.entries()) {
            const {grade,t} = grades[atGrade++];
            const steep = Math.abs(grade ?? 1e6);
            if (steep>max) {
                max=steep;
                peak={p:at(c,t),s:route.stations[i]+length(split(c,t)[0]),grade};
            }
            if (i) {
                const prev=curves[i-1], a=tangent(prev,1), b=tangent(c,0);
                const angle = Math.abs(turn(a.bearing,b.bearing));
                if (angle>1) flag("kink",c[0],id+" changes direction by "+round(angle)+"° at this node.",
                    {route:id,degrees:round(angle),station:round(route.stations[i])});
                if (Math.abs(a.grade-b.grade)>.6) flag("grade-break",c[0],id+" has an abrupt change of slope.",{route:id,
                    change:round(b.grade-a.grade),station:round(route.stations[i])});
            }
        }
        metrics.set(id,{maxGrade:round(max),limit,peakAt:round(peak?.s ?? 0)});
        if (max>limit+.005) flag("grade",peak.p,id+" reaches "+round(max)+"%. The "+route.mode+" target is "+limit+"%.",
            {route:id,actual:round(max),limit,station:round(peak.s)});
        const desired = spec.routes.find(r=>r.id===id);
        const average = (endpoint(route,true).y-endpoint(route,false).y)*100/route.length;
        if (desired?.grade!=null && Math.abs(desired.grade-average)>.01)
            flag("fixed-height",endpoint(route,true),id+" has fixed ends. Their average grade is "+round(average)+"%.",
                {route:id,grade:desired.grade,actual:round(average)});
        flatten(route,span=>{
            const p = span.a;
            if (!site.flat && !outside && Math.max(Math.abs(p.x-site.center.x),Math.abs(p.z-site.center.z))>site.radius) {
                flag("survey",p,id+" leaves the surveyed area. Check the terrain and structures beyond it.",{route:id});
                outside=true;
            }
            const height = p.y-sample(site,p);
            if (desired?.profile==="terrain" && height < -3 && !buried) {
                flag("ground",p,id+" dips below ground. Check whether a tunnel is intended.",{route:id});
                buried=true;
            }
            if (!wet && height>-4 && depth(site,p)>.25 && height<depth(site,p)+1) {
                flag("water",p,id+" meets the water. Consider a raised span or a deeper tunnel.",{route:id});
                wet=true;
            }
            const ids = new Set();
            blocked(p,ids);
            for (const object of ids) if (!hits.has(object)) {
                const o = items.get(object);
                // A support owned by the very node we extend meets the
                // deck intentionally. Keep testing it on any return leg.
                if (o.support && joined.some(j=>j.node===o.owner && Math.abs(span.s-j.s)<route.width+6)) continue;
                hits.add(object);
                if (o.kind==="building" || o.support) flag(o.support ? "support" : "building",p,
                    id+" may intersect "+o.name+".",{route:id,object});
            }
        });
    }
    return {issues,crossings,metrics};
}
