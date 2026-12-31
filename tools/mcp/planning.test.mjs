import test from "node:test";
import assert from "node:assert/strict";
import { z } from "zod/v4";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { StdioClientTransport } from "@modelcontextprotocol/sdk/client/stdio.js";
import { fileURLToPath } from "node:url";
import { registerTraces, diamond, rankSites, compileLayout, placements, step } from "./fixtures.mjs";
import { corridor } from "./planning.mjs";
import { planting, sample, obstacles } from "./site.mjs";
import { framing, renderMap } from "./map.mjs";
import { plan } from "./schema.mjs";

const center = {x:0,z:0};
test("PNG site maps register the same north-up frame used by the overlay", () => {
    const site = {center,radius:250,heights:[[2,3],[5,6]],waterDepths:[[0,0],[2,0]],
        objects:[{at:{x:20,z:45},kind:"building",size:{x:16,z:25},yaw:50}],roads:[]};
    const curve = [-100,-50,50,100].map(x=>({x,z:50,y:-14}));
    const line = {width:6,mode:"rail",structure:"tunnel",curve};
    const bounds = framing([line]);
    assert.deepEqual(bounds.center,{x:0,z:50});
    assert.ok(bounds.radius>100);
    const {png,landmarks,width,height} = renderMap(site,[line]);
    const header = Buffer.from(png,"base64");
    assert.equal(header.toString("ascii",1,4),"PNG");
    assert.equal(header.readUInt32BE(16),width);
    assert.equal(header.readUInt32BE(20),height);
    const [nw,se] = landmarks;
    const marks = [nw,{u:(nw.u+se.u)/2,v:(nw.v+se.v)/2},se];
    const {steps} = registerTraces({landmarks,traces:[{network:"path",points:marks}]});
    assert.deepEqual(steps[0].points.map(({x,z})=>[x,z]),[[-250,250],[0,0],[250,-250]]);
});
test("registration preserves metric scale, orientation, offsets and translation", () => {
    const r = registerTraces({ landmarks:[{u:10,v:20,world:{x:5,z:8}}, {u:30,v:20,world:{x:5,z:48}}],
        traces:[{ network:"path", points:[{u:30,v:20},{u:10,v:30,offset:-12}] }] });
    assert.equal(r.metresPerPixel, 2);
    assert.deepEqual(r.steps[0].points,[{x:5,z:48,offset:0},{x:25,z:8,offset:-12}]);
    assert.throws(()=>registerTraces({landmarks:[{u:1,v:2},{u:1,v:2}]}));
});
test("four ground marks rectify an angled reference without assuming a constant scale", () => {
    const landmarks = [[100,0,0,400],[300,0,400,400],[400,200,400,0],[0,200,0,0]]
        .map(([u,v,x,z])=>({u,v,world:{x:x+5500,z:z-2000}}));
    const ref = {landmarks,traces:[{network:"path",points:[{u:200,v:200/3,offset:12},{u:200,v:200}]}]};
    const result = registerTraces(ref);
    assert.equal(result.metresPerPixel,undefined);
    assert.deepEqual(result.steps[0].points,[{x:5700,z:-1800,offset:12},{x:5700,z:-2000,offset:0}]);
    assert.throws(()=>registerTraces({...ref,landmarks:landmarks.slice(1)}));
    assert.throws(()=>registerTraces({...ref,landmarks:[...landmarks.slice(1),landmarks[1]]}));
    assert.throws(()=>registerTraces({...ref,landmarks:landmarks.map(p=>({...p,world:{...p.world,z:0}}))}));
});
test("two reference points locate and size the entire interchange", () => {
    const landmarks = [{u:0,v:0,world:{x:5,z:8}},{u:100,v:0,world:{x:205,z:8}}];
    const result = registerTraces({landmarks, axes:[{kind:"stack",from:{u:10,v:750},to:{u:10,v:10}}]});
    assert.deepEqual(result.steps,[{kind:"stack",center:{x:25,z:-752},yaw:90,length:1480}]);
    assert.equal(compileLayout(step.parse(result.steps[0]),false).routes.length,28);
});
test("either side of the secondary road sets the same crossing angle", () => {
    const from = {u:0,v:100}, to = {u:200,v:100};
    const landmarks = [{...from,world:{x:200,z:-740}},{...to,world:{x:200,z:740}}];
    for (const across of [{u:120,v:30},{u:80,v:170}]) {
        const request = registerTraces({landmarks,axes:[{kind:"turbine",from,to,across}]});
        const layout = step.parse(request.steps[0]);
        assert.equal(layout.crossAngle,74.055);
        assert.equal(layout.yaw,90);
        const {routes} = compileLayout(layout,false);
        const a = routes[7].points[0], b = routes[25].points.at(-1);
        const theta = Math.atan2((a.z+b.z)/2,(a.x+b.x)/2-200)*180/Math.PI;
        assert.ok(Math.abs(theta-164.055)<.01);
    }
    assert.throws(()=>registerTraces({landmarks,axes:[{kind:"stack",from,to,across:from}]}));
});
test("diamond has six intended junctions and six open ends in either traffic direction", () => {
    const input = step.parse({kind:"diamond",center,yaw:37,street:"example"});
    for (const left of [false,true]) {
        const d = step.parse(diamond(input,left));
        const degrees = new Map();
        for (const {points} of d.routes) for (const point of [points[0],points.at(-1)]) {
            const key = JSON.stringify(point);
            degrees.set(key,(degrees.get(key)??0)+1);
        }
        assert.deepEqual([...degrees.values()].sort(), [1,1,1,1,1,1,3,3,3,3,4,4]);
    }
});
test("route avoids occupied land and can pass underneath it", () => {
    const spec = {network:"path",from:{x:-150,z:0},to:{x:150,z:0},explore:90,grade:5,margin:5};
    const site = {center,radius:250,heights:[[0,0],[0,0]],objects:[]};
    assert.equal(corridor(spec,site,6).step.points.length,2);
    site.objects.push({object:"4.5",at:{...center,y:0},size:{x:30,z:30,y:12},yaw:45});
    const result = corridor(spec,site,6);
    assert.deepEqual(result.conflicts,[]);
    assert.equal(result.step.points.length,4);
    spec.from.offset = spec.to.offset = -15;
    assert.equal(corridor(spec,site,6).step.points.length,2);
});
test("corridor raises a level span across a channel and lands on both banks", () => {
    const site = {center,radius:500,objects:[],heights:[[1,1],[1,1]],
        waterDepths:Array.from({length:11},()=>[0,0,0,0,0,5,0,0,0,0,0])};
    const spec = {network:"Small Road",from:{x:-500,z:0},to:{x:500,z:0},explore:0,
        clearance:10,water:"bridge",grade:6,margin:6};
    const {step:draw,bridge,estimatedGrade} = corridor(spec,site,16);
    assert.equal(step.parse(draw).points.length,4);
    assert.equal(bridge.height,16);
    assert.ok(bridge.length>=200 && estimatedGrade<6);
    assert.ok(draw.points[1].y===16 && draw.points[2].y===16);
    assert.equal(corridor({...spec,water:"ignore"},site,16).step.points.length,2);
});
test("placement ranking keeps the requested centre if clear and moves within budget when occupied", () => {
    const site = {center,radius:1200,objects:[],heights:[[5,5],[5,5]],leftHandTraffic:false};
    const layout = step.parse({kind:"stack",center});
    const spec = {layout,explore:350,rotate:0};
    assert.deepEqual(rankSites(spec,site)[0].step.center,center);
    site.objects.push({object:"4.5",at:{x:440,z:13,y:5},size:{x:25,z:25,y:9},yaw:35});
    const [choice] = rankSites(spec,site);
    assert.deepEqual(choice.survey.conflicts,[]);
    assert.ok(choice.survey.shift>0 && choice.survey.shift<=350);
    assert.deepEqual(rankSites({...spec,explore:0},site)[0].survey.conflicts,["4.5"]);
});
test("a diamond may shorten unassigned street ends to stop before an existing crossing", () => {
    const site = {center,radius:600,objects:[],heights:[[5,5],[5,5]],leftHandTraffic:false,
        roads:[{edge:"5.1",width:16,curve:[-50,-20,20,50].map(x=>({x,y:5,z:250}))}]};
    const layout = step.parse({kind:"diamond",center,street:"Small Road"});
    const input = {layout,explore:0,rotate:0};
    const [short] = rankSites(input,site);
    assert.deepEqual(short.survey.conflicts,[]);
    assert.equal(short.step.streetLength,340);
    const [fixed] = rankSites({...input,layout:{...layout,streetLength:900}},site);
    assert.deepEqual(fixed.survey.conflicts,["5.1"]);
});
test("tree rows respect the road, rotated lots and water and repeat from a seed", () => {
    const site = {center,radius:100,heights:[[0,0],[0,0]],waterDepths:[[0,0,0],[0,0,0],[0,4,4]],
        objects:[{object:"3.4",at:{x:-40,z:-40,y:0},size:{x:12,z:36,y:10},yaw:45}],
        roads:[{edge:"2.3",width:12,curve:[-100,-40,40,100].map(x=>({x,y:0,z:0}))}]};
    const spec = step.parse({kind:"plant",assets:["5.6","6.7"],pattern:"rows",spacing:10,center,radius:70});
    const draft = planting(spec,site);
    const blocked = obstacles(site,spec.margin);
    assert.deepEqual(draft,planting(spec,site));
    assert.ok(draft.items.length>10);
    for (const {at} of draft.items) {
        assert.ok(Math.abs(at.z)>=10 && sample(site,at,site.waterDepths)<=.1);
        assert.ok(!blocked({...at,y:0}));
    }
});
test("trees avoid open cuts and overhead decks but can grow over a deep tunnel", () => {
    const road = (structure,y) => ({edge:"1.1",width:16,structure,curve:[-60,-20,20,60].map(x=>({x,y,z:0}))});
    const blocks = r=>obstacles({roads:[r],objects:[]},4,{trees:true})({...center,y:0});
    assert.ok(blocks(road("surface",-11.5)));
    assert.ok(blocks(road("elevated",18)));
    assert.ok(!blocks(road("tunnel",-12)));
});
test("very broad margins are checked without expanding the spatial grid", () => {
    const site = {objects:[{object:"1.1",at:{...center,y:0},size:{x:12,z:12,y:5},yaw:0}]};
    const hit = obstacles(site,1e20);
    assert.ok(hit({x:500,z:-1000,y:0}));
    assert.ok(!hit({x:500,z:-1000,y:20}));
});
test("nearby approach matching is opt-in and survives compilation", () => {
    for (const spec of [{kind:"stack",center},{kind:"turbine",center},{kind:"diamond",street:"Small Road",center}]) {
        assert.equal(compileLayout(step.parse(spec),false).connectWithin,undefined);
        const draft = compileLayout(step.parse({...spec,connectWithin:85}),true);
        assert.equal(step.parse(draft).connectWithin,85);
    }
});
test("fitting checks the requested approaches before moving to open land", () => {
    const layout = step.parse({kind:"stack",center,connectWithin:75});
    const requested = {step:layout,survey:{shift:0,rotation:0,steepestTerrain:0,conflicts:["8.1"]}};
    const clear = {step:{...layout,center:{x:100,z:0}},survey:{shift:100,rotation:0,steepestTerrain:0,conflicts:[]}};
    assert.deepEqual([...placements([clear,requested])],[requested,clear]);
});
test("fit can recover the centre and skew from four pairs of open approaches within the allowed range", () => {
    const wanted = step.parse({kind:"stack",center,yaw:11,crossAngle:70});
    const routes = compileLayout(wanted,false).routes;
    const roads = [];
    for (const i of [0,7,14,21]) for (const incoming of [false,true]) {
        const near = incoming ? routes[i].points[0] : routes[i+4].points.at(-1);
        const ray = [1,1.04,1.08,1.12].map(d=>({x:d*near.x,y:0,z:d*near.z}));
        const id = roads.length;
        roads.push({network:"Highway Oneway - 3 lanes",forward:3,back:0,width:16,edge:id+".1",
            start:id+".2",end:id+".3",curve:incoming ? ray.reverse() : ray});
    }
    const site = {center,radius:1000,heights:[[0,0],[0,0]],objects:[],roads};
    const layout = step.parse({kind:"stack",center:{x:52,z:35},connectWithin:55});
    const [match] = placements(rankSites({layout,rotate:25,explore:135},site));
    assert.ok(match.survey.alignedToRoads);
    assert.deepEqual(match.step.center,center);
    assert.ok(Math.abs(match.step.yaw-11)<.02 && Math.abs(match.step.crossAngle-70)<.02);
    const [fixed] = placements(rankSites({layout:{...layout,connectWithin:75,crossAngle:82},rotate:5,explore:0},site));
    assert.deepEqual(fixed.step.center,layout.center);
    assert.equal(fixed.step.crossAngle,82);
    assert.equal(fixed.step.yaw,5);
    const [still] = placements(rankSites({layout,rotate:0,explore:0},site));
    assert.deepEqual(still.step,layout);
    // One side of the main road is 70 m closer than the other. Both
    // carriageways end at each cut. The crossing is still at the origin.
    for (let i=0;i<roads.length;i++) {
        const shift = [-120,-50,-90,-90,-50,-120,-90,-90][i];
        for (const p of roads[i].curve) {
            p.x *= (740+shift)/740;
            p.z *= (740+shift)/740;
        }
    }
    const [resized] = rankSites({layout,rotate:25,explore:175},site);
    assert.ok(Math.hypot(resized.step.center.x,resized.step.center.z)<.02);
    assert.ok(Math.abs(resized.step.length-1310)<1);
    const [locked] = rankSites({layout:{...layout,length:1480},rotate:25,explore:175},site);
    assert.equal(locked.step.length,1480);
});
for (const kind of ["stack","turbine"]) test(kind+" joins sixteen forks and merges in both traffic directions", () => {
    for (const left of [false,true]) for (const tunnel of kind==="stack" ? [false,true] : [true]) {
        const spec = step.parse({ kind,center,yaw:23,...(kind==="stack" ? {tunnel} : {}) });
        const { routes } = step.parse(compileLayout(spec,left));
        const nodes = new Map();
        for (const {points} of routes) for (const i of [0,-1]) {
            const key = JSON.stringify(points.at(i));
            const arms = nodes.get(key) ?? [];
            arms.push(i);
            nodes.set(key,arms);
        }
        const forks = [...nodes.values()].filter(a => a.length > 1);
        assert.equal(forks.length,16);
        assert.equal(nodes.size,24);
        assert.ok(forks.every(a=>a.length===3 && a.includes(0) && a.includes(-1)));
        assert.equal(routes.some(r=>r.points.some(p=>p.offset<0)),tunnel);
    }
});
test("Charlotte keeps the calibrated reference geometry and separate through lines", () => {
    const prototype = step.parse({kind:"charlotte",center,corridors:[{network:"rail",offset:-32}]});
    const layout = compileLayout(prototype,true);
    assert.equal(layout.kind,"charlotte");
    assert.equal(layout.deck,11);
    assert.deepEqual(layout.routes[0].points,[{x:-874,z:0,offset:-32},{x:874,z:0,offset:-32}]);
});
test("Charlotte can shorten the approaches before a steep bank while preserving a specified length", () => {
    const grid = Array.from({length:41},(_,i)=>Array(41).fill(i>33 ? 45 : 0));
    const site = {center,radius:1000,heights:grid,objects:[]};
    const layout = step.parse({kind:"charlotte",center,corridors:[{network:"path",offset:-17}]});
    const spec = {layout,explore:0,rotate:0};
    const [short,full] = rankSites(spec,site);
    assert.equal(short.step.length,1480);
    assert.ok(short.survey.steepestTerrain===0 && full.survey.steepestTerrain>10);
    assert.equal(compileLayout(short.step,false).routes[0].points[0].x,-740);
    const fixed = rankSites({...spec,layout:{...layout,length:1748}},site);
    assert.equal(fixed.length,1);
    assert.equal(fixed[0].step.length,1748);
});
test("a single interchange request can carry two more modes through the same centre", () => {
    const layout = step.parse({kind:"stack",center,yaw:90,corridors:[
        {network:"track",offset:-27},{network:"path",offset:-12,shift:40,yaw:90,length:700}
    ]});
    const bundle = step.parse(compileLayout(layout,true));
    assert.deepEqual(bundle.routes.at(-2).points,[{x:0,z:-740,offset:-27},{x:0,z:740,offset:-27}]);
    assert.deepEqual(bundle.routes.at(-1).points,[{x:350,z:-40,offset:-12},{x:-350,z:-40,offset:-12}]);
});
test("the smoother fit keeps fork heights and only offers extra cover for automatic depth", () => {
    const request = step.parse({kind:"stack",center});
    const survey = {steepestTerrain:4};
    const choices = [...placements([{step:request,survey}])];
    assert.equal(choices.length,3);
    const fitted = compileLayout(choices[1].step,false);
    const graded = fitted.routes.filter(r=>r.profile==="smooth");
    assert.equal(graded.length,6);
    assert.ok(graded.every(r=>r.points[0].offset===0 && r.points.at(-1).offset===0));
    assert.equal(Math.min(...graded.flatMap(r=>r.points.map(p=>p.offset))),-12);
    assert.equal(choices[2].step.tunnelDepth,13);
    assert.equal([...placements([{step:{...request,tunnelDepth:11},survey}])].length,2);
    assert.equal([...placements([{step:{...request,profile:"terrain"},survey}])].length,1);
    assert.equal([...placements([{step:request,survey:{steepestTerrain:0}}])].length,1);
});
test("preview default, typed selections, explicit terrain and demolition", () => {
    const city = "a".repeat(32);
    assert.equal(z.object(plan).parse({city,steps:[{kind:"draw",network:"path",points:[center,{x:10,z:10}]}]}).apply,false);
    assert.throws(()=>step.parse({kind:"terrain",center,radius:20}));
    assert.throws(()=>step.parse({kind:"objects",items:[{action:"delete"}]}));
    assert.throws(()=>step.parse({kind:"connect",from:{edge:"1.1",t:0},to:center}));
    const curve={kind:"connect",from:{edge:"1.1",t:0},to:{edge:"2.1",t:1},bend:-4,bendAlong:12};
    assert.deepEqual(z.object(plan).parse({city,steps:[curve]}).steps[0],curve);
});
test("stdio publishes usable tools and supports reference registration without a game", async () => {
    const client = new Client({name:"test",version:"1"});
    try {
        await client.connect(new StdioClientTransport({command:process.execPath,
            args:[fileURLToPath(new URL("server.mjs",import.meta.url))]}));
        const {tools} = await client.listTools();
        assert.equal(tools.find(t=>t.name==="plan").annotations.readOnlyHint,false);
        const points = [{u:10,v:30},{u:20,v:40}];
        const response = await client.callTool({name:"align_reference",arguments:{
            landmarks:points.map((p,i)=>({...p,world:{x:100*i,z:0}})),traces:[{network:"path",points}]}});
        const mapped=JSON.parse(response.content[0].text);
        assert.equal(mapped.steps[0].points[1].x,100);
        const draft=await client.callTool({name:"draft",arguments:mapped.draft});
        assert.ok(!draft.isError,draft.content[0].text);
        const fit=JSON.parse(draft.content[0].text).referenceFit;
        assert.equal(fit.routes[0].maxError,0);
    } finally { await client.close(); }
});
