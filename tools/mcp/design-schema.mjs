import {z} from "zod/v4";
import {city,point,pixel,imageRegistration,bendOffset,balance} from "./schema.mjs";
import {directions} from "./intent.mjs";

const num=z.number(), positive=num.positive(), flag=z.boolean().optional(), name=z.string().min(1);
const edge=z.string().regex(/^\d+\.-?\d+$/);
const xyz=point.extend({y:num});
const curve=z.array(xyz).length(4).describe("3D cubic Bézier ordered as start, control 1, control 2, end.");
const bearing=z.union([num,z.enum(directions)]).describe("Compass direction or degrees clockwise from north (+Z).");
const at=z.union([num,z.enum(["start","end"])]).describe("Metres from start, negative metres back from end, start, or end.");
const free=point.extend({y:num.optional(),offset:num.optional(),bearing:bearing.optional()})
    .refine(p=>p.y==null || p.offset==null,"Choose absolute y or offset from terrain.");
const deckOptions={
    through:z.array(name).min(1).max(2).optional()
        .describe("Keep these main arms aligned across the junction. Give one route on each side, or just the continuing route at a live approach."),
    balance:z.enum(["auto","keep"]).optional().describe("Auto adds missing lanes on a new common road. Keep leaves every approach as specified.")
};
const junction=z.strictObject({id:name,...deckOptions,at:z.union([point.extend({y:num.optional(),offset:num.optional()}),
    z.strictObject({edge,t:z.union([z.literal(0),z.literal(1)])})]),bearing:bearing.optional()
        .describe("Direction from back to front. Omit at an interior junction of a corridor to follow its curve."),
    length:positive.optional(),gap:num.nonnegative().optional().describe("Gap in metres between adjacent shoulders at the junction. It can widen later along the branch."),grade:num.optional(),
    fit:num.nonnegative().optional().describe("How many metres the nearest free guide on each branch can move to smooth the split together. Defaults to zero.")})
    .refine(j=>j.at.y==null || j.at.offset==null,"Choose absolute y or offset from terrain.")
    .describe("Shared junction centred at a point, or extending from an existing edge end towards the front. Length is the span between approaches. Grade follows the bearing, in percent.");
const target=z.union([free,
    z.strictObject({junction:name,side:z.enum(["back","front"]).optional(),order:num.optional(),bearing:bearing.optional()})
        .describe("Meet a shared junction. Depart from front or arrive at back by default. Order runs left to right looking along the junction bearing."),
    z.strictObject({route:name,at:at.optional(),near:point.optional(),reverse:flag,bearing:bearing.optional(),
        slide:num.nonnegative().optional().describe("Allow takeoff or landing to move by up to this many metres along the parent. Fixed by default.")})
        .refine(p=>p.at==null || !p.near,"Use a distance or the nearest point."),
    z.strictObject({edge,t:num.min(0).max(1),reverse:flag,bearing:bearing.optional()})]);
const count=z.int().nonnegative();
const lanes=z.union([z.int().positive(),z.strictObject({forward:count,back:count})])
    .refine(n=>typeof n==="number" || n.forward+n.back>0,"Specify at least one lane.")
    .describe("Road lanes in route order. A number means one way. For two-way roads specify forward and back. Use a network in the desired road family.");
const common={id:name,network:name,mode:z.enum(["road","rail","path"]).optional(),
    lanes:lanes.optional(),
    laneChanges:z.array(z.strictObject({at:num,lanes})).optional()
        .describe("Explicit lane counts from these stations in travel order. Use negative metres from the end. Overrides automatic widening on this road."),
    balanceA:balance,balanceB:balance,
    auxiliaryLength:positive.optional().describe("Length of the extra lane before an exit or after a merge, in metres."),
    width:positive.optional().describe("Offline width estimate. The live catalog takes precedence."),
    maxGrade:positive.optional(),lockHeight:flag,
    over:z.array(name).optional().describe("Named routes or edge IDs this route should cross above."),
    under:z.array(name).optional(),quay:z.enum(["left","right"]).optional()};
const vertical={grade:num.optional().describe("Grade in percent, positive in travel direction. A free ramp with a run beyond its taper eases into this grade after the taper."),
    rise:num.optional(),profile:z.enum(["smooth","terrain"]).optional()};
