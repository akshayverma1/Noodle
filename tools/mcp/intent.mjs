// A design is a graph of named routes. A station refers to distance along
// the fitted horizontal alignment. No game entities are created here.
import { distance, sample } from "./site.mjs";
import { bridge, measure, length, split, flip, heading, radians, polar, turn, at, tangent, station, portion, nearest } from "./curve.mjs";
import { solve } from "./solver.mjs";
import { placeJunctions } from "./junction.mjs";
import { corridors, continueLine, fitCorridor } from "./corridor.mjs";
import { catalogType, laneContact, sharedLanes, shoulderGuide, variant } from "./lanes.mjs";
import { fitGuides, guideChanges, structureCost } from "./alignment.mjs";

export const directions = ["north","northeast","east","southeast","south","southwest","west","northwest"];
const bearing = b => typeof b === "number" ? b : directions.indexOf(b)*45;
const plain = ({x,y,z}) => ({x,y,z});
const opposite = p => ({...p,bearing:(p.bearing+180)%360,curvature:-p.curvature,grade:-p.grade});
const end = (route,last) => station(route,last ? "end" : "start");

export function networkType(spec, site) {
    const name = spec.network;
    if (spec.lanes && ["highway","street"].includes(name))
        return variant({family:name,mode:"road"},spec.lanes,site,true);
    const type = site.catalog?.find(n => n.network===name || n.label===name || n.alias===name);
    const road = site.roads.find(e => e.network===name);
    const lanes = /^highway-([1-5])$/.exec(name)?.[1];
    if ((site.city || site.catalog) && !type && !road && !lanes && name !== "path")
        throw new Error("Select a network from the city catalog. Unknown network " + name + ".");
    const mode = type ? type.kind==="path" ? "path" : ["street","highway"].includes(type.kind) ? "road" : "rail" :
        road?.mode ?? spec.mode ?? (/rail|track|train|subway|tram/i.test(name) ? "rail" : /path/i.test(name) ? "path" : "road");
    // On a blank worksheet there is no city catalogue. Keep the named
    // double and quad tracks distinct even in the first lane sketch.
    const tracks = mode==="rail" && !type && !road ?
        /\bquad\b/i.test(name) ? 4 : /\bdouble\b/i.test(name) ? 2 : 1 : 0;
    const width = type?.width ?? road?.width ?? spec.width ?? (lanes ? 4*Number(lanes)+6 : tracks===4 ? 22 : mode==="rail" ? 12 : mode==="path" ? 4 : 14);
    const base = mode==="road" && type ? catalogType(type,site) : {
        network:type?.network ?? name, mode, width, bridgeSpan:type?.bridgeSpan,
        family:/highway/i.test(name) ? "highway" : "street", median:0,
        elevationLimit:type?.elevationLimit,bridgeOnly:type?.bridgeOnly,estimatedWidth:!type && !road && !spec.width,
        forward:type?.lanes ?? road?.forward ?? (tracks===4?2:Number(lanes??1)),
        back:type?.back ?? road?.back ?? Math.floor(tracks/2) };
    return spec.lanes ? variant(base,spec.lanes,site,true) : base;
}

const streetKey = text => text?.normalize("NFD").toLowerCase().replace(/[^\p{L}\p{N}]/gu,"");

// A city aggregate is not ordered. Walk degree-two nodes only. At a
// branch, use the caller's location to choose one run without guessing
// which diverging arm the user meant.
function chains(edges) {
    const links = new Map(), unused = new Set(edges);
    for (const e of edges) for (const n of [e.start,e.end]) {
        if (!links.has(n)) links.set(n,[]);
        links.get(n).push(e);
    }
    const runs = [];
    function walk(start,e) {
        const run = [];
        while (e && unused.delete(e)) {
            run.push(e);
            start = e.start===start ? e.end : e.start;
            const options = links.get(start);
            e = options.length===2 ? options.find(item=>unused.has(item)) : null;
        }
        if (run.length) runs.push(run);
    }
    for (const [n,arms] of links) if (arms.length!==2) for (const e of arms) walk(n,e);
    for (const e of unused) walk(e.start,e);
    return runs;
}

