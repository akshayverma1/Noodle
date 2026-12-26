// Read the road curves exported by RouteArchive.Write, without loading a city.
// These checks apply to the straight stock highways in EditorSmoke.EditorRoads.
// In this test area traffic flows along +X and the driver's right is -Z.
import { readFileSync } from "node:fs";
import assert from "node:assert/strict";

function readRoutes(path) {
    const b = readFileSync(path);
    let p = 0;
    function int() { const n = b.readInt32LE(p); p += 4; return n; }
    function point() {
        const x = b.readFloatLE(p), y = b.readFloatLE(p+4), z = b.readFloatLE(p + 8);
        p += 12;
        assert.ok([x, y, z].every(Number.isFinite), "Non-finite curve coordinate");
        return { x, y, z };
    }
    const version = int();
    assert.ok(version === 1 || version === 2, "Unexpected TestCity.routes version");
    const count = int();
    assert.ok(count > 0 && count <= 192);
    const routes = [];
    function label() {
        // BinaryWriter's short ASCII labels have a one-byte length.
        const bytes = b.readUInt8(p++);
        assert.ok(bytes < 128);
        const value = b.toString("utf8", p, p + bytes);
        p += bytes;
        return value;
    }
    for (let i = 0; i < count; i++) {
        const pair = label(), scenario = version > 1 ? label() : "";
        const twoWay = int(), n = int();
        assert.ok(twoWay >= 0 && twoWay <= 3, "Unknown route direction");
        assert.ok(n >= 2 && n <= 192);
        const roads = Array.from({ length: n }, () => [point(), point(), point(), point()]);
        routes.push({ pair, roads, twoWay, scenario });
    }
    assert.equal(p, b.length);
    return routes;
}

// Same tolerance as the native alignment check, including rounding at
// large map coordinates. Keep the measured errors in the report.
const tolerance = .015;
const saved = readRoutes(process.argv[2]);
const routes = saved.filter(r => !r.twoWay);
const anchor = routes.find(r => r.pair === "A5->B1")?.roads[0][0];
assert.ok(anchor, "Expected a combined batch with the five-lane split");
// The test area moves to a suitable flat spot on each run. Find the
// original axes from the known layout, independently of the new road ends.
const site = (x, z) => ({ x: anchor.x + 200 + x, z: anchor.z - 228 + z });
function find(x, z, pair) {
    const start = site(x, z);
    const hits = routes.filter(r => r.pair === pair &&
        Math.hypot(r.roads[0][0].x - start.x, r.roads[0][0].z - start.z) < tolerance);
    assert.equal(hits.length, 1, "Missing or duplicate " + pair + " at " + x + ", " + z);
    return hits[0].roads;
}

let maxDrift = 0, count = 0, total = 0;
function check(name, x, z, join, end, before, after, right, firstThrough, branch, gap) {
    const through = find(x, z, firstThrough).slice(1);
    const axis = site(join, z);
    const side = right ? 1 : -1;
    // The unchanged edge is opposite the ramp. All widths are stock
    // highway widths on this map, supplied independently of the solver.
    const edge = axis.z + side * before / 2;
    let drift = 0, next = axis.x;
    for (const cubic of through) {
        assert.ok(Math.abs(cubic[0].x - next) < tolerance, name + " discontinuity");
        // The convex hull of the controls bounds the cubic, including
        // points between nodes where the edge might bow out.
        const lateral = Math.max(...cubic.map(q => Math.abs(q.z + side * after / 2 - edge)));
        // The tangent is a positive combination of control differences.
        // Bound the shift of the edge if its normal is slightly off axis.
        let maxSlope = 0;
        for (let i = 1; i < cubic.length; ++i) {
            const dx = cubic[i].x - cubic[i - 1].x;
            assert.ok(dx > 0, name + " turned back");
            maxSlope = Math.max(maxSlope, Math.abs((cubic[i].z - cubic[i - 1].z) / dx));
        }
        drift = Math.max(drift, lateral + after / 2 * (1 - 1 / Math.hypot(1, maxSlope)));
        next = cubic[3].x;
    }
    assert.ok(Math.abs(next - site(end, z).x) < tolerance, name + " far end shifted");
    assert.ok(drift < tolerance, name + " retained edge drift " + drift + " m");
    const merge = after > before;
    const contact = merge ? branch.at(-2)[3] : branch[1][0];
    // Each side has a 2 m shoulder. The ramp occupies the exiting lanes
    // on the old road, or the new outer lanes on the shifted receiving road.
    const branchWidth = Math.abs(before - after) + 4;
    const shift = merge ? (after - before) / 2 : 0;
    const expected = axis.z - side * (shift + ((merge ? after : before) - branchWidth) / 2);
    const miss = Math.hypot(contact.x - axis.x, contact.z - expected);
    assert.ok(miss < tolerance, name + " ramp centre missed by " + miss + " m");
    if (gap !== undefined) {
        const straight = branch.at(-1);
        const measured = side * (through.at(-1)[3].z - straight[3].z) - (after + branchWidth) / 2;
        // Interior test retries at 6 m only when Cities II rejects 0 m.
        assert.ok(gap.some(value => Math.abs(value - measured) < tolerance), name + " gap " + measured);
        // The zero-gap trial keeps the first accepted taper. A standard
        // split or the nonzero fallback always has the original 72 m taper.
        const tapers = gap.includes(0) && Math.abs(measured) < tolerance ? [72, 32, 20] : [72];
        assert.ok(Math.abs(straight[3].x - straight[0].x - 76) < tolerance &&
            tapers.some(m => Math.abs(straight[0].x - axis.x - m) < tolerance) &&
            straight.every(q => Math.abs(q.z - straight[3].z) < tolerance), name + " curved or shortened tail");
    }
    maxDrift = Math.max(maxDrift, drift);
    total += end - join;
    count++;
    console.log(`PASS ${name}, ${end - join} m through, edge bound ${(1000 * drift).toFixed(4)} mm, ramp centre error ${(1000 * miss).toFixed(4)} mm`);
}