const link={from:target,to:target};
const guide=free.safeExtend({flex:num.nonnegative().optional().describe("Allow this guide to move by up to this many metres to ease the turn. Zero pins it.")});
const connect={via:z.array(guide).optional(),...bendOffset,
    auto:flag.describe("Compare straights, smooth curves and return turns. At a fork, also fit the angle of a free branch through the junction. Specify its bearing to pin it."),
    allowLoop:flag,preferredRadius:positive.optional().describe("Preferred minimum turn radius in metres. A soft target, with gentler defaults for rail."),
    eased:flag,ease:num.nonnegative().optional()};
const side=z.enum(["left","right"]).optional();
const loop={radius:positive.optional(),side,crossing:z.enum(["over","under"]).optional(),clearance:positive.optional()};
const ramp={
    entry:flag.describe("An exit starts at from. An entrance lands at to."),side,
    taper:positive.optional(),gap:num.optional(),angle:num.min(0).lt(90).optional(),
    mouth:num.optional().describe("Override where the ramp begins across the road, in metres towards the selected side. The default follows the outside lane."),
    follow:flag.describe("Follow the named parent through the taper, even on a bend."),
    along:name.optional().describe("For an already separated ramp at a junction, follow this adjacent route from the shared mouth."),
    junction:z.enum(["auto","standard","super"]).optional()
        .describe("Auto combines overlapping deck barriers when the branches follow the same grade. Standard keeps separate decks.")};
const parallel={along:name,side,gap:num.optional(),lift:num.optional(),reverse:flag};
const straightSpans=z.array(z.number().int().nonnegative()).optional();
const straightness={
    straight:flag.describe("Join the two ends with one straight."),
    straightSpans:straightSpans.describe("Keep these spans straight in an otherwise curved connection. Count from 0 between consecutive marks, including both ends.")
};
const station=z.union([at,point]).describe("Station or nearest point on the parent route.");
const route=z.discriminatedUnion("kind",[
    z.strictObject({kind:z.literal("existing"),id:name,edges:z.array(edge).min(1).optional(),
        street:name.optional(),near:point.optional(),toward:bearing.optional(),reverse:flag})
        .describe("Reference a surveyed street by name or by connected edge IDs. Use near for multiple runs and toward to orient the chain."),
    z.strictObject({kind:z.literal("connect"),...common,...link,...vertical,...connect,...straightness}),
    z.strictObject({kind:z.literal("extend"),...common,...vertical,from:target,length:positive,
        bearing:bearing.optional(),turn:num.optional().describe("Change of heading in degrees, positive right."),bend:num.optional()}),
    z.strictObject({kind:z.literal("loop"),...common,...link,...loop}),
    z.strictObject({kind:z.literal("ramp"),...common,...vertical,...connect,from:target.optional(),to:target.optional(),
        straightSpans:straightSpans.describe("Keep these spans of the connecting curve straight. Count from 0 in travel order between both ends and the guides, excluding the stretch alongside the parent."),
        ...ramp,run:num.nonnegative().optional(),turn:num.min(-90).max(90).optional(),
        until:z.union([station,z.literal("auto")]).optional().describe("Leave the parent at this station or near this map point. Auto compares releases on the way to the other end.")}),
    z.strictObject({kind:z.literal("follow"),...common,...vertical,...parallel,start:station.optional(),until:station.optional(),
        length:positive.optional()})
]).superRefine((r,c)=>{
    const fail = message=>c.addIssue({code:"custom",message});
    if (r.kind==="existing" && !!r.edges===!!r.street) fail("Choose a street name or a set of connected sections.");
    if (r.kind==="ramp" && !(r.entry ? r.to : r.from)) fail(r.entry ? "An entrance needs a destination." : "An exit needs a start.");
    if (r.kind==="ramp" && (r.follow || r.until!=null) && !r.along && !(r.entry ? r.to : r.from)?.route)
        fail("Follow needs a named parent route.");
    if (r.kind==="ramp" && r.until!=null && r.run!=null) fail("Choose a run length or a release point.");
    if (r.kind==="ramp" && r.until==="auto" && !(r.entry?r.from:r.to)) fail("Auto release needs a destination.");
    if (r.kind==="ramp" && r.turn && (r.follow || r.along || r.until!=null)) fail("Choose a turn angle or a road to follow.");
    if ((r.from?.slide || r.to?.slide) && !["connect","ramp"].includes(r.kind)) fail("Slide is available for connectors and ramps.");
    if (r.grade!=null && r.rise!=null) fail("Choose a grade or a rise.");
    if (r.kind==="follow" && r.until!=null && r.length!=null) fail("Choose a length or an end station.");
    if (r.via?.length && (r.bend || r.bendAlong)) fail("Choose a bend or guide points.");
    if (r.kind==="ramp" && r.via?.length && (!r.from || !r.to)) fail("Guide points need both ends.");
    if (r.kind==="connect" && r.straight && (r.bend || r.bendAlong || r.via?.length)) fail("Straight connections cannot include a bend.");
    if (r.straightSpans?.length) {
        if (!r.from || !r.to) fail("A straight section of the connection needs both ends.");
        if (r.straightSpans.some(i=>i>(r.via?.length??0))) fail("Count spans from zero, starting at the first mark.");
        if (r.bend || r.bendAlong) fail("Add a guide point to curve around a straight section.");
    }
});
// A trace is evidence about the shape of one route. Connections are
// explicit, so two marks on top of each other can still be on distinct levels.
const trace={...common,id:name.optional(),points:z.array(pixel.extend({offset:num.optional(),flex:num.nonnegative().optional()})).min(2)
    .describe("Mark in travel order, including both ends. Interior Connect marks can include a height above terrain or allowed sideways movement in metres.")};