function asRun(items) {
    let next;
    const pieces = items.map((e,i) => {
        const b = items[i+1];
        const reverse = i ? e.end===next : b ? e.start===b.start || e.start===b.end : false;
        if (i && (reverse ? e.end : e.start)!==next)
            throw new Error("The selected edges do not form a continuous run at " + e.edge + ".");
        next = reverse ? e.start : e.end;
        return {edge:e.edge,width:e.width,reverse,curve:reverse ? e.curve.slice().reverse() : e.curve};
    });
    return pieces;
}

function existing(spec, edgeMap) {
    const key = streetKey(spec.street);
    const edges = spec.edges ? spec.edges.map(id => {
        const edge = edgeMap.get(id);
        if (!edge) throw new Error("Survey the area containing " + id + " first.");
        return edge;
    }) : [...edgeMap.values()].filter(e=>streetKey(e.name)===key);
    if (!edges.length) throw new Error("Survey the area containing " + spec.street + " first.");
    if (new Set(edges).size!==edges.length) throw new Error("Each section can only appear once in a run.");
    const runs = chains(edges);
    if (runs.length>1 && (spec.edges || !spec.near))
        throw new Error(spec.edges ? "Choose a continuous run of sections." :
            "Several stretches of "+spec.street+" are in view. Specify near or the desired edge IDs.");
    const cost = run => {
        const path=measure(asRun(run).map(e=>e.curve));
        return distance(spec.near,station(path,nearest(path,spec.near)));
    };
    const items = runs.length===1 ? runs[0] : runs.sort((a,b)=>cost(a)-cost(b))[0];
    // Keep the supplied traversal when the selected sections are already ordered.
    let pieces;
    if (spec.edges) {
        try { pieces=asRun(edges); } catch { /* Unordered selection from locate. */ }
    }
    pieces ??= asRun(items);
    const {network,mode,width,forward,back} = items[0];
    const toward = heading(pieces[0].curve[0],pieces.at(-1).curve[3]);
    const reverse = spec.toward!=null ? Math.abs(turn(toward,bearing(spec.toward)))>90 :
        !!spec.street && (pieces[0].reverse ? forward>back : back>forward);
    if (reverse!==!!spec.reverse) {
        pieces.reverse();
        for (const p of pieces) { p.curve=p.curve.slice().reverse(); p.reverse=!p.reverse; }
    }
    for (const p of pieces) {
        const e=edgeMap.get(p.edge);
        p.forward=p.reverse?e.back:e.forward;
        p.back=p.reverse?e.forward:e.back;
    }
    return {id:spec.id,network,mode,width,forward,back,existing:true,pieces,
        ...measure(pieces.map(p=>p.curve)),solvers:[]};
}

function resolve(p, first, routes, edgeMap, site, junctions) {
    if (!p) return;
    if (p.junction) return junctions.get(p);
    let pose;
    if (p.route) {
        const route = routes.get(p.route);
        if (!route) throw new Error("Unknown route " + p.route + ".");
        const at = p.near ? nearest(route,p.near) : p.at ?? (first ? "end" : "start");
        const hit = station(route,at);
        pose = {...hit,width:route.width,link:{route:p.route,s:hit.s}};
        if (route.existing) {
            const e = route.pieces[hit.i];
            pose.width = e.width;
            pose.link.edge = e.edge;
            pose.link.t = e.reverse ? 1-hit.t : hit.t;
        }
    } else if (p.edge) {
        const e = edgeMap.get(p.edge);
        if (!e) throw new Error("Survey edge " + p.edge + " first.");
        pose = {...at(e.curve,p.t),...tangent(e.curve,p.t),width:e.width,link:{edge:p.edge,t:p.t}};
        // End-to-end joins continue the incoming tangent even when the
        // prefab happens to be stored backwards in the simulation.
        if (first && p.t===0 || !first && p.t===1) pose = opposite(pose);
    } else pose = {x:p.x,z:p.z,y:p.y ?? sample(site,p)+(p.offset ?? 0)};
    if (p.reverse) pose = opposite(pose);
    if (p.bearing!=null) { pose.bearing=bearing(p.bearing); pose.curvature=0; }
    return pose;
}

