#!/usr/bin/env node
// Noodle's stdio entry point. The game never opens a network listener.
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { randomUUID } from "node:crypto";
import { send } from "./mailbox.mjs";
import { corridor, projectRoutes, registerTraces } from "./planning.mjs";
import { planting } from "./site.mjs";
import * as schema from "./schema.mjs";
import * as draftSchema from "./design-schema.mjs";
import { brief, design, drawing, flat, mergeIntent, operation } from "./model.mjs";
import { nativeReview } from "./native-review.mjs";

const server = new McpServer({ name: "noodle", version: "0.1.0" }, {
    instructions: [
        "Design in the currently loaded Cities II city. Survey first, using overview for large sites. Work in metres, x and z on the ground, offset relative to terrain.",
        "Read the user's brief and images to choose the topology. Use locate for place names, survey for existing edges, and draft for a custom graph of named routes. Use distance along a named route instead of hand-placing nodes.",
        "Read numbered clearance, grade, building and barrier reports. Use review_design on a draft before build_design. When a fork needs a Super Node, keep its original taper. Use plan for individual in-game tool actions.",
        "Use route_corridor for a new alignment and plan for existing road edits. A port's to list indexes the other ports from zero. A map shows buried routes as dashed lines.",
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

tool("locate", "Find a named district, road, building, bridge or the player's Site brush. Returns matches with map bounds and compass directions. Look up a district first, then use near with kind bridge to find a crossing nearby. No camera movement.",schema.locate,
    async ({map,...input},options)=>{
        const result = await send("locate",input,options);
        const candidate = result.matches?.[0];
        if (candidate && map) Object.assign(result,await mapOf(result.city,options,[],candidate));
        return result;
    });

tool("survey", "Survey around the camera, coordinates or Site brush. Returns city, live road IDs, names, lanes, cubic curves, structures and terrain. North is +Z and east is +X. Cache a detailed site for drafts with compact=true. Overview only counts open ends and assets.", schema.survey,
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

tool("align_reference", "Turn image marks into steps. For a capture or map, supply its view ID. For an external image, match two landmarks to world coordinates, or four ground points for perspective. Trace a few representative points in travel order. Pixel v grows down. Supply offsets for bridges or tunnels.", schema.reference,
    async (spec,options)=>{
        if (!spec.view) return registerTraces(spec);
        if (spec.landmarks) throw new Error("Choose the game view or two landmarks.");
        if (!surveyed) throw new Error("Survey the current city in this session first.");
        if (spec.view===lastMap?.view && lastMap.city===surveyed.city)
            return registerTraces({...spec,landmarks:lastMap.landmarks});
        const pixels = spec.traces.flatMap(t=>t.points);
        const projected = await send("project",{city:surveyed.city,view:spec.view,pixels},options);
        if (projected.error) return projected;
        const positions = new Map(pixels.map((p,i)=>[p,projected.points[i]]));
        return {steps:projectRoutes(spec,p=>({...positions.get(p),offset:p.offset ?? 0}))};
    });

async function surveySite(city,center,radius,options,trees = false) {
    const site = await send("survey", { center, radius, samples: 97, trees }, options);
    if (site.error) throw new Error(site.error);
    if (site.city !== city) throw new Error("Survey the current city first.");
    return site;
}

// The game stays responsible for the fitted curves. Render the chosen
// preview only, and keep its potentially large arrays out of the model input.
async function siteMap(site,curves=[],issues=[],area=site) {
    const {renderMap} = await import("./map.mjs");
    const {landmarks,...image} = renderMap(site,curves,area,issues);
    const view=randomUUID();
    lastMap={city:site.city,landmarks,view};
    return {...image,view,landmarks};
}
async function mapOf(city,options,curves,area) {
    const {framing,renderMap} = await import("./map.mjs");
    const frame = area ?? framing(curves);
    const site = await surveySite(city,frame.center,frame.radius,options);
    return siteMap(site,curves);
}

tool("draft","Fast, read-only Noodle.Core mockup. Omit city for flat ground or reuse a detailed survey. Compose named connect, extend, ramp, follow and loop routes. An existing route can use a street name and compass direction or surveyed edge IDs. Set over/under to resolve crossings before a game preview. Returns stations, grades, crossings, timed changes and numbered issues. Revise a base draft with only changed routes.",draftSchema.draft,
    async ({city,base,drop,map,geometry,ground,leftHandTraffic,...changes})=>{
        const start=performance.now();
        const previous=base && current(base);
        const target=city ?? previous?.site.city;
        const site=city ? surveyed : previous?.site ?? flat(ground,leftHandTraffic);
        if (!site || site.city!==target || !site.roads)
            throw new Error("Survey the site in this session first with compact=true or overview=false.");
        const spec=mergeIntent(previous?.spec,{...(!previous && site.defaults),...changes},drop);
        const model=await design(spec,site);
        const id=randomUUID();
        drafts.set(id,{site,spec,model});
        while (drafts.size>32) drafts.delete(drafts.keys().next().value);
        const result={design:id,solveMs:Math.round(performance.now()-start),stage:"mockup",...brief(model)};
        if (geometry) result.model=model;
        if (map) {
            const lines=drawing(model);
            const {framing}=await import("./map.mjs");
            Object.assign(result,await siteMap(site,lines,model.issues,lines.length ? framing(lines) : site));
        }
        return result;
    });

tool("export_design","Export editable intent or the solved 3D model with logical nodes, cubic curves, clearances and issues. Use schema for input JSON Schema, model-schema for output JSON Schema, or svg for a layered plan.",draftSchema.exportDesign,
    async ({design:id,format})=>{
        const {model,site,spec}=current(id);
        if (format==="svg") return {svg:(await import("./svg.mjs")).svg(model,site)};
        if (format==="intent") return {intent:spec};
        if (format==="schema") return {schema:draftSchema.intentSchema()};
        if (format==="model-schema") return {schema:draftSchema.modelSchema()};
        return {model};
    });

async function gameDesign({city,design:id,map,allowSideEffects},options,apply) {
    const record=current(id), {model}=record;
    if (city!==model.city || city!==surveyed?.city) throw new Error("Draft against a survey of the loaded city first.");
    const result=await send("plan",{city,apply,map:true,steps:[operation(model,allowSideEffects)]},{...options,timeout:120000});
    const preview=result.steps?.[0];
    result.design=id;
    result.stage=preview?.applied ? "built" : "game preview";
    result.advisories=model.issues;
    if (preview?.alignment) {
        const curves=preview.alignment;
        delete preview.alignment;
        try {
            result.measured=await nativeReview(record,curves);
            if (map) {
                const {framing}=await import("./map.mjs");
                Object.assign(result,await siteMap(record.site,curves,result.measured.issues,framing(curves)));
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
