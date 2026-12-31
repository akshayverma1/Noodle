import test from "node:test";
import assert from "node:assert/strict";
import { fileURLToPath } from "node:url";
import { mkdtemp, rmdir, unlink, writeFile } from "node:fs/promises";
import { join } from "node:path";
import { tmpdir } from "node:os";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { StdioClientTransport } from "@modelcontextprotocol/sdk/client/stdio.js";
import { z } from "zod/v4";
import { intent, intentSchema, networkModel, reference } from "./design-schema.mjs";
import { design, flat, mergeIntent, operation } from "./model.mjs";
import { flip, measure, nearest, station, portion, tangent, polar } from "./curve.mjs";
import { step } from "./schema.mjs";
import { svg } from "./svg.mjs";
import { bindIntent, exportIntent } from "./bindings.mjs";
import { snapshot } from "./project.mjs";
import { registerTraces, referenceFit } from "./reference.mjs";

const road = {id:"ramp",kind:"connect",network:"highway-1",from:{x:-600,z:5,y:2},to:{x:600,z:-5,y:2}};
const rail = {id:"rail",kind:"connect",network:"Double Train Track",from:{x:0,z:-500},to:{x:0,z:500}};
const highway = {id:"highway",kind:"connect",network:"highway-3",from:{x:-600,z:0,y:12},to:{x:600,z:40,y:12},bend:25};

test("a traced straight continues into a curved rail alignment in the same connection", async () => {
    const landmarks=[{u:0,v:0,world:{x:0,z:0}},{u:100,v:0,world:{x:100,z:0}}];
    const trace={network:"Double Train Track",straightSpans:[0],
        points:[{u:0,v:0},{u:86,v:0},{u:211,v:24},{u:408,v:84}]};
    const {steps,draft}=registerTraces(z.strictObject(reference).parse({landmarks,traces:[trace]}));
    assert.equal(step.parse(steps[0]).points[1].straight,true);
    assert.equal(steps[0].points[2].straight,undefined);
    const model=await design(intent.parse(draft));
    assert.deepEqual(model.routes[0].solvers,["ThroughSolver"]);
    const [approach,curve]=model.sections;
    assert.ok(approach.curve.every(p=>Math.abs(p.z)<1e-6));
    assert.ok(Math.abs(approach.curve.at(-1).x-86)<1e-6);
    assert.ok(Math.abs(curve.curve[1].z)<1e-6 && Math.abs(curve.curve.at(-1).z)>1);
    draft.routes[0].straightSpans=[3];
    assert.throws(()=>intent.parse(draft),/spans from zero/);
});

test("a traced ramp keeps its straight approach on either side of a curved follow",async()=>{
    const p=(u,v)=>({u,v}),landmarks=[{u:0,v:0,world:{x:0,z:0}},{u:100,v:0,world:{x:100,z:0}}];
    const parent={id:"main",network:"highway-3",points:[p(0,0),p(330,30),p(680,0)]};
    for (const entry of [false,true]) {
        const ramp={kind:"ramp",id:"branch",network:"highway-1",entry,release:2,taper:80,straightSpans:[entry?0:3],
            ...entry?{to:{route:"main"},points:[p(40,120),p(160,120),p(340,50),p(450,40),p(620,7)]}:
                     {from:{route:"main"},points:[p(60,7),p(200,32),p(340,50),p(520,120),p(640,120)]}};
        const trace=()=>registerTraces(z.strictObject(reference).parse({landmarks,traces:[parent,ramp]}));
        const {draft}=trace();
        assert.deepEqual(draft.routes[1].straightSpans,[entry?0:1]);
        const model=await design(draft);
        const arm=main(model,"branch");
        assert.ok(arm.solvers.includes("ParallelFork") && arm.solvers.includes("ThroughSolver"));
        const straight=arm.sections.map(i=>model.sections[i].curve).filter(c=>c.every(p=>Math.abs(p.z+120)<.001));
        assert.ok(Math.abs(straight[0][0].x-(entry?40:520))<.01);
        assert.ok(Math.abs(straight.at(-1)[3].x-straight[0][0].x-120)<.01);
        ramp.straightSpans=[entry?2:1];
        assert.throws(trace,/outside the stretch/);
        delete ramp.release;
        assert.throws(trace,/Mark where/);
    }
});

