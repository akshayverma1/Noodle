#!/usr/bin/env node
// Noodle's stdio entry point. The game never opens a network listener.
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { randomUUID } from "node:crypto";
import { send } from "./mailbox.mjs";
import { corridor } from "./planning.mjs";
import { corridorReport, corridorSummary, junctionSteering } from "./corridor.mjs";
import { registerTraces, referenceFit } from "./reference.mjs";
import { planting } from "./site.mjs";
import * as schema from "./schema.mjs";
import * as draftSchema from "./design-schema.mjs";
import { brief, design, drawing, flat, mergeIntent, operation } from "./model.mjs";
import { nativeReview, measuredModel } from "./native-review.mjs";
import { checkColumns, seatColumns } from "./supports.mjs";
import { bindIntent, exportIntent } from "./bindings.mjs";
import { readProject, snapshot } from "./project.mjs";

// File access is selected at process startup only. The offline server
// exposes no game operations and accepts no file paths through MCP.
const project=process.argv[2]==="--project" ? await readProject(process.argv[3]) : undefined;

const server = new McpServer({ name: "noodle", version: "0.1.0" }, {
    instructions: project ?
        "Offline Noodle project. Call draft with no arguments to reopen the network or change named routes and junctions. Review and export designs without running Cities II." : [
        "Design in the currently loaded Cities II city. Survey first, using overview for large sites. Work in metres, x and z on the ground, offset relative to terrain.",
        "Read the user's brief and images to choose the topology. Use locate for place names, survey for existing edges, and draft for a custom graph of named routes. Use distance along a named route instead of hand-placing nodes.",
        "For a reference image, mark each route in travel order with align_reference. Check referenceFit for unexpected crossings and drift before changing heights. If two exits cross in the wrong order, check which side of the junction they leave and their order across it.",
        "Use auto for a gentle connection. Name the through route and leave branch bearings free for a fork. Use slide only where a takeoff may shift. Start with the small default shoulder gap. Follow the parent with ramp along until a point or auto, then diverge. Check later widening and crossings before increasing the gap at the fork.",
        "Check groundOffset at shared junctions. A deep open cut can show through the pavement. For a surface fork, try shifting the split along the slope or adjusting the junction grade. Inspect the low point and both ends after building. Keep any requested spot grading separate from the network.",
        "Read numbered clearance, grade, building and barrier reports. Use review_design on a draft before build_design. When a fork needs a Super Node, keep its original taper. Use plan for individual in-game tool actions.",
        "Use route_corridor for a new alignment and plan for existing road edits. A port's to list indexes the other ports from zero.",
        "Link consecutive Connect routes in corridors to continue highways and tracks through forks. Check laneChecks for unexplained lane gains, retained approaches and shoulderGaps. Keep ramps close at the fork and diverge later. Compare junctionSteering after review_design, including side branches. Prefer less steering back unless the reference needs an S. Use export_design with source game, format png or svg and junctions for close-ups. Markings are schematic.",
        "Look at affected assets, grade and lane routes before applying. Preserve existing structures unless asked to change them. Never assume a batch rolled back. Survey and capture to verify."
    ].join(" ")
});
let surveyed, lastMap;
const drafts = new Map();
const current = id => {
    const record=drafts.get(id);
    if (!record) throw new Error("Draft expired. Submit its intent again in this session.");
    return record;
};

function tool(name, description, inputSchema, run, readOnlyHint = true) {
    if (project && name!=="draft" && name!=="export_design" && name!=="align_reference") return;
    server.registerTool(name, { description, inputSchema, annotations: { readOnlyHint, openWorldHint: false } },
        async (input, { signal }) => {
            try {
                const { jpeg, png, ...data } = await run(input, { signal });
                const content = [{ type: "text", text: JSON.stringify(data) }];
                if (jpeg) content.push({ type: "image", mimeType: "image/jpeg", data: jpeg });
                if (png) content.push({ type: "image", mimeType: "image/png", data: png });
                return { content, isError: !!data.error };
            } catch (error) {
                return { isError: true, content: [{ type: "text", text: error.message }] };
            }
        });
}