const linked={...trace,from:target.optional(),to:target.optional()};
const corridor=z.strictObject({id:name,routes:z.array(name).min(2),
    runIn:num.nonnegative().optional().describe("Continue the starting bearing straight for this many metres."),
    runOut:num.nonnegative().optional().describe("Finish straight on the destination bearing for this many metres."),
    preferredRadius:positive.optional(),eased:flag})
    .describe("Fit a continuous line through consecutive Connect routes. Each pair shares a junction. Its mark slides to the nearest point on the line, taking the local bearing and curvature. Use via to pin a point on the line. Branches attach afterwards.");
export const reference={
    ...imageRegistration,
    corridors:z.array(corridor).optional(),
    traces:z.array(z.discriminatedUnion("kind",[
        z.strictObject({...linked,kind:z.literal("connect").optional(),...vertical,...straightness,auto:flag}),
        z.strictObject({...linked,kind:z.literal("loop"),...loop}),
        z.strictObject({...linked,kind:z.literal("ramp"),...vertical,...ramp,auto:flag,
            straightSpans:straightSpans.describe("Keep these spans straight outside the stretch alongside the parent. Count from 0 between consecutive image marks. Include the release mark."),
            release:z.number().int().nonnegative().optional().describe("Zero-based mark where the ramp stops following the parent. Use the last mark for a free exit or the first for a free entrance.")}),
        z.strictObject({...trace,kind:z.literal("follow"),...parallel,...vertical})
    ])).min(1).describe("Use connect by default. Use ramp to follow a parent up to a mark, loop for a crossing turn, or follow to trace a parallel run. A linked end replaces the mark. A named parent without a station snaps to the nearest mark."),
    junctions:z.array(z.strictObject({id:name,back:pixel,front:pixel,...deckOptions,
        gap:num.nonnegative().optional(),offset:num.optional(),grade:num.optional(),fit:num.nonnegative().optional()}))
        .optional().describe("Mark the back and front centres of each shared deck. Link traces by junction name. Branches are ordered from the image unless you supply order.")
};
export const intent=z.strictObject({
    routes:z.array(route).min(1),
    junctions:z.array(junction).optional(),
    corridors:z.array(corridor).optional(),
    reference:z.array(z.strictObject({id:name,points:z.array(point).min(2)})).optional()
        .describe("Original plan marks in world metres. Compare the fitted lines to these after each revision without pinning the geometry."),
    bindings:z.array(z.strictObject({edge,network:name,curve})).optional()
        .describe("Saved section geometry from export_design. Keep these when reopening an intent on a fresh survey."),
    supports:z.enum(["slide","keep"]).optional().describe("Slide new bridge supports along the deck to avoid traffic and lots with Anarchy on. Defaults to slide for resolve=true and keep otherwise."),
    roadGrade:positive.optional(),railGrade:positive.optional(),pathGrade:positive.optional(),
    clearance:positive.optional().describe("Target vertical separation between road surfaces, in metres. Default 8."),
    railClearance:positive.optional().describe("Target separation at rail crossings in metres. Default 10."),
    margin:num.nonnegative().optional(),eased:flag,
    nudge:num.nonnegative().optional().describe("Maximum sideways adjustment in metres for a near miss. Keep existing networks, fixed contacts and guide points in place."),
    resolve:flag.describe("Default adjusts explicit over/under crossings. True also fits unassigned crossings. False reports only.")
});
const design=z.string().uuid();
export const draft={city:city.optional().describe("Use the cached survey. Omit for an offline flat site."),
    base:design.optional().describe("Revise a draft by ID. Supply only the changed routes, junctions or settings."),
    drop:z.array(name).optional().describe("Remove named routes, junctions or corridors from the base design."),
    ...intent.shape,routes:intent.shape.routes.optional(),
    ground:num.optional().describe("Absolute ground level for a flat mockup."),leftHandTraffic:flag,
    map:flag,geometry:flag.describe("Include the full network model inline. export_design also returns it.")};
