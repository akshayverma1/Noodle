// A design is a graph of named routes. A station refers to distance along
// the fitted horizontal alignment. No game entities are created here.
import { distance, sample } from "./site.mjs";
import { measure, length, split, flip, heading, radians, polar, turn, at, tangent, station, portion, nearest } from "./curve.mjs";
import { solve } from "./solver.mjs";
import { placeJunctions } from "./junction.mjs";

export const directions = ["north","northeast","east","southeast","south","southwest","west","northwest"];
const bearing = b => typeof b === "number" ? b : directions.indexOf(b)*45;
const plain = ({x,y,z}) => ({x,y,z});
const opposite = p => ({...p,bearing:(p.bearing+180)%360,curvature:-p.curvature,grade:-p.grade});
const end = (route,last) => station(route,last ? "end" : "start");

export function networkType(spec, site) {
    const name = spec.network;
    const type = site.catalog?.find(n => n.network===name || n.label===name || n.alias===name);
    const road = site.roads.find(e => e.network===name);
    const lanes = /^highway-([1-5])$/.exec(name)?.[1];
    if ((site.city || site.catalog) && !type && !road && !lanes && name !== "path")
        throw new Error("Select a network from the city catalog. Unknown network " + name + ".");
    const mode = type ? type.kind==="path" ? "path" : ["street","highway"].includes(type.kind) ? "road" : "rail" :
        road?.mode ?? spec.mode ?? (/rail|track|train|subway|tram/i.test(name) ? "rail" : /path/i.test(name) ? "path" : "road");
    const width = type?.width ?? road?.width ?? spec.width ?? (lanes ? 4*Number(lanes)+6 : mode==="rail" ? 12 : mode==="path" ? 4 : 14);
    return { network:type?.network ?? name, mode, width, bridgeSpan:type?.bridgeSpan,
        elevationLimit:type?.elevationLimit,bridgeOnly:type?.bridgeOnly,estimatedWidth:!type && !road && !spec.width,
        forward:type?.lanes ?? road?.forward ?? Number(lanes ?? 1), back:type?.back ?? road?.back ?? 0 };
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
        return {edge:e.edge,reverse,curve:reverse ? e.curve.slice().reverse() : e.curve};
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

// A parallel exit can stay on a curved alignment through the taper. Noodle
// solves the lateral profile in a local frame. Map the endpoint derivatives
// through the reference curve, including its curvature, to avoid chord kinks.
function mapFork(curves, source, start, sign) {
    const project = p => {
        const q = station(source,start+sign*p.x);
        const h = q.bearing+(sign===1 ? 0 : 180);
        const pos = polar(q,h+90,-p.z);
        return { ...pos,y:q.y+p.y,h,scale:1+p.z*q.curvature*sign,grade:q.grade*sign };
    };
    const handle = (q,p,control) => {
        const a = polar(q,q.h,(control.x-p.x)*q.scale);
        return {...polar(a,q.h+90,p.z-control.z),y:q.y+control.y-p.y+(control.x-p.x)*q.grade/100};
    };
    return curves.map(([a,b,c,d]) => {
        const first = project(a), last = project(d);
        return [plain(first), handle(first,a,b), handle(last,d,c), plain(last)];
    });
}

async function arm(spec, origin, type, entry, routes, left) {
    if (origin.bearing==null) throw new Error("Start a ramp on a route or supply the approach bearing.");
    const direction = (spec.side ? spec.side==="right" : !left) ? 1 : -1;
    const offset = direction*((origin.width ?? type.width)/2+type.width/2+(spec.gap ?? 4));
    const source = routes.get(origin.link?.route);
    const follow = spec.follow && source;
    const sign = entry ? -1 : 1;
    const request = { kind:"ramp",points:[follow ? {x:0,z:0,y:0,bearing:90} : entry ? opposite(origin) : origin],
        taper:spec.taper ?? 110, run:spec.run ?? 0, angle:spec.angle ?? 0, turn:(spec.turn ?? 0)*sign,
        mouth:(spec.mouth ?? 0)*direction*sign, offset:offset*sign,
        grade:follow ? 0 : spec.grade ?? origin.grade ?? 0 };
    if (!follow) request.grade*=sign;
    let {curves,solver} = await solve(request);
    if (follow) curves = mapFork(curves,source,origin.link.s,sign);
    return {curves:entry ? flip(curves) : curves,solver};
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

async function routeFor(spec, routes, edgeMap, site, options, junctions) {
    if (spec.kind==="existing") return existing(spec,edgeMap);
    let from = resolve(spec.from,true,routes,edgeMap,site,junctions), to = resolve(spec.to,false,routes,edgeMap,site,junctions);
    const via = (spec.via ?? []).map(p=>resolve(p,true,routes,edgeMap,site));
    const links = {start:from?.link,end:to?.link};
    const type = networkType(spec,site);
    const limit = spec.maxGrade ?? options[type.mode+"Grade"] ?? (type.mode==="rail" ? 1.5 : 6);
    const solvers = [];
    let head = [], tail = [], body = [];
    const first = from, last = to;
    if (spec.kind==="follow") {
        const ref = routes.get(spec.along);
        if (!ref) throw new Error("Choose a route to follow.");
        const start = spec.start ?? "start", finish = spec.until ??
            (spec.length!=null ? station(ref,start).s+spec.length : "end");
        const run = portion(ref,start,finish);
        const offset = ((ref.width+type.width)*.5+(spec.gap ?? 4))*(spec.side==="left" ? -1 : 1);
        const result = await solve({kind:"follow",curves:run,width:type.width,offset});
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
            const result = await arm(spec, spec.entry ? to : from,type,spec.entry,routes,site.leftHandTraffic);
            solvers.push(result.solver);
            if (spec.entry) { tail = result.curves; to = end(measure(tail),false); }
            else { head = result.curves; from = end(measure(head),true); }
        }
        if (from && to) {
            const result = await solve({kind:spec.kind==="loop" ? "loop" : "connect",points:[from,...via,to],
                width:type.width,bend:spec.bend,straight:spec.straight,eased:spec.eased ?? options.eased,
                entry:endpointGrade(from),exit:endpointGrade(to),ease:spec.ease,
                radius:spec.radius,right:spec.side ? spec.side==="right" : undefined,
                over:spec.crossing!=="under",clearance:spec.clearance,limit});
            body = result.curves;
            solvers.push(result.solver);
        }
    }
    const curves = head.concat(body,tail);
    if (!curves.length) throw new Error("Supply the required start and destination.");
    const route = {id:spec.id,...type,limit,links,solvers,quay:spec.quay,...measure(curves)};
    const a = end(route,false), b = end(route,true);
    const specified = spec.grade!=null || spec.rise!=null;
    if (specified || spec.profile==="terrain" || via.some((p,i)=>spec.via[i].y!=null || spec.via[i].offset!=null) ||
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

export async function resolveRoutes(spec,site) {
    const edges = new Map(site.roads.map(e=>[e.edge,e]));
    const junctions = placeJunctions(spec,site,networkType,bearing);
    const pending = new Map(), routes = new Map();
    for (const route of spec.routes) {
        if (pending.has(route.id)) throw new Error("Duplicate route name " + route.id + ".");
        pending.set(route.id,route);
    }
    while (pending.size) {
        const before = pending.size;
        for (const [id,r] of pending) {
            const refs = [r.from?.route,r.to?.route,r.along,...(r.via ?? []).map(p=>p.route)].filter(Boolean);
            if (refs.some(name=>pending.has(name))) continue;
            try { routes.set(id, await routeFor(r,routes,edges,site,spec,junctions)); }
            catch (err) { throw new Error(id + " · " + err.message); }
            pending.delete(id);
        }
        if (pending.size===before) throw new Error("Circular references between " + [...pending.keys()].join(", ") + ". Start with a through route.");
    }
    return routes;
}
