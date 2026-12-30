import test from "node:test";
import assert from "node:assert/strict";
import { fileURLToPath } from "node:url";
import { mkdtemp, rmdir, unlink, writeFile } from "node:fs/promises";
import { join } from "node:path";
import { tmpdir } from "node:os";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { StdioClientTransport } from "@modelcontextprotocol/sdk/client/stdio.js";
import { intent, intentSchema, networkModel } from "./design-schema.mjs";
import { design, flat, mergeIntent, operation } from "./model.mjs";
import { measure, station, portion, tangent } from "./curve.mjs";
import { step } from "./schema.mjs";
import { svg } from "./svg.mjs";
import { bindIntent, exportIntent } from "./bindings.mjs";
import { snapshot } from "./project.mjs";

const road = {id:"ramp",kind:"connect",network:"highway-1",from:{x:-600,z:5,y:2},to:{x:600,z:-5,y:2}};
const rail = {id:"rail",kind:"connect",network:"Double Train Track",from:{x:0,z:-500},to:{x:0,z:500}};
const highway = {id:"highway",kind:"connect",network:"highway-3",from:{x:-600,z:0,y:12},to:{x:600,z:40,y:12},bend:25};
const exit = {id:"exit",kind:"ramp",network:"highway-1",from:{route:"highway",at:210},follow:true,taper:148};
const site=flat();
const main = (model,id)=>model.routes.find(r=>r.id===id);
const surveyed = {edge:"25.1",network:"highway-1",width:10,mode:"road",start:"a",end:"b",
    curve:[0,20,40,60].map(x=>({x,z:0,y:5}))};