check("Right split 5 to 4", -200, 228, -70, 78, 24, 20, true, "A1->B1", find(-200, 228, "A5->B1"), [6.25]);
check("Left split 5 to 3", -200, 130, -70, 78, 24, 16, false, "A3->B1", find(-200, 130, "A1->B1"), [6.25]);
check("Interior split 5 to 4", -110, 65, -70, 90, 24, 20, false, "A2->B1", find(-110, 65, "A1->B1"), [0, 6]);
const one = find(-200, -70, "A1->B4");
check("Left exit 3 to 2", -200, -70, -100, -15, 16, 12, false, "A2->B1", one);
check("Right merge 3 to 4", 15, -10, 100, 200, 16, 20, true, "A1->B1", one);
check("Left merge 3 to 4", 10, -153, 100, 198, 16, 20, false, "A1->B2", find(-200, -106, "A1->B1"));
const two = find(-200, -650, "A1->B4");
assert.deepEqual(two, find(-200, -650, "A2->B5"));
check("Left exit 4 to 2", -200, -650, -100, -15, 20, 12, false, "A3->B1", two);
check("Right merge 3 to 5", 15, -576, 100, 200, 16, 24, true, "A1->B1", two);

// Earlier archives used 12 m. Keep replaying them against their own
// intended separation rather than inferring it from the measured curve.
// The 0.8 approach leaves room for a 6% descent at 8.75 m clearance.
const straightSpan = process.argv.includes("--spirals") ? 306 : 216;
const clearance = Number(process.argv.find(a => a.startsWith("--clearance="))?.slice(12) ?? 12);
// The 0.6–0.8 captures predate per-end angles. Only replay those
// captures with their original 2° upper bound. New checks assert the
// actual target at both mouths, including a lower bound on shared forks.
const anarchy = process.argv.includes("--anarchy");
const legacyForks = process.argv.includes("--legacy-forks");
function checkFork(measured, expected, name) {
    const ok = legacyForks ? measured < (anarchy ? 2.02 : 6.02) : Math.abs(measured - expected) < .02;
    assert.ok(ok, name + " measured " + measured.toFixed(4) + "°, expected " +
        (legacyForks ? "the recorded fork limit" : expected + "°"));
}
assert.ok(Number.isFinite(clearance) && clearance > 0, "Invalid crossing clearance");
function verifyLoops() {
    const loops = routes.filter(r => r.scenario === "slide" || !r.scenario && r.roads.length > 16);
    const sliding = loops.some(r => r.scenario === "slide") ? 1 : 0;
    const isTangent = roads => Math.hypot(roads[0][3].x - roads[0][0].x,
        roads[0][3].z - roads[0][0].z + 54) < tolerance;
    const designs = process.argv.includes("--designs") || loops.some(r => isTangent(r.roads));
    assert.equal(loops.length, designs ? 4 + sliding : 3, "Missing a practice loop");
    const kinds = new Set();
    for (const { roads, pair, scenario } of loops) {
        // Reconstruct the saved splines in 3D, independently of the game solver.
        // Only the connector itself counts. Its approaches cannot supply a crossing.
        const points = [], steps = 32;
        for (const c of roads.slice(1, -1)) {
            for (let j = 0; j < steps; ++j) {
                const t = j / steps, u = 1 - t;
                const coordinate = k => u**3*c[0][k] + 3*t*u*u*c[1][k] + 3*t*t*u*c[2][k] + t**3*c[3][k];
                points.push({ x: coordinate("x"), y: coordinate("y"), z: coordinate("z") });
            }
        }
        points.push(roads.at(-2)[3]);
        const hits = [];
        for (let i = 1; i < points.length; ++i) {
            const a = points[i - 1], b = points[i], dx = b.x - a.x, dz = b.z - a.z;
            for (let j = i + 2; j < points.length; ++j) {
                const c = points[j - 1], d = points[j], ex = d.x - c.x, ez = d.z - c.z;
                const det = dx * ez - dz * ex;
                if (Math.abs(det) < 1e-10) continue;
                const t = ((c.x - a.x) * ez - (c.z - a.z) * ex) / det;
                const u = ((c.x - a.x) * dz - (c.z - a.z) * dx) / det;
                if (t < 0 || t >= 1 || u < 0 || u >= 1) continue;
                hits.push(c.y + u * (d.y - c.y) - a.y - t * (b.y - a.y));
            }
        }
        const kind = scenario === "slide" ? "Slide" : isTangent(roads) ? "Straight entry" : !pair ? "Large loop" : roads.at(-1)[3].x < roads.at(-1)[0].x ? "Loop over" : "Loop under";
        assert.equal(hits.length, 1, kind + " must cross itself once");
        assert.ok(Math.abs(hits[0] - (kind === "Loop under" ? -clearance : clearance)) < tolerance, kind + " level order or gap");
        if (kind === "Straight entry") {
            // Both approaches must remain tangent all the way to the crossing.
            const inX = roads[0][0].x, outZ = roads.at(-1)[3].z;
            assert.ok(Math.hypot(roads.at(-1)[3].x - inX - straightSpan, outZ - roads[0][0].z + 150) < tolerance,
                "A loop approach moved");
            const entry = points.findIndex(q => q.z < outZ - tolerance);
            const exit = points.findLastIndex(q => q.x < inX - tolerance);
            assert.ok(entry > 1 && exit > entry && exit < points.length - 2, "Incomplete straight approaches");
            assert.ok(points.slice(0, entry).every(q => Math.abs(q.x - inX) < tolerance) &&
                      points.slice(exit + 1).every(q => Math.abs(q.z - outZ) < tolerance),
                      "Loop steers before the crossing");
        }
        kinds.add(kind);
        console.log("PASS " + kind + ", one self-crossing, return height relative to entry " + hits[0].toFixed(4) + " m");
    }
    assert.equal(kinds.size, designs ? 4 + sliding : 3);
}

