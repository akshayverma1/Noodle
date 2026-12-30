// Keep vision and style interpretation with the client. Metric registration,
// grade sampling and obstacle scoring are deterministic.
import { distance, lerp, round, imageFrame, sample, depth, obstacles, waterSurface } from "./site.mjs";

export function registerTraces(spec) {
    const {project,...scale} = imageFrame(spec.landmarks);
    return {...scale,steps:projectRoutes(spec,p=>({...project(p),offset:p.offset ?? 0}))};
}

export function projectRoutes({traces = []}, project) {
    if (!traces.length) throw new Error("Mark at least one route on the reference.");
    return traces.map(t=>({kind:"draw",network:t.network,points:t.points.map(project)}));
}

// Rank corridors before asking Noodle to fit the final curve. Obstacles are
// oriented footprints expanded by half the road width and the requested margin.
export function corridor(spec, site, width) {
    const { from, to, explore, margin, grade, network, water="avoid", clearance=12 } = spec;
    const length = distance(from, to);
    if (!length) throw new Error("Choose distinct endpoints.");
    const buffer = width / 2 + margin;
    const occupied = obstacles(site,buffer,{roads:false});
    function at(t, offset) {
        return { x: round(lerp(from.x, to.x, t) - offset * (to.z - from.z) / length),
            z: round(lerp(from.z, to.z, t) + offset * (to.x - from.x) / length),
            offset: lerp(from.offset ?? 0, to.offset ?? 0, t) };
    }
    let best;
    const range = explore ? 6 : 0;
    for (let a = -range; a <= range; a++) for (let b = -range; b <= range; b++) {
        const hits = new Set();
        const points = [from, at(.33, explore*a/6), at(.67, explore*b/6), to];
        let cost = Math.abs(a-b) * 4, steepest = 0, last, wet = 0;
        const stations = [];
        for (let i = 1; i < points.length; i++) {
            const u = points[i-1], v = points[i], dist = distance(u, v);
            const count = Math.min(2048, Math.max(1,Math.ceil(dist / Math.max(2, buffer/2))));
            cost += dist;
            for (let k = i === 1 ? 0 : 1; k <= count; k++) {
                const t = k/count;
                const p = { x: lerp(u.x, v.x, t), z: lerp(u.z, v.z, t) };
                p.ground = sample(site,p);
                p.y = p.ground + lerp(u.offset ?? 0,v.offset ?? 0,t);
                p.depth = depth(site,p);
                p.s = last ? last.s+distance(p,last) : 0;
                if (last && p.depth>.1 && p.y>p.ground-6 && p.y<p.ground+p.depth+clearance) wet += p.s-last.s;
                p.bend = (a || b) && k === count;
                stations.push(p);
                last = p;
            }
        }
        let bridge;
        if (wet && water === "bridge") {
            const banks = stations.filter(p=>p.depth>.1);
            const height = Math.max(...banks.map(p=>waterSurface(site,p)))+clearance;
            // Carry one level span past both banks. The native Draw solver
            // supplies the vertical easements between these sparse points.
            const lo = banks[0].s-20, hi = banks.at(-1).s+20;
            let start, end;
            for (const p of stations.slice(1,-1)) {
                if (p.s < lo || p.s > hi) continue;
                start ??= p;
                end = p;
                p.y = Math.max(p.y,height);
            }
            if (start && end) {
                start.bend = end.bend = true;
                bridge = {length:round(end.s-start.s), height:round(height)};
                for (const p of stations) {
                    if (p.s < start.s) p.y = lerp(stations[0].y,start.y,p.s/start.s);
                    if (p.s > end.s) p.y = lerp(end.y,last.y,(p.s-end.s)/(last.s-end.s));
                }
            }
        }
        last = null;
        for (const p of stations) {
            occupied(p,hits);
            if (last && p.s > last.s) {
                const g = 100*Math.abs(p.y-last.y)/(p.s-last.s);
                steepest = Math.max(steepest,g);
                cost += Math.max(0,g-grade)*(p.s-last.s);
            }
            last = p;
        }
        if (water === "avoid") cost += wet*100;
        cost += hits.size * 1e6;
        if (!best || cost < best.cost) {
            const via = stations.slice(1,-1).filter(p=>p.bend).map(p=>({x:round(p.x),z:round(p.z),
                ...bridge ? {y:round(p.y)} : {offset:round(p.y-p.ground)}}));
            best = {cost, proposal:{estimatedGrade:round(steepest), waterMetres:round(wet), bridge,
                conflicts:[...hits], step:{kind:"draw",network,points:[from,...via,to]}}};
        }
    }
    return best.proposal;
}