function endpointGrade(p, fixed) {
    return p?.link && !fixed ? p.grade : undefined;
}

// In construction order both off- and on-ramps run away from the
// shared end. A separately drawn deck already supplies the mouth offset.
function rampGuide(spec, origin, routes, fraction, options, site) {
    if (!spec.follow && !spec.along && spec.until==null) return;
    const route = routes.get(spec.along ?? origin.link?.route);
    if (!route) throw new Error("Choose a route to follow.");
    const parent=shoulderGuide(route,options.routes.find(r=>r.id===route.id),site);
    const separate = spec.along && spec.along!==origin.link?.route;
    const shared = origin.link?.deck;
    const s = !separate && parent===route ? origin.link.s : shared && parent.links?.start?.deck===shared ? 0 :
        shared && parent.links?.end?.deck===shared ? parent.length : nearest(parent,origin);
    const p = station(parent,s);
    const sign = Math.abs(turn(p.bearing,origin.bearing+(spec.entry ? 180 : 0)))>90 ? -1 : 1;
    const room = sign>0 ? parent.length-s : s;
    if (room<.01) throw new Error("Pick a starting point with more road ahead.");
    // When the branch slides, the usable length changes too. Search a
    // fraction of the remaining run, always keeping B on the parent.
    const min=Math.min(room,spec.taper??(separate?Math.min(30,room*.4):110));
    const finish = spec.until==="auto" ? s+sign*(min+fraction*(room-min)) :
        typeof spec.until==="object" ? nearest(parent,spec.until) :
        spec.until!=null ? station(parent,spec.until).s :
        s+sign*((spec.taper??(separate?0:110))+(spec.run??0) || room);
    if ((finish-s)*sign<.01 || (finish-s)*sign>room+.005)
        throw new Error("Choose a release point ahead of the ramp in construction order.");
    return {parent,s,separate,finish:Math.max(0,Math.min(parent.length,finish))};
}

// Use the shoulder of each selected section. A connected lane drop can
// shift both the centre and the width, even within the taper.
function corridor(parent,start,end) {
    const indices=[];
    const curves=portion(parent,start,end,indices);
    const widths=indices.map(i=>parent.pieces?.[i].width??parent.width);
    const width=widths[0];
    const staggered=parent.pieces && curves.some((c,i)=>i && (widths[i]!==width ||
        distance(curves[i-1][3],c[0])>.001 || Math.abs(curves[i-1][3].y-c[0].y)>.001));
    return {curves,width,offsets:(offset,side)=>staggered ?
        widths.map(w=>offset+side*(w-width)/2) : undefined};
}

async function arm(spec, origin, type, entry, guide, left, release, contact, defaultGap) {
    if (origin.bearing==null) throw new Error("Start a ramp on a route or supply the approach bearing.");
    const direction = (spec.side ? spec.side==="right" : !left) ? 1 : -1;
    const sign = entry ? -1 : 1;
    const runGuide = guide && corridor(guide.parent,guide.s,release);
    const width = runGuide?.width ?? origin.width ?? type.width;
    const gap = spec.gap ?? defaultGap;
    let offset = direction * sign * ((width+type.width)/2+gap);
    let mouth = (spec.mouth!=null ? spec.mouth*direction : contact?.mouth??0)*sign;
    const taper=spec.taper??110;
    const run=guide ? Math.abs(release-guide.s)-taper : spec.run??0;
    // With a free tip and room beyond the taper, use Ramp's own vertical
    // eases. Grade in a design is signed in the direction of travel.
    const afterTaper=run>.01 && !(entry?spec.from:spec.to) && (spec.grade!=null || spec.rise!=null);
    const rise=afterTaper && spec.rise!=null ? spec.rise*sign : undefined;
    let result, rampProfile=afterTaper;
    if (guide) {
        const {separate} = guide;
        // A cut at a lane change has two physical centres. Work in the
        // frame of the section we actually follow, in construction order.
        const first=runGuide.curves[0], p=first[0], h=radians(tangent(first,0).bearing);
        const lateral=(origin.x-p.x)*Math.cos(h)-(origin.z-p.z)*Math.sin(h);
        if (contact && spec.mouth==null) mouth+=lateral;
        if (separate) {
            mouth = lateral;
            offset = spec.gap==null ? mouth : (Math.sign(lateral)||direction*sign)*((width+type.width)/2+gap);
        }
        const constant = Math.abs(offset-mouth)<.005;
        rampProfile=afterTaper && !constant;
        const connectedOffsets=runGuide.offsets(offset,separate && Math.sign(lateral) || direction*sign);
        result = await solve({kind:constant && !connectedOffsets?"follow":"curvedRamp",curves:runGuide.curves,
            mouth,offset,connectedOffsets,width:type.width,taper,angle:spec.angle??0,
            grade:rampProfile && spec.grade!=null ? spec.grade*sign : undefined,rise});
        if (separate) {
            const [a,b] = result.curves[0];
            if (distance(a,origin)>.05) throw new Error("The selected mouth is not beside this stretch.");
            // Keep the real mouth exactly, even with rounded survey data.
            for (const k of ["x","z","y"]) { b[k]+=origin[k]-a[k]; a[k]=origin[k]; }
        }
    } else {
        result = await solve({kind:"ramp",points:[entry?opposite(origin):origin],
            taper,run,angle:spec.angle??0,turn:(spec.turn??0)*sign,
            mouth,offset,grade:(spec.grade??origin.grade??0)*sign,rise});
    }
    return {curves:entry ? flip(result.curves) : result.curves,solver:result.solver,rampProfile};
}

