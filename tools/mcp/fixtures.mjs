// Regression inputs for the original gallery and stress tests only.
// Production MCP schemas and tools import no interchange recipes.
import { z } from "zod/v4";
import { step as live, point } from "./schema.mjs";
const number=z.number(), network=z.string().min(1), flag=z.boolean().optional();
const consent={allowSideEffects:flag};
const op=(kind,fields)=>z.strictObject({kind:z.literal(kind),...fields});
const horizontal = { center: point, yaw: number.default(0).describe("Degrees from +X toward +Z.") };
const profile = z.enum(["terrain","smooth"]).optional().describe(
    "Follow local ground between picks or ease through just the marked elevations. On an interchange, smooth only grades the ramps and decks.");
const connectWithin = number.positive().optional().describe(
    "Look this many metres around each open end for a facing dead end of the same network. Fit the approach to it. Omit to leave ends free.");
const interchange = { ...consent, ...horizontal, corridors: z.array(z.strictObject({
    network, yaw: number.default(0).describe("Degrees relative to the interchange axis."),
    shift: number.default(0).describe("Lateral displacement in metres, positive toward local +Z."),
    offset: number.describe("Height relative to the terrain, negative for rail or pedestrian tunnels."),
    length: number.positive().optional()
})).optional().describe("Extra through routes to build in the same native preview, e.g. a train line at -27 m.") };
const crossing = { ...interchange, profile, connectWithin, crossAngle: number.gt(0).lt(180).optional().describe(
    "Angle of the other approaches from the main axis toward local +Z. Defaults to 90 degrees.") };
const fourWayFields = { ...crossing, length: number.positive().optional().describe(
    "Overall length in metres. Defaults to 1480. With approach matching the fitter can infer it from the existing roads."),
    highway: network.default("highway-3"), ramp: network.default("highway-1"),
    median: number.positive().default(26), clearance: number.positive().optional()
        .describe("Height above the ground at the first crossing. Defaults to 12 m, or 10 m for an all-elevated stack."),
    tunnelDepth: number.positive().optional().describe(
        "Depth of the lowered ramps. Defaults to one level on a stack or 16.5 m on a turbine. Set to keep the depth fixed.") };
const interchanges = [
    op("charlotte", { ...interchange, scale: number.positive().default(1).describe(
        "Scale the Charlotte reference turbine. Its tight overlaps normally need Anarchy."), deck: number.default(11),
        length: number.positive().optional().describe(
            "Total length across the interchange. Omit to let the fitter shorten steep approaches without shrinking the ramps.") }),
    op("turbine", fourWayFields),
    op("stack", { ...fourWayFields, tunnel: z.boolean().default(true) }),
    op("diamond", { ...crossing, length: number.positive().default(900),
        highway: network.default("highway-3"), street: network, deck: number.default(12),
        streetLength: number.positive().optional().describe("Total cross-street length. Omit to allow shorter ends around obstacles."),
        median: number.positive().default(22), span: number.positive().default(180) })
];

export const step = z.union([live,...interchanges]);
// Keep vision and style interpretation with the client. Metric registration,
// lane orientation, symmetry, grade sampling and obstacle scoring are deterministic.
import { distance, lerp, round, frame, imageFrame, sample, depth, obstacles, waterSurface } from "./site.mjs";

export function registerTraces(spec) {
    const {project,...scale} = imageFrame(spec.landmarks);
    return {...scale,steps:projectRoutes(spec,p=>({...project(p),offset:p.offset ?? 0}))};
}

const heading = (p,q) => Math.atan2(q.z-p.z,q.x-p.x)*180/Math.PI;
const middle = (a,b) => ({x:(a.x+b.x)/2,z:(a.z+b.z)/2});
export function projectRoutes({traces = [], axes = []}, project) {
    const steps = axes.map(({from,to,across,...layout})=>{
        const p = project(from), q = project(to);
        const length = round(distance(p,q));
        if (!length) throw new Error("Mark both ends of the interchange axis.");
        const center = middle(p,q);
        const result = {...layout,length,center,yaw:round(heading(p,q))};
        if (across) {
            const arm = project(across);
            const angle = round((heading(center,arm)-result.yaw+360)%180);
            if (!distance(center,arm) || !angle || angle===180)
                throw new Error("Mark the other road away from the main axis.");
            result.crossAngle = angle;
        }
        return result;
    });
    for (const t of traces) steps.push({kind:"draw",network:t.network,points:t.points.map(project)});
    if (!steps.length) throw new Error("Mark an interchange axis or trace a route.");
    return steps;
}