test("an image of a fork across a railway becomes an ordered draft in either orientation", async () => {
    const p=(u,v,offset)=>({u,v,...offset!=null?{offset}:{}});
    for (const angle of [.3,2.71]) {
        const landmarks=[{u:0,v:0,world:{x:100,z:40}},
            {u:100,v:0,world:{x:100+100*Math.cos(angle),z:40+100*Math.sin(angle)}}];
        const spec={landmarks,junctions:[{id:"fork",back:p(250,200),front:p(310,200),gap:.5,offset:12}],
            traces:[
                {id:"bottom",network:"highway-1",from:{junction:"fork"},points:[p(310,200),p(495,244),p(740,349,12)]},
                {id:"west",network:"highway-2",to:{junction:"fork"},points:[p(20,200,12),p(250,200)]},
                {id:"top",network:"highway-1",from:{junction:"fork"},points:[p(310,200),p(495,156),p(740,51,12)]},
                {id:"track",network:"Quad Train Track",mode:"rail",straight:true,
                    points:[p(605,0),p(605,200),p(605,400)]}
            ]};
        const {draft,steps}=registerTraces(spec);
        assert.equal(steps.length,4);
        const [bottom,west,top]=draft.routes;
        assert.equal(bottom.from.order,1);
        assert.equal(top.from.order,0);
        assert.equal(west.to.side,"back");
        assert.equal(bottom.via[0].offset,undefined);
        assert.equal(spec.traces[0].from.order,undefined);
        const m=await design(draft);
        assert.equal(m.routes.length,4);
        const check=referenceFit(m,draft.reference);
        assert.equal(check.crossings.length,2);
        assert.ok(check.crossings.every(p=>p.extra===0 && p.b==="track" && Number.isFinite(p.shift)));
        assert.ok(check.routes.find(r=>r.id==="track").maxError<=.002);
        assert.ok(m.routes.find(r=>r.id==="track").maxGrade<.001);
        assert.ok(m.routes.find(r=>r.id==="bottom").maxGrade<.001);
        const crossed=mergeIntent(draft,{routes:[{...bottom,from:{...bottom.from,order:0}},
            {...top,from:{...top.from,order:1}}]});
        const changes=referenceFit(await design(crossed),crossed.reference);
        assert.ok(changes.crossings.some(c=>c.a==="bottom" && c.b==="top" && c.extra===1));
    }
});

test("image marks drive a curved exit, a parallel rail pair and a loop through their native solvers", async () => {
    const p=(u,v)=>({u,v}),landmarks=[{u:0,v:0,world:{x:0,z:0}},{u:100,v:0,world:{x:100,z:0}}];
    const trace={landmarks,traces:[
        {id:"main",network:"highway-3",points:[p(0,0),p(220,30),p(485,25),p(800,-80)]},
        {id:"exit",network:"highway-1",kind:"ramp",from:{route:"main"},release:2,taper:100,gap:.5,
            points:[p(124,27),p(208,43),p(395,49),p(519,81),p(680,190)]},
        {id:"track",network:"Double Train Track",kind:"follow",along:"main",side:"left",gap:8,
            points:[p(65,-21),p(200,-3),p(470,-5)]},
        {id:"loop",network:"highway-1",kind:"loop",side:"left",radius:82,crossing:"under",clearance:9,
            points:[p(0,560),p(50,560),p(178,470),p(210,560),p(260,560)]}
    ]};
    const {draft}=registerTraces(z.strictObject(reference).parse(trace));
    const exit=draft.routes[1];
    assert.deepEqual(exit.from,{route:"main",near:{x:124,z:-27}});
    assert.deepEqual(exit.until,{x:395,z:-49});
    assert.deepEqual(exit.via,[{x:519,z:-81}]);
    const model=await design(draft);
    const arm=main(model,"exit");
    assert.ok(arm.solvers.includes("ParallelFork"));
    assert.ok(arm.alignment.release>395 && arm.alignment.release<400);
    assert.ok(main(model,"track").solvers.includes("ParallelFit"));
    assert.ok(main(model,"loop").solvers.includes("LoopSolver"));
    const comparison=referenceFit(model,draft.reference);
    assert.ok(comparison.routes.find(r=>r.id==="exit").maxError<1.1);
    assert.equal(comparison.crossings.length,1);
    const crossing=comparison.crossings.find(p=>p.a==="loop" && p.b==="loop");
    assert.equal(crossing.extra,1);
    assert.equal(crossing.solved.length,1);
    trace.traces[1].release=4;
    const free=registerTraces(trace).draft;
    assert.equal(free.routes[1].to,undefined);
    assert.equal(free.routes[1].via,undefined);
    assert.ok(main(await design(free),"exit").solvers.includes("ParallelFork"));
    trace.traces[1].release=7;
    assert.throws(()=>registerTraces(trace),/release/);
});