export const getDesign={design};
export const exportDesign={design,showReference:flag.describe("Include the original marks on a separate SVG layer, over the fitted geometry."),
    junctions:z.array(name).min(1).optional().describe("For SVG or PNG close-ups, list junction names or roads to show their lane changes. Use the branch name for an automatic Super Node."),
    source:z.enum(["draft","game"]).default("draft")
    .describe("Game uses the most recent successful preview or build, including native subdivisions and support positions."),format:z.enum(["model","svg","png","intent","project","schema","model-schema"]).default("model")};
export const checkDesign={city,design,map:flag,geometry:flag.describe("Include native curves and generated supports. By default return measurements and issues.")};
export const buildDesign={...checkDesign,allowSideEffects:flag};
export const intentSchema=()=>z.toJSONSchema(intent);

// Consumer contract for solved geometry. Do not accept these coordinates
// as build commands. Only a draft solved against the current city can build.
const index=z.int().nonnegative();
const mode=z.enum(["road","rail","path"]);
const shared={at:xyz,length:num,changeInHeight:num,mouths:z.array(xyz),
    groundOffset:z.strictObject({min:num,max:num,low:xyz}).optional().describe(
        "Signed metres above the surveyed ground along the shared approaches. Low is the point of minimum offset. Negative means a cut."),
    peakLaneGrade:num.optional().describe("Maximum grade inside the game junction, in percent."),
    laneGradeLimit:positive.optional(),
    approaches:z.array(z.strictObject({route:name,width:num,mode,curves:z.array(curve)}))};
const summary={id:name,network:name,mode,width:positive,length:num.nonnegative(),
    laneRuns:z.array(z.strictObject({start:num,end:num,forward:index,back:index})).optional()
        .describe("Lane counts along the route, in horizontal metres from the start. Back travels towards the start.")};
const crossing=z.strictObject({a:name,b:name,at:xyz,stationA:num,stationB:num,existing:z.boolean(),
    above:name.nullable(),actual:num,required:positive,centreDistance:num});
const flow={incoming:index,outgoing:index};
const strip=z.strictObject({left:curve,right:curve});
const movement={mode:z.enum(["road","rail"]),from:index,to:index,curve,twoWay:flag,unsafe:flag};
const laneGeometry=z.strictObject({
    surfaces:z.array(z.strictObject({section:index,body:z.array(strip),start:z.array(strip).optional(),end:z.array(strip).optional()})),
    nodes:z.array(z.strictObject({at:xyz,sections:z.array(index),
        retained:z.array(z.strictObject({at:xyz,handle:xyz.optional(),strips:z.array(strip),
            lanes:z.array(z.strictObject(movement)).optional()})).optional()})),
    lanes:z.array(z.union([z.strictObject({...movement,section:index}),z.strictObject({...movement,node:index})]))
}).describe("Game surface strips and directed car and track curves. Each lane belongs to a section or a node of this snapshot. Match to and from to trace movements. Path point IDs are local to this export.");
const steering={minRadius:num.nullable(),counterTurn:num,reversals:index};
const drive=z.strictObject({...steering,reverse:z.boolean(),lanes:z.array(index)})
    .describe("One connected path through the game lane graph. Lane indices are in travel order.");