test("editable exports follow the same curves when the game reassigns edge IDs",async()=>{
    const s={...flat(),roads:[surveyed]};
    const spec={routes:[{kind:"extend",id:"branch",network:surveyed.network,from:{edge:"25.1",t:1},length:120}]};
    const saved=intent.parse(exportIntent(spec,s));
    const shape=await design(spec,s);
    const renamed={...surveyed,edge:"311.7"};
    const rebuilt=await design(saved,{...s,roads:[renamed,{...surveyed,curve:surveyed.curve.map(p=>({...p,y:40}))}]});
    assert.equal(rebuilt.nodes[0].anchor.edge,renamed.edge);
    assert.deepEqual(rebuilt.sections,shape.sections);
    assert.equal(saved.routes[0].from.edge,surveyed.edge);
    assert.ok(intentSchema().properties.bindings);
    assert.deepEqual(exportIntent({routes:[rail]},s),{routes:[rail]});
});
test("bindings cover junctions, chains and crossing constraints, leaving route names alone",()=>{
    const host={edge:"25.1",t:0};
    const spec={routes:[{id:"25.2",kind:"existing",edges:[host.edge]},
        {...road,from:host,to:host,over:["25.2"],under:[host.edge]}],
        junctions:[{id:"deck",at:host,bearing:"east"}]};
    const saved=exportIntent(spec,{roads:[surveyed]});
    assert.equal(saved.bindings.length,1);
    const next=bindIntent(saved,{roads:[{...surveyed,edge:"11.3"}]});
    assert.deepEqual(next.routes[0].edges,["11.3"]);
    assert.deepEqual(next.routes[1].over,["25.2"]);
    assert.deepEqual(next.routes[1].under,["11.3"]);
    for (const end of [next.junctions[0].at,next.routes[1].to,next.routes[1].from])
        assert.equal(end.edge,"11.3");
});
test("changed or ambiguous approaches cannot silently reattach a saved intent",()=>{
    const saved=exportIntent({routes:[{...road,to:{edge:surveyed.edge,t:1}}]},{roads:[surveyed]});
    const moved=structuredClone(surveyed);
    moved.curve[1].y+=.1;
    for (const r of [moved,{...surveyed,network:"highway-2"},{...surveyed,curve:surveyed.curve.slice().reverse()}])
        assert.throws(()=>bindIntent(saved,{roads:[r]}),/No section matches/);
    assert.throws(()=>bindIntent(saved,{roads:[surveyed,{...surveyed,edge:"201.2"}]}),/Several sections/);
    assert.deepEqual(bindIntent({...saved,routes:[road]},flat()),{routes:[road]});
});
test("conflicting rail and road decks have named, metric, numbered diagnostics",async()=>{
    const model=await design({routes:[road,rail]});
    assert.equal(model.issues.length,1);
    const [issue]=model.issues;
    assert.equal(issue.kind,"clearance");
    assert.equal(issue.required,10);
    assert.equal(issue.actual,2);
    assert.ok(Math.abs(issue.stationA-600)<.2);
    assert.ok(Math.abs(issue.at.x)<.2);
    assert.equal(main(model,"rail").limit,1.5);
    assert.equal(main(model,"ramp").limit,6);
});
test("explicit layer order can be solved in one request without moving the rail",async()=>{
    const model=await design({routes:[{...road,over:["rail"]},rail]});
    assert.equal(model.changes.length,1);
    assert.equal(model.changes[0].route,"ramp");
    assert.equal(model.issues.length,0);
    assert.equal(main(model,"rail").maxGrade,0);
    assert.ok(main(model,"ramp").maxGrade<6);
    assert.ok(model.crossings[0].actual>=10);
    assert.equal(main(model,"ramp").start.y,2);
    assert.equal(main(model,"ramp").end.y,2);
});
test("fixed layers get advice instead of a silent reroute",async()=>{
    const m=await design({resolve:true,routes:[{...road,lockHeight:true},{...rail,lockHeight:true}]});
    assert.equal(m.changes.length,0);
    assert.equal(m.issues[0].kind,"clearance");
    const fixed=await design({routes:[{...road,under:["rail"]},rail],resolve:false});
    assert.equal(fixed.issues[0].kind,"layer-order");
});
test("rail and highway grade targets stay independent",async()=>{
    const m=await design({routes:[{...rail,grade:2.4},{...road,grade:4}]});
    assert.deepEqual(m.issues.filter(i=>i.kind==="grade").map(i=>i.route),["rail"]);
    const eased=await design({routes:[{...rail,grade:2.4,maxGrade:2.5}]});
    assert.equal(eased.issues.length,0);
});
test("existing networks and rotated building footprints take part in the same review",async()=>{
    const r=await design({routes:[rail]});
    const city={...site,roads:r.sections.map(e=>({...e,edge:e.id+".1"})),
        objects:[{object:"333.1",name:"Offices",kind:"building",size:{x:10,y:50,z:80},at:{x:305,z:2,y:0},yaw:20}]};
    const m=await design({routes:[road]},city);
    assert.ok(m.issues.some(i=>i.existing));
    assert.ok(m.issues.some(i=>i.object==="333.1"));
});
test("near-parallel decks can conflict without a centreline crossing",async()=>{
    const m=await design({routes:[road,{...road,id:"second",from:{x:-600,z:12},to:{x:600,z:2}}]});
    assert.equal(m.issues.length,1);
    assert.equal(m.issues[0].kind,"clearance");
    assert.ok(m.issues[0].centreDistance>5);
});
test("curved tapers preserve a logical junction and the Noodle taper",async()=>{
    const m=await design({routes:[exit,highway]});
    networkModel.parse(m);
    assert.deepEqual(main(m,"exit").solvers,["ParallelFork"]);
    assert.equal(m.junctions.length,1);
    assert.ok(m.junctions[0].length>50);
    assert.equal(m.nodes.filter(x=>x.degree===3).length,1);
    assert.equal(m.issues.length,0);
    const keep=await design({routes:[highway,{...exit,junction:"standard"}]});
    assert.equal(keep.junctions.length,0);
    assert.equal(keep.issues[0].kind,"barriers");
    assert.equal(keep.issues[0].suggest,"supernode");
    const tilted=await design({routes:[{...highway,grade:3},exit]});
    assert.equal(tilted.junctions.length,1);
    assert.ok(tilted.junctions[0].changeInHeight>1);
    assert.ok(!tilted.issues.some(i=>i.kind==="barriers"));
    assert.ok(main(tilted,"exit").maxGrade<3.1);
    const split=await design({routes:[{...highway,grade:3},{...exit,grade:-1}]});
    assert.equal(split.junctions.length,0);
    assert.ok(split.issues.some(i=>i.kind==="barriers"));
});
test("an entrance follows its named parent in reverse construction order",async()=>{
    const m=await design({routes:[highway,{...exit,from:undefined,entry:true,to:{route:"highway",at:-240},junction:"standard"}]});
    const a=main(m,"exit");
    assert.ok(a.start.x<a.end.x);
    const base=measure(m.sections.filter(e=>e.route==="highway").map(e=>e.curve));
    assert.ok(Math.abs(a.end.x-station(base,-240).x)<.01);
    assert.equal(m.nodes.filter(x=>x.degree===3).length,1);
});
test("follow, extend, reverse and compass navigation keep signed grades",async()=>{
    const m=await design({routes:[highway,
        {id:"beside",kind:"follow",network:"highway-3",along:"highway",side:"left",reverse:true,grade:4},
        {id:"up",kind:"extend",network:"path",from:{x:20,z:30},length:200,bearing:"north",grade:-2}]});
    assert.ok(main(m,"beside").start.x>main(m,"beside").end.x);
    assert.ok(main(m,"beside").solvers.includes("ParallelFit"));
    assert.equal(main(m,"beside").maxGrade,4);
    assert.deepEqual(main(m,"up").end,{x:20,z:230,y:-4});
});
test("loop uses the crossing solver and checks its own vertical separation",async()=>{
    const m=await design({routes:[{id:"loop",kind:"loop",network:"highway-1",from:{x:0,z:0,bearing:"east"},
        to:{x:260,z:0,bearing:"east"},side:"left",radius:82,crossing:"under",clearance:9}]});
    assert.equal(m.routes[0].solvers[0],"LoopSolver");
    assert.equal(m.crossings.length,1);
    assert.equal(m.crossings[0].actual,9);
    assert.equal(m.issues.length,0);
});
test("stations use arc length and retain exact native cubic tangents at cuts",async()=>{
    const model=await design({routes:[highway]});
    const run=measure(model.sections.map(x=>x.curve));
    const piece=measure(portion(run,75,-220));
    assert.ok(Math.abs(piece.length-(run.length-295))<.002);
    assert.ok(Math.abs(tangent(piece.curves[0],0).bearing-station(run,75).bearing)<.01);
});
test("live endpoints retain their entity bindings, existing sections are never redrawn",async()=>{
    const through=await design({routes:[road]});
    const roads=through.sections.map((e,i)=>({...e,edge:(i+1)+".1"}));
    const existing={kind:"existing",id:"main",edges:roads.map(r=>r.edge)};
    const model=await design({routes:[existing,{id:"longer",kind:"extend",network:"highway-1",length:240,from:{route:"main"}}]},{...site,roads});
    const op=operation(model);
    assert.equal(op.nodes.filter(n=>n.anchor).length,1);
    assert.equal(op.nodes[0].anchor.edge,roads.at(-1).edge);
    assert.equal(op.nodes[0].anchor.t,1);
    assert.ok(op.sections.every(x=>x.route==="longer"));
});
test("street names resolve unordered runs, cardinal direction and only the intended supports",async()=>{
    const p=x=>({x,z:22,y:17});
    const roads=[1,0,2].map(i=>({edge:(100+i)+".3",start:i+".2",end:(i+1)+".2",name:"Magnólia Highway",
        curve:[0,30,60,90].map(n=>p(i*90+n)),mode:"road",width:14,network:"highway-2",forward:2,back:0}));
    const objects=[270,352].map((x,i)=>({object:(400+i)+".3",kind:"prop",name:"Vertical Pillar",support:true,
        owner:(3+i)+".2",at:{x,y:0,z:22},size:{x:3,y:15,z:3},yaw:0}));
    const existing={kind:"existing",id:"main",street:"magnolia HIGHWAY",toward:"east"};
    const longer={id:"longer",kind:"extend",network:"highway-2",length:120,from:{route:"main"}};
    const city={...site,roads,objects};
    const named=await design({routes:[existing,longer]},city);
    networkModel.parse(named);
    assert.equal(main(named,"longer").end.x,390);
    assert.deepEqual(named.issues.map(i=>i.object),["401.3"]);
    const west=await design({routes:[{...existing,street:undefined,edges:roads.map(e=>e.edge),toward:"west"},longer]},city);
    assert.equal(main(west,"longer").end.x,-120);
    const elsewhere={...roads[0],edge:"800.3",start:"101.1",end:"102.1",curve:[850,880,910,940].map(p)};
    const split={...city,roads:[...roads,elsewhere]};
    await assert.rejects(design({routes:[existing,longer]},split),/Several stretches/);
    const near=await design({routes:[{...existing,near:{x:860,z:22}},longer]},split);
    assert.equal(main(near,"longer").end.x,1060);
});
test("patching by name respects the base and malformed references are actionable",async()=>{
    const original={routes:[road,rail]};
    const changed=mergeIntent(original,{routes:[{...road,bend:4}]});
    assert.equal(original.routes[0].bend,undefined);
    assert.equal(changed.routes[1].id,"rail");
    assert.throws(()=>mergeIntent(null,{routes:[road,road]}),/unique/);
    await assert.rejects(design({routes:[{...road,from:{route:"ramp"}}]}),/Circular/);
    await assert.rejects(design({routes:[{...road,over:["unknown"]}]}),/Unknown/);
    assert.throws(()=>intent.parse({routes:[{...road,grade:3,rise:50}]}));
    for (const kind of ["stack","charlotte","diamond","turbine"]) assert.equal(step.safeParse({kind,center:{x:0,z:0}}).success,false);
    assert.ok(intentSchema().properties.routes);
});
test("SVG encodes data as inert paths with IDs, units and numbered markers",async()=>{
    const model=await design({routes:[{...road,id:'<script>"'},rail]});
    const image=svg(model,site);
    assert.ok(image.includes("data-section=") && image.includes('id="markers"') && image.includes(" C"));
    assert.ok(!image.includes("<script>"));
    assert.ok(image.includes("&lt;script&gt;"));
});
test("unregistered stdio client can draft, revise and export without the game",async()=>{
    const client=new Client({name:"offline",version:"1"});
    try {
        await client.connect(new StdioClientTransport({ command:process.execPath,args:[fileURLToPath(new URL("server.mjs",import.meta.url))] }));
        const {tools}=await client.listTools();
        assert.equal(tools.some(t=>t.name==="fit_interchange"),false);
        assert.equal(tools.find(t=>t.name==="draft").annotations.readOnlyHint,true);
        const call=async(name,args)=>{
            const reply=await client.callTool({name,arguments:args});
            assert.ok(!reply.isError,reply.content[0].text.slice(0,300));
            return JSON.parse(reply.content[0].text);
        };
        const m=await call("draft",{routes:[road,rail],map:true});
        assert.equal(m.issues.length,1);
        const n=await call("draft",{base:m.design,routes:[{...road,over:["rail"]}]});
        assert.equal(n.issues.length,0);
        const exported=(await call("export_design",{design:m.design})).model;
        assert.equal(networkModel.parse(exported).issues.length,1);
        assert.ok((await call("export_design",{design:n.design,format:"model-schema"})).schema.properties.sections);
        assert.ok((await call("export_design",{design:n.design,format:"svg"})).svg.startsWith("<svg"));
        const {project}=await call("export_design",{design:n.design,format:"project"});
        assert.equal(project.schema,"noodle.project/1");
        assert.equal(project.site.flat,true);
    } finally { await client.close(); }
});

