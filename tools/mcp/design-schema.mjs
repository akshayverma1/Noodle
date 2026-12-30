import {z} from "zod/v4";
import {city,point} from "./schema.mjs";
import {directions} from "./intent.mjs";

const num=z.number(), positive=num.positive(), flag=z.boolean().optional(), name=z.string().min(1);
const edge=z.string().regex(/^\d+\.-?\d+$/);
const bearing=z.union([num,z.enum(directions)]).describe("Compass direction or degrees clockwise from north (+Z).");
const at=z.union([num,z.enum(["start","end"])]).describe("Metres from start, negative metres back from end, start, or end.");
const free=point.extend({y:num.optional(),offset:num.optional(),bearing:bearing.optional()})
    .refine(p=>p.y==null || p.offset==null,"Choose absolute y or offset from terrain.");
const target=z.union([free,
    z.strictObject({route:name,at:at.optional(),near:point.optional(),reverse:flag,bearing:bearing.optional()})
        .refine(p=>p.at==null || !p.near,"Use a distance or the nearest point."),
    z.strictObject({edge,t:num.min(0).max(1),reverse:flag,bearing:bearing.optional()})]);
const common={id:name,network:name,mode:z.enum(["road","rail","path"]).optional(),
    width:positive.optional().describe("Offline width estimate. The live catalog takes precedence."),
    maxGrade:positive.optional(),lockHeight:flag,
    over:z.array(name).optional().describe("Named routes or edge IDs this route should cross above."),
    under:z.array(name).optional(),quay:z.enum(["left","right"]).optional()};
const vertical={grade:num.optional().describe("Requested grade in percent, positive in travel direction."),
    rise:num.optional(),profile:z.enum(["smooth","terrain"]).optional()};
const link={from:target,to:target};
const connect={via:z.array(free).optional(),bend:num.optional().describe("Midpoint displacement in metres, positive to the right."),
    eased:flag,ease:num.nonnegative().optional()};
const side=z.enum(["left","right"]).optional();
const route=z.discriminatedUnion("kind",[
    z.strictObject({kind:z.literal("existing"),id:name,edges:z.array(edge).min(1).optional(),
        street:name.optional(),near:point.optional(),toward:bearing.optional(),reverse:flag})
        .describe("Reference a surveyed street by name or by connected edge IDs. Use near for multiple runs and toward to orient the chain."),
    z.strictObject({kind:z.literal("connect"),...common,...link,...vertical,...connect,straight:flag}),
    z.strictObject({kind:z.literal("extend"),...common,...vertical,from:target,length:positive,
        bearing:bearing.optional(),turn:num.optional().describe("Change of heading in degrees, positive right."),bend:num.optional()}),
    z.strictObject({kind:z.literal("loop"),...common,...link,radius:positive.optional(),side,
        crossing:z.enum(["over","under"]).optional(),clearance:positive.optional()}),
    z.strictObject({kind:z.literal("ramp"),...common,...vertical,...connect,from:target.optional(),to:target.optional(),
        entry:flag.describe("An exit starts at from. An entrance lands at to."),side,
        taper:positive.optional(),run:num.nonnegative().optional(),gap:num.optional(),angle:num.min(0).lt(90).optional(),
        turn:num.min(-90).max(90).optional(),mouth:num.optional(),
        follow:flag.describe("Follow the named parent through the taper, even on a bend."),
        junction:z.enum(["auto","standard","super"]).optional()
            .describe("Auto combines overlapping deck barriers when the branches follow the same grade. Standard keeps separate decks.")}),
    z.strictObject({kind:z.literal("follow"),...common,...vertical,along:name,start:at.optional(),until:at.optional(),
        length:positive.optional(),side,gap:num.optional(),lift:num.optional(),reverse:flag})
]).superRefine((r,c)=>{
    const fail = message=>c.addIssue({code:"custom",message});
    if (r.kind==="existing" && !!r.edges===!!r.street) fail("Choose a street name or a set of connected sections.");
    if (r.kind==="ramp" && !(r.entry ? r.to : r.from)) fail(r.entry ? "An entrance needs a destination." : "An exit needs a start.");
    if (r.kind==="ramp" && r.follow && !(r.entry ? r.to : r.from)?.route) fail("Follow needs a named parent route.");
    if (r.grade!=null && r.rise!=null) fail("Choose a grade or a rise.");
    if (r.kind==="follow" && r.until!=null && r.length!=null) fail("Choose a length or an end station.");
    if (r.via?.length && r.bend) fail("Choose a bend or guide points.");
    if (r.kind==="ramp" && r.via?.length && (!r.from || !r.to)) fail("Guide points need both ends.");
    if (r.kind==="connect" && r.straight && (r.bend || r.via?.length)) fail("Straight connections cannot include a bend.");
});
export const intent=z.strictObject({
    routes:z.array(route).min(1),
    roadGrade:positive.optional(),railGrade:positive.optional(),pathGrade:positive.optional(),
    clearance:positive.optional().describe("Target vertical separation between road surfaces, in metres. Default 8."),
    railClearance:positive.optional().describe("Target separation at rail crossings in metres. Default 10."),
    margin:num.nonnegative().optional(),eased:flag,
    resolve:flag.describe("Default adjusts explicit over/under crossings. True also fits unassigned crossings. False reports only.")
});
const design=z.string().uuid();
export const draft={city:city.optional().describe("Use the cached survey. Omit for an offline flat site."),
    base:design.optional().describe("Revise a previous draft by ID. Supplied named routes replace only those entries."),
    drop:z.array(name).optional(),...intent.shape,
    ground:num.optional().describe("Absolute ground level for a flat mockup."),leftHandTraffic:flag,
    map:flag,geometry:flag.describe("Include the full network model inline. export_design also returns it.")};