function verifyTapers() {
    // Use the original road axes, never the logical intersection centre.
    function mouths(name, chain, exit, entry) {
        const start = chain[0][3], end = chain.at(-1)[0];
        const a = chain[1][0], b = chain.at(-2)[3];
        const miss = Math.max(Math.hypot(a.x - start.x, a.z - start.z - exit, a.y - start.y),
            Math.hypot(b.x - end.x, b.z - end.z - entry, b.y - end.y));
        assert.ok(miss < tolerance, name + " missed a lane by " + miss + " m");
        console.log("PASS " + name + ", maximum ramp centre error " + (miss * 1000).toFixed(4) + " mm");
    }
    for (const right of [false, true]) {
        const exits = routes.filter(r => r.pair === (right ? "A3->B1" : "A1->B3") &&
            Math.abs(r.roads[0][3].x - r.roads[0][0].x - 99) < tolerance &&
            Math.abs(r.roads.at(-1)[0].z - r.roads[0][3].z - (right ? -65 : 64)) < tolerance);
        assert.equal(exits.length, 1, "Missing existing lane change");
        mouths(right ? "Right exit to left gain" : "Left exit to right gain", exits[0].roads,
            right ? -4 : 4, right ? 4 : -4);
    }
    mouths("Existing end to free road", find(-200, -405, "A1->B1"), 4, 0);
    mouths("Free road to existing start", find(-610, -116, "A1->B3"), 0, -4);
    const both = find(-610, 108, "A1->B3");
    assert.deepEqual(both, find(-610, 108, "A2->B4"));
    mouths("Two existing lanes", both, 4, -4);
    const mixed = find(-610, -330, "A1->B3");
    mouths("Existing end to new start", mixed, 6, -4);
    check("Right merge 2 to 3", -405, -255, -315, -215, 12, 16, true, "A1->B1", mixed);
}


// A valid route can still make a visible half-lane jog. For each pair of
// existing roads locate the retained section via the *wide* road and the
// independently recorded through movement, then measure the original edge.
function alignedTapers() {
    let tested = 0, mm = 0;
    function retained(name, link, exit, right, lost, held = false) {
        const wide = exit ? link[0] : link.at(-1);
        const matches = routes.filter(r => r.roads.length === (held ? 3 : 2) &&
            JSON.stringify(exit ? r.roads[0] : r.roads[1]) === JSON.stringify(wide));
        assert.ok(matches.length >= 2, name + " has no recorded through lanes");
        const narrow = matches[0].roads[exit ? 1 : 0];
        const expected = (exit ? wide[3] : wide[0]).z + (right ? 1 : -1) * lost * 2;
        // The 0.6–0.8 recordings bent back to the shared node at the far end.
        const error = Math.max(...narrow.map((p, i) =>
            Math.abs(p.z - (legacyForks && held && i > 1 ? wide[3].z : expected))));
        assert.ok(error < tolerance, name + " has an edge jog of " + error + " m");
        for (const m of matches) assert.deepEqual(m.roads[exit ? 1 : 0], narrow);
        if (held) {
            const next = matches[0].roads[2];
            // The node joins two mouths offset by half a lane. Neither
            // section should curve to meet the other's centreline.
            assert.ok(Math.abs(next[0].x - narrow[3].x) < tolerance &&
                Math.abs(next[0].y - narrow[3].y) < tolerance);
            assert.ok(next.every(p => Math.abs(p.z - wide[3].z) < tolerance));
        }
        mm = Math.max(mm, error * 1000);
        tested++;
    }
    for (const right of [false, true]) {
        const link = routes.find(r => r.pair === (right ? "A3->B1" : "A1->B3") &&
            Math.abs(r.roads[0][3].x - r.roads[0][0].x - 99) < tolerance &&
            Math.abs(r.roads.at(-1)[0].z - r.roads[0][3].z - (right ? -65 : 64)) < tolerance).roads;
        retained("Existing exit", link, true, right, 1);
        retained("Existing merge", link, false, !right, 1);
    }
    retained("Lane ends", find(-200, -405, "A1->B1"), true, false, 1);
    retained("Lane begins", find(-610, -116, "A1->B3"), false, true, 1);
    const two = find(-610, 108, "A1->B3");
    retained("Two-lane exit", two, true, false, 2);
    retained("Two-lane merge", two, false, true, 2);
    retained("Existing exit to new lane", find(-610, -330, "A1->B3"), true, false, 1);
    retained("Connected exit", find(-600, -205, "A1->B1"), true, false, 1, true);
    console.log("PASS " + tested + " retained roads at existing lane changes, maximum control point drift " +
        mm.toFixed(4) + " mm, including the section beside a shared node");
}