// Rotate the second axis while preserving each station's radius. A shear
// would squeeze the median and narrow the forks on acute approaches.
function interchangeFrame(spec) {
    const point = frame(spec);
    if (!spec.crossAngle || spec.crossAngle===90) return point;
    const angle = (spec.crossAngle-90)*Math.PI/180;
    return (x,z,y=0) => {
        const radius2 = x*x+z*z;
        let weight = radius2 ? z*z/radius2 : 0;
        if (spec.kind==="diamond") {
            // Keep the two short street junctions square at the bridge.
            const t = Math.max(0,Math.min(1,(Math.sqrt(radius2)/spec.length-.08)/.23));
            weight = lerp(.5,weight,t*t*(3-2*t));
        }
        const c = Math.cos(angle*weight), s = Math.sin(angle*weight);
        return point(c*x-s*z,s*x+c*z,y);
    };
}

// Stack and turbine share the approaches, eight forks, eight merges and
// four outside turns. Their through roads and inside turns differ in level.
function fourWay(spec, leftHandTraffic) {
    const { highway, ramp, median, tunnel = true, clearance = tunnel ? 12 : 10, allowSideEffects } = spec;
    const turbine = spec.kind === "turbine";
    const point = interchangeFrame(spec);
    const h = fullLength(spec) / 2, m = median / 2, side = leftHandTraffic ? -1 : 1;
    const routes = [];
    const dirs = [[1,0],[0,-side],[-1,0],[0,side]];
    function at(i, along, across = m, height = 0) {
        const [x,z] = dirs[i%4];
        return point(along*x + side*across*z, along*z - side*across*x, height);
    }
    const add = (network, ...points) => routes.push({network,points});
    for (let i = 0; i < 4; i++) {
        const outer = h * .82, inner = h * (tunnel ? .57 : .645);
        const deck = i%2 ? clearance : 0;
        const depth = spec.tunnelDepth ?? (turbine ? 16.5 : clearance);
        const exit = at(i,-outer), split = at(i,-inner);
        const merge = at(i,inner), entry = at(i,outer);
        add(highway,at(i,-h),exit);
        add(highway,exit,split);
        if (turbine) {
            // Carry both axes over the turning ramps. Keep their piers
            // outside the four crossings and lift one more deck at centre.
            const crossing = 184*h/740, span = m+9, pier = m+15;
            const top = clearance + (i%2 ? 9.5 : 0);
            const approach = sign => [at(i,sign*(crossing+span),m,clearance),
                at(i,sign*(crossing-span),m,clearance),at(i,sign*pier,m,top)];
            add(highway,split,...approach(-1),...approach(1).reverse(),merge);
        } else add(highway,split,at(i,-38,m,deck),at(i,38,m,deck),merge);
        add(highway,merge,entry);
        add(highway,entry,at(i,h));
        add(ramp,exit,at(i,-h*.50,h*.13),at(i,-h*.27,h*.27),
            at(i+1,h*.50,h*.13),at(i+1,outer));
        if (turbine) {
            // The same curve rotates around all four quadrants. Each ramp
            // passes over its neighbours on entry and below them on exit.
            // Hold the tunnel past the last diagonal crossing before rising.
            const arc = (x,z,d = 0) => at(i,x*h/740,z*h/740,-d*depth);
            add(ramp,split,arc(-310,45),arc(-210,100),arc(-118,153),arc(-25,184),
                arc(25,184,.1),arc(77.8,109.8,.5),arc(144,25,.9),arc(144,-25,1),
                arc(118,-118,.91),arc(95,-210,.67),arc(45,-310,.28),at(i+3,inner));
            continue;
        }
        // On the highest deck the game can split a diagonal span and
        // put a pier through the flyover below. Give it explicit supports
        // either side of both crossings and begin the climb farther out.
        const pier = m + 17;
        const high = !tunnel && i%2;
        const fly = i%2 ? (tunnel ? -depth : 3*clearance) : 2*clearance;
        const a = m + 13, b = a + 16;
        const spans = high ? [[-2*a-b,a],[-b,-a],[-a,-b],[a,-2*a-b]] :
            [[-3*pier,pier],[-pier,-pier],[pier,-3*pier]];
        const first = h * (tunnel ? .43 : .478), second = h * (tunnel ? .25 : .27);
        const low = fly * (high ? .26 : .31), mid = fly * (high ? .72 : .73);
        add(ramp,split,at(i,-first,m+32,low),at(i,-second,pier*2.2,mid),
            ...spans.map(([x,z])=>at(i,x,z,fly)),
            at(i+3,second,pier*2.2,mid),at(i+3,first,m+32,low),at(i+3,inner));
    }
    return { kind:"bundle", routes, allowSideEffects };
}