test("a portable project opens without live operations, retaining surveyed elevations and route edits",async()=>{
    const directory=await mkdtemp(join(tmpdir(),"noodle-project-"));
    const path=join(directory,"city.json");
    const server=fileURLToPath(new URL("server.mjs",import.meta.url));
    const client=new Client({name:"portable",version:"1"});
    const spec={routes:[{...road,from:{x:0,z:100},to:{x:100,z:100}}]};
    const site={...flat(43),flat:false,center:{x:0,z:0,y:43},city:"a".repeat(32),roads:[surveyed]};
    const project=snapshot(spec,site);
    assert.ok(!("city" in project.site));
    await writeFile(path,JSON.stringify({project}),{flag:"wx"});
    try {
        await client.connect(new StdioClientTransport({command:process.execPath,args:[server,"--project",path]}));
        const {tools}=await client.listTools();
        assert.deepEqual(tools.map(t=>t.name).sort(),["draft","export_design"]);
        const run=async args=>{
            const reply=await client.callTool({name:"draft",arguments:args});
            assert.ok(!reply.isError,reply.content[0].text.slice(0,300));
            return JSON.parse(reply.content[0].text);
        };
        const m=await run({});
        assert.equal(m.routes[0].start.y,43);
        assert.equal(m.city,undefined);
        const n=await run({base:m.design,routes:[{...spec.routes[0],grade:4}]});
        assert.equal(n.routes[0].end.y,47);
        assert.ok((await client.callTool({name:"draft",arguments:{city:site.city}})).isError);
    } finally {
        await client.close();
        await unlink(path);
        await rmdir(directory);
    }
});