export const networkModel=z.strictObject({
    schema:z.literal("noodle.network/1"), units:z.literal("m"),
    stage:z.enum(["preview","built"]).optional(),
    supportStage:z.enum(["proposed","preview","built"]).optional(),
    supports:z.array(z.strictObject({role:name,at:xyz,size:xyz,yaw:num,sections:z.array(index)}))
        .optional().describe("Pivot of each cap, foot and height of each column, and indices of the sections carried."),
    axes:z.strictObject({x:z.literal("east"),z:z.literal("north"),y:z.literal("up"),bearing:z.literal("clockwise from north")}),
    city:city.optional(),site:z.union([z.strictObject({ground:num}),z.strictObject({center:xyz,radius:positive})]),
    leftHandTraffic:z.boolean(),
    laneGeometry:laneGeometry.optional(),
    junctionSteering:z.array(z.strictObject({node:index,junction:name,
        movements:z.array(z.strictObject({from:name,to:name,paths:index,unsafe:index,
            minRadius:num.nullable(),minCounterTurn:num,maxCounterTurn:num,reversals:index}))})).optional()
        .describe("Steering inside each native fork or merge. Counter turn is the amount steered back in degrees. Each movement reports its range across the linked lanes and the highest reversal count. Unsafe counts paths flagged by the game."),
    corridors:z.array(z.strictObject({id:name,routes:z.array(name),junctions:z.array(name),
        ...steering,paths:z.array(drive).optional()})).optional()
        .describe("Steering across the whole line including junctions. CounterTurn is in degrees. Paths, when present, are continuous game lanes without discretionary lane changes."),
    laneChecks:z.array(z.strictObject({node:index,junction:name,bearing:num,balanced:z.boolean(),
        forward:z.strictObject(flow),back:z.strictObject(flow),
        shoulderGaps:z.array(z.strictObject({left:name,right:name,metres:num})).optional()
            .describe("Gap between nominal road edges where new branches meet a shared junction. Negative means overlap. Decorative railings may extend beyond these edges."),
        roads:z.array(z.strictObject({route:name,side:z.enum(["front","back"]),retained:z.literal(true).optional(),...flow}))})).optional()
        .describe("Incoming and outgoing lanes per direction at a fork. Forward follows the bearing. Retained arms already exist in the city. Check junctionSteering in a game preview for linked paths."),
    nodes:z.array(z.strictObject({id:index,at:xyz,degree:index,
        anchor:z.strictObject({edge,t:num,point:xyz}).optional()}))
        .describe("Logical junctions. A Super Node can have several physically offset road ends."),
    routes:z.array(z.union([
        z.strictObject({...summary,existing:z.literal(true),edges:z.array(z.strictObject({edge,reverse:z.boolean(),width:positive.optional(),curve}))}),
        z.strictObject({...summary,estimatedWidth:z.boolean(),solvers:z.array(name),sections:z.array(index),
            quay:side.describe("Requested quay side where this route is raised. See each section for its resulting structure."),
            start:xyz,end:xyz,startBearing:num,endBearing:num,maxGrade:num,limit:positive,peakAt:num,
            alignment:z.strictObject({minRadius:num.nullable(),reversals:index,
                counterTurn:num.optional().describe("Degrees steered against the overall turn. Includes small corrections. An intentional S-curve also has a nonzero value."),
                takeoff:num.optional(),landing:num.optional(),release:num.optional(),along:name.optional(),
                guides:z.array(z.strictObject({index,from:point,to:point})).optional(),
                nudge:z.strictObject({station:num,dx:num,dz:num}).optional()}).optional()})
    ])),
    sections:z.array(z.strictObject({id:index,route:name,network:name,mode,width:positive,forward:index,back:index,
        start:index,end:index,sourceSection:index.optional(),reversed:z.boolean().optional(),station:num,endStation:num,structure:z.enum(["surface","elevated","tunnel","quay-left","quay-right"]),curve}))
        .describe("Start and end index the node list. Stations are horizontal metres from the route start. Grades use percent."),
    changes:z.array(z.strictObject({route:name,station:num,target:num,peakGrade:num})),
    junctions:z.array(z.discriminatedUnion("kind",[
        z.strictObject({kind:z.literal("supernode"),route:name,parent:name,...shared}),
        z.strictObject({kind:z.literal("junction"),id:name,bearing:num,width:positive,grade:num,axis:z.array(curve).optional(),...shared})
    ])),
    crossings:z.array(crossing).describe("Surface separation at the least-clear point of each contact."),
    issues:z.array(z.looseObject({kind:name,number:index,at:xyz,message:name}))
});
export const modelSchema=()=>z.toJSONSchema(networkModel,{reused:"ref"});