export function diamond(spec, leftHandTraffic) {
    const { highway, street, length, median, span, deck, allowSideEffects } = spec;
    const point = interchangeFrame(spec);
    const routes = [];
    const route = (network, ...points) => routes.push({ network, points });
    const d = length / 2, exit = .8 * d, crossing = span / 2;
    for (const dir of [-1, 1]) {
        const z = dir * (leftHandTraffic ? 1 : -1);
        const line = x => point(dir * x, z * median / 2);
        const start = line(-exit), end = line(exit);
        const junction = point(0, z * crossing);
        route(highway, line(-d), start);
        route(highway, start, point(-dir * 42, z * median / 2, deck),
            point(dir * 42, z * median / 2, deck), end);
        route(highway, end, line(d));
        // The bend on the acute side needs room to clear the mainline
        // before it turns back towards the street.
        const spread = .53 + Math.abs((spec.crossAngle ?? 90)-90)*.65/90;
        const ramp = sign => point(sign * dir * exit * .54, z * (median * .25 + crossing * spread));
        route("highway-1", start, ramp(-1), junction);
        route("highway-1", junction, ramp(1), end);
    }
    const reach = (spec.streetLength ?? Math.max(length,span*2))/2;
    if (reach <= crossing) throw new Error("The cross street needs to extend past both ramp junctions.");
    const stations = [-reach, -crossing, crossing, reach];
    for (let i = 1; i < stations.length; i++) route(street, point(0, stations[i-1]), point(0, stations[i]));
    return { kind: "bundle", routes, allowSideEffects };
}

// The calibrated turbine is 1,748 m end to end before scaling.
const fullLength = layout => layout.length ?? (layout.kind==="charlotte" ? 1748*layout.scale : 1480);

export function compileLayout(layout,left) {
    const result = layout.kind === "stack" || layout.kind === "turbine" ? fourWay(layout,left) :
        layout.kind === "diamond" ? diamond(layout,left) :
        layout.kind === "charlotte" ? {...layout,routes:[]} : layout;
    if (layout.connectWithin) result.connectWithin = layout.connectWithin;
    if (layout.profile==="smooth" && result.kind==="bundle")
        for (const r of result.routes) if (r.points.some(p=>p.offset)) r.profile = "smooth";
    for (const {network,yaw,offset,shift,length} of layout.corridors ?? []) {
        const at = frame({center:layout.center,yaw:layout.yaw+yaw});
        const h = (length ?? fullLength(layout))/2;
        result.routes.push({network,points:[at(-h,shift,offset),at(h,shift,offset)]});
    }
    return result;
}

// Keep the shared junctions on the game terrain in both profiles. At a
// rolling site offer a smoother fallback. On flat ground keep the stock fit.
export function* placements(ranked) {
    // Loose approaches look occupied to the footprint sampler. Try the
    // requested alignment before exploring clear land farther from them.
    const initial = ranked.find(c=>c.step.connectWithin && !c.survey.shift && !c.survey.rotation);
    const preferred = ranked.filter(c=>c.survey.alignedToRoads || c===initial);
    const choices = [...preferred,...ranked.filter(c=>!preferred.includes(c))];
    for (const candidate of choices.slice(0,4)) {
        const {step,survey} = candidate;
        yield candidate;
        if (step.profile || step.kind==="charlotte" || survey.steepestTerrain<.5) continue;
        yield {...candidate,step:{...step,profile:"smooth"}};
        // A support can extend into the roof of the tunnel on sloping land.
        // Only offer extra cover after the normal-depth profile, and never
        // override a depth supplied by the designer.
        if ((step.kind==="turbine" || step.tunnel) && step.tunnelDepth==null) {
            const depth = step.kind==="turbine" ? 16.5 : step.clearance ?? 12;
            yield {...candidate,step:{...step,profile:"smooth",tunnelDepth:depth+1}};
        }
    }
}