const fork={
    junctions:[{id:"viaduct",at:{x:0,z:0,y:10},bearing:"east",length:100,grade:2}],
    routes:[
        {kind:"connect",id:"main",network:"highway-2",from:{x:-400,z:0,y:5},to:{junction:"viaduct"}},
        {kind:"connect",id:"exit",network:"highway-1",from:{junction:"viaduct",order:2},to:{x:410,z:-55,y:12}},
        {kind:"connect",id:"incoming",network:"highway-1",to:{junction:"viaduct",side:"front",order:1},from:{x:410,z:55,y:12}}
    ]
};
test("shared junctions order mouths by width and maintain grade in either direction",async()=>{
    const model=networkModel.parse(await design(fork));
    assert.equal(model.issues.length,0);
    const [j]=model.junctions;
    assert.equal(j.kind,"junction");
    assert.equal(j.changeInHeight,2);
    assert.equal(j.mouths.length,3);
    assert.equal(model.nodes.filter(n=>n.degree===3).length,1);
    const incoming=main(model,"incoming"),exit=main(model,"exit");
    assert.equal(incoming.end.z-exit.start.z,incoming.width/2+exit.width/2+1);
    assert.equal(exit.start.y,11);
    assert.equal(incoming.endBearing,270);
    assert.equal(exit.startBearing,90);
    assert.equal(model.sections[incoming.sections.at(-1)].end,model.sections[exit.sections[0]].start);
    assert.ok(Math.abs(tangent(model.sections[incoming.sections.at(-1)].curve,1).grade+2)<.01);
});
test("crossings through a shared deck are checked, including after revising only the junction",async()=>{
    const base=mergeIntent(null,{...fork,routes:[...fork.routes,{...rail,from:{x:0,z:-160,y:9},to:{x:0,z:160,y:9}}]});
    const model=await design(base);
    assert.equal(model.issues.length,1);
    assert.equal(model.issues[0].b,"viaduct");
    assert.equal(model.issues[0].required,10);
    assert.equal(model.issues[0].kind,"clearance");
    const moved=mergeIntent(base,{junctions:[{...fork.junctions[0],at:{x:0,z:0,y:21}}]});
    assert.equal(moved.routes.length,4);
    assert.equal((await design(moved)).issues.filter(i=>i.kind==="clearance").length,0);
    assert.equal(mergeIntent(moved,{railGrade:1.3}).railGrade,1.3);
    await assert.rejects(design(mergeIntent(moved,{},["viaduct"])),/Unknown junction/);
    await assert.rejects(design(mergeIntent(moved,{},["main"])),/each side/);
});