// Evidence is the actual edge geometry of the saved road, independent of the
// core solver. Closest approach to a design point may fall inside an edge.
// The 0.5 archive uses the original Draw site. New batches move all five
// drawings 180 m west so the large loop has clear ground underneath.
const drawShift = routes.some(r => !r.pair &&
    Math.hypot(r.roads[0][0].x - site(-395, 310).x, r.roads[0][0].z - site(-395, 310).z) < tolerance) ? -180 : 0;
const drawn = (x, z, pair) => find(x + drawShift, z, pair);
function verifyDraw() {
    let worst = 0;
    function waypoints(roads, points) {
        const samples = [];
        for (const [i,c] of roads.entries()) {
            if (i) assert.deepEqual(roads[i - 1][3], c[0], "Draw road is disconnected");
            for (let j = 0; j < 256; j++) {
                const t = j/256, u = 1-t;
                const coord = k => u**3*c[0][k] + 3*u*u*t*c[1][k] + 3*u*t*t*c[2][k] + t**3*c[3][k];
                samples.push({ x: coord("x"), z: coord("z") });
            }
        }
        samples.push(roads.at(-1)[3]);
        let last = -1;
        for (const [x,z] of points) {
            const target = site(x + drawShift,z);
            let d = Infinity, index = -1;
            for (let k = 1; k < samples.length; k++) {
                const a = samples[k-1], b = samples[k];
                const dx = b.x-a.x, dz = b.z-a.z;
                const t = Math.max(0, Math.min(1, ((target.x-a.x)*dx + (target.z-a.z)*dz) / (dx*dx + dz*dz)));
                const miss = Math.hypot(a.x + t*dx - target.x, a.z + t*dz - target.z);
                if (miss < d) { d = miss; index = k-1+t; }
            }
            assert.ok(d < .08 && index > last, "Missed or out-of-order Draw point " + [x,z] + " by " + d + " m");
            worst = Math.max(worst, d);
            last = index;
        }
    }
    const free = drawn(-215, 310, "");
    waypoints(free, [[-215,310], [-105,345], [15,338], [130,295]]);
    assert.ok(Math.abs(free.at(-1)[3].y - free[0][0].y - 1.2) < tolerance, "Draw rise changed");
    const snapped = drawn(-278,416,"A1->B1");
    assert.deepEqual(snapped, drawn(-278,416,"A2->B2"));
    waypoints(snapped, [[-278,416], [-195,416], [-95,426], [0,460], [100,470], [189,470]]);
    const reverse = drawn(-106,532,"");
    assert.equal(reverse.length, 3);
    waypoints(reverse, [[-106,532], [-360,532]]);
    for (const c of reverse) for (let i = 1; i < 4; ++i)
        assert.ok(c[i].x < c[i-1].x && Math.abs(c[i].z - reverse[0][0].z) < tolerance);
    const both = saved.filter(r => r.twoWay === 3);
    assert.equal(both.length, 2, "Missing a direction of the two-way road");
    assert.deepEqual(both[0].roads, both[1].roads.slice().reverse());
    waypoints(both[0].roads, [[-53,550], [65,524], [190,522]]);
    waypoints(drawn(-235,615,""), [[-235,615], [-98,640], [50,623]]);
    console.log("PASS Draw on five roads, edited waypoints, 1.2 m rise, snapped ends, reverse, both directions and a selected one-lane road, largest horizontal waypoint miss " +
        (worst * 1000).toFixed(3) + " mm");
}