export function footprintRadius(layout) {
    const half = fullLength(layout)/2;
    let extent = Math.max(half,layout.span ?? 0,(layout.median ?? 0)/2,(layout.streetLength ?? 0)/2);
    for (const r of layout.corridors ?? []) extent = Math.max(extent,Math.hypot(r.length ? r.length/2 : half,r.shift));
    return extent+25;
}

// A pair of loose carriageways describes an arm. Average both sides so
// different gaps at the ends don't bias the measured direction. The final
// decision to join each end still belongs to Draw and the game's preview.
function measureApproaches({layout,explore,rotate},site) {
    if (!layout.connectWithin || !rotate || !["stack","turbine"].includes(layout.kind)) return;
    const degree = new Map();
    for (const road of site.roads) for (const node of [road.start,road.end])
        degree.set(node, (degree.get(node) ?? 0)+1);
    const arms = Array.from({length:4},()=>[null,null]);
    const {center,yaw,highway} = layout;
    const length = fullLength(layout);
    const lanes = /^highway-([1-5])$/.exec(highway);
    for (const r of site.roads) {
        if (r.forward && r.back) continue;
        if (r.network!==highway && !(lanes && /highway/i.test(r.network) && r.forward+r.back===Number(lanes[1]))) continue;
        for (const start of [true,false]) {
            if (degree.get(start?r.start:r.end)!==1) continue;
            const p = r.curve[start?0:3], behind = r.curve[start?1:2];
            const gap = Math.abs(distance(center,p)-length/2);
            if (gap>layout.connectWithin+explore || distance(center,behind)<=distance(center,p)) continue;
            const turn = (heading(center,p)-yaw)/90;
            const arm = arms[(Math.round(turn)%4+4)%4];
            const direction = (start?r.back:r.forward) ? 0 : 1;
            const score = gap+90*Math.abs(turn-Math.round(turn));
            if (!arm[direction] || score<arm[direction].score) arm[direction] = {p,score};
        }
    }
    if (arms.flat().some(v=>!v)) return;
    const [east,north,west,south] = arms.map(([a,b])=>middle(a.p,b.p));
    const rotation = (from,to,base) => {
        const diff = heading(from,to)-base;
        return Math.max(-rotate,Math.min(rotate,diff-360*Math.round(diff/360)));
    };
    const main = rotation(west,east,yaw);
    const other = rotation(south,north,yaw+90);
    const crossAngle = layout.crossAngle ?? round(90+other-main);
    // Roads on opposite sides may end at different distances. Intersect
    // the two measured centrelines so a longer stub cannot drag the centre.
    const cross = p => (p.x-south.x)*(north.z-south.z)-(p.z-south.z)*(north.x-south.x);
    const t = cross(west)/(cross(west)-cross(east));
    if (!(t>0 && t<1)) return;
    const target = {x:lerp(west.x,east.x,t),z:lerp(west.z,east.z,t)};
    const amount = Math.min(1,explore/(distance(center,target)||1));
    const at = {x:round(lerp(center.x,target.x,amount)),z:round(lerp(center.z,target.z,amount))};
    if (crossAngle<=0 || crossAngle>=180) return;
    const match = {...layout,center:at,yaw:round(yaw+main),crossAngle};
    // Minimise the worst longitudinal miss while retaining the stock
    // ramp proportions whenever all eight ends are already within reach.
    const radii = arms.flat().map(({p})=>distance(at,p));
    if (!layout.length && radii.some(r=>Math.abs(r-length/2)>layout.connectWithin))
        match.length = round(Math.min(...radii)+Math.max(...radii));
    if (main || other || distance(center,at) || match.length!==layout.length) return match;
}