tool("locate", "Find a named district, road, building, bridge or the area marked in the AI panel. Returns matches with map bounds and compass directions. Look up a district first, then use near with kind bridge to find a crossing nearby. No camera movement.",schema.locate,
    async ({map,...input},options)=>{
        const result = await send("locate",input,options);
        const candidate = result.matches?.[0];
        if (candidate && map) Object.assign(result,await mapOf(result.city,options,[],candidate));
        return result;
    });

tool("survey", "Survey around the camera, coordinates or the area marked in the AI panel. Returns city, live road IDs, names, lanes, cubic curves, structures and terrain. North is +Z and east is +X. Cache a detailed site for drafts with compact=true. Overview only counts open ends and assets.", schema.survey,
    async (input, options) => {
        const site = await send("survey", {...input,overview:input.compact ? false : input.overview}, options);
        if (site.error) return site;
        surveyed=site;
        const {catalog,roads,objects,heights,waterDepths,...summary}=site;
        let result = input.compact ? {...summary,sections:roads.length,objects:objects.length,
            selected:roads.filter(e=>e.selected).map(e=>e.edge)} : { ...site,catalog:undefined };
        if (input.map) Object.assign(result, roads ? await siteMap(site) : await mapOf(site.city,options,[],site));
        return result;
    });

tool("catalog", "Search currently available roads, rail, paths or static objects by name. Use network or asset in plan.", schema.catalog,
    async ({ skip, limit, ...input }, options) => {
        const result = await send("catalog", input, options);
        if (result.error) return result;
        if (input.query) {
            const query = input.query.toLowerCase();
            const rank = r => {
                const name = (r.name ?? r.network).toLowerCase();
                return name===query ? 0 : name.startsWith(query) ? 1 : 2;
            };
            result.items.sort((a,b)=>rank(a)-rank(b));
        }
        return { total: result.items.length, items: result.items.slice(skip, skip+limit) };
    });

tool("inspect_routes", "Check the live lane graph for a list of sections or a square around a centre. Reports grade, bridges, tunnels, directed routes and open ports you can use as anchors. Ports and routes are relative to the selected sections. This checks lane connectivity, not simulated traffic.", schema.inspect,
    (spec,options)=>send("inspect_routes",spec,options));

tool("align_reference", "Map image pixels to editable routes. Match two landmarks for a plan or four for perspective, or use a capture view. Mark each route in travel order and link shared ends explicitly. Use corridors to align through routes across forks. Use ramp with a release mark to follow a curved parent, loop for a crossing turn or follow for parallel tracks. Pixel v grows down. Pass the returned draft to draft with the survey city if available. Keep reference to check drift and crossing changes. Draw steps remain available for single lines.", draftSchema.reference,
    async (spec,options)=>{
        if (!spec.view) return registerTraces(spec);
        if (spec.landmarks) throw new Error("Choose a view or landmarks.");
        if (project) throw new Error("Use landmarks to align an image in an offline project.");
        if (!surveyed) throw new Error("Survey the current city in this session first.");
        if (spec.view===lastMap?.view && lastMap.city===surveyed.city)
            return registerTraces({...spec,landmarks:lastMap.landmarks});
        const pixels = spec.traces.flatMap(t=>t.points).concat((spec.junctions??[]).flatMap(j=>[j.back,j.front]));
        const projected = await send("project",{city:surveyed.city,view:spec.view,pixels},options);
        if (projected.error) return projected;
        const positions = new Map(pixels.map((p,i)=>[p,projected.points[i]]));
        return registerTraces(spec,p=>positions.get(p));
    });

async function surveySite(city,center,radius,options,trees = false) {
    const site = await send("survey", { center, radius, samples: 97, trees }, options);
    if (site.error) throw new Error(site.error);
    if (site.city !== city) throw new Error("Survey the current city first.");
    return site;
}