// Locate the practice pad separately from the editor examples. The game
// chooses a flat site for each, and the two can be kilometres apart.
function verifyDesigns() {
    function only(list, label) {
        assert.equal(list.length, 1, "Missing or duplicate " + label);
        return list[0].roads;
    }
    const len = (p, q) => Math.hypot(q.x - p.x, q.z - p.z);
    const near = (a, b) => Math.abs(a-b) < tolerance;
    const base = only(routes.filter(({ pair, roads: r }) => pair === "A1->B1" &&
        near(r[0][0].z - r[0][3].z, 54) && near(r.at(-1)[3].x - r[0][0].x, straightSpan)), "straight entry")[0][0];
    const pad = (x, z) => ({ x: base.x - 406 + x, z: base.z - 60 + z });
    const at = (p, x, z) => len(p, pad(x, z)) < tolerance;
    function heading(a, b) { return Math.atan2(b.z - a.z, b.x - a.x); }
    function turn(a, b) {
        const d = heading(b[0], b[1]) - heading(a[2], a[3]);
        return Math.abs(Math.atan2(Math.sin(d), Math.cos(d))) * 180 / Math.PI;
    }
    // Measure the actual tangent at each lane mouth, after the game has
    // regenerated the roads. Include the original connecting ramp and both
    // ends of the balanced one- and two-lane ramps.
    const keep = only(routes.filter(({roads:r}) => at(r[0][0], -188, -30) &&
        at(r.at(-1)[3], 188, 30) && r.length > 3), "connecting ramp");
    const ends = r => [turn(r[0],r[1]), turn(r.at(-2),r.at(-1))];
    const shared = ends(keep);
    shared.forEach(a => checkFork(a, 6, "Connect Keep"));
    const gain = find(-200,-106,"A1->B1");
    const balanced = [...ends(one), ...ends(two), turn(gain.at(-2),gain.at(-1))];
    balanced.forEach(a => checkFork(a, anarchy ? 0 : 6, "Connect lane change"));
    const exits = [];
    for (const r of [find(-200,228,"A5->B1"), find(-200,130,"A1->B1"), find(-110,65,"A1->B1")]) {
        exits.push(turn(r[0],r[1]));
        assert.ok(turn(r.at(-2),r.at(-1)) < .02, "The ramp ended in a bend");
    }
    exits.forEach(a => checkFork(a, anarchy ? 0 : 5, "Dedicated exit"));
    const angles = values => values.map(v => v.toFixed(3) + "°").join(", ");
    console.log("PASS Keep " + angles(shared) + ", Connect lane changes " + angles(balanced) + ", exits " + angles(exits));
    for (const right of [true, false]) {
        const n = right ? 5 : 3;
        const z = right ? -120 : 0, x = right ? -525 : -425;
        const lane = right ? 5 : 1, side = right ? -1 : 1;
        const incoming = routes.filter(({ roads: r }) => at(r.at(-1)[0], x, z) && at(r.at(-1)[3], -345, z));
        const ramp = only(incoming.filter(r => r.pair === "A1->B" + lane), "on-ramp");
        assert.ok(at(ramp.at(-2)[3], x, z + side * (n - 1) * 2), "Ramp misses the outside lane");
        const angle = turn(ramp.at(-2), ramp.at(-1));
        checkFork(angle, anarchy ? 0 : 5, "Dedicated entry");
        for (let i = 1; i < n; i++) {
            const through = only(incoming.filter(r => r.pair === "A" + i + "->B" + (i + (right ? 0 : 1))), "through");
            assert.ok(through.slice(0,-1).flat().every(p => near(p.z, pad(x, z - 2 * side).z)), "Through lanes jog");
        }
        console.log("PASS " + (right ? "Right" : "Left") + " on-ramp to B" + lane +
            ", retained edge aligned, " + angle.toFixed(3) + "° entry");
    }
    for (const smooth of [false, true]) {
        const z = smooth ? 634 : 561;
        const section = only(routes.filter(({ roads: r }) => at(r[0][0], -192, z)), smooth ? "Smooth" : "Move");
        assert.equal(section.length, 8, "Lost a road section");
        assert.ok(at(section.at(-1)[3],128,z+(smooth ? 40 : 0)), "Lost an end");
        let angle = 0;
        for (let i = 1; i < section.length; i++) {
            const p = section[i][0], prev = section[i-1];
            assert.ok(len(prev[3],p) < tolerance, "Break in curve");
            if (smooth) assert.ok(p.z > prev[0].z, "Smooth left a reverse bend");
            angle = Math.max(angle, turn(prev, section[i]));
        }
        assert.ok(angle < .02, "Tangent discontinuity " + angle);
        if (!smooth) {
            assert.ok(at(section[4][0], -32, 588), "Missed drag point");
            for (const i of [2,3,5,6]) assert.ok(section[i][0].z > pad(0, 562).z, "A nearby node did not follow");
        }
        console.log("PASS " + (smooth ? "Smooth" : "Move together") + ", eight sections, largest tangent change " + angle.toFixed(4) + "°");
    }
    for (const angled of [false, true]) {
        const incoming = only(saved.filter(({ roads: r, twoWay }) => twoWay === 2 &&
            near(r[0][0].x, pad(angled ? 168 : -670,0).x) &&
            near(Math.abs(r[0][0].z - pad(0,angled ? -570 : 220).z),angled ? 52 : 22)), "two-way approach");
        const stem = incoming.at(-1);
        const outgoing = only(saved.filter(r => r.twoWay === 1 && JSON.stringify(r.roads[0]) === JSON.stringify(stem)), "two-way return");
        const a = incoming.at(-2)[3], b = outgoing[1][0];
        assert.ok(near(len(stem[0], stem[3]),angled ? 62 : 52), "Wrong two-way length");
        assert.ok(near(len(a,b),8) && near(len(a,stem[0]),4) && near(len(b,stem[0]),4), "Two-way lane offset");
        const direction = heading(stem[0],stem[3]);
        assert.ok(Math.abs((a.x-b.x)*Math.cos(direction) + (a.z-b.z)*Math.sin(direction)) < tolerance,
            "Road mouths are staggered along the stem");
        assert.ok(turn(incoming.at(-2),stem) < 6.02 && turn(stem.slice().reverse(), outgoing[1]) < 6.02,
            "Two-way arms join at a steep angle");
        console.log("PASS " + (angled ? "Angled" : "Parallel") + " merge, both carriageways aligned at the shared stem");
    }
}