// Rank placements without touching the city. Template corridors are a first
// estimate only. The game still has the final say on piers, turns and costs.
export function rankSites(spec,site) {
    const occupied = obstacles(site,16);
    const ranked = rankFootprint(spec,site,occupied);
    const {layout} = spec;
    // Where free ends hit a slope or an obstacle, try shorter approaches.
    // Keep the ramps, junctions and explicitly requested spans intact.
    const {conflicts,steepestTerrain} = ranked[0].survey;
    let shorter;
    if (layout.kind==="charlotte" && !layout.length && (steepestTerrain>10 || conflicts.length))
        shorter = {...layout,length:1480*layout.scale};
    if (layout.kind==="diamond" && !layout.streetLength && conflicts.length) {
        const streetLength = layout.span+160;
        if (streetLength < Math.max(layout.length,2*layout.span)) shorter = {...layout,streetLength};
    }
    if (shorter) {
        for (const s of rankFootprint({...spec,layout:shorter},site,occupied)) ranked.push({...s,score:s.score+30});
        ranked.sort((a,b)=>a.score-b.score);
    }
    const measured = measureApproaches(spec,site);
    if (measured) {
        const [match] = rankFootprint({layout:measured,explore:0,rotate:0},site,occupied);
        Object.assign(match.survey,{alignedToRoads:true,shift:round(distance(layout.center,match.step.center)),
            rotation:round(measured.yaw-layout.yaw)});
        ranked.unshift(match);
    }
    return ranked;
}

function rankFootprint({layout,explore,rotate},site,occupied) {
    const placements = [];
    const directions = rotate ? [0,rotate/2,-rotate/2,rotate,-rotate] : [0];
    for (const angle of directions) {
        const base = {...layout,center:{x:0,z:0},yaw:layout.yaw+angle};
        const at = frame(base);
        // The Charlotte variant is fitted by C# from the reference, so approximate its
        // envelope with the two axes and concentric bands around the ramps.
        const routes = compileLayout(base,site.leftHandTraffic).routes;
        if (base.kind === "charlotte") for (const dx of [.694,-.807]) {
            const a = Math.atan(dx)*(site.leftHandTraffic ? -1 : 1);
            const reach = fullLength(base)/2;
            routes.push({points:[-reach,reach].map(r=>at(r*Math.sin(a),-r*Math.cos(a)))});
        }
        if (base.kind === "charlotte") for (let r=40;r<=400;r+=40)
            routes.push({points:Array.from({length:41},(_,i)=>at(Math.cos(i*Math.PI/20)*r*base.scale,
                Math.sin(i*Math.PI/20)*r*base.scale))});
        const samples = [];
        for (const {points} of routes) for (let j=1;j<points.length;j++) {
            const a = points[j-1], b = points[j];
            const count = Math.max(1,Math.min(256,Math.ceil(distance(a,b)/18)));
            for (let i=0;i<=count;i++) {
                const t = i/count;
                samples.push({x:lerp(a.x,b.x,t),z:lerp(a.z,b.z,t),offset:lerp(a.offset,b.offset,t),first:i===0});
            }
        }
        const n = explore ? 3 : 0;
        for (let i=-n;i<=n;i++) for (let j=-n;j<=n;j++) {
            const shift = Math.hypot(i,j)*explore/3;
            if (shift > explore) continue;
            const center = {x:round(layout.center.x+i*explore/3),z:round(layout.center.z+j*explore/3)};
            const hits = new Set();
            let min = Infinity, max = -Infinity, wet = 0, steep = 0, total = 0, last;
            for (const q of samples) {
                const p = {x:center.x+q.x,z:center.z+q.z};
                const h = sample(site,p);
                p.y = h+q.offset;
                occupied(p,hits);
                min = Math.min(min,h);
                max = Math.max(max,h);
                const d = depth(site,p);
                if (d>.1 && q.offset>-8 && q.offset<d+6) wet++;
                if (!q.first) {
                    const grade = Math.abs(h-last.h)*100/Math.max(1,distance(p,last));
                    steep = Math.max(steep,grade);
                    total += Math.max(0,grade-3);
                }
                last = {...p,h};
            }
            const score = hits.size*1e5 + wet*50 + steep*4 + total/samples.length*20 +
                max-min + shift/30 + Math.abs(angle)/4;
            placements.push({score,step:{...base,center},survey:{shift:round(shift),rotation:angle,
                relief:round(max-min),steepestTerrain:round(steep),wetSamples:wet,conflicts:[...hits]}});
        }
    }
    return placements.sort((a,b)=>a.score-b.score);
}