// The game stays responsible for the fitted curves. Render the chosen
// preview only, and keep its potentially large arrays out of the model input.
async function siteMap(site,curves=[],issues=[],area=site,routes=[]) {
    const {renderMap} = await import("./map.mjs");
    const {landmarks,...image} = renderMap(site,curves,area,issues,routes);
    const view=randomUUID();
    lastMap={city:site.city,landmarks,view};
    return {...image,view,landmarks};
}
async function mapOf(city,options,curves,area) {
    const {framing} = await import("./map.mjs");
    const frame = area ?? framing(curves);
    const site = await surveySite(city,frame.center,frame.radius,options);
    return siteMap(site,curves);
}

tool("draft","Fast, read-only Noodle.Core mockup. Omit city for flat ground or reuse a detailed survey. Compose named connect, extend, ramp, follow and loop routes. Specify lanes in route order and laneChanges by station. Inspect laneRuns and directional laneChecks for shared or missing lanes. Group consecutive Connect routes in corridors to keep the curve through forks and switches. Check corridor counterTurn and lane paths on preview. Existing routes can use a street name and compass direction or surveyed edge IDs. Set over/under to resolve crossings. Returns grades, crossings and numbered issues. Revise a base draft with only the changes.",draftSchema.draft,
    async ({city,base,drop,map,geometry,ground,leftHandTraffic,...changes})=>{
        const start=performance.now();
        if (project && (city || ground!=null || leftHandTraffic!=null))
            throw new Error("This offline session uses the saved project's site and driving side.");
        const previous=base ? current(base) : project && {site:project.site,spec:project.intent};
        const target=city ?? previous?.site.city;
        const site=city ? surveyed : previous?.site ?? flat(ground,leftHandTraffic);
        if (!site || site.city!==target || !site.roads)
            throw new Error("Survey the site in this session first with compact=true or overview=false.");
        const baseSpec=previous && previous.site!==site ? exportIntent(previous.spec,previous.site) : previous?.spec;
        const spec=bindIntent(mergeIntent(baseSpec,{...(!previous && site.defaults),...changes},drop),site);
        const model=await design(spec,site);
        const id=randomUUID();
        drafts.set(id,{site,spec,model});
        while (drafts.size>32) drafts.delete(drafts.keys().next().value);
        const result={design:id,solveMs:Math.round(performance.now()-start),stage:"mockup",...brief(model)};
        if (spec.reference?.length) result.referenceFit=referenceFit(model,spec.reference);
        if (geometry) result.model=model;
        if (map) {
            const lines=drawing(model,site);
            const {framing}=await import("./map.mjs");
            Object.assign(result,await siteMap(site,lines,model.issues,lines.length ? framing(lines) : site,model.routes));
        }
        return result;
    });

tool("export_design","Export an editable project, intent, schema, model-schema or solved 3D model. Use svg for a layered plan or png for an image. List junctions for lane close-ups. Choose source game after reviewing to use actual lane curves. A project includes the cached survey for server.mjs --project file.json.",draftSchema.exportDesign,
    async ({design:id,format,source,showReference,junctions})=>{
        const {model:draft,site,spec,measured}=current(id);
        const model=source==="game" ? measured : draft;
        if (!model && (format==="svg" || format==="png" || format==="model"))
            throw new Error("Run review_design or build_design successfully before exporting game geometry.");
        if (format==="svg" || format==="png") {
            const {svg,sheetPng}=await import("./svg.mjs");
            const sheet=svg(model,site,showReference?spec.reference:undefined,junctions);
            return format==="png"?sheetPng(sheet):{svg:sheet};
        }
        if (format==="intent") return {intent:exportIntent(spec,site)};
        if (format==="project") return {project:snapshot(spec,site)};
        if (format==="schema") return {schema:draftSchema.intentSchema()};
        if (format==="model-schema") return {schema:draftSchema.modelSchema()};
        return {model};
    });