// Measure the actual lanes and grades at the new junctions. These
// fixtures use stock 4 m lanes, driving east with the ramp to the right.
function verifyRefinements() {
    const tagged = name => saved.filter(r => r.scenario === name);
    const oneRoute = name => {
        const records = tagged(name);
        assert.equal(records.length, 1, "Missing or duplicate " + name);
        return records[0];
    };
    const distance = (a, b) => Math.hypot(a.x - b.x, a.y - b.y, a.z - b.z);
    const tangent = (a, b) => Math.atan2(b.z - a.z,b.x - a.x);
    const grade = (a, b) => (b.y - a.y) / Math.hypot(b.x - a.x, b.z - a.z);
    const forward = (roads, reverse) => reverse ? [...roads].reverse().map(c => [...c].reverse()) : roads;
    const near = (a, b) => Math.abs(a - b) < tolerance;
    const fixtures = [
        ["share-exit", 3, 3], ["widen-entry", 4, 3], ["widen-exit", 4, 3],
        ["share-single-entry", 1, 1], ["widen-end", 4, 3],
        ["ramp-at-node", 3, 2], ["ramp-at-gain", 3, 2], ["ramp-at-drop", 3, 2]
    ];
    let largest = 0, worstGrade = 0;
    for (const [name, n, m] of fixtures) {
        const entry = name.endsWith("entry") || name.endsWith("gain");
        const slope = name === "share-exit" || name === "widen-entry";
        const { pair, roads } = oneRoute(name);
        assert.equal(pair, entry ? "A1->B" + n : "A" + n + "->B1", "Wrong ramp lane at " + name);
        const [parent, ...arm] = forward(roads, entry);
        const common = parent[3], branch = arm[0][0];
        // The first road centre sits on the outer driving lane, even
        // when an asymmetric approach needs to be widened at its far end.
        const delta = Math.hypot(common.x - branch.x, common.z - 2 * (n - 1) - branch.z);
        assert.ok(delta < tolerance, "Ramp misses the outside lane at " + name);
        if (!legacyForks) {
            const angle = tangent(branch, arm[0][1]) - tangent(parent[2], common);
            const degrees = Math.abs(Math.atan2(Math.sin(angle), Math.cos(angle))) * 180 / Math.PI;
            checkFork(degrees, n === m || !anarchy ? 5 : 0, name);
        }
        largest = Math.max(delta, largest);
        const through = tagged(name + "-through");
        assert.equal(through.length, m, "Through lane count at " + name);
        for (let i = 0; i < m; ++i) {
            const route = through.find(r => r.pair === "A" + (i + 1) + "->B" + (i + 1));
            assert.ok(route, "Through lane swap at " + name);
            const [before, ...after] = forward(route.roads, entry);
            assert.deepEqual(before, parent);
            assert.ok(after.flat().every(p => near(p.z, common.z + 2 * (n - m))), "Through edge jog at " + name);
        }
        let remaining = 0;
        for (const c of arm) {
            const d = Math.abs(c[3].x - branch.x);
            if (d <= 72 + tolerance) {
                assert.ok(c.every(p => near(p.y, common.y)), "Slope on ramp taper at " + name);
                remaining = d;
            } else {
                assert.ok(c.every(p => near(p.z, arm.at(-1)[3].z)), "Curve after the taper at " + name);
            }
        }
        assert.ok(near(remaining, 72), "Missing level end of taper at " + name);
        const end = arm.at(-1)[3];
        assert.ok(near(Math.abs(end.x - branch.x), 148) && near(end.y - branch.y, slope ? 2.28 : 0),
            "Wrong ramp length or rise at " + name);
        if (slope) {
            // Evaluate all controls, not just the sampled node heights.
            // The tangent runs at 4% between two 19 m parabolas.
            for (const c of arm.slice(-3)) {
                for (let j = 0; j <= 24; ++j) {
                    const t = j / 24, u = 1 - t;
                    const at = k => u**3*c[0][k] + 3*t*u*u*c[1][k] + 3*t*t*u*c[2][k] + t**3*c[3][k];
                    const x = Math.abs(at("x") - branch.x) - 72;
                    const rise = x < 19 ? .02*x*x/19 : x < 57 ? .04*(x-9.5) : 2.28 - .02*(76-x)**2/19;
                    const error = Math.abs(at("y") - branch.y - rise);
                    assert.ok(error < .003, "Non-parabolic rise at " + name);
                    worstGrade = Math.max(worstGrade, error);
                }
            }
            const [a,b,c] = arm.slice(-3);
            assert.ok(Math.abs(grade(a[0],a[1])) < .0001 && Math.abs(grade(c[2],c[3])) < .0001 &&
                Math.abs(grade(b[0],b[3])-.04) < .0001, "Wrong slope at " + name);
        }
    }
    const ring = oneRoute("ring").roads;
    const seam = oneRoute("ring-seam").roads;
    assert.deepEqual(seam, [ring.at(-1),ring[0]], "The ring does not close at the original node");
    for (let i = 0; i < ring.length; i++) {
        const a = ring[i], b = ring[(i+1) % ring.length];
        assert.ok(distance(a[3], b[0]) < tolerance, "Disconnected drawn ring");
        const turn = tangent(a[2],a[3]) - tangent(b[0],b[1]);
        assert.ok(Math.abs(Math.atan2(Math.sin(turn),Math.cos(turn))) < .001, "Kink at Draw junction");
    }
    console.log("PASS 8 ramp configurations, largest outside lane error " + (1000 * largest).toFixed(4) +
        " mm, largest vertical error " + (1000 * worstGrade).toFixed(4) + " mm and " + ring.length + " continuous ring sections");
}