// Preserve tangents when changing the height of a route. VerticalCurve
// supplies both the height and the derivative at every native cut.
export async function profile(path, pins, entry, exit) {
    const result = await solve({kind:"profile",stations:pins.map(p=>p.s),
        heights:pins.map(p=>p.y),entry,exit,samples:path.stations});
    return path.curves.map(([a,b,c,d],i) => {
        const start = result.samples[i], end = result.samples[i+1];
        return [{...a,y:start.y},{...b,y:start.y+distance(a,b)*start.grade/100},
            {...c,y:end.y-distance(c,d)*end.grade/100},{...d,y:end.y}];
    });
}

async function routeFor(spec, routes, edgeMap, site, options, junctions, release, part) {
    if (spec.kind==="existing") return existing(spec,edgeMap);
    let from = resolve(spec.from,true,routes,edgeMap,site,junctions), to = resolve(spec.to,false,routes,edgeMap,site,junctions);
    const via = (spec.via ?? []).map(p=>resolve(p,true,routes,edgeMap,site));
    const links = {start:from?.link,end:to?.link};
    const type = networkType(spec,site);
    const limit = spec.maxGrade ?? options[type.mode+"Grade"] ?? (type.mode==="rail" ? 1.5 : 6);
    const solvers = [];
    const choice = {};
    if (spec.from?.slide) choice.takeoff = from.link.s;
    if (spec.to?.slide) choice.landing = to.link.s;
    let head = [], tail = [], body = [], rampProfile = false;
    const first = from, last = to;
    function contact(point,other,start) {
        const name=point?.link?.route;
        if (name) return laneContact(routes.get(name),options.routes.find(r=>r.id===name),
            point,other,start,spec,type,site);
    }
    const entry=contact(first,via[0]??last,true), exit=contact(last,via.at(-1)??first,false);
    from=entry?.pose??from;
    to=exit?.pose??to;
    const line=part && continueLine(part,from,to);
    if (line) {
        const path=measure(line);
        const pins=[{s:0,y:from.y},{s:path.length,y:to.y}];
        body=await profile(path,pins,endpointGrade(from),endpointGrade(to));
        solvers.push(part.solver,"VerticalCurve");
    } else if (spec.kind==="follow") {
        const parent = routes.get(spec.along);
        if (!parent) throw new Error("Choose a route to follow.");
        const ref=shoulderGuide(parent,options.routes.find(r=>r.id===parent.id),site);
        const locate=p=>typeof p==="object" ? nearest(ref,p) : p;
        const start = locate(spec.start) ?? "start", finish = locate(spec.until) ??
            (spec.length!=null ? station(ref,start).s+spec.length : "end");
        const run = corridor(ref,start,finish);
        const side = spec.side==="left" ? -1 : 1;
        const offset = ((run.width+type.width)*.5+(spec.gap ?? 4))*side;
        const connectedOffsets = run.offsets(offset,side);
        const result = await solve({kind:connectedOffsets?"curvedRamp":"follow",curves:run.curves,
            width:type.width,mouth:offset,offset,connectedOffsets});
        body = spec.reverse ? flip(result.curves) : result.curves;
        solvers.push(result.solver);
    } else {
        if (spec.kind==="extend") {
            const h = spec.bearing!=null ? bearing(spec.bearing) : from.bearing;
            if (h==null) throw new Error("Provide a direction for the extension.");
            const angle = spec.turn ?? 0;
            const scale = angle ? 2*Math.sin(radians(angle)/2)/radians(angle) : 1;
            to = {...polar(from,h+angle/2,spec.length*scale),bearing:h+angle};
            from = {...from,bearing:from.bearing ?? h};
        }
        if (spec.kind==="ramp") {
            const origin = spec.entry ? to : from;
            const guide = rampGuide(spec,origin,routes,release,options,site);
            if (guide) {
                choice.along = guide.parent.id;
                choice.release = guide.finish;
            }
            const result = await arm(spec, origin,type,spec.entry,guide,site.leftHandTraffic,choice.release,
                spec.entry?exit:entry,options.rampGap);
            rampProfile = result.rampProfile;
            solvers.push(result.solver);
            if (spec.entry) { tail = result.curves; to = end(measure(tail),false); }
            else { head = result.curves; from = end(measure(head),true); }
        }
        if (from && to) {
            const straight=spec.straightSpans?.length ? Array.from({length:via.length+1},(_,i)=>spec.straightSpans.includes(i)) : undefined;
            const result = await solve({kind:spec.kind==="loop" ? "loop" : "connect",points:[from,...via,to],
                width:type.width,bend:spec.bend,bendAlong:spec.bendAlong,straight:spec.straight||straight?.length===1,
                straightSpans:via.length?straight:undefined,eased:spec.eased ?? options.eased,
                entry:endpointGrade(from),exit:endpointGrade(to),ease:spec.ease,
                auto:spec.auto,preferredRadius:spec.preferredRadius,rail:type.mode==="rail",foot:type.mode==="path",
                allowLoop:spec.allowLoop ?? spec.kind!=="ramp",radius:spec.radius,right:spec.side ? spec.side==="right" : undefined,
                over:spec.crossing!=="under",clearance:spec.clearance,limit});
            body = result.curves;
            solvers.push(result.solver);
        }
    }
    const curves = head.concat(body,tail);
    if (!curves.length) throw new Error("Supply the required start and destination.");
    const route = {id:spec.id,...type,limit,links,solvers,choice,quay:spec.quay,...measure(curves)};
    if (spec.kind==="ramp") route.freeRun=[measure(head).length,route.length-measure(tail).length];
    const a = end(route,false), b = end(route,true);
    const specified = spec.grade!=null || spec.rise!=null;
    if (rampProfile) route.rampProfile = true;
    else if (specified || spec.profile==="terrain" || via.some((p,i)=>spec.via[i].y!=null || spec.via[i].offset!=null) ||
        spec.kind==="ramp" && (first && last) || spec.kind==="follow" && spec.lift!=null) {
        const delta = spec.rise ?? (spec.grade ?? 0)*route.length/100;
        let y0 = a.y+(spec.lift ?? 0), y1 = b.y+(spec.lift ?? 0);
        if (specified) {
            if (last?.link && !first?.link) y0 = y1-delta;
            else if (!last?.link) y1 = y0+delta;
        }
        const pins = [{s:0,y:y0}];
        if (!specified && spec.profile==="terrain") {
            const n = Math.ceil(route.length/35);
            for (let i=1;i<n;i++) {
                const t = i/n, s=route.length*t;
                pins.push({s,y:sample(site,station(route,s))+(y0-sample(site,a))*(1-t)+(y1-sample(site,b))*t});
            }
        } else if (!specified) {
            for (const [i,p] of via.entries()) if (spec.via[i].y!=null || spec.via[i].offset!=null)
                pins.push({s:nearest(route,p),y:p.y});
        }
        pins.push({s:route.length,y:y1});
        if (pins.some((p,i)=>i && p.s<=pins[i-1].s)) throw new Error("Reorder the elevation points along the route.");
        route.curves = await profile(route,pins,endpointGrade(first,specified),endpointGrade(last,specified));
        solvers.push("VerticalCurve");
    }
    // Store a chronological reference for both ends of any connection.
    for (const [endpoint,link] of Object.entries(links)) {
        if (!link) continue;
        const p = endpoint==="start" ? first : last;
        link.point ??= plain(p);
        link.width = p.width;
    }
    return route;
}

