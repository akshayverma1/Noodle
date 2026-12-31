import { distance, obstacles, round, sample, depth } from "./site.mjs";
import { at, length, measure, mix, nearest, portion, radians, split, station, tangent, turn } from "./curve.mjs";
import { solve } from "./solver.mjs";
import { decks } from "./junction.mjs";
import { contact as overlap, deckSlice } from "./footprint.mjs";
import { quality } from "./intent.mjs";

const point = p => ({x:round(p.x),z:round(p.z),y:round(p.y)});
const clamp = x => Math.max(0, Math.min(1,x));
const product = (a,b) => a.x*b.x+a.z*b.z;
const difference = (a,b) => ({x:a.x-b.x,z:a.z-b.z});
const level = (r,p,site) => r.quay || r.structure==="elevated" || r.structure?.startsWith("quay") || p.y-sample(site,p)>2;

// Horizontal nearest points on two *finite* segments. Intersections are
// exact on the chords, including oblique crossings between sample points.
export function closest(l,r) {
    const u = difference(l.b,l.a), v = difference(r.b,r.a), w = difference(l.a,r.a);
    const a = product(u,u), b = product(u,v), c = product(v,v), d = product(u,w), e = product(v,w);
    const denominator = a*c-b*b;
    let s = denominator>1e-12 ? clamp((b*e-c*d)/denominator) : 0;
    const t = clamp((b*s+e)/c);
    s = clamp((b*t-d)/a);
    return [mix(l.a,l.b,s),mix(r.a,r.b,t),l.s+s*l.length,r.s+t*r.length];
}

export function flatten(route,fn) {
    function span(c,s,width) {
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
            return span(b,span(a,s,width),width);
        }
        if (chord>.0001) fn({route,width,a:c[0],b:c[3],da:difference(c[1],c[0]),db:difference(c[3],c[2]),s,length:chord});
        return s+chord;
    }
    for (let i=0;i<route.curves.length;i++)
        span(route.curves[i],route.stations[i],route.pieces?.[i]?.width??route.width);
}