// Captured native curves. The four bends face opposite shoulders and include
// both a new cut and an existing junction. Normalize the branch to point away
// from its parent. Stock highway driving lanes are 4 m apart in these fixtures.
function verifySpirals() {
    const tagged = name => saved.filter(r => r.scenario === name);
    function one(name) {
        const matches = tagged(name);
        assert.equal(matches.length, 1, "Missing or duplicate " + name);
        return matches[0];
    }
    const outward = (r, entry) => entry ? r.roads.slice().reverse().map(c => c.slice().reverse()) : r.roads;
    const distance = (a,b) => Math.hypot(a.x-b.x,a.y-b.y,a.z-b.z);
    let worst = 0;
    for (const [name, side, lanes] of [
        ["bend-cut-exit", -1, 3], ["bend-cut-entry", 1, 3],
        ["bend-node-exit", 1, 3], ["bend-node-entry", -1, 4]
    ]) {
        const entry = name.endsWith("entry"), main = one(name);
        const outer = side === -1 ? lanes : 1;
        assert.equal(main.pair, entry ? "A1->B" + outer : "A" + outer + "->B1", "Wrong outside lane");
        const [approach, ...arm] = outward(main, entry), p = approach[3], b = arm[0][0];
        const vector = { x:p.x-approach[2].x, z:p.z-approach[2].z };
        const length = Math.hypot(vector.x, vector.z);
        const tx = vector.x/length, tz = vector.z/length;
        const across = q => ((q.z-p.z)*tx - (q.x-p.x)*tz) * (entry ? -1 : 1);
        const along = q => (q.z-p.z)*tz + (q.x-p.x)*tx;
        const miss = Math.hypot(along(b), across(b)-side*2*(lanes-1), b.y-p.y);
        assert.ok(miss < tolerance, "Disconnected tangent at " + name + " " + miss);
        const armError = Math.max(...arm.flat().map(q => Math.abs(across(q)-across(b))));
        assert.ok(armError < tolerance && along(arm.at(-1)[3]) > 20, "Tangent changes course at " + name + " " + armError);
        for (let i = 1; i < arm.length; ++i) assert.ok(distance(arm[i-1][3],arm[i][0]) < tolerance);
        const through = tagged(name+"-through");
        assert.equal(through.length,lanes-1);
        for (let i = 1; i < lanes; ++i) {
            const wide = side === -1 ? i : i+1;
            const pair = "A" + (entry ? i : wide) + "->B" + (entry ? wide : i);
            const matching = through.find(r => r.pair === pair);
            assert.ok(matching, "Through lane swap at " + name);
            const [common, ...far] = outward(matching, entry);
            assert.deepEqual(approach,common);
            const edge = Math.hypot(along(far[0][0]), across(far[0][0]) + 2*side);
            assert.ok(edge < tolerance, "Through offset at " + name + " " + edge);
            assert.ok(side * across(far.at(-1)[3]) < -8, "Test main road does not bend away from its tangent");
            worst = Math.max(worst, edge);
        }
        worst = Math.max(worst, miss, armError);
    }
    const source = one("spiral-source").roads, copy = one("spiral-copy").roads;
    const start = source[0][0], end = source.at(-1)[3];
    assert.ok(Math.abs(end.x-start.x-280) < tolerance && Math.abs(end.z-start.z) < tolerance);
    assert.ok(source[2][0].z-start.z > 10 && source[2][3].z-start.z > 10, "Fitted bend disappeared");
    assert.ok(copy[0][0].x > copy.at(-1)[3].x && Math.abs(copy[0][0].z-end.z+15.75) < tolerance,
        "Wrong direction, side or gap");
    for (const road of [source,copy]) {
        for (let i = 1; i < road.length; ++i) {
            const a = road[i-1], b = road[i];
            assert.ok(distance(a[3],b[0]) < tolerance, "Gap within the fitted road");
            const turn = Math.atan2(a[3].z-a[2].z,a[3].x-a[2].x) - Math.atan2(b[1].z-b[0].z,b[1].x-b[0].x);
            assert.ok(Math.abs(Math.sin(turn)) < .001 && Math.cos(turn) > 0,"Sharp join in a fitted road");
        }
    }
    // Independent closest point check against a dense chordal survey, in both
    // directions. Neither curve has to use the same number of native nodes.
    function survey(curves, steps) {
        const points = [curves[0][0]];
        for (const c of curves) for (let j=1; j<=steps; ++j) {
            const t = j/steps, u = 1-t;
            const v = k => u**3*c[0][k]+3*t*u*u*c[1][k]+3*t*t*u*c[2][k]+t**3*c[3][k];
            points.push({x:v("x"),z:v("z")});
        }
        return points;
    }
    function maxGap(a,b) {
        const points = survey(b,512);
        let error = 0;
        for (const p of survey(a,72)) {
            let best = Infinity;
            for (let i=1; i<points.length; ++i) {
                const q = points[i-1], dx = points[i].x-q.x, dz = points[i].z-q.z;
                const x = p.x-q.x, z = p.z-q.z;
                const t = Math.max(0,Math.min(1,(dx*x+dz*z)/(dx*dx+dz*dz)));
                best = Math.min(best,(x-dx*t)**2+(z-dz*t)**2);
            }
            error = Math.max(error,Math.abs(Math.sqrt(best)-15.75));
        }
        return error;
    }
    const spacing = Math.max(maxGap(source,copy),maxGap(copy,source));
    assert.ok(spacing < .02, "Fitted copy wanders from the selected gap " + spacing);
    console.log("PASS 4 curved ramp tangents and through lanes, maximum error " + (1000*worst).toFixed(3) +
        " mm. Reversed spiral copy with 3.75 m gap, maximum spacing error " + (1000*spacing).toFixed(3) + " mm");
}