async function gameDesign({city,design:id,map,geometry,allowSideEffects},options,apply) {
    const record=current(id), {model}=record;
    if (city!==model.city || city!==surveyed?.city) throw new Error("Draft against a survey of the loaded city first.");
    const adjust=record.spec.supports==="slide" || (record.spec.supports==null && record.spec.resolve===true);
    const op=operation(model,allowSideEffects);
    if (adjust && apply) op.seatSupports=true;
    record.measured=undefined;
    const result=await send("plan",{city,apply,map:true,steps:[op]},{...options,timeout:120000});
    const preview=result.steps?.[0];
    result.design=id;
    result.stage=preview?.applied ? "built" : "game preview";
    result.advisories=model.issues;
    if (preview?.alignment) {
        const curves=preview.alignment;
        const lanes=preview.built?.laneGeometry??preview.laneGeometry;
        const columns=preview.built?.supports ?? preview.supports;
        const batch=preview.built?.supportBatch;
        if (preview.built) delete preview.built.supportBatch;
        if (!geometry) {
            delete preview.alignment;
            delete preview.supports;
            delete preview.laneGeometry;
            if (preview.built) {
                delete preview.built.supports;
                delete preview.built.laneGeometry;
            }
        }
        try {
            result.measured=await nativeReview(record,curves,preview.built?.junctionProfiles??preview.junctionProfiles);
            let actual=columns;
            if (columns && result.measured.issues) {
                const check=(items,issues)=>checkColumns(model,record.site,curves,items,issues);
                const before=[];
                const original=check(columns,before);
                const report={...original,stage:preview.applied ? "built" : "preview"};
                if (adjust && result.anarchy && original.conflicts && (!apply || batch)) {
                    const {proposed,changes}=seatColumns(model,record.site,curves,columns);
                    if (changes.length) {
                        report.originalConflicts=original.conflicts;
                        if (geometry) report.originalIssues=before;
                        if (!apply) {
                            actual=proposed;
                            report.stage="proposed";
                            report.proposed=changes.length;
                            if (geometry) preview.proposedSupports=proposed;
                        } else {
                            // Only this build's new supports can move. The game
                            // has already built, so surface that fact on failure.
                            try {
                                const readback=await send("seatSupports",{city,batch,moves:changes.flat()},options);
                                if (readback.error || !readback.supports) throw new Error(readback.error??"No readback.");
                                actual=readback.supports;
                                report.adjusted=changes.length;
                                if (geometry) preview.built.supports=actual;
                            } catch (e) {
                                result.supportWarning="The network was built. Survey supports before retrying. "+e.message;
                            }
                        }
                    }
                }
                result.measured.supports={...report,...check(actual,result.measured.issues)};
            }
            record.measured=measuredModel(model,curves,result.measured,actual,preview.applied?"built":"preview",lanes);
            if (record.measured?.laneGeometry)
                result.measured.junctionSteering=record.measured.junctionSteering=await junctionSteering(record.measured,record.site);
            if (record.measured && record.spec.corridors?.length) {
                record.measured.corridors=await corridorReport(record.measured,record.spec);
                result.measured.corridors=corridorSummary(record.measured.corridors);
            }
            if (record.measured && record.spec.reference?.length)
                result.measured.referenceFit=referenceFit(record.measured,record.spec.reference);
            if (map) {
                const {framing}=await import("./map.mjs");
                const lines=record.measured ? drawing(record.measured,record.site) : curves;
                Object.assign(result,await siteMap(record.site,lines,result.measured.issues??[],framing(lines),record.measured?.routes));
            }
        } catch (e) { result.reviewWarning=e.message; }
    }
    return result;
}
tool("review_design","Run the game's native temporary preview of one solved custom network. Inspect costs, affected structures and lane connectivity. Leaves the city unchanged.",draftSchema.checkDesign,
    (args,options)=>gameDesign(args,options,false));
