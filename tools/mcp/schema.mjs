import { z } from "zod/v4";

const number = z.number();
const flag = z.boolean().optional();
const name = z.string().min(1);
const id = z.string().regex(/^\d+\.-?\d+$/);
export const city = z.string().regex(/^[a-f0-9]{32}$/).describe("Current loaded city token from survey.");
export const point = z.strictObject({ x: number, z: number });
const free = point.extend({
    offset: number.optional().describe("Metres above current terrain. Negative for a tunnel."),
    straight: flag.describe("Keep the preceding span straight.")
});
const station = free.extend({
    y: number.optional().describe("Absolute height. Using y makes the route interpolate the supplied heights across valleys and water.")
}).refine(p=>p.y==null || p.offset==null,"Choose either y or offset.");
const edge = z.strictObject({ edge: id, t: number.min(0).max(1).describe("0 start, 1 end, or fraction along the cubic.") });
const nearby = free.extend({ on: name.describe("Nearest network of this type at this level."), within: number.positive().optional() });
const anchor = z.union([edge, nearby]);
const side = z.enum(["left", "right"]).optional();
const quay = side.describe("On raised sections put the quay wall on this side in the order of the points.");
const network = name.describe("Catalog network, highway-1 through highway-5, or path.");
const consent = { allowSideEffects: flag.describe("Only after reviewing the proposed changes to unselected assets.") };
const link = { ...consent, from: anchor, to: anchor };
const connection = {
    ...link, network: network.optional(), a: z.int().positive().optional(), b: z.int().positive().optional(),
    keepLanes: flag, angle: number.optional()
};
const arm = { ...consent, from: anchor, lanes: z.int().positive().optional(), gap: number.optional(),
    taper: number.positive().optional(), run: number.nonnegative().optional(), rise: number.optional() };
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
const item = z.discriminatedUnion("action", [
    z.strictObject({ action: z.literal("move"), object: id, at: free, yaw: number.optional() }),
    z.strictObject({ action: z.literal("add"), asset: id, at: free, yaw: number.optional() }),
    z.strictObject({ action: z.literal("delete"), object: id })
]);
const op = (kind, fields) => z.strictObject({ kind: z.literal(kind), ...fields });
const crossing = { ...interchange, profile, connectWithin, crossAngle: number.gt(0).lt(180).optional().describe(
    "Angle of the other approaches from the main axis toward local +Z. Defaults to 90 degrees.") };