function targets(routes,site) {
    const result = [...routes.values()].filter(r=>!r.existing).concat(decks(routes));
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
    for (const deck of decks(routes)) for (const arm of deck.live??[]) {
        const e=site.roads.find(e=>e.edge===arm.edge);
        out.push({a:deck.id,b:e.edge,sa:0,sb:arm.t?length(e.curve):0,reach:(e.width+deck.width)/2+3});
    }
    for (const route of routes.values()) {
        if (route.existing) continue;
        for (const [end,link] of Object.entries(route.links)) {
            if (!link) continue;
            const edge = link.edge && site.roads.find(e=>e.edge===link.edge);
            const parent = link.deck ?? routes.get(link.route) ?? {...edge,id:link.edge,...measure([edge.curve])};
            const s = link.s ?? length(split(edge.curve,link.t)[0]);
            const atEnd = end==="end";
            const child = atEnd ? route.length : 0;
            const widthAt=i=>parent.pieces?.[i]?.width??parent.width;
            const radius = ((edge?.width??parent.width)+route.width)*.5;
            const junction = {a:route.id,b:parent.id,sa:child,sb:s,reach:radius+3};
            out.push(junction);
            if (!link.deck && route.solvers.includes("ParallelFork")) {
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
                    // Arc lengths on concentric bends diverge. Check true
                    // lateral separation before ending the shared deck.
                    if (distance(r,q) >= (widthAt(q.i)+route.width)*.5+.1) {
                        const closest=station(parent,nearest(parent,r));
                        if (distance(r,closest) >= (widthAt(closest.i)+route.width)*.5+.1) { separated = true; break; }
                    }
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
    return checkDecks(targets(routes,site),options,joins);
}

function checkDecks(lines,options,joins,focus) {
    const grid = new Map(), contacts = new Map(), existing = new Set();
    const key = (a,b) => JSON.stringify([a,b]);
    const clearance = (a,b) => a.mode==="rail" || b.mode==="rail" ?
        options.railClearance ?? 10 : options.clearance ?? 8;
    function test(l,r) {
        const a = l.route, b = r.route;
        if (a.existing && b.existing) return;
        if (a===b && Math.abs(l.s-r.s)<a.width) return;
        const limit = (l.width+r.width)/2+(options.margin ?? 0);
        if (distance(l.a,r.a)>limit+l.length+r.length+.06) return;
        const [p,q,sa,sb] = closest(l,r);
        const gap = distance(p,q);
        if (gap>=limit+.055 || adjacent(a,b,sa,sb,joins)) return;
        const required = clearance(a,b);
        const delta = p.y-q.y, actual = Math.abs(delta);
        const id = key(a.id,b.id);
        if (!contacts.has(id)) contacts.set(id,[]);
        const found = contacts.get(id);
        const hit=overlap(l,r,gap<.00001 ? {sa,sb,yA:p.y,yB:q.y,delta,actual,gap,at:mix(p,q,.5)} : undefined);
        if (!hit) return;
        const pos = {a:a.id,b:b.id,...hit,required,at:point(hit.at)};
        // Several grid cells can discover the edges of the same crossing
        // in a different order. Coalesce touching station intervals on
        // both paths, keeping the least clearance across their full width.
        const contact = {closest:{...pos,gap},worst:pos,minA:sa,maxA:sa,minB:sb,maxB:sb,samples:[pos]};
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
            if (other.samples.length>contact.samples.length) [contact.samples,other.samples]=[other.samples,contact.samples];
            for (const sample of other.samples) contact.samples.push(sample);
            const l=other.worst, r=contact.worst;
            if (l.actual<r.actual-.00001 || l.actual<=r.actual && l.gap<r.gap) contact.worst=l;
            found.splice(i,1);
        }
        found.push(contact);
    }
    // Index only proposed routes. Dense cities can have many thousands of
    // existing sections but those are never tested against one another.
    for (const route of lines) {
        if (route.existing) existing.add(route.id);
        flatten(route,span=>{
            span.corners=deckSlice(span,options.margin??0);
            const pad = span.width/2+(options.margin ?? 0)+.06;
            const low = axis=>Math.floor((Math.min(span.a[axis],span.b[axis])-pad)/48);
            const high = axis=>Math.floor((Math.max(span.a[axis],span.b[axis])+pad)/48);
            const seen = new Set();
            for (let x=low("x");x<=high("x");x++)
            for (let z=low("z");z<=high("z");z++) {
                const k = x+","+z;
                const earlier = grid.get(k) ?? [];
                for (const other of earlier) if (!seen.has(other)) {
                    if (focus && route!==focus && other.route!==focus) continue;
                    seen.add(other);
                    test(other,span);
                }
                if (!route.existing) { earlier.push(span); grid.set(k,earlier); }
            }
        });
    }
    const pairs = [...contacts.values()].flat().map(({closest,worst,samples}) => ({
        ...worst, samples, closest, crosses:closest.gap<.07, centre:closest.at, existing:existing.has(worst.b)
    }));
    return {pairs,joins};
}

// ClearanceFit moves heights only. The control hull in plan bounds every
// possible deck, even when the new grade changes its subdivision. Re-check
// the complete footprint against those neighbours and reuse unrelated hits.
function verticalTrials(lines,options,joins) {
    const boxes=lines.map(r=>{
        const widest=r.pieces?.reduce((w,p)=>Math.max(w,p.width??w),r.width)??r.width;
        const pad=(widest+(options.margin??0))*.5+.06;
        let left=Infinity,right=-Infinity,low=Infinity,high=-Infinity;
        for (const c of r.curves) for (const p of c) {
            left=Math.min(left,p.x-pad); right=Math.max(right,p.x+pad);
            low=Math.min(low,p.z-pad); high=Math.max(high,p.z+pad);
        }
        return {left,right,low,high};
    });
    const neighbours=new Map();
    return (pass,r,curves)=>{
        if (!neighbours.has(r)) {
            const a=boxes[lines.indexOf(r)];
            neighbours.set(r,lines.filter((_,i)=>{
                const b=boxes[i];
                return b.left<=a.right && b.right>=a.left && b.low<=a.high && b.high>=a.low;
            }));
        }
        const trial={...r,curves};
        const hits=checkDecks(neighbours.get(r).map(q=>q===r?trial:q),options,joins,trial);
        const unchanged=pass.pairs.filter(p=>p.a!==r.id && p.b!==r.id);
        return {pairs:unchanged.concat(hits.pairs),joins};
    };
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

// Fit all crossing envelopes along a route together. Keep both ends and
// every junction with a child at their original height and grade.
async function fitRoute(r,pass,spec,reverse,gradeOnly=false) {
    const bounds=[],fixedNodes=[];
    for (const j of pass.joins) if (j.b===r.id) {
        const index=r.stations.findIndex(s=>Math.abs(s-j.sb)<.01);
        if (index<0) return;
        fixedNodes.push(index);
    }
    for (const pair of gradeOnly ? [] : pass.pairs) {
        if (pair.a===pair.b || (pair.a!==r.id && pair.b!==r.id)) continue;
        const first=pair.a===r.id, order=orderFor(spec,pair);
        const adjust=deficit(spec,pair)>.01;
        if (adjust && !order && !spec.resolve) continue;
        const sign=(first ? 1 : -1)*(order || (pair.delta<0?-1:1)*(reverse===pair?-1:1));
        // Include the edges of a long, oblique crossing and protect clear
        // neighbours. Limit coincident requests to one per six metres.
        const byStation=new Map();
        for (const p of pair.samples) {
            const s=first?p.sa:p.sb, y=first?p.yA:p.yB;
            const target=(first?p.yB:p.yA)+sign*(pair.required+(adjust ? .18 : .02));
            const key=Math.floor(s/6), need=(target-y)*sign;
            if (!byStation.has(key) || byStation.get(key).need<need) byStation.set(key,{s,target,need});
        }
        for (const {s,target} of byStation.values()) {
            const {i,t}=station(r,Math.max(0,Math.min(r.length,s)));
            bounds.push({span:i,t,height:target,above:sign>0});
        }
    }
    if (!gradeOnly && !bounds.length) return;
    const result=await solve({kind:"clearance",curves:r.curves,bounds,fixedNodes,limit:r.limit});
    if (result.maxGrade>r.limit+.005) {
        const {grades}=await solve({kind:"grades",curves:r.curves});
        if (result.maxGrade>Math.max(...grades.map(g=>Math.abs(g.grade)))+.005) return;
    }
    return result;
}

// Small, explicitly budgeted sideways corrections precede a new flyover.
// Keep anchors, guide points, the followed part of a ramp and every parent
// with attachments fixed. The Move solver edits the actual native cubics.
async function nudge(routes,site,spec,specs) {
    const locked=new Set(spec.routes.flatMap(r=>[r.from?.route,r.to?.route,r.along]));
    const references=new Map([...routes,...decks(routes).map(r=>[r.id,r])]);
    for (const e of site.roads) references.set(e.edge,{...e,...measure([e.curve])});
    const violations=pass=>pass.pairs.filter(p=>deficit(spec,p)>.01);
    let pass=encounters(routes,site,spec);
    let baseline=(await review(routes,site,spec,pass,false)).issues;
    for (const p of violations(pass)) {
        if (p.crosses || p.a===p.b || orderFor(spec,p) || !violations(pass).some(x=>x.a===p.a&&x.b===p.b)) continue;
        let best;
        for (const name of [p.a,p.b]) {
            const r=routes.get(name), item=specs.get(name);
            if (!r || r.existing || locked.has(name) || item.straight || item.bend || item.grade!=null ||
                !["connect","ramp"].includes(item.kind) || r.solvers.includes("LoopSolver")) continue;
            const other=references.get(name===p.a?p.b:p.a);
            if (!other) continue;
            const near=p.closest;
            const s=name===p.a?near.sa:near.sb;
            const point=station(r,s), q=station(other,name===p.a?near.sb:near.sa);
            const need=(r.width+other.width)/2+(spec.margin??0)-distance(point,q);
            if (need>spec.nudge+.02) continue;
            const side=radians(point.bearing), nx=Math.cos(side), nz=-Math.sin(side);
            const sign=Math.sign((point.x-q.x)*nx+(point.z-q.z)*nz);
            if (!sign) continue;
            let [a,b]=r.freeRun??[0,r.length];
            for (const [i,g] of (item.via??[]).entries()) {
                const at=nearest(r,r.choice?.guides?.find(e=>e.index===i)?.to??g);
                if (at<=s) a=Math.max(a,at); else b=Math.min(b,at);
            }
            if (Math.min(s-a,b-s)<4) continue;
            const pivot=r.stations.find(x=>x>a+.01&&x<b-.01&&Math.abs(x-s)<5)??s;
            const before=a>.01?portion(r,0,a):[], after=b<r.length-.01?portion(r,b,r.length):[];
            const left=portion(r,a,pivot), right=portion(r,pivot,b);
            if ([...left,...right].some(c=>length(c)<3)) continue;
            const current=await quality(r,item);
            for (const amount of new Set([Math.min(spec.nudge,Math.max(.1,need+.12)),spec.nudge])) {
                const dx=sign*amount*nx,dz=sign*amount*nz;
                const move=await solve({kind:"move",curves:[...left,...right],pivot:left.length,points:[{x:dx,z:dz,y:0}]});
                if (!move.adjusted) continue;
                const route={...r,...measure([...before,...move.curves,...after])};
                const trial=new Map(routes).set(name,route);
                const next=encounters(trial,site,spec);
                if (violations(next).length>=violations(pass).length ||
                    violations(next).some(x=>x.a===p.a&&x.b===p.b)) continue;
                const score=await quality(route,item);
                if (score.cost>current.cost+1 || score.radius!=null &&
                    score.radius<Math.min(current.radius??Infinity,item.preferredRadius??(r.mode==="rail"?240:120))*.95) continue;
                const issues=(await review(trial,site,spec,next,false)).issues;
                if (issues.some(i=>!baseline.some(j=>i.kind===j.kind&&i.route===j.route&&i.object===j.object&&
                    i.a===j.a&&i.b===j.b&&severity(i)<=severity(j)+.01))) continue;
                const cost=amount+(score.cost-current.cost)+(r.mode==="rail"?spec.nudge:0);
                if (!best || cost<best.cost) best={name,cost,route,next,issues,change:{station:round(pivot),dx:round(dx),dz:round(dz)}};
                break;
            }
        }
        if (best) {
            const {name,route,next,change}=best;
            baseline=best.issues;
            route.choice={...route.choice,nudge:change};
            route.solvers.push("Move");
            routes.set(name,route);
            references.set(name,route);
            locked.add(name);
            pass=next;
        }
    }
}

export async function improve(routes,site,spec) {
    const changes=[];
    if (spec.resolve===false) return {...encounters(routes,site,spec),changes};
    const specs=new Map(spec.routes.map(r=>[r.id,r]));
    if (spec.nudge>0) await nudge(routes,site,spec,specs);
    const canFit=r=>{
        if (!r || r.existing) return false;
        const intent=specs.get(r.id);
        return !intent.lockHeight && intent.grade==null && intent.rise==null &&
            !r.solvers.includes("LoopSolver") && !intent.via?.some(p=>p.y!=null || p.offset!=null);
    };
    function use(r,curves,s,maxGrade) {
        r.curves=curves;
        if (!r.solvers.includes("ClearanceFit")) r.solvers.push("ClearanceFit");
        changes.push({route:r.id,station:round(s),target:round(station(r,s).y),peakGrade:round(maxGrade)});
    }
    const joins=attachments(routes,site);
    if (spec.resolve) {
        const eligible=[...routes.values()].filter(canFit);
        const {grades}=await solve({kind:"grades",curves:eligible.flatMap(r=>r.curves)});
        let offset=0;
        for (const r of eligible) {
            const local=grades.slice(offset,offset+=r.curves.length);
            const peak=local.reduce((a,b)=>Math.abs(a.grade)>=Math.abs(b.grade)?a:b);
            if (Math.abs(peak.grade)<=r.limit+.005) continue;
            const fit=await fitRoute(r,{joins},spec,null,true);
            if (!fit || fit.maxGrade>=Math.abs(peak.grade)-.005) continue;
            const index=local.indexOf(peak);
            use(r,fit.curves,r.stations[index]+length(split(r.curves[index],peak.t)[0]),fit.maxGrade);
        }
    }
    const lines=targets(routes,site);
    let pass=checkDecks(lines,spec,joins);
    const trial=verticalTrials(lines,spec,joins);
    const error=pairs=>pairs.reduce((s,p)=>s+Math.max(0,deficit(spec,p))**2,0);
    // A large draft can have more than eight independent crossings.
    // Allow two improvements per route while the total shortfall shrinks.
    for (let iteration=0;iteration<Math.max(8,2*routes.size);iteration++) {
        const score=error(pass.pairs);
        if (score<.0001) break;
        const tasks=new Map();
        for (const pair of pass.pairs) {
            if (pair.a===pair.b || deficit(spec,pair)<=.01 || (!orderFor(spec,pair)&&!spec.resolve)) continue;
            for (const name of [pair.a,pair.b]) {
                if (!canFit(routes.get(name))) continue;
                if (!tasks.has(name) || deficit(spec,pair)>deficit(spec,tasks.get(name))) tasks.set(name,pair);
            }
        }
        let best;
        for (const [name,pair] of tasks) {
            const r=routes.get(name);
            // Prefer moving a road to disturbing a railway. Never silently
            // reverse a specified layer order to achieve better clearance.
            const bias=r.mode==="rail" ? 12 : 1;
            for (const reverse of orderFor(spec,pair) ? [null] : [null,pair]) {
                const fit=await fitRoute(r,pass,spec,reverse);
                if (!fit) continue;
                const {curves,maxGrade}=fit;
                const next=trial(pass,r,curves);
                const gain=score-error(next.pairs);
                if (gain<.0001) continue;
                const merit=gain/(bias*(1+maxGrade/r.limit));
                const s=pair.a===name ? pair.sa : pair.sb;
                if (!best || merit>best.merit) best={name,curves,merit,next,s,maxGrade};
                if (gain>=score-.0001) break;
            }
        }
        if (!best) break;
        const r=routes.get(best.name);
        use(r,best.curves,best.s,best.maxGrade);
        pass=best.next;
    }
    // Publish in normal route order, with a full independent check.
    if (changes.length) pass=checkDecks(lines,spec,joins);
    return {...pass,changes};
}

function severity(i) {
    switch (i.kind) {
        case "clearance": return i.required-i.actual;
        case "layer-order": return i.required+i.actual;
        case "grade": return i.actual-i.limit;
        case "fixed-height": return Math.abs(i.actual-i.grade);
        case "kink": return i.degrees;
        case "grade-break": return Math.abs(i.change);
        case "barriers": return i.overlap;
        default: return 0;
    }
}

export async function review(routes,site,spec,pass,measureAlignment=true) {
    const issues = [], crossings = [], metrics = new Map();
    function flag(kind,at,message,data) {
        issues.push({number:issues.length+1,kind,at:point(at),message,...data});
    }
    const edges = new Map(site.roads.map(e=>[e.edge,e]));
    const display=id=>edges.get(id)?.name || id;
    for (const p of pass.pairs) {
        const record = {a:p.a,b:p.b,at:p.at,stationA:round(p.sa),stationB:round(p.sb),existing:p.existing,
            above:p.actual<.0005 ? null : p.delta>0 ? p.a : p.b,actual:round(p.actual),required:p.required,centreDistance:round(p.gap)};
        if (p.crosses || deficit(spec,p)>.01) crossings.push(record);
        if (deficit(spec,p)>.01) {
            const wrong = p.delta*orderFor(spec,p)<0;
            flag(wrong ? "layer-order" : "clearance",p.at,
                display(p.a)+" and "+display(p.b)+" have "+round(p.actual)+" m of vertical separation. "+
                (wrong ? "Reverse their vertical order." : "Allow "+p.required+" m."),record);
        }
    }
    for (const j of pass.joins) if (j.barrier && !j.combined) {
        flag("barriers",j.position,"The inside barriers may overlap for "+round(j.overlap)+" m. "+
            (j.separated ? "Preview a Super Node here." : "Give the branch more room to clear the deck."),
            {a:j.a,b:j.b,overlap:round(j.overlap),heightChange:round(j.rise),suggest:j.separated ? "supernode" : "increase-run"});
    }
    const planned = [...routes.values()].filter(r=>!r.existing).concat(decks(routes));
    const {grades} = await solve({kind:"grades",curves:planned.flatMap(r=>r.curves)});
    let atGrade=0;
    const items = new Map(site.objects.map(o=>[o.object,o]));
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
        if (measureAlignment && desired) {
            const q=await quality(route,desired);
            metrics.get(id).alignment={...route.choice,minRadius:q.radius==null?null:round(q.radius),
                reversals:q.reversals,counterTurn:round(q.counterTurn)};
        }
        const average = (endpoint(route,true).y-endpoint(route,false).y)*100/route.length;
        if (!route.rampProfile && desired?.grade!=null && Math.abs(desired.grade-average)>.01)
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