tool("build_design","Apply this exact city draft as one native preview and build. Only allow side effects after reviewing them.",draftSchema.buildDesign,
    (args,options)=>gameDesign(args,options,true),false);

async function withMap(result,city,steps,options) {
    const curves = [];
    for (const s of steps) if (s.alignment) {
        curves.push(...s.alignment);
        delete s.alignment;
    }
    if (curves.length) {
        try { Object.assign(result,await mapOf(city,options,curves)); }
        catch (error) { result.mapWarning = error.message; }
    }
    return result;
}

tool("route_corridor", "Propose a terrain-aware Draw between free points, ranking alternatives around buildings and props. Avoid water by default or choose bridge for a raised span. Returns estimates along the sampled corridor. Preview the fitted curve with plan before building.", schema.corridor,
    async (spec, options) => {
        const { from, to, explore, network } = spec;
        const center = { x: (from.x + to.x)/2, z: (from.z + to.z)/2 };
        const radius = explore + Math.hypot(to.x-from.x, to.z-from.z)/2;
        if (!radius) throw new Error("Choose distinct endpoints.");
        const site = await surveySite(spec.city,center,radius,options);
        const catalog = await send("catalog", { city: spec.city, kind: "networks" }, options);
        if (catalog.error) return catalog;
        const match = catalog.items.find(r => r.network === network || r.label === network);
        const lanes = /^highway-([1-5])$/.exec(network);
        const width = match?.width ?? (lanes ? 4 * Number(lanes[1]) + 6 : network === "path" ? 4 : null);
        if (!width) throw new Error("Select a network from the catalog.");
        return corridor(spec, site, width);
    });

tool("plan", "Preview by default. Apply steps sequentially with apply=true. Stops at the first error and keeps earlier edits. Previews evaluate each step independently in the current city. Use bundle for a combined layout with shared endpoints, draw for automatic junctions, connect for existing roads, ramp for a branch, loop for a self-crossing link. Use draft for custom interchanges. Supernode joins logical nodes and keeps the approach curves. Separate detaches selected arms. Remove deletes exact surveyed edges. Use plant for trees, objects for individual buildings or props and terrain for a soft grading brush. Terrain previews report targets. Planting surveys again after previous steps are built.", schema.plan,
    async ({ steps, city, apply, map }, options) => {
        if (surveyed?.city!==city) throw new Error("Survey the current city in this session first.");
        const result = {city,steps:[]};
        try {
            for (let i = 0; i<steps.length;) {
                // Resolve planting against the roads and lots that survived
                // the previous Apply. Keep ordinary road edits in one batch.
                const compiled = [], first = i;
                do {
                    const s = steps[i++];
                    if (s.kind==="plant") {
                        const site = await surveySite(city,s.center,s.radius+s.margin+20,options,true);
                        compiled.push(planting(s,site));
                    } else compiled.push(s);
                } while (i<steps.length && (!apply || steps[i].kind!=="plant"));
                const batch = await send("plan",{steps:compiled,city,apply,map},{...options,timeout:120000});
                result.anarchy = batch.anarchy;
                for (const item of batch.steps ?? []) {
                    item.kind = steps[result.steps.length].kind;
                    result.steps.push(item);
                }
                if (batch.error || batch.steps?.length!==i-first) {
                    result.error = batch.error ?? "The plan stopped early. Survey again before continuing.";
                    break;
                }
            }
        } catch (error) {
            result.error = error.message;
        }
        return withMap(result,city,result.steps,options);
    }, false);

tool("capture", "Capture the game viewport or request a top-down survey with map=true. Supplying center for a screenshot moves the camera. Width is in metres, pitch 88 is overhead. Returns image dimensions and a view ID for align_reference.", schema.capture,
    (input,options) => input.map ? mapOf(input.city,options,[],{center:input.center,radius:input.width/2}) :
        send("capture",input,options), false);

await server.connect(new StdioServerTransport());
