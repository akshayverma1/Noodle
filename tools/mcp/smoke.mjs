// Start-Smoke.ps1 -Planner runs this batch. In a -Planner -Interactive
// session, pass individual case names once Noodle.log says Planner city ready.
import fs from "node:fs/promises";
import assert from "node:assert/strict";
import path from "node:path";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { StdioClientTransport } from "@modelcontextprotocol/sdk/client/stdio.js";
import { fileURLToPath } from "node:url";
import { setTimeout as sleep } from "node:timers/promises";

const data = process.env.CSII_USERDATAPATH;
const log = await fs.readFile(path.join(data, "Logs", "Noodle.log"), "utf8");
const match = log.match(/Planner city ready (.*)/);
const folder = (await fs.readdir(path.join(data, "Mods"))).find(s => /^NoodleSmoke-[a-f0-9]{32}$/.test(s));
if (!folder || !match || log.includes("Unloaded Noodle")) throw new Error("Start a disposable Planner session first.");
const pads = [...match[1].matchAll(/float3\(([^)]+)\)/g)].map(m => m[1].replaceAll("f","").split(",").map(Number));
const out = fileURLToPath(new URL("../../artifacts/sessions/" + folder + "/", import.meta.url));
const client = new Client({ name: "noodle-smoke", version: "1" });
await client.connect(new StdioClientTransport({ command: process.execPath, args: [fileURLToPath(new URL("server.mjs", import.meta.url))] }));
const p = (x, z, offset = 0, pad = 0) => ({ x: pads[pad][0]+x, z: pads[pad][2]+z, offset });
const center = (pad = 0) => ({ x:pads[pad][0], z:pads[pad][2] });
import {step as fixture, compileLayout, footprintRadius, rankSites, placements, registerTraces} from "./fixtures.mjs";
let city, approaches, left;
async function fitCase(spec,label="fixture") {
    spec = {explore:250,rotate:0,...spec,layout:fixture.parse(spec.layout)};
    const {layout,explore} = spec;
    const site = await call("survey",{center:layout.center,radius:footprintRadius(layout)+explore+(layout.connectWithin ?? 0)+30,samples:97},label+"-site");
    const ranked = rankSites(spec,site);
    const attempts = [];
    let best;
    for (const {step,survey} of placements(ranked)) {
        const result = await call("plan",{steps:[step],apply:false,map:spec.map},label+"-"+attempts.length,{allowRejection:true});
        const preview = result.steps?.[0];
        if (!preview) throw new Error(result.error ?? "No preview from the game.");
        preview.kind = layout.kind;
        attempts.push({center:step.center,yaw:step.yaw,length:step.length,crossAngle:step.crossAngle,profile:step.profile,tunnelDepth:step.tunnelDepth,
        streetLength:step.streetLength,connections:preview.connections?.length,maxGrade:preview.maxGrade,
        status:result.error ?? preview.status,problems:preview.problems?.slice(0,3)});
        if (result.error) {
            // A rejected candidate must report its own status, even after
            // previewing a much larger layout with many more sections.
            if (preview.status) assert.equal(result.error,preview.status);
            if (preview.problems?.length && preview.sections===0) assert.equal(preview.modelDelta.previewSections,0);
            continue;
        }
        const extra = layout.corridors?.length ?? 0;
        const baseEnds = layout.kind==="diamond" ? 6 : 8;
        const complete = !preview.checkTrafficAt && preview.openEnds===baseEnds+2*extra &&
        (layout.kind==="diamond" ? preview.junctions===6 && preview.carRoutes>=14 :
            preview.junctions===16 && preview.carRoutes>=12);
        const loose = layout.connectWithin ? Math.max(0,baseEnds-preview.connections.length) : 0;
        const score = (preview.review ? 1000 : 0) + (preview.nearBuildings?.length ?? 0)*100 +
        (complete ? 0 : 500) + loose*10 + Math.max(0,preview.maxGrade-10);
        if (!best || best.score>score) best = {score,step,survey,preview,anarchy:result.anarchy,view:result.view};
        if (score===0) break;
    }
    if (!best) return {error:"No placement passed the game's preview.",attempts,survey:ranked[0].survey};
    const {score,...accepted} = best;
    if (accepted.preview.connections?.length) {
        const joined = new Set(accepted.preview.connections.map(c=>c.edge));
        accepted.survey.conflicts = accepted.survey.conflicts.filter(id=>!joined.has(id));
    }
    return {...accepted,attempts};
}
async function call(name, input, label = name, {allowRejection=false}={}) {
    if (name==="plan") input = {...input,steps:input.steps.map(s=>compileLayout(fixture.parse(s),left))};
    if (name==="align_reference" && input.axes) return registerTraces(input);
    const response = await client.callTool({ name, arguments: { city, ...input } }, undefined, { timeout: 130000 });
    const image = response.content[1];
    if (image) await fs.writeFile(path.join(out, label+(image.mimeType==="image/png"?".png":".jpg")), image.data, "base64");
    const text = response.content[0].text;
    await fs.writeFile(path.join(out, label+".json"), text);
    if (response.isError && !allowRejection) throw new Error(text.slice(0, 600));
    return JSON.parse(text);
}
const plan = async (label, steps, apply = true) => {
    const result = await call("plan", { steps, apply }, label);
    console.log(label, result.anarchy, JSON.stringify(result.steps.map(s => ({
        ...s,edges:s.edges?.length,objects:s.objects?.length,ports:undefined,
        built:s.built && [s.built.carRoutes,s.built.railRoutes,s.built.pathRoutes]
    }))));
    assert.equal(result.steps.length,steps.length);
    for (const s of result.steps) {
        assert.equal(s.applied,apply);
        if (apply && s.sections) assert.equal(s.edges.length,s.sections);
    }
    return result.steps;
};
const draw = (network, ...points) => ({ kind:"draw", network, points });
const highway = "highway-2";
const edge = (id,t) => ({edge:id,t});
async function run(task) {
    switch (task) {
        case "top":
            await call("capture",{center:center(1),width:2450,yaw:45},task);
            break;
        case "mark-map": {
            const shot = await call("capture",{center:center(1),pitch:65,yaw:35,width:450},"map");
            const pt = (x,y)=>({u:x*shot.width,v:y*shot.height});
            const marks = [pt(.3,.57),pt(.5,.5),pt(.72,.46)];
            const {steps} = await call("align_reference",{view:shot.view,
                traces:[{network:"Small Road",points:marks},{network:"path",points:[pt(.1,.5),pt(.9,.5)]}]},"from-map");
            const [a,b,c] = steps[0].points;
            const error = Math.hypot(b.x-center(1).x,b.z-center(1).z);
            const [left,right] = steps[1].points;
            const width = Math.hypot(right.x-left.x,right.z-left.z)/.8;
            console.log("Projected centre offset",error,"m, span",width,"m, route",a,c);
            assert.ok(shot.width<=1600 && error<2 && Math.abs(width-450)<5);
            // Treat this angled capture like an external reference. Rectify
            // its four corners independently and compare interior marks to
            // the game's raycasts on the level test pad.
            const corners = [pt(.1,.15),pt(.9,.15),pt(.9,.85),pt(.1,.85)];
            const direct = await call("align_reference",{view:shot.view,
                traces:[{network:"path",points:corners}]},"perspective-landmarks");
            const landmarks = direct.steps[0].points.map(({x,z},i)=>({...corners[i],world:{x,z}}));
            const rectified = await call("align_reference",{landmarks,
                traces:[{network:"path",points:marks}]},"perspective-check");
            const miss = Math.max(...rectified.steps[0].points.map((p,i)=>
                Math.hypot(p.x-steps[0].points[i].x,p.z-steps[0].points[i].z)));
            console.log("Perspective reference error",miss,"m");
            assert.ok(miss<1);
            const [proposal] = await plan("map-preview",[steps[0]],false);
            assert.ok(!proposal.review && proposal.sections>0);
            await assert.rejects(call("align_reference",{view:"expired",traces:[
                {network:"path",points:marks}]},"expired-view"),/view changed/);
            const map = await call("capture",{center:center(1),width:450,map:true},"survey-map");
            const [nw,se] = map.landmarks;
            const v = (nw.v+se.v)/2;
            const projected = await call("align_reference",{view:map.view,traces:[
                {network:"path",points:[{u:nw.u,v},{u:se.u,v}]}]},"map-route");
            assert.equal(projected.steps[0].points[1].x-projected.steps[0].points[0].x,450);
            break;
        }
        case "low":
            await call("capture",{center:center(1),pitch:22,width:465,yaw:31},task);
            break;
        case "vanilla":
            await fs.writeFile(path.join(out,"finish.vanilla"),"");
            await sleep(500);
            break;
        case "anarchy":
            await fs.rm(path.join(out,"finish.vanilla"),{force:true});
            await sleep(500);
            break;
        case "brush": {
            const flag=path.join(out,"finish.brush");
            await fs.writeFile(flag,"");
            try {
                await sleep(500);
                const {matches}=await call("locate",{kind:"selection"},"selection");
                assert.equal(matches[0].kind,"selection");
                const marked=await call("survey",{samples:13,map:true},"painted");
                assert.equal(marked.selection.strokes.length,1);
                assert.equal(marked.selection.strokes[0].points.length,2);
                assert.equal(marked.center.z,center(1).z+80);
                assert.ok(marked.roads.some(r=>r.selected) && marked.roads.some(r=>!r.selected));
                assert.ok(marked.objects.some(r=>r.support && r.size.y>3));
            } finally {
                await fs.rm(flag);
            }
            await sleep(500);
            assert.equal((await call("locate",{kind:"selection"},"cleared")).matches.length,0);
            break;
        }
        case "catalog": {
            const {items} = await call("catalog", {limit:400});
            console.log(items.filter(r => r.kind !== "highway" && (r.lanes === 1 && r.back === 1 || r.kind !== "street")).map(r=>r.network).slice(0,45));
            console.log((await call("catalog", {kind:"objects",query:"pine",limit:6}, "trees")).items);
            break;
        }
        case "preview":
            await plan(task,[draw(highway,p(-188,-30),p(-100,-30))],false);
            break;
        case "mockup": case "build-mockup": {
            const at = (x,z,offset=0)=>p(x,z,offset,1);
            const area={center:center(1),radius:730,samples:65};
            const before=await call("survey",area,"mockup-before");
            const rail={kind:"connect",id:"rail",network:"Double Train Track",from:at(70,-595),to:at(80,610)};
            const through={kind:"connect",id:"east",network:"highway-3",from:at(-625,70,15),to:at(620,95,15),bend:30};
            const hazard=await call("draft",{routes:[rail,{...through,from:at(-625,70,2),to:at(620,95,2)}],map:true},"hazard");
            assert.ok(hazard.issues.some(i=>i.kind==="clearance"));
            const corrected=await call("draft",{base:hazard.design,routes:[through],map:true},"corrected");
            assert.equal(corrected.issues.length,0);
            const model=await call("draft",{base:corrected.design,map:true,routes:[
                {kind:"follow",along:"east",id:"west",network:"highway-3",side:"left",reverse:true,gap:9},
                {kind:"ramp",id:"exit",network:"highway-1",from:{route:"east",at:248},taper:140,run:50,side:"right",follow:true},
                {kind:"extend",id:"landing",network:"highway-1",from:{route:"exit"},length:480,turn:65,grade:-1.25},
                {kind:"connect",id:"path",network:"path",from:at(-550,-240,-15),to:at(570,-320,-15)}
            ]},"custom");
            console.log("Mockup",model.solveMs,model.sections,model.issues,model.junctions);
            const input={design:model.design};
            await call("export_design",input,"model");
            const {svg}=await call("export_design",{...input,format:"svg"},"svg");
            await fs.writeFile(path.join(out,"custom.svg"),svg);
            const check=await call("review_design",{...input,map:true},"checked");
            const after=await call("survey",area,"mockup-after");
            assert.deepEqual(after.roads,before.roads);
            const s=check.steps[0];
            console.log("Preview",s.sections,s.modelDelta,s.carRoutes,s.railRoutes,s.pathRoutes,s.junctionProfiles);
            if (task==="build-mockup") {
                const built=await call("build_design",input,"built-custom");
                const verified=await call("inspect_routes",{edges:built.steps[0].edges},"verified");
                console.log("Built",verified.sections,verified.carRoutes,verified.railRoutes,verified.pathRoutes,verified.junctionProfiles);
                await call("capture",{center:center(1),width:1600,pitch:86},"built-custom-top");
                const j=model.junctions[0].at;
                await call("capture",{center:{x:j.x+50,z:j.z},width:270,pitch:62,yaw:7},"built-custom-fork");
                assert.ok(verified.carRoutes>=3 && verified.railRoutes>=2 && verified.pathRoutes>=2);
            }
            break;
        }
        case "model-loop": {
            const from={...p(-130,0),bearing:"east"}, to={...p(130,0),bearing:"east"};
            const m=await call("draft",{routes:[{kind:"loop",network:"highway-1",id:"return",from,to,side:"left",
                radius:82,crossing:"over",clearance:10}],map:true},"model-loop");
            const preview=await call("review_design",{design:m.design,map:true},"loop-game");
            console.log("Loop",preview.steps[0].modelDelta,preview.steps[0].maxGrade);
            assert.equal(preview.steps[0].carRoutes,1);
            break;
        }
        case "super": {
            const [host]=await plan("host",[draw(highway,p(-260,-550,10),p(260,-550,26))]);
            const area={center:{x:center().x,z:center().z-550},radius:285,samples:5};
            const survey=await call("survey",area,"host-before");
            const line=survey.roads.filter(r=>host.edges.includes(r.edge)).sort((a,b)=>a.curve[0].x-b.curve[0].x);
            const pick=line[Math.floor(line.length/2)];
            const join={kind:"supernode",nodes:[pick.start,pick.end]};
            const [preview]=await plan("super-preview",[join],false);
            console.log(preview.junctionProfiles);
            const [built]=await plan("super-build",[join]);
            assert.ok(built.maxGrade<3.1);
            assert.ok(built.junctionProfiles.some(j=>j.mouthHeightRange>1 && Math.abs(j.laneRise)>1 && j.peakLaneGrade<3.1));
            await call("capture",{center:area.center,width:350,pitch:25},"super-profile");
            const check=await call("survey",area,"host-combined");
            const ends=check.roads.filter(r=>built.edges.includes(r.edge));
            const shared=[ends[0].start,ends[0].end].find(n=>ends[1].start===n || ends[1].end===n);
            assert.ok(shared);
            await plan("super-separate",[{kind:"separate",node:shared}]);
            await call("survey",area,"host-separate");
            break;
        }
        case "pitch": case "pitch-reload": {
            const area={center:center(),radius:600,samples:33};
            if (task==="pitch") {
                await call("survey",area,"pitch-site");
                const m=await call("draft",{routes:[
                    {id:"rising",kind:"connect",network:"highway-3",from:p(-515,0,12),to:p(515,0,37),straight:true},
                    {id:"depart",kind:"ramp",network:"highway-1",from:{route:"rising",at:410},side:"right",
                        follow:true,taper:141,run:140,angle:0}
                ],map:true},"pitch-draft");
                const params={design:m.design,map:true};
                const preview=await call("review_design",params,"pitch-preview");
                console.log("Pitch preview",preview.steps[0].junctionProfiles,preview.steps[0].modelDelta);
                assert.ok(preview.steps[0].maxGrade<3);
                assert.ok(preview.steps[0].modelDelta.maxHeightShift<.02);
                assert.ok(!preview.measured.issues.some(i=>i.kind==="grade" || i.kind==="grade-break"));
                const built=await call("build_design",params,"pitch-built");
                console.log("Pitch applied",built.steps[0].built?.junctionProfiles);
            } else {
                await fs.writeFile(path.join(out,"finish.reload"),"");
                await waitFor("Planner temporary reload");
                city=undefined;
                city=(await call("survey",area,"pitch-reloaded")).city;
            }
            await call("capture",{center:center(),width:325,pitch:21,yaw:5},task+"-side");
            const verified=await call("inspect_routes",{center:center(),radius:250},task+"-checked");
            console.log("Pitch checked",verified.junctionProfiles);
            assert.ok(verified.junctionProfiles.some(j=>j.mouthHeightRange>1 && Math.abs(j.laneRise)>1 &&
                j.peakLaneGrade<5 && j.longestLaneSpan>60));
            assert.ok(verified.maxGrade<3);
            break;
        }
        case "remove": {
            const [host]=await plan("short-crossing",[draw(highway,p(-310,500),p(310,500))]);
            const area={center:{x:center().x,z:center().z+500},radius:335,samples:9};
            const before=await call("survey",area,"remove-before");
            const edges=host.edges.slice(2,-2);
            assert.ok(edges.length);
            const op={kind:"remove",edges};
            await plan("remove-check",[op],false);
            const [cut]=await plan("removed",[op]);
            assert.equal(cut.boundary.length,2);
            const after=await call("survey",area,"remove-after");
            assert.ok(edges.every(id=>!after.roads.some(e=>e.edge===id)));
            const anchors=host.edges.filter(e=>!edges.includes(e));
            for (const key of anchors) assert.deepEqual(after.roads.find(e=>e.edge===key).curve,before.roads.find(e=>e.edge===key).curve);
            const m=await call("draft",{routes:[{kind:"connect",id:"patch",network:highway,from:edge(anchors[1],1),to:edge(anchors[2],0),bend:12}]},"repair");
            const build=await call("build_design",{design:m.design},"repair-build");
            const test=await call("inspect_routes",{edges:[...anchors,...build.steps[0].edges]},"repair-verify");
            assert.equal(test.carRoutes,1);
            break;
        }
        case "queue": {
            const cases = [1,2,3].map(n=>plan("queue-"+n,[draw(highway,p(-190,-30),p(-100,-30))],false));
            await Promise.all(cases);
            await assert.rejects(call("catalog",{city:"0".repeat(32)},"stale"),/Survey/);
            const after = await call("survey",{center:center(),radius:200,samples:5},"untouched");
            assert.equal(after.roads.length,0);
            break;
        }
        case "river": {
            // A real valley west of the two level test areas on Plains.
            const route = await call("route_corridor",{network:"Small Road",from:{x:-4100,z:-1600},
                to:{x:-2900,z:-1600},explore:0,water:"bridge",clearance:12},"river-route");
            assert.ok(route.bridge && route.bridge.length>100);
            const [deck] = await plan(task,[route.step]);
            assert.ok(deck.maxGrade<6 && deck.bridgeSections>0);
            const center = {x:-3580,z:-1600};
            const survey = await call("survey",{center,radius:175,samples:13},"river-site");
            const spans = survey.roads.filter(r=>r.structure==="elevated" && deck.edges.includes(r.edge));
            assert.ok(spans.length>1);
            const middle = spans.flatMap(r=>r.curve).filter(p=>Math.abs(p.x-center.x)<95);
            assert.ok(middle.length && middle.every(p=>Math.abs(p.y-route.bridge.height)<.5));
            await call("capture",{center,width:600,pitch:30,yaw:10},"river-view");
            break;
        }
        case "reference": {
            const pixels = [{u:20,v:0},{u:90,v:15},{u:180,v:0}];
            const trace = await call("align_reference",{
                landmarks:[{...pixels[0],world:{x:p(-350,150).x,z:p(-350,150).z}},
                    {...pixels.at(-1),world:{x:p(-190,150).x,z:p(-190,150).z}}],
                traces:[{network:"Small Road",points:pixels}]});
            assert.equal(trace.metresPerPixel,1);
            await plan(task,trace.steps);
            break;
        }
        case "lanes": {
            // A fresh test pad. Check the city after placement, independently
            // of the counts returned by the planning layer.
            for (const manual of [false,true]) {
                const z=manual?230:-230, label=manual?"explicit":"automatic";
                const [a,b]=await plan(label+"-roads",[
                    draw(highway,p(-310,z+54),p(-190,z+54)),draw(highway,p(190,z-54),p(310,z-54))]);
                const [ramp]=await plan(label+"-link",[{kind:"connect",network:"highway-1",
                    from:edge(a.edges.at(-1),.5),to:edge(b.edges[0],.5),a:2,b:1,
                    ...manual?{balanceA:"remove",balanceB:"keep"}:{}}]);
                assert.ok(ramp.applied);
                const {roads}=await call("survey",{center:center(),radius:450,samples:5},label+"-survey");
                const arms=new Map();
                for (const e of roads) {
                    if (e.mode!=="road" || Math.abs(e.curve[0].z-p(0,z).z)>115) continue;
                    for (const [n,forward,back] of [[e.start,e.forward,e.back],[e.end,e.back,e.forward]]) {
                        if (!arms.has(n)) arms.set(n,[]);
                        arms.get(n).push(back-forward);
                    }
                }
                const forks=[...arms.values()].filter(group=>group.length===3).map(g=>g.sort((a,b)=>b-a));
                assert.ok(forks.some(g=>String(g)===(manual?"2,-1,-1":"3,-1,-2")),JSON.stringify(forks));
                assert.ok(forks.some(g=>String(g)===(manual?"2,1,-2":"2,1,-3")),JSON.stringify(forks));
                console.log("PASS "+label+" lane counts at A and B",forks);
            }
            break;
        }
        case "connect": {
            const [a,b] = await plan("ends",[draw(highway,p(-188,-30),p(-100,-30)),draw(highway,p(100,30),p(188,30))]);
            await plan(task,[{ kind:"connect", from:edge(a.edges.at(-1),1), to:edge(b.edges[0],0), bend:5 }]);
            break;
        }
        case "loop": {
            const [a,b] = await plan("stubs",[draw("highway-1",p(-213,418),p(-125,418)),draw("highway-1",p(-125,264),p(-213,264))]);
            await plan(task,[{ kind:"loop", from:edge(a.edges.at(-1),1), to:edge(b.edges[0],0), crossing:"over", radius:65 }]);
            break;
        }
        case "terrain":
            const [raise] = await plan(task,[{ kind:"terrain", center:{x:p(-400,-300).x,z:p(-400,-300).z}, radius:65, delta:3 }]);
            assert.ok(Math.abs(raise.after-raise.before-3)<.2);
            break;
        case "plant": {
            const {items} = await call("catalog",{kind:"tree",query:"Pine"},"pine");
            const assets = items.map(i=>i.asset);
            const [patch] = await plan(task,[{kind:"plant",center:{x:p(245,270).x,z:p(245,270).z},
                radius:36,spacing:14,assets}]);
            assert.ok(patch.count>1 && patch.objects.length===patch.count);
            break;
        }
        case "avenue": {
            const {items} = await call("catalog",{kind:"tree",query:"Pine"},"conifers");
            assert.ok(items.length>0 && items.every(r=>r.kind==="tree"));
            const at = {x:p(0,191).x,z:p(0,191).z};
            const [road,grove] = await plan(task,[draw("Small Road",p(-94,191),p(94,191)),
                {kind:"plant",assets:items.map(t=>t.asset),center:at,pattern:"rows",spacing:14,margin:5,radius:62}]);
            const spot = await call("survey",{center:at,radius:110,trees:true,samples:3},"avenue-check");
            const added = spot.objects.filter(r=>grove.objects.includes(r.object));
            assert.ok(added.length>0 && added.length===grove.count);
            assert.ok(added.every(r=>Math.abs(r.at.z-at.z)>=13.9));
            assert.ok(road.edges.every(id=>spot.roads.some(r=>r.edge===id)));
            break;
        }
        case "trees": case "building": {
            const query = task === "trees" ? "Pine" : "Park";
            const { items } = await call("catalog", {kind:"objects", query, limit:200},task+"-catalog");
            const asset = items.find(r => task === "trees" ? /^Pine/i.test(r.name) : /^BicyclePark01$/i.test(r.name));
            console.log(asset ?? items.slice(-5));
            if (!asset) throw new Error("Missing " + query);
            const objects = item => [{kind:"objects",items:[item]}];
            const z = task === "trees" ? -230 : -130;
            const [add] = await plan(task+"-add", objects({action:"add",asset:asset.asset,at:p(-460,z)}));
            if (task==="building") {
                const [straight] = await plan("through-park",[draw("Small Road",p(-590,z),p(-330,z))],false);
                assert.ok(straight.nearBuildings?.some(o=>o.object===add.objects[0]));
                const proposal = await call("route_corridor",{network:"Small Road",
                    from:p(-590,z),to:p(-330,z),explore:100,margin:10});
                assert.equal(proposal.conflicts.length,0);
                assert.ok(proposal.step.points.length>2);
                const [bypass] = await plan("bypass",[proposal.step],false);
                assert.ok(!bypass.review);
                assert.equal(bypass.nearBuildings,undefined);
                const centre = {x:p(-460,z).x,z:p(-460,z).z};
                const unchanged = await call("survey",{center:centre,radius:34,samples:3},"park-check");
                assert.ok(unchanged.objects.some(o=>o.object===add.objects[0]));
            }
            const [move] = await plan(task+"-move", objects({action:"move",object:add.objects[0],at:p(-400,z),yaw:45}));
            await plan(task+"-delete", objects({action:"delete",object:move.objects[0]}));
            break;
        }
        case "modes":
            const [modes] = await plan(task,[{kind:"bundle",routes:[
                {network:"Small Road",points:[p(-120,-400),p(380,-400)]},
                {network:"Double Train Track",points:[p(130,-620,-15),p(130,-180,-15)]},
                {network:"path",points:[p(70,-540),p(35,-440,12),p(35,-360,12),p(70,-260)]}
            ]}]);
            assert.ok(modes.bridgeSections && modes.tunnelSections);
            assert.deepEqual([modes.built.carRoutes,modes.built.railRoutes,modes.built.pathRoutes],[2,2,2]);
            break;
        case "choose": {
            const choice = await fitCase({layout:{kind:"stack",center:center(1)},explore:60,rotate:5});
            console.log("Site",choice.survey,choice.attempts,choice.preview.carRoutes);
            assert.equal(choice.preview.carRoutes,12);
            break;
        }
        case "natural": {
            // Measured on a 900 px overhead view. Register just the main
            // axis on ungraded land east of the first Plains test pad.
            const from = {u:265,v:66}, to = {u:634,v:439};
            const start = performance.now();
            const aligned = await call("align_reference",{
                landmarks:[{...from,world:{x:4540,z:-2400}},{...to,world:{x:6020,z:-2400}}],
                axes:[{kind:"stack",from,to}]
            },"aligned-stack");
            const choice = await fitCase({layout:aligned.steps[0],explore:0,map:true},"natural-fit");
            console.log("Natural site",choice.survey,choice.attempts);
            assert.ok(choice.view && !choice.preview.alignment && !choice.mapWarning);
            assert.ok(!choice.anarchy && !choice.preview.review && !choice.preview.nearBuildings);
            assert.ok(choice.preview.carRoutes===12 && choice.preview.maxGrade<=10);
            const [built] = await plan("natural-build",[choice.step]);
            const trace = await call("inspect_routes",{edges:built.edges},"natural-trace");
            assert.equal(trace.carRoutes,12);
            assert.equal(trace.junctions,16);
            assert.equal(trace.sections,choice.preview.sections);
            assert.ok(trace.tunnelSections>0 && trace.bridgeSections>0 && trace.maxGrade<=10);
            console.log("Reference to built and verified",Math.round(performance.now()-start),"ms");
            await call("capture",{center:choice.step.center,width:2250,pitch:87,yaw:45},"natural-top");
            await call("capture",{center:choice.step.center,width:530,pitch:28,yaw:35},"natural-low");
            break;
        }
        case "natural-diamond": {
            const layout = {kind:"diamond",street:"Small Road",center:{x:4860,z:-1360},yaw:-15};
            const area = {center:layout.center,radius:820,samples:9};
            const before = await call("survey",area,"diamond-before");
            const fit = await fitCase({layout,explore:250,rotate:25},"diamond-fit");
            assert.ok(!fit.anarchy && !fit.preview.review && !fit.preview.nearBuildings);
            assert.deepEqual(fit.survey.conflicts,[]);
            assert.ok(fit.preview.maxGrade<10 && fit.preview.carRoutes===14);
            const [built] = await plan("diamond-build",[fit.step]);
            assert.equal(built.built.carRoutes,14);
            const after = await call("survey",area,"diamond-after");
            for (const road of before.roads)
                assert.deepEqual(after.roads.find(r=>r.edge===road.edge)?.curve,road.curve);
            console.log("Diamond preserved",before.roads.length,"nearby roads");
            await call("capture",{center:fit.step.center,pitch:68,yaw:6,width:1340},"diamond-top");
            break;
        }
        case "approaches": {
            // Leave an unequal gap and lateral shift on each carriageway.
            // The model supplies one search radius, no end-by-end pairings.
            const [s] = await plan("free-ends",[{kind:"stack",center:center(1)}],false);
            const routes = s.ports.map((port,i)=>{
                const dx = Math.round((port.x-center(1).x)/740), dz = Math.round((port.z-center(1).z)/740);
                const point = distance=>({x:port.x+dx*distance-dz*5,z:port.z+dz*distance+dx*5});
                const points = [point(-36+4*i),point(34)];
                if (port.entry) points.reverse();
                return {network:port.network,points};
            });
            [approaches] = await plan(task,[{kind:"bundle",routes}]);
            const survey = await call("survey",{center:center(1),radius:800,samples:9,overview:true},"overview-before");
            assert.equal(survey.openEnds,16);
            assert.equal(survey.nearestEnds.length,16);
            assert.ok(survey.nearestEnds.every(p=>approaches.edges.includes(p.anchor.edge)));
            assert.equal(survey.roads,undefined);
            const fit = await fitCase({layout:{kind:"stack",center:center(1),connectWithin:85}},"attached-fit");
            assert.equal(fit.preview.connections.length,8);
            assert.equal(fit.survey.shift,0);
            assert.ok(!fit.survey.conflicts.some(id=>approaches.edges.includes(id)));
            assert.ok(!fit.preview.review && fit.preview.carRoutes===12);
            const rough = {kind:"stack",center:{x:center(1).x+42,z:center(1).z+38},yaw:12,connectWithin:65};
            const measured = await fitCase({layout:rough,rotate:20,explore:100},"measured-fit");
            assert.ok(measured.survey.alignedToRoads);
            assert.ok(Math.abs(measured.step.yaw)<1 && Math.abs(measured.step.crossAngle-90)<1);
            assert.equal(measured.preview.connections.length,8);
            assert.equal(measured.preview.carRoutes,12);
            const sized = await fitCase({layout:{...rough,connectWithin:18},rotate:20,explore:100},"measured-span");
            assert.ok(sized.step.length<1480 && sized.step.length>1400);
            assert.equal(sized.preview.connections.length,8);
            assert.equal(sized.preview.carRoutes,12);
            console.log("Measured",sized.step.length,"m across all eight ends in",sized.attempts.length,"preview(s)");
            break;
        }
        case "combined": case "build-combined": {
            const layout = {kind:"stack",center:center(1),connectWithin:approaches?85:undefined,corridors:[
                {network:"Double Train Track",offset:-27},
                {network:"path",yaw:90,shift:-207,offset:-12}
            ]};
            const [s] = await plan(task,[layout],task==="build-combined");
            for (const graph of s.applied ? [s,s.built] : [s]) {
                assert.deepEqual([graph.carRoutes,graph.railRoutes,graph.pathRoutes],[12,2,2]);
                assert.equal(graph.openEnds,12);
                assert.equal(graph.junctions,16);
            }
            if (s.applied) {
                assert.ok(s.built.ports.every(p=>s.edges.includes(p.anchor.edge)));
                if (approaches) {
                    assert.equal(s.connections.length,8);
                    assert.ok(s.connections.every(c=>approaches.edges.includes(c.edge)));
                    const trace = await call("inspect_routes",{edges:[...approaches.edges,...s.edges]},"through-approaches");
                    assert.deepEqual([trace.openEnds,trace.carRoutes,trace.railRoutes,trace.pathRoutes],[12,12,2,2]);
                    assert.ok(trace.ports.filter(p=>p.network.startsWith("Highway")).every(p=>approaches.edges.includes(p.anchor.edge)));
                    break;
                }
                const port = s.built.ports.find(p=>!p.entry && p.x<layout.center.x-600);
                await plan("join-port",[draw("highway-3",port.anchor,{x:port.x-105,z:port.z})],false);
            }
            break;
        }
        case "above": case "build-above": case "stack": case "build-stack": {
            const tunnel = !task.endsWith("above");
            const [s] = await plan(task,[{kind:"stack",center:center(1),tunnel}],task.startsWith("build-"));
            assert.equal(s.openEnds,8);
            assert.equal(s.junctions,16);
            assert.ok(!s.checkTrafficAt);
            assert.equal(s.carRoutes,12);
            assert.equal(s.tunnelSections>0,tunnel);
            assert.ok(s.maxGrade<10 && s.bridgeSections>0);
            if (s.applied) {
                assert.equal(s.built.carRoutes,12);
                assert.equal(s.built.junctions,16);
                assert.ok(s.built.ports.every(port=>!port.to.length || port.to.length===3));
            }
            break;
        }
        case "ramp": {
            const [trunk] = await plan("deck",[draw("highway-3",p(-525,10,14),p(-525,340,14))]);
            const [branch] = await plan(task,[{kind:"ramp",from:edge(trunk.edges.at(-1),1),side:"right"}]);
            assert.equal(branch.fork,undefined);
            break;
        }
        case "quay": {
            const at = {x:p(-662,100).x,z:p(-662,100).z};
            const [trunk] = await plan(task,[{...draw("highway-3",p(-662,0,12),p(-662,170,12)),quay:"left"}]);
            const verify = async label=>{
                const site = await call("survey",{center:at,radius:105,samples:3},label);
                const source = site.roads.filter(r=>trunk.edges.includes(r.edge));
                assert.ok(source.length>0 && source.every(r=>r.structure==="quay-left"),JSON.stringify(source.map(r=>r.structure)));
            };
            await verify("quay-check");
            const [branch] = await plan("quay-ramp",[{kind:"ramp",from:edge(trunk.edges.at(-1),1),side:"right",separateBarriers:true}]);
            assert.ok(branch.fork);
            await verify("quay-after");
            await call("capture",{center:{...at,z:at.z+75},pitch:47,yaw:15,width:155},"quay-view");
            break;
        }
        case "diamond":
            const [diamond] = await plan(task,[{kind:"diamond",center:center(1),street:"Small Road"}],false);
            assert.equal(diamond.junctions,6);
            assert.equal(diamond.openEnds,6);
            break;
        case "cross":
            await plan(task,[draw("Small Road",p(280,-120),p(500,-120)),draw("Small Road",p(390,-200),p(390,-10))]);
            break;
        case "edit": {
            const [road] = await plan("source",[draw(highway,p(395,30),p(430,220),p(410,490))]);
            const from = edge(road.edges[0],0), to = edge(road.edges.at(-1),1);
            for(const edit of [
                {kind:"smooth",from,to,bend:5},
                {kind:"slope",from,to,profile:"crest",rise:10},
                {kind:"move",from:edge(road.edges[1],1),across:10},
                {kind:"divide",from:to,lanes:1},
                {kind:"parallel",from,to,gap:10,reverse:true}
            ]) {
                try {
                    const [result] = await plan(edit.kind,[edit],edit.kind==="parallel");
                    if (edit.kind==="slope") assert.ok(result.maxGrade > 4 && result.maxGrade < 8);
                }
                catch(e) {console.log(edit.kind,e.message.slice(0,300));process.exitCode=1;}
            }
            break;
        }
        case "merge": {
            const [a,b] = await plan("pair",[draw("highway-1",p(-560,-235),p(-460,-235)),
                draw("highway-1",p(-560,-200),p(-460,-200))]);
            await plan(task,[{kind:"merge",from:edge(a.edges.at(-1),1),to:edge(b.edges.at(-1),1)}]);
            break;
        }
        case "crest": {
            const source = JSON.parse(await fs.readFile(path.join(out,"source.json"),"utf8"));
            const road = source.steps[0];
            const [built] = await plan(task,[{kind:"slope",from:edge(road.edges[0],0),
                to:edge(road.edges.at(-1),1),profile:"crest",rise:10}]);
            const fresh = await call("survey",{center:center(),radius:630,samples:3},"crest-site");
            const heights = fresh.roads.filter(r=>built.edges.includes(r.edge)).flatMap(r=>r.curve.map(p=>p.y));
            assert.ok(Math.abs(Math.max(...heights)-Math.min(...heights)-10)<.1);
            break;
        }
        case "overview":
            await call("capture",{center:center(),width:2250},task);
            break;
        case "fork":
            await call("capture",{center:{x:p(-525,355).x,z:p(-525,355).z},pitch:54,yaw:12,width:115},task);
            break;
        case "turbine": case "build-turbine": {
            const kind = "turbine";
            const result = await call("plan",{map:true,steps:[{kind,center:center(1)}],
                apply:task==="build-turbine" },task);
            const [t] = result.steps;
            assert.ok(result.view && !t.alignment && !result.mapWarning);
            console.log(kind,t.sections,"sections",t.carRoutes,"driving routes",t.maxGrade,"max grade");
            assert.equal(t.openEnds,8);
            assert.equal(t.junctions,16);
            assert.ok(!t.checkTrafficAt);
            assert.equal(t.carRoutes,12);
            if (kind==="turbine") assert.ok(t.maxGrade<10 && t.bridgeSections>0 && t.tunnelSections>0);

            break;
        }
        case "capture":
            await call("capture",{center:center(1),width:1850},task);
            break;
        case "site": {
            const site = await call("survey", {center:center(1),radius:920,samples:5},task);
            console.log(site.roads.length,site.objects.length,site.heights);
            break;
        }
        case "reload": {
            const area = {center:center(1),radius:800};
            const before = await call("inspect_routes",area,"before-reload");
            const old = city;
            await fs.writeFile(path.join(out,"finish.reload"),"");
            await waitFor("Planner temporary reload");
            await assert.rejects(call("catalog",{},"old-city"),/Survey/);
            const survey = await call("survey",{...area,samples:5},"after-reload");
            city = survey.city;
            assert.notEqual(city,old);
            const after = await call("inspect_routes",{edges:survey.roads.map(r=>r.edge)},"reloaded-routes");
            for (const field of ["sections","bridgeSections","tunnelSections","junctions","openEnds",
                "carTurns","carRoutes","railRoutes","pathRoutes"]) assert.equal(after[field],before[field],field);
            assert.deepEqual([after.carRoutes,after.railRoutes,after.pathRoutes],[12,2,2]);
            const map = await call("capture",{center:area.center,width:area.radius*2,map:true},"multimodal-map");
            assert.ok(map.view && map.width>800);
            console.log("Reload verified",after.sections,"sections",after.carRoutes,"car routes",
                after.railRoutes,"rail directions",after.pathRoutes,"path directions");
            break;
        }
        case "drive":
            await fs.writeFile(path.join(out,"finish.drive"),"");
            await waitFor("Planner 12 cars");
            break;
        default: throw new Error("Unknown test " + task);
    }
}
async function waitFor(milestone) {
    for (let i=0;i<180;i++) {
        const text = await fs.readFile(path.join(data,"Logs","Noodle.log"),"utf8");
        const line = text.split(/\r?\n/).find(l=>l.includes("PASS "+milestone));
        if (line) { console.log(line); return; }
        if (text.includes("Smoke failed")) break;
        await sleep(1000);
    }
    throw new Error(milestone+" failed. See Noodle.log.");
}
try {
    const site = await call("survey",{ center:center(),radius:650,samples:5 });
    city = site.city;
    left = site.leftHandTraffic;
    console.log(folder, pads, city, site.roads.length, site.objects.length, site.treeCount);
    const tasks = process.argv.slice(2);
    if (!tasks.length) {
        const development = (await fs.readdir(out)).includes("Development.json");
        tasks.push("vanilla","queue","river","choose","above","combined","diamond","turbine","reference","mark-map","connect",
            "loop","modes","ramp","fork","quay","avenue","edit","crest","cross");
        if (development) tasks.push("anarchy","trees","building","plant","vanilla");
        if (!site.leftHandTraffic) tasks.push("natural","natural-diamond");
        tasks.push("terrain","merge","approaches","build-combined","site","reload","top","low","drive");
    }
    for (const task of tasks) {
        try { await run(task); }
        catch (error) {
            console.error(task,error.message);
            process.exitCode = 1;
            if (["approaches","build-combined","reload"].includes(task)) break;
            await sleep(400);
        }
    }
} finally { await client.close(); }