test("ramp and reversed companion follow changes in surveyed width, centre and height",async()=>{
    const world=flat();
    world.roads=[12,16,20].map((width,i)=>({edge:(22+i)+".3",width,network:"highway-2",mode:"road",
        forward:2,back:0,start:"n"+i,end:"n"+(i+1),
        curve:[0,40,80,120].map(x=>({x:x+i*120,z:i*2,y:i*.27}))}));
    const m=networkModel.parse(await design({routes:[
        {id:"spine",kind:"existing",edges:world.roads.map(r=>r.edge)},
        {id:"branch",kind:"ramp",network:"highway-1",from:{route:"spine",at:20},until:324,taper:100,gap:.5},
        {id:"copy",kind:"follow",network:"highway-1",along:"spine",start:335,until:24,gap:.5}
    ]},world));
    assert.deepEqual(main(m,"spine").edges.map(e=>e.width),[12,16,20]);
    assert.deepEqual(main(m,"branch").end,{x:324,z:-11.5,y:.54});
    assert.deepEqual(main(m,"copy").start,{x:335,z:19.5,y:.54});
    assert.deepEqual(main(m,"copy").end,{x:24,z:11.5,y:0});
});

test("clearance fitting can resolve more than eight independent crossings without moving a locked road",async()=>{
    const tracks=Array.from({length:11},(_,j)=>({id:"cross"+j,kind:"connect",network:"highway-1",
        straight:true,over:["main"],from:{x:j*120,z:-540},to:{x:j*120,z:540}}));
    const m=await design({routes:[{id:"main",kind:"connect",network:"highway-2",
        from:{x:-220,z:0},to:{x:1600,z:0},lockHeight:true},...tracks],resolve:true});
    assert.equal(m.issues.length,0);
    assert.equal(m.crossings.length,tracks.length);
    assert.ok(m.crossings.every(c=>c.above!=="main" && c.actual>=8));
    assert.ok(main(m,"main").sections.every(i=>m.sections[i].curve.every(p=>p.y===0)));
});