if (process.argv.includes("--spirals")) verifySpirals();
if (process.argv.includes("--refinements")) verifyRefinements();
if (process.argv.includes("--designs")) verifyDesigns();
if (process.argv.includes("--aligned")) alignedTapers();
if (process.argv.includes("--draw")) verifyDraw();
if (process.argv.includes("--crossings")) verifyLoops();
if (process.argv.includes("--tapers")) verifyTapers();
console.log(`PASS ${count} junctions covering ${total} m, maximum lateral drift bound ${(1000 * maxDrift).toFixed(4)} mm`);

// Prove the offline checks can spot the player-visible failures, even
// when the archive still lists the intended lane pairs. Only substitute
// copies of the controls in memory. Keep the captured routes intact.
if (process.argv.includes("--regressions")) {
    function rejects(curves, change, check, message) {
        const original = curves.map(c => c.slice());
        try {
            for (const c of curves) for (let i = 0; i < c.length; i++)
                c[i] = change({ ...c[i] });
            assert.throws(check, message);
        } finally {
            curves.forEach((c, i) => c.splice(0, c.length, ...original[i]));
        }
    }
    if (!legacyForks && process.argv.includes("--designs") && process.argv.includes("--refinements")) {
        // Recreate the old 2° departure at two straight junctions. The
        // saved lane pairs and contact points stay valid in both cases.
        function oldAngle(arm) {
            const [start, handle] = arm;
            return p => p.x === handle.x ? {
                ...p, z: start.z + (handle.x - start.x) * Math.tan(2 * Math.PI / 180)
            } : p;
        }
        const shared = saved.find(r => r.scenario === "share-exit").roads[1];
        rejects([shared], oldAngle(shared), verifyRefinements, /share-exit measured/);
        rejects([one[1]], oldAngle(one[1]), verifyDesigns, /Connect lane change measured/);
        console.log("PASS Rejected the previous 2° angle on both shared and dedicated lanes");
        const connected = ["A2->B1", "A3->B2"].map(pair => find(-600, -205, pair)[1]);
        const mid = (connected[0][0].x + connected[0][3].x) / 2;
        rejects(connected, p => p.x > mid ? { ...p, z: site(-400, -205).z } : p,
            alignedTapers, /Connected exit has an edge jog/);
        console.log("PASS Rejected a through road bending back towards the next node");
    }
    if (process.argv.includes("--spirals")) {
        const tagged = name => saved.find(r => r.scenario === name).roads;
        rejects([tagged("bend-cut-entry").at(-2)], p => ({...p, z:p.z-.2}), verifySpirals, /Disconnected tangent/);
        const copy = tagged("spiral-copy");
        const target = copy[2][2];
        rejects([copy[2]], p => p.x === target.x ? {...p, z:p.z+.4} : p, verifySpirals, /Sharp join|wanders/);
        rejects(tagged("spiral-source"), p => ({...p,z:tagged("spiral-source")[0][0].z}), verifySpirals,
            /Fitted bend disappeared/);
        console.log("PASS Rejected an offset tangent, a kink in the copy and a flattened fitted bend");
    }
    const narrow = ["A2->B1", "A3->B2"].map(pair => find(-200, -405, pair)[1]);
    rejects(narrow, q => ({ ...q, z: site(-200, -405).z }), alignedTapers, /edge jog/);
    const loop = routes.find(r => r.roads.length > 16).roads;
    rejects(loop, q => ({ ...q, y: loop[0][0].y }), verifyLoops, /level order or gap/);
    const secondPoint = site(-105 + drawShift, 345);
    rejects(drawn(-215, 310, ""), q => Math.abs(q.x - secondPoint.x) < 1 ? { ...q, z: q.z + 1 } : q,
        verifyDraw, /Missed or out-of-order/);
    console.log("PASS Rejected a centred 3-to-2 taper, a level crossing and a Draw road missing its points");
    if (process.argv.includes("--refinements")) {
        const tagged = name => saved.find(r => r.scenario === name).roads;
        const entry = tagged("widen-entry");
        rejects([entry.at(-2)], p => ({ ...p, z: p.z + 4 }), verifyRefinements, /misses the outside lane/);
        rejects([tagged("ramp-at-drop-through")[1]], p => ({ ...p, z: p.z - 2 }), verifyRefinements, /Through edge jog/);
        const ramp = tagged("share-exit");
        rejects([ramp[1]], p => ({ ...p, y: p.y + .2 }), verifyRefinements, /Slope on ramp taper/);
        const eased = ramp.at(-3);
        rejects([eased], p => p.x === eased[1].x ? { ...p, y: p.y + .08 } : p,
            verifyRefinements, /Non-parabolic rise/);
        rejects([tagged("ring")[0]], p => ({ ...p, z: p.z + 1 }), verifyRefinements, /does not close/);
        rejects(loop, p => ({ ...p, y: loop[0][0].y + (p.y - loop[0][0].y) * 7.5 / clearance }),
            verifyLoops, /level order or gap/);
        console.log("PASS Rejected a misplaced merge, mainline jog, early slope, abrupt rise, open ring and low deck");
    }
}
