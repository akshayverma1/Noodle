#!/usr/bin/env node
// Noodle's stdio entry point. The game never opens a network listener.
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { randomUUID } from "node:crypto";
import { send } from "./mailbox.mjs";
import { compileLayout, corridor, footprintRadius, placements, projectRoutes, rankSites, registerTraces } from "./planning.mjs";
import { planting } from "./site.mjs";
import * as schema from "./schema.mjs";

const server = new McpServer({ name: "noodle", version: "0.1.0" }, {
    instructions: [
        "Design in the currently loaded Cities II city. Survey first, using overview for large sites. Work in metres, x and z on the ground, offset relative to terrain.",
        "Infer route hierarchy, travel directions, levels and style from the user's image or brief. Use a preset or a few gesture points. Let Noodle fit the curves and build the junctions.",
        "Use fit_interchange with map=true to check a proposed layout. With four pairs of open roads, supply connectWithin and a rotation budget to measure their axes. Pass the fitted step to plan.",
        "Use route_corridor for a new alignment and plan for existing road edits. A port's to list indexes the other ports from zero. A map shows buried routes as dashed lines.",
        "Look at affected assets, grade and lane routes before applying. Preserve existing structures unless asked to change them. Never assume a batch rolled back. Survey and capture to verify."
    ].join(" ")
});
let surveyed, lastMap;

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

tool("survey", "Start here. Survey a square around the camera or x,z centre in metres. Returns a city token, road cubic points, lane counts, structure footprints and terrain grid from minimum z to maximum z, each row increasing x. y is absolute height. Use a small radius for dense areas.", schema.survey,
    async (input, options) => {
        const site = await send("survey", input, options);
        if (!site.error) surveyed = {city:site.city,left:site.leftHandTraffic};
        return site;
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

tool("align_reference", "Turn image marks into steps. For a capture or map, supply its view ID. For an external image, match two landmarks to world coordinates, or four ground points for perspective. Mark a stack, turbine or diamond by its main axis, optionally mark the cross road, or trace a few points in travel order. Pixel v grows down. Supply offsets for bridges or tunnels.", schema.reference,
    async (spec,options)=>{
        if (!spec.view) return registerTraces(spec);
        if (spec.landmarks) throw new Error("Choose the game view or two landmarks.");
        if (!surveyed) throw new Error("Survey the current city in this session first.");
        if (spec.view===lastMap?.view && lastMap.city===surveyed.city)
            return registerTraces({...spec,landmarks:lastMap.landmarks});
        const pixels = [...spec.axes.flatMap(a=>a.across ? [a.from,a.to,a.across] : [a.from,a.to]),
            ...spec.traces.flatMap(t=>t.points)];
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
async function mapOf(city,options,curves,area) {
    const {framing,renderMap} = await import("./map.mjs");
    const frame = area ?? framing(curves);
    const site = await surveySite(city,frame.center,frame.radius,options);
    const {landmarks,...image} = renderMap(site,curves);
    const view = randomUUID();
    lastMap = {city,landmarks,view};
    return {...image,view,landmarks};
}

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

tool("fit_interchange", "Find and preview a stack, turbine or diamond near a chosen centre. The tighter charlotte variant usually needs Anarchy. Scores terrain, water and occupied land. Tries up to four locations and can smooth the ramp profiles. Returns a plan step. Does not apply changes or terraform.", schema.fit,
    async (spec, options) => {
        const {city,layout,explore} = spec;
        const site = await surveySite(city,layout.center,footprintRadius(layout)+explore+(layout.connectWithin ?? 0)+30,options);
        const ranked = rankSites(spec,site);
        const attempts = [];
        let best;
        for (const {step,survey} of placements(ranked)) {
            const result = await send("plan",{steps:[compileLayout(step,site.leftHandTraffic)],city,apply:false,map:spec.map},options);
            const preview = result.steps?.[0];
            if (!preview) throw new Error(result.error ?? "No preview from the game.");
            preview.kind = layout.kind;
            attempts.push({center:step.center,yaw:step.yaw,length:step.length,crossAngle:step.crossAngle,profile:step.profile,tunnelDepth:step.tunnelDepth,
                streetLength:step.streetLength,connections:preview.connections?.length,maxGrade:preview.maxGrade,
                status:result.error ?? preview.status,problems:preview.problems?.slice(0,3)});
            if (result.error) continue;
            const extra = layout.corridors?.length ?? 0;
            const baseEnds = layout.kind==="diamond" ? 6 : 8;
            const complete = !preview.checkTrafficAt && preview.openEnds===baseEnds+2*extra &&
                (layout.kind==="diamond" ? preview.junctions===6 && preview.carRoutes>=14 :
                    preview.junctions===16 && preview.carRoutes>=12);
            const loose = layout.connectWithin ? Math.max(0,baseEnds-preview.connections.length) : 0;
            const score = (preview.review ? 1000 : 0) + (preview.nearBuildings?.length ?? 0)*100 +
                (complete ? 0 : 500) + loose*10 + Math.max(0,preview.maxGrade-10);
            if (!best || best.score>score) best = {score,step,survey,preview,anarchy:result.anarchy};
            if (score===0) break;
        }
        if (!best) return {error:"No placement passed the game's preview.",attempts,survey:ranked[0].survey};
        const {score,...accepted} = best;
        if (accepted.preview.connections?.length) {
            const joined = new Set(accepted.preview.connections.map(c=>c.edge));
            accepted.survey.conflicts = accepted.survey.conflicts.filter(id=>!joined.has(id));
        }
        return withMap({...accepted,attempts},city,[accepted.preview],options);
    });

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

tool("plan", "Preview by default. Apply steps sequentially with apply=true. Stops at the first error and keeps earlier edits. Previews evaluate each step independently in the current city. Use bundle for a combined layout with shared endpoints, draw for automatic junctions, connect for existing roads, ramp for a branch, loop for a self-crossing link. Stack builds a four-level interchange, turbine a sweeping four-arm design, diamond a highway and cross street. Use plant for trees, objects for individual buildings or props and terrain for a soft grading brush. Terrain previews report targets. Planting surveys again after previous steps are built.", schema.plan,
    async ({ steps, city, apply, map }, options) => {
        if (surveyed?.city!==city) throw new Error("Survey the current city in this session first.");
        const {left} = surveyed;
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
                    } else compiled.push(compileLayout(s,left));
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