test("a two-axis bend moves the actual handle at the same fixed ends", async () => {
    for (const auto of [false,true]) {
        const r={id:"new",kind:"connect",network:"highway-1",from:{x:0,z:0,bearing:"east"},
            to:{x:360,z:0,bearing:"east"},bend:25,bendAlong:35,auto};
        const m=await design({routes:[r]});
        const path=measure(m.sections.map(s=>s.curve));
        const point={x:215,z:-25},grip=station(path,nearest(path,point));
        assert.ok(Math.hypot(grip.x-point.x,grip.z-point.z)<.12);
        assert.equal(m.routes[0].start.x,0);
        assert.equal(m.routes[0].end.x,360);
    }
});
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
    const nominal=await design({routes:[highway]});
    const base=measure(nominal.sections.map(e=>e.curve));
    const axis=station(base,-240),lane=polar(axis,axis.bearing+90,8);
    assert.ok(Math.hypot(a.end.x-lane.x,a.end.z-lane.z)<.01);
    const fork=m.nodes.find(x=>x.degree===3).at;
    assert.ok(Math.hypot(fork.x-axis.x,fork.z-axis.z)<.01);
    assert.ok(main(m,"highway").laneRuns.some(s=>s.forward===4));
    assert.equal(m.nodes.filter(x=>x.degree===3).length,1);
});
test("a free ramp follows the bend, holds its taper level, then eases into the requested travel grade",async()=>{
    for (const entry of [false,true]) for (const height of [{grade:4},{grade:-4},{rise:8}]) {
        const r={...exit,entry,taper:90,gap:.5,junction:"standard",...height,
            ...(entry ? {from:undefined,to:{route:"highway",at:720},until:330} : {until:600})};
        const v=await design({routes:[highway,r]});
        const a=main(v,"exit");
        const run=measure(a.sections.map(k=>v.sections[k].curve));
        assert.ok(Math.abs(station(run,entry?-45:45).grade)<.001);
        if (height.grade!=null) {
            assert.ok(Math.abs(a.maxGrade-4)<.005);
            assert.ok(Math.abs(station(run,entry?-225:225).grade-height.grade)<.005);
        } else assert.ok(Math.abs(a.end.y-a.start.y-8)<.001);
        assert.ok(!v.issues.some(i=>i.kind==="fixed-height"));
    }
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
test("a fixed or sliding departure can choose a curve, a straight run or a crossing loop",async()=>{
    const spine={...road,id:"spine",from:{x:0,z:0},to:{x:550,z:0}};
    const leg={...road,id:"leg",auto:true,from:{route:"spine",at:320},to:{x:458,z:-122,bearing:150}};
    const locked=main(await design({routes:[spine,leg]}),"leg");
    assert.equal(locked.start.x,320);
    const loose=main(await design({routes:[{...leg,from:{...leg.from,slide:70}},spine]}),"leg");
    assert.equal(loose.solvers[0],"AlignmentSolver");
    assert.ok(loose.alignment.takeoff>=250 && loose.alignment.takeoff<320);
    assert.ok(loose.alignment.minRadius>locked.alignment.minRadius);
    for (const y of [20,-20]) {
        const high={...road,id:"rise",auto:true,from:{x:0,z:0,bearing:90},to:{x:260,z:0,y,bearing:90}};
        const direct=await design({routes:[{...high,allowLoop:false}]});
        assert.ok(direct.issues.some(i=>i.kind==="grade"));
        const auto=await design({routes:[high]});
        assert.equal(auto.routes[0].solvers[0],"LoopSolver");
        assert.ok(auto.routes[0].maxGrade<=6.005 && auto.crossings[0].actual>=9.99);
    }
});
test("best fit keeps the better native curve when subdivision tightens the alternative",async()=>{
    const turn={...road,from:{x:0,z:0,bearing:90},to:{x:150,z:150,bearing:35}};
    const direct=(await design({routes:[turn]})).routes[0];
    const search=(await design({routes:[{...turn,auto:true}]})).routes[0];
    assert.ok(search.alignment.minRadius>=direct.alignment.minRadius-.01);
    assert.equal(search.alignment.reversals,0);
});
test("live commands accept a curved ramp with its own grade and a full-run Smooth refit",()=>{
    const from={edge:"2.1",t:.2},to={edge:"2.1",t:.8};
    const ramp={kind:"ramp",from,followTo:to,grade:4,gap:.5};
    assert.deepEqual(step.parse(ramp),ramp);
    assert.equal(step.parse({kind:"smooth",from,to,refit:85}).refit,85);
    assert.equal(step.parse({kind:"connect",from,to,shape:"auto"}).shape,"auto");
});
test("ramps can release at a picked point B or search and retain the connection to C",async()=>{
    const first={...exit,taper:80,until:{x:65,z:0},gap:.5,junction:"standard"};
    const draft=networkModel.parse(await design({routes:[first,highway]}));
    const branch=main(draft,"exit");
    const center=measure(draft.sections.filter(s=>s.route===highway.id).map(s=>s.curve));
    const b=station(center,branch.alignment.release);
    assert.ok(Math.abs(Math.hypot(branch.end.x-b.x,branch.end.z-b.z)-(branch.width+main(draft,"highway").width)/2-.5)<.03);
    assert.ok(Math.abs(branch.endBearing-b.bearing)<.005);
    const to={x:455,z:-100,bearing:120};
    const auto=main(await design({routes:[highway,{...first,until:"auto",to}]}),"exit");
    assert.ok(auto.alignment.release>=290 && auto.alignment.release<=center.length+.01);
    assert.equal(auto.end.x,to.x);
    assert.equal(auto.end.z,to.z);
    assert.ok(auto.solvers.includes("AlignmentSolver"));
    const nearEnd=main(await design({routes:[highway,{...first,until:"auto",to:{x:820,z:-115,bearing:105},
        from:{route:"highway",at:"end",slide:280}}]}),"exit");
    assert.ok(nearEnd.alignment.takeoff<center.length);
    assert.ok(nearEnd.alignment.release>nearEnd.alignment.takeoff && nearEnd.alignment.release<=center.length+.005);
    assert.throws(()=>intent.parse({routes:[{...first,run:30}]}),/run length/);
    assert.throws(()=>intent.parse({routes:[{...first,until:"auto"}]}),/destination/);
});
test("a separate junction mouth follows an adjacent deck in either travel direction",async()=>{
    const shared={junction:"landing",side:"front"};
    const input={junctions:[{id:"landing",at:{x:0,z:0,y:7},bearing:"east",gap:.5,length:60}],
        routes:[{...road,id:"approach",from:{x:-210,z:0,y:7},to:{junction:"landing"}},
            {...road,id:"in",kind:"ramp",entry:true,from:{x:410,z:60,y:7,bearing:260},to:{...shared,order:0},along:"deck",until:95},
            {...road,id:"out",kind:"ramp",from:{...shared,order:2},to:{x:390,z:-85,y:7,bearing:120},along:"deck",until:100},
            {...road,id:"deck",from:{...shared,order:1},to:{x:400,z:-16,y:7,bearing:92}}]};
    const m=networkModel.parse(await design(input));
    const deck=main(m,"deck");
    for (const name of ["in","out"]) {
        const ramp=main(m,name);
        assert.equal(ramp.solvers[0],"ParallelFit");
        const start=name==="in"?ramp.end:ramp.start;
        assert.equal(Math.abs(start.z-deck.start.z),10.5);
        assert.equal(ramp.alignment.along,"deck");
    }
});
test("joint guide fitting keeps a compact pair out of each other's way",async()=>{
    const j={id:"split",at:{x:0,z:0},length:60,gap:.5,bearing:90};
    const requests=[{...road,id:"base",from:{x:-300,z:0},to:{junction:"split"}},
        ...[1,-1].map((sign,k)=>({...road,id:"arm"+k,from:{junction:"split",order:k},
            via:[{x:165,z:sign*2}],to:{x:400,z:sign*48,bearing:90+sign*-12}}))];
    const before=await design({junctions:[j],routes:requests});
    assert.ok(before.issues.some(i=>i.kind==="clearance"));
    const fitted=networkModel.parse(await design({junctions:[{...j,fit:12}],routes:requests}));
    assert.equal(fitted.junctions[0].width,20.5);
    assert.equal(fitted.issues.length,0);
    for (const name of ["arm0","arm1"]) {
        const r=main(fitted,name);
        assert.deepEqual(r.start,main(before,name).start);
        assert.deepEqual(r.end,main(before,name).end);
        const [{from,to}]=r.alignment.guides;
        assert.ok(Math.hypot(from.x-to.x,from.z-to.z)<=12.001);
    }
    assert.equal(requests[1].via[0].z,2);
});
test("five branches in both directions hold a half-metre gap beyond a compact split",async()=>{
    const deck={id:"fork",at:{x:0,z:0,y:10},length:80,gap:.5,bearing:90};
    const stem={...road,id:"stem",from:{x:-230,z:0,y:10},to:{junction:"fork"}};
    const arms=[0,1,2,3,4].map(order=>{
        const side=2-order;
        const mouth={junction:"fork",side:"front",order};
        const end={x:485,z:side*58,y:10,bearing:90-side*11};
        const link=order===1 || order===2 ? {from:{...end,bearing:end.bearing+180},to:mouth} : {from:mouth,to:end};
        return {...road,id:"arm"+order,via:[{x:184,z:side*8}],...link};
    });
    const routes=[stem,...arms];
    const initial=await design({junctions:[deck],routes});
    assert.equal(initial.issues.filter(i=>i.kind==="clearance").length,4);
    const v=await design({junctions:[{...deck,fit:12}],routes});
    assert.equal(v.issues.length,0);
    assert.equal(v.junctions[0].width,52);
    const runs=arms.map(r=>{
        const cs=main(v,r.id).sections.map(k=>v.sections[k].curve);
        return measure(r.to.junction?flip(cs):cs);
    });
    for (let i=1;i<runs.length;i++) for (let s=0;s<=200;s+=2) {
        const p=station(runs[i-1],s);
        const q=station(runs[i],nearest(runs[i],p));
        assert.ok(Math.hypot(p.x-q.x,p.z-q.z)>=10.49);
    }
});
test("guide fitting considers buildings while respecting the available movement",async()=>{
    const city={...flat(),objects:[{object:"70.4",name:"Tower",at:{x:0,z:0,y:1},
        size:{x:8,z:8,y:50},kind:"building",yaw:0}]};
    for (const flex of [0,3,14]) {
        const r={...road,from:{x:-210,z:0},to:{x:210,z:0},via:[{x:0,z:.5,flex}]};
        const v=await design({routes:[r]},city);
        assert.equal(v.issues.some(i=>i.object==="70.4"),flex<14);
        const guide=v.routes[0].alignment.guides?.[0];
        if (guide) assert.ok(Math.abs(guide.to.z-.5)<=flex+.001);
        if (flex===14) assert.ok(Math.abs(guide.to.z)>=9);
    }
});
test("Move clears a near miss only within the requested budget and keeps both contacts fixed",async()=>{
    const city={...flat(),roads:[{...surveyed,curve:[[-15,10],[-5,9.5],[5,9.5],[15,10]].map(([x,z])=>({x,z,y:0}))}]};
    const r={...road,from:{x:-200,z:0},to:{x:200,z:0}};
    for (const nudge of [0,.1,1]) {
        const m=networkModel.parse(await design({routes:[r],nudge},city));
        const a=m.routes[0];
        assert.equal(a.solvers.includes("Move"),nudge===1);
        assert.equal(m.issues.length,nudge===1?0:1);
        assert.equal(a.start.z,0);
        assert.equal(a.end.z,0);
        if (nudge===1) assert.ok(Math.abs(a.alignment.nudge.dz)<=nudge);
    }
    const pinned=await design({routes:[{...r,via:[{x:0,z:0}]}],nudge:1},city);
    assert.ok(!pinned.routes[0].solvers.includes("Move"));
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
        const m=await call("draft",{routes:[road,rail],map:true,reference:[{id:rail.id,points:[{x:0,z:-500},{x:0,z:500}]}]});
        assert.equal(m.issues.length,1);
        const n=await call("draft",{base:m.design,routes:[{...road,over:["rail"]}]});
        assert.equal(n.issues.length,0);
        const exported=(await call("export_design",{design:m.design})).model;
        assert.equal(networkModel.parse(exported).issues.length,1);
        assert.ok((await call("export_design",{design:n.design,format:"model-schema"})).schema.properties.sections);
        const clean=(await call("export_design",{design:n.design,format:"svg"})).svg;
        assert.ok(clean.startsWith("<svg"));
        assert.doesNotMatch(clean,/id="reference"/);
        const overlay=(await call("export_design",{design:n.design,format:"svg",showReference:true})).svg;
        assert.match(overlay,/id="reference"/);
        assert.match(overlay,/polyline points="0,-500 0,500"/);
        const picture=await client.callTool({name:"export_design",arguments:{design:n.design,format:"png"}});
        assert.equal(picture.content[1]?.mimeType,"image/png");
        assert.equal(JSON.parse(picture.content[0].text).width,1200);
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
        assert.deepEqual(tools.map(t=>t.name).sort(),["align_reference","draft","export_design"]);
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
    assert.equal(incoming.end.z-exit.start.z,incoming.width/2+exit.width/2+.5);
    assert.equal(exit.start.y,11);
    assert.equal(incoming.endBearing,270);
    assert.equal(exit.startBearing,90);
    assert.equal(model.sections[incoming.sections.at(-1)].end,model.sections[exit.sections[0]].start);
    assert.ok(Math.abs(tangent(model.sections[incoming.sections.at(-1)].curve,1).grade+2)<.01);
});
test("ramps start close and a separate Follow arm inherits the junction gap, including zero",async()=>{
    for (const gap of [undefined,0,3.25]) {
        const expected=gap??.5;
        const through={kind:"connect",id:"main",network:"highway-2",from:{x:0,z:0,y:0,bearing:90},
            to:{x:600,z:0,y:0,bearing:90},straight:true};
        const ramp={kind:"ramp",id:"exit",network:"highway-1",side:"right",run:36,taper:100};
        const m=await design({routes:[through,{...ramp,gap,from:{route:"main",at:200},follow:true}]});
        const a=main(m,"main"),b=main(m,"exit");
        assert.ok(Math.abs(-b.end.z-(a.width+b.width)/2-expected)<.01);
        const j={...fork.junctions[0],grade:0,gap,through:["main","beyond"]};
        const front={junction:j.id,order:0};
        const deck=await design({junctions:[j],routes:[fork.routes[0],
            {...through,id:"beyond",from:front,to:{x:400,z:0,bearing:90,y:10}},
            {...ramp,from:{...front,order:1},along:"beyond"}]});
        const primary=main(deck,"beyond"),arm=main(deck,"exit");
        assert.ok(Math.abs(primary.start.z-arm.start.z-(primary.width+arm.width)/2-expected)<.01);
        assert.equal(arm.solvers[0],"ParallelFit");
    }
});
test("a sloping shared junction reports its low point against the original ground without blocking cuts",async()=>{
    const model=await design(fork,flat(10));
    const {min,max,low}=model.junctions[0].groundOffset;
    assert.equal(min,-1);
    assert.equal(max,1);
    assert.equal(low.x,-50);
    assert.equal(low.y,9);
    assert.equal(model.issues.length,0);
    const partial=await design(fork,{...flat(10),flat:false,radius:40});
    assert.equal(partial.junctions[0].groundOffset,undefined);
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

test("native alignment measures changes to the curve without losing the chosen controls",async()=>{
    const {nativeReview,measuredModel}=await import("./native-review.mjs");
    const spec=intent.parse({routes:[{...road,from:{x:0,z:0,y:2},to:{x:95,z:0,y:2}}]});
    const model=await design(spec,site);
    const planned=model.routes[0].alignment;
    assert.equal(planned.minRadius,null);
    planned.nudge={station:50,dx:.5,dz:0};
    const native=model.sections.map(s=>({...s,part:s.id,curve:structuredClone(s.curve)}));
    native[0].curve[1].z+=3;
    const review=await nativeReview({model,site,spec},native);
    const output=networkModel.parse(measuredModel(model,native,review,undefined,"preview"));
    assert.ok(output.routes[0].alignment.minRadius>0);
    assert.deepEqual(output.routes[0].alignment.nudge,planned.nudge);
    assert.equal(planned.minRadius,null);
});

test("a steep game lane inside a flat rail switch is reported separately from the approach grades",async()=>{
    const {nativeReview,measuredModel}=await import("./native-review.mjs");
    const junction={id:"switch",bearing:90,length:44,gap:.5,at:{x:0,z:0}};
    const spec=intent.parse({junctions:[junction],routes:[
        {...rail,id:"west",from:{x:-300,z:0},to:{junction:"switch"}},
        ...[1,-1].map((sign,i)=>({...rail,id:"track"+i,from:{junction:"switch",order:i},to:{x:320,z:sign*48}}))]});
    const model=await design(spec,site);
    const native=model.sections.map(s=>({...s,part:s.id}));
    const sections=model.routes.map(r=>r.id==="west"?r.sections.at(-1):r.sections[0]);
    const profiles=[{at:{x:7.33,z:0,y:0},peakLaneGrade:4.285,lanes:8,sections}];
    const review=await nativeReview({model,site,spec},native,profiles);
    const measured=networkModel.parse(measuredModel(model,native,review,undefined,"preview"));
    assert.equal(measured.junctions[0].peakLaneGrade,4.285);
    assert.equal(measured.junctions[0].laneGradeLimit,1.5);
    assert.ok(measured.routes.every(r=>r.maxGrade===0));
    assert.ok(measured.issues.some(i=>i.kind==="junction-grade" && i.route==="switch"));
    assert.equal(model.junctions[0].peakLaneGrade,undefined);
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