// A slide window is an allowance, never an instruction to move a pick.
// Search each degree of freedom in turn, refining the best interval.
async function choose(spec,routes,edges,site,options,junctions,score,part) {
    const trial = (r,release,contacts=junctions) => routeFor(r,routes,edges,site,options,contacts,release,part);
    const controls = [],branches=[];
    for (const k of ["from","to"]) {
        const ref = spec[k];
        const point=junctions.get(ref);
        if (point?.branch && !part) {
            const angle=point.branch.angle;
            branches.push({k,point});
            controls.push({k,s:0,min:Math.min(0,angle),max:Math.max(0,angle)});
        }
        if (!ref?.slide) continue;
        const path = routes.get(ref.route);
        const s = resolve(ref,k==="from",routes,edges,site,junctions).s;
        controls.push({k,ref,s,min:Math.max(0,s-ref.slide),max:Math.min(path.length,s+ref.slide)});
    }
    if (spec.until==="auto") controls.push({k:"release",s:0,min:0,max:1});
    const auto = spec.auto ?? (controls.length>0);
    if (part && !controls.length) return trial(spec);
    if (!controls.length && !auto) return trial(spec);
    let best, failure;
    const initial = Object.fromEntries(controls.map(c=>[c.k,c.s]));
    const tried = new Set();
    async function consider(values) {
        const id = JSON.stringify(values);
        if (tried.has(id)) return;
        tried.add(id);
        const r = {...spec};
        for (const {k,ref} of controls) if (ref) r[k]={...ref,near:undefined,at:values[k]};
        const contacts=branches.length?new Map(junctions):junctions;
        for (const {k,point} of branches) if (values[k])
            contacts.set(r[k],{...point,bearing:point.bearing+values[k],curvature:0});
        const motion = controls.reduce((d,c)=>d+(c.ref?Math.abs(values[c.k]-c.s):0),0);
        // Fitting the chosen line to native sections can tighten a bend.
        // Compare the original Connect curve again with the finished grade,
        // approach and nearby structures. Keep a required loop intact.
        for (const search of auto ? [true,false] : [false]) {
            let route;
            try { route = await trial({...r,auto:search},values.release,contacts); }
            catch (err) { failure ??= err; continue; }
            // Compare the whole movement. A branch can look perfect
            // alone while forcing a sharp S inside the shared junction.
            const q = await score(route,spec);
            if (branches.length) {
                const curves=route.curves.slice();
                for (const {k,point} of branches) {
                    const tip=end(route,k==="to"), other=point.branch.start;
                    if (k==="from") curves.unshift(bridge(other,tip));
                    else curves.push(bridge(tip,other));
                }
                q.cost+=(await quality({...route,curves},spec)).cost;
            }
            const {grades} = await solve({kind:"grades",curves:route.curves});
            const over = Math.max(0,...grades.map(g=>Math.abs(g.grade??1e6)-route.limit));
            const cost = q.cost + over*4 + .001*motion;
            if (!best || cost < best.cost-1e-6) best = {values,cost,route};
            if (!route.solvers.includes("AlignmentSolver")) break;
        }
    }
    await consider(initial);
    for (const scale of [1,.25]) for (const c of controls) {
        const centre = best?.values??initial;
        const step=(c.max-c.min)*scale/6;
        const start=scale===1 ? c.min : centre[c.k]-3*step;
        for (let i=0; i<=6 && step>.01; ++i) {
            const at = Math.min(c.max,Math.max(c.min,start+i*step));
            await consider({...centre,[c.k]:at});
        }
    }
    if (!best) throw failure;
    return best.route;
}