export const getDesign={design};
export const exportDesign={design,format:z.enum(["model","svg","intent","schema","model-schema"]).default("model")};
export const checkDesign={city,design,map:flag};
export const buildDesign={...checkDesign,allowSideEffects:flag};
export const intentSchema=()=>z.toJSONSchema(intent);

// Consumer contract for solved geometry. Do not accept these coordinates
// as build commands. Only a draft solved against the current city can build.
const xyz=point.extend({y:num});
const curve=z.array(xyz).length(4).describe("3D cubic Bézier ordered as start, control 1, control 2, end.");
const index=z.int().nonnegative();
const mode=z.enum(["road","rail","path"]);
const summary={id:name,network:name,mode,width:positive,length:num.nonnegative()};
const crossing=z.strictObject({a:name,b:name,at:xyz,stationA:num,stationB:num,existing:z.boolean(),
    above:name.nullable(),actual:num,required:positive,centreDistance:num});
export const networkModel=z.strictObject({
    schema:z.literal("noodle.network/1"), units:z.literal("m"),
    axes:z.strictObject({x:z.literal("east"),z:z.literal("north"),y:z.literal("up"),bearing:z.literal("clockwise from north")}),
    city:city.optional(),site:z.union([z.strictObject({ground:num}),z.strictObject({center:xyz,radius:positive})]),
    leftHandTraffic:z.boolean(),
    nodes:z.array(z.strictObject({id:index,at:xyz,degree:index,
        anchor:z.strictObject({edge,t:num,point:xyz}).optional()}))
        .describe("Logical junctions. A Super Node can have several physically offset road ends."),
    routes:z.array(z.union([
        z.strictObject({...summary,existing:z.literal(true),edges:z.array(z.strictObject({edge,reverse:z.boolean(),curve}))}),
        z.strictObject({...summary,estimatedWidth:z.boolean(),solvers:z.array(name),sections:z.array(index),
            start:xyz,end:xyz,startBearing:num,endBearing:num,maxGrade:num,limit:positive,peakAt:num})
    ])),
    sections:z.array(z.strictObject({id:index,route:name,network:name,mode,width:positive,forward:index,back:index,
        start:index,end:index,station:num,endStation:num,structure:z.enum(["surface","elevated","tunnel","quay-left","quay-right"]),curve}))
        .describe("Start and end index the node list. Stations are horizontal metres from the route start. Grades use percent."),
    changes:z.array(z.strictObject({route:name,station:num,target:num,peakGrade:num})),
    junctions:z.array(z.strictObject({kind:z.literal("supernode"),route:name,parent:name,at:xyz,length:num,changeInHeight:num,
        mouths:z.array(xyz),approaches:z.array(z.strictObject({route:name,width:num,mode,curves:z.array(curve)}))})),
    crossings:z.array(crossing).describe("Surface separation at the least-clear point of each contact."),
    issues:z.array(z.looseObject({kind:name,number:index,at:xyz,message:name}))
});
export const modelSchema=()=>z.toJSONSchema(networkModel,{reused:"ref"});