const fourWay = { ...crossing, length: number.positive().optional().describe(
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
    op("turbine", fourWay),
    op("stack", { ...fourWay, tunnel: z.boolean().default(true) }),
    op("diamond", { ...crossing, length: number.positive().default(900),
        highway: network.default("highway-3"), street: network, deck: number.default(12),
        streetLength: number.positive().optional().describe("Total cross-street length. Omit to allow shorter ends around obstacles."),
        median: number.positive().default(22), span: number.positive().default(180) })
];
const map = flag.describe("Include a top-down diagram of the game's preview, with contours, buildings and buried routes.");
export const fit = { city, map, layout: z.discriminatedUnion("kind", interchanges),
    explore: number.nonnegative().default(250).describe("Maximum permitted translation in metres."),
    rotate: number.nonnegative().default(0).describe(
        "Maximum rotation in degrees. With connectWithin, a stack or turbine can measure both axes from four pairs of open roads within this range.") };
export const step = z.discriminatedUnion("kind", [
    op("draw", { ...consent, network, profile, quay, points: z.array(z.union([anchor, station])).min(2),
        closed: flag, reverse: flag, junctions: flag.describe("Join at-grade crossings by default.") }),
    op("connect", { ...connection, shape: z.enum(["curve", "straight"]).optional(),
        bend: number.optional().describe("Shift the middle of the curve in metres, positive to the right in travel order."),
        rise: number.optional(), grade: number.optional() }),
    op("loop", { ...connection, side, radius: number.positive().optional(), slide: flag, center: point.optional(),
        clearance: number.positive().optional(), crossing: z.enum(["over", "under"]).optional() }),
    op("ramp", { ...arm, side, entry: flag, separateBarriers: flag, network: network.optional(), rampAngle: number.optional(),
        balance: z.enum(["auto", "add", "keep", "remove"]).optional() }),
    op("divide", arm),
    op("merge", { ...link, network: network.optional(), taper: number.positive().optional(), run: number.nonnegative().optional() }),
    op("parallel", { ...link, gap: number.optional(), side, reverse: flag }),
    op("smooth", { ...link, smoothing: number.nonnegative().optional(), bend: number.optional() }),
    op("slope", { ...link, profile: z.enum(["between", "crest", "end"]).default("between"),
        rise: number.optional(), grade: number.optional(), peak: number.nonnegative().optional(),
        deck: number.nonnegative().optional(), easeIn: number.optional(), easeOut: number.optional() }),
    op("move", { ...consent, from: anchor, along: number.optional(), across: number.optional(),
        height: number.optional(), stiffness: number.min(0).max(100).optional(), reach: number.nonnegative().optional() }),
    ...interchanges,
    op("bundle", { ...consent, connectWithin, routes: z.array(z.strictObject({ network, profile, quay, points: z.array(station).min(2) })).min(1) }),
    op("terrain", { center: point, radius: number.positive(), core: number.min(0).lt(1).default(.5),
        level: number.optional().describe("Absolute world height."), delta: number.optional().describe("Raise or lower by metres.") }),
    op("plant", { ...horizontal, assets: z.array(id).min(1), radius: number.positive(),
        spacing: number.positive().default(10), margin: number.nonnegative().default(4),
        pattern: z.enum(["grove","rows"]).default("grove"), seed: z.int().default(1) }),
    op("objects", { ...consent, items: z.array(item).min(1) })
]).superRefine((s, ctx) => {
    if (s.kind === "terrain" && (s.level == null) === (s.delta == null))
        ctx.addIssue({ code: "custom", message: "Choose either level or delta." });
    if (s.grade != null && s.rise != null) ctx.addIssue({ code: "custom", message: "Choose grade or rise." });
    if (s.kind === "slope" && s.profile === "between" && (s.grade != null || s.rise != null))
        ctx.addIssue({ code:"custom", message:"Choose end or crest to change height. Between holds both endpoints." });
});
export const survey = { center: point.optional(), radius: number.positive().default(250),
    samples: z.int().min(2).max(129).default(13), trees: flag,
    overview: flag.describe("For large sites, return counts and the 32 nearest open ends with lane directions instead of all curves and lots.") };
export const inspect = { city, edges: z.array(id).min(1).optional().describe("If given, inspect only these network sections."),
    center: point.optional(), radius: number.positive().default(250) };
export const plan = { city, map, steps: z.array(step).min(1), apply: z.boolean().default(false) };
export const capture = { city, center: point.optional(), map: flag.describe(
    "Draw a square site map with tunnels, structures and terrain. Leaves the camera alone and ignores pitch and yaw."), yaw: number.default(0),
    pitch: number.default(88), width: number.positive().default(650) };
export const catalog = { city, query: z.string().default(""), kind: z.enum(["networks", "objects", "tree", "building", "prop"]).default("networks"),
    skip: z.int().nonnegative().default(0), limit: z.int().positive().default(60) };
export const pixel = z.strictObject({ u: number, v: number });
const landmark = pixel.extend({world:point});
const imageAxis = { from: pixel, to: pixel, highway: network.optional(),
    across: pixel.optional().describe("One point on the cross road, away from the centre, for an angled crossing.") };
export const reference = {
    landmarks: z.union([z.array(landmark).length(2),z.array(landmark).length(4)]).optional().describe(
        "Two landmarks for an overhead image, or four around the same ground plane for an angled reference."),
    view: name.optional().describe("Use a view ID from a capture or map. Mark pixels in the returned image."),
    axes: z.array(z.discriminatedUnion("kind",[
        op("stack",{...imageAxis,tunnel:flag}), op("turbine",imageAxis), op("diamond",{...imageAxis,street:network})
    ])).default([]).describe("Two ends of each interchange along its main axis in image pixels."),
    traces: z.array(z.strictObject({ network, points: z.array(pixel.extend({ offset: number.optional() })).min(2) })).default([])
};
export const corridor = { city, network, from: free, to: free, margin: number.nonnegative().default(6),
    explore: number.nonnegative().default(200), grade: number.positive().default(6),
    water: z.enum(["avoid","bridge","ignore"]).default("avoid"), clearance: number.positive().default(12) };