test("a flyover can clear two tracks in one pass with unchanged approach slopes",async()=>{
    const tracks=[-85,85].map((x,i)=>({...rail,id:"line"+i,from:{x,z:-200},to:{x,z:200}}));
    const proposal={routes:[{...road,over:tracks.map(r=>r.id)},...tracks]};
    const base=await design({...proposal,resolve:false}),m=await design(proposal);
    assert.equal(base.issues.length,2);
    assert.equal(m.issues.length,0);
    assert.equal(m.changes.length,1);
    const r=main(m,"ramp");
    assert.ok(r.solvers.includes("ClearanceFit"));
    assert.ok(r.maxGrade<=r.limit);
    for (const i of r.sections) for (const [k,p] of m.sections[i].curve.entries()) {
        const q=base.sections[i].curve[k];
        assert.equal(p.x,q.x);
        assert.equal(p.z,q.z);
        if (i===r.sections[0]&&k<2 || i===r.sections.at(-1)&&k>1) assert.equal(p.y,q.y);
    }
});
test("two finite road ends do not project past their actual terminal faces",async()=>{
    const a={...road,from:{x:-100,z:0},to:{x:0,z:0}};
    const b={...road,id:"gap",from:{x:2,z:0},to:{x:100,z:0}};
    assert.equal((await design({routes:[a,b]})).issues.length,0);
    assert.equal((await design({routes:[a,{...b,from:{x:-2,z:0}}]})).issues.length,1);
});
test("an anchored fork reuses a shared logical game node without replacing its offset approaches",async()=>{
    const host={edge:"80.5",start:"a",end:"s",width:10,mode:"road",network:"highway-1",
        endNode:{x:0,z:0,y:10},curve:[-90,-60,-30,0].map(x=>({x,y:10,z:5}))};
    const back={...host,edge:"82.5",start:"s",end:"b",curve:host.curve.map(p=>({...p,z:-5})).reverse()};
    const model=networkModel.parse(await design({junctions:[{id:"riverside",at:{edge:host.edge,t:1},
        length:85,bearing:90,grade:1}],routes:[1,-1].map((sign,i)=>({kind:"connect",id:"side"+i,
            network:host.network,from:{junction:"riverside",order:i},to:{x:400,z:sign*100,y:8}}))},
        {...flat(),roads:[host,back]}));
    const fixed=model.nodes.filter(n=>n.anchor);
    assert.equal(fixed.length,1);
    assert.deepEqual(fixed[0].at,host.endNode);
    assert.deepEqual(fixed[0].anchor.point,host.curve[3]);
    assert.equal(fixed[0].degree,2);
    assert.equal(model.routes[0].start.x,85);
    assert.equal(model.routes[0].start.y,10.85);
    assert.equal(model.issues.length,0);
});

