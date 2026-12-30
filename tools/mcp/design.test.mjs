import test from "node:test";
import assert from "node:assert/strict";
import { fileURLToPath } from "node:url";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { StdioClientTransport } from "@modelcontextprotocol/sdk/client/stdio.js";
import { intent, intentSchema, networkModel } from "./design-schema.mjs";
import { design, flat, mergeIntent, operation } from "./model.mjs";
import { measure, station, portion, tangent } from "./curve.mjs";
import { step } from "./schema.mjs";
import { svg } from "./svg.mjs";

const road = {id:"ramp",kind:"connect",network:"highway-1",from:{x:-600,z:5,y:2},to:{x:600,z:-5,y:2}};
const rail = {id:"rail",kind:"connect",network:"Double Train Track",from:{x:0,z:-500},to:{x:0,z:500}};
const highway = {id:"highway",kind:"connect",network:"highway-3",from:{x:-600,z:0,y:12},to:{x:600,z:40,y:12},bend:25};
const exit = {id:"exit",kind:"ramp",network:"highway-1",from:{route:"highway",at:210},follow:true,taper:148};
const site=flat();
const main = (model,id)=>model.routes.find(r=>r.id===id);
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
    } finally { await client.close(); }
});