export function quality(route,spec) {
    return solve({kind:"quality",curves:route.curves,preferredRadius:spec.preferredRadius,
        rail:route.mode==="rail",foot:route.mode==="path"});
}

let defaults;
export async function resolveRoutes(spec,site) {
    // Read the map tool's default once. A separate ramp inherits the
    // mouth chosen by its junction unless its own gap was set explicitly.
    if (spec.junctions?.length || spec.routes.some(r=>r.kind==="ramp")) {
        const {rampGap}=defaults??=await solve({kind:"defaults"});
        spec={...spec,rampGap,junctions:spec.junctions?.map(j=>j.gap==null?{...j,gap:rampGap}:j)};
    }
    const edges = new Map(site.roads.map(e=>[e.edge,e]));
    const penalty=structureCost(site);
    const score=async(route,r)=>{
        const q=await quality(route,r);
        if (route.width) q.cost+=penalty(route);
        return q;
    };
    const plan=corridors(spec);
    const junctions = placeJunctions(spec,site,networkType,bearing,plan.frames);
    const pending = new Map(), routes = new Map();
    for (const route of spec.routes) {
        if (pending.has(route.id)) throw new Error("Duplicate route name " + route.id + ".");
        pending.set(route.id,route);
    }
    const waiting=p=>p?.route && pending.has(p.route) || p?.junction && !junctions.has(p);
    const fit = r=>choose(r,routes,edges,site,spec,junctions,score,plan.parts.get(r.id));
    while (pending.size) {
        const before = pending.size+plan.pending.size;
        for (const [id,chain] of plan.pending) {
            if (waiting(chain.steps[0].start) || waiting(chain.steps.at(-1).end) ||
                chain.steps.some(({r})=>r.via?.some(waiting))) continue;
            await fitCorridor(chain,plan,(p,first)=>resolve(p,first,routes,edges,site,junctions),r=>networkType(r,site),spec);
            placeJunctions(spec,site,networkType,bearing,plan.frames,junctions);
            plan.pending.delete(id);
        }
        for (const [id,r] of pending) {
            const refs = [r.from?.route,r.to?.route,r.along,...(r.via ?? []).map(p=>p.route)].filter(Boolean);
            if (refs.some(name=>pending.has(name)) || waiting(r.from) || waiting(r.to)) continue;
            try { routes.set(id, await fit(r)); }
            catch (err) { throw new Error(id + " · " + err.message); }
            pending.delete(id);
        }
        if (pending.size+plan.pending.size===before) throw new Error("Circular references between " + [...pending.keys()].join(", ") + ". Start with a through route.");
    }
    const move=spec.junctions?.some(j=>j.fit) || spec.routes.some(r=>r.via?.some(p=>p.flex));
    const edits=move?await fitGuides(spec,routes,fit,score):new Map();
    const profiles=sharedLanes(routes,spec,site);
    if (edits.size || profiles.size) {
        // Re-evaluate dependants in graph order so each arm sees the
        // final guides and any lane it shares with a neighbouring ramp.
        const affected=new Set([...edits.keys(),...profiles.keys()]);
        for (const id of routes.keys()) {
            const original=spec.routes.find(r=>r.id===id);
            const r=edits.get(id)??original;
            if ([r.from?.route,r.to?.route,r.along,...(r.via??[]).map(p=>p.route)].some(k=>affected.has(k))) {
                routes.set(id,await fit(r));
                affected.add(id);
            }
            if (edits.has(id)) routes.get(id).choice.guides=guideChanges(original,r);
            if (profiles.has(id)) routes.set(id,{...routes.get(id),sharedLanes:profiles.get(id)});
        }
    }
    // Store only the winning direction in the estimate used by the
    // crossing checks. Never mutate a junction during candidate trials.
    for (const r of spec.routes) for (const first of [true,false]) {
        const tip=junctions.get(first?r.from:r.to);
        if (!tip?.branch) continue;
        const c=tip.branch.curve, h=end(routes.get(r.id),!first).bearing;
        c[1]={...polar(c[0],h,(first?-1:1)*distance(c[0],c[1])),y:c[1].y};
    }
    return routes;
}