test("game export preserves travel order after native splits on reversed roads and maps the support IDs",async()=>{
    const {measuredModel}=await import("./native-review.mjs");
    const {split}=await import("./curve.mjs");
    const model=await design({routes:[{...road,from:{x:0,z:0,y:14},to:{x:150,z:0,y:14}}]});
    const draft=JSON.stringify(model);
    const first=model.sections[0], [a,b]=split(first.curve,.5);
    const native=[{...first,structure:"surface",curve:b},{...first,curve:a},...model.sections.slice(1)]
        .map(s=>({width:s.width,curve:s.curve.slice().reverse(),part:s.id,structure:s.structure,reversed:true}));
    const review={routes:[],issues:[],crossings:[],supports:{stage:"proposed"}};
    const column={role:"vertical",size:{x:2,z:2,y:10},at:{x:33,z:0,y:0},yaw:90,sections:[0]};
    const v=networkModel.parse(measuredModel(model,native,review,[column],"preview"));
    assert.equal(v.stage,"preview");
    assert.equal(v.supportStage,"proposed");
    assert.deepEqual(v.sections[0].curve,a);
    assert.equal(v.sections[0].end,v.sections[1].start);
    assert.deepEqual(v.sections[1].curve,b);
    assert.equal(v.sections[1].sourceSection,0);
    assert.deepEqual(v.supports[0].sections,[1]);
    assert.equal(v.sections[1].structure,"surface");
    assert.match(svg(v,site),/id="supports"/);
    assert.equal(JSON.stringify(model),draft);
});
test("catalog deck thresholds guide a mockup before native review",async()=>{
    const network="Example",live={...flat(),catalog:[{network,kind:"highway",width:8,lanes:1,elevationLimit:4}]};
    const fixed=y=>design({routes:[{...road,network,from:{x:0,z:0,y},to:{x:120,z:0,y}}]},live)
        .then(d=>d.sections[0].structure);
    assert.equal(await fixed(7),"surface");
    assert.equal(await fixed(9),"elevated");
    assert.equal(await fixed(-13),"tunnel");
});
test("a quay request follows the route, including sections estimated to stay at ground level",async()=>{
    const live={...flat(),catalog:[{network:"Example",kind:"highway",width:8,lanes:1,elevationLimit:5}]};
    const fixed=y=>design({routes:[{...road,network:"Example",quay:"right",from:{x:0,z:0,y},to:{x:120,z:0,y}}]},live);
    for (const [y,expected] of [[-18,"tunnel"],[4,"surface"],[6,"quay-right"]]) {
        const model=networkModel.parse(await fixed(y));
        assert.ok(model.sections.every(s=>s.structure===expected));
        assert.ok(operation(model).sections.every(s=>s.quay==="right"));
    }
});
