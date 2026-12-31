import test from "node:test";
import assert from "node:assert/strict";
import {design,flat,operation} from "./model.mjs";
import {measuredModel,nativeReview} from "./native-review.mjs";
import {laneDividers,laneLabels,laneSchedule,laneText} from "./lane-labels.mjs";
import {checkLanes} from "./lanes.mjs";
import {registerTraces} from "./reference.mjs";
import {intent,networkModel,reference} from "./design-schema.mjs";
import {step} from "./schema.mjs";
import {svg} from "./svg.mjs";
import {renderMap} from "./map.mjs";

const p=(x,z=0)=>({x,z,y:12,bearing:90});
const road={id:"Main",kind:"connect",network:"highway",lanes:{forward:2,back:2},
    from:p(-400),to:p(400),straight:true};
function town(left=false) {
    const catalog=[[2,2],[3,2],[1,0],[2,0],[3,0],[4,0]].map(([lanes,back])=>({
        network:"H"+lanes+"-"+back,width:4*(lanes+back+1),kind:"highway",lanes,back,
        median:(left?1:-1)*(lanes-back)*1.75
    }));
    return {...flat(0,left),catalog};
}
const fan={junctions:[{id:"Merge",at:{x:0,z:0,y:12},bearing:90,through:["Main","Beyond"]}],
    routes:[{...road,to:{junction:"Merge"},auxiliaryLength:100},
        {...road,id:"Beyond",from:{junction:"Merge",order:1}},
        {id:"In",network:"H1-0",kind:"connect",from:{x:400,z:90,y:12,bearing:270},
            to:{junction:"Merge",side:"front",order:0}}]};
const roadRuns=(m,id="Main")=>m.routes.find(r=>r.id===id).laneRuns.map(r=>[r.forward,r.back]);
const fake=m=>operation(m).sections.map((s,part)=>{
    const e=m.sections[part];
    return {...s,part,structure:e.structure,mode:e.mode,width:e.width,
        forward:e.reversed?e.back:e.forward,back:e.reversed?e.forward:e.back};
});
for (const left of [false,true]) test("a reversed auxiliary lane keeps the median and the mainline aligned, left traffic "+left,async()=>{
    const site=town(left);
    const model=networkModel.parse(await design(fan,site));
    assert.deepEqual(roadRuns(model),[[2,2],[2,3]]);
    assert.equal(model.laneChecks[0].balanced,true);
    assert.deepEqual(model.laneChecks[0].shoulderGaps,[{left:"In",right:"Beyond",metres:.5}]);
    assert.deepEqual(model.laneChecks[0].back,{incoming:3,outgoing:3});
    const main=model.routes[0],s=model.sections[main.sections.at(-1)];
    assert.equal(s.reversed,true);
    assert.equal(s.network,"H3-2");
    assert.ok(Math.abs(s.curve[3].z-(left?-1.75:1.75))<.001);
    assert.ok(Math.abs(model.sections[model.routes[1].sections[0]].curve[0].z)<.001);
    assert.equal(model.nodes.filter(n=>n.degree===1).length,3);
    const native=fake(model);
    assert.deepEqual(native[s.id].curve,s.curve.slice().reverse());
    const review=await nativeReview({site,model,spec:fan},native);
    assert.equal(review.laneChecks[0].balanced,true);
    assert.deepEqual(review.laneChecks[0].shoulderGaps,model.laneChecks[0].shoulderGaps);
    const wider=structuredClone(native);
    for (const e of wider) if (model.sections[e.part].route==="In") e.width+=1;
    const touching=await nativeReview({site,model,spec:fan},wider);
    assert.equal(touching.laneChecks[0].shoulderGaps[0].metres,0);
    const verified=networkModel.parse(measuredModel(model,native,review,null,"preview"));
    assert.deepEqual(roadRuns(verified),roadRuns(model));
    assert.deepEqual(verified.sections[s.id].curve,s.curve);
    native[s.id].forward=2;
    const changed=await nativeReview({site,model,spec:fan},native);
    assert.ok(changed.issues.some(i=>i.kind==="lane-mismatch"));
    assert.equal(changed.laneChecks[0].balanced,false);
    assert.deepEqual(roadRuns(measuredModel(model,native,changed,null,"preview")),[[2,2],[2,3],[2,2]]);
});

test("a retained highway gets a lane table in the requested direction without adding construction",async()=>{
    const roads=[0,1].map(i=>({edge:(100+i)+".1",start:i+".1",end:(i+1)+".1",name:"Main",
        mode:"road",structure:"surface",width:12+4*i,network:"H"+(2+i)+"-0",forward:2+i,back:0,
        curve:[0,30,60,90].map(n=>({x:i*90+n,z:0,y:12}))}));
    const site={...town(),roads};
    const m=await design({routes:[{kind:"existing",street:"Main",toward:"west",id:"West"}]},site);
    assert.equal(m.sections.length,0);
    assert.deepEqual(laneSchedule(m.sections,m.routes).rows.map(r=>[r.id,r.range,r.text]),
        [["West","0–90 m","←3"],["West","90–180 m","←2"]]);
    const table=svg(m,site).split('id="lane-schedule"')[1];
    assert.ok(table.includes("West") && table.includes("←2") && table.includes("←3"));
    assert.ok(renderMap(site,[],site,[],m.routes).height>renderMap(site).height);
});

test("road fork counts exclude crossing rails and use a retained end only once",()=>{
    const curve=[0,30,60,90].map(n=>p(n));
    const e={mode:"road",forward:1,back:0,curve};
    const single={sections:[{...e,start:0,route:"Off"}],junctions:[],
        nodes:[{at:p(0),anchor:{edge:"1.1",t:0}}]};
    const site={roads:[{...e,edge:"1.1"}]};
    assert.deepEqual(checkLanes(single,site),[]);
    single.nodes[0].anchor.t=.5;
    site.roads[0].mode="rail";
    assert.deepEqual(checkLanes(single,site),[]);
});

test("a missing type and Keep preserve the through lanes and report the missing merge independently",async()=>{
    for (const keep of [false,true]) {
        const site=town(), spec=structuredClone(fan);
        if (keep) spec.junctions[0].balance="keep";
        else site.catalog=site.catalog.filter(t=>t.back===0 || t.lanes===2);
        const m=await design(spec,site);
        assert.deepEqual(roadRuns(m),[[2,2]]);
        assert.equal(m.laneChecks[0].balanced,false);
        assert.deepEqual(m.laneChecks[0].forward,{incoming:2,outgoing:2});
        assert.deepEqual(m.laneChecks[0].back,{incoming:3,outgoing:2});
    }
});

test("requested cross-sections are visible in previews and in the interop schema",async()=>{
    const site=town(), route={...road,laneChanges:[{at:145,lanes:{forward:3,back:2}},{at:-80,lanes:2}]};
    const m=networkModel.parse(await design({routes:[route]},site));
    assert.deepEqual(roadRuns(m),[[2,2],[3,2],[2,0]]);
    const tags=laneLabels(m.sections,[],p=>[500+p.x,300-p.z],[0,0,1000,600]);
    assert.deepEqual(tags.map(t=>t.text).sort(),["←2  2→","←2  3→","2→"].sort());
    assert.equal(laneText({forward:3,back:2},true),"←3  2→");
    const output=svg(m,site);
    assert.match(output,/data-forward="3" data-back="2"/);
    assert.match(output,/id="lane-counts"/);
    assert.match(output,/id="lane-schedule"/);
    assert.deepEqual(laneSchedule(m.sections).rows.map(r=>r.range),["0–145 m","145–720 m","720–800 m"]);
    assert.match(output,/145–720 m/);
    const asymmetric=m.sections.find(s=>s.forward===3);
    for (const left of [true,false]) {
        const lines=laneDividers(asymmetric,left,1);
        assert.equal(lines.length,4);
        assert.equal(lines[1].median,true);
        assert.equal(lines[1].curve[0].z-asymmetric.curve[0].z,left?-2:2);
    }
    for (const t of tags) assert.ok(output.includes(t.text));
    assert.ok(renderMap(site,m.sections).png.length>100);
    const marks=[{u:0,v:0,world:{x:0,z:0}},{u:500,v:500,world:{x:500,z:-500}}];
    const traces=reference.traces.parse([{network:"highway",points:marks.map(({u,v})=>({u,v})),lanes:3}]);
    const sketch=registerTraces({landmarks:marks,traces});
    assert.equal(sketch.draft.routes[0].lanes,3);
    assert.equal(sketch.steps.length,0); // Plain Draw would lose the counts.
    assert.throws(()=>intent.parse({routes:[{...road,lanes:{forward:0,back:0}}]}));
    await assert.rejects(()=>design({routes:[{...road,lanes:12}]},site),/No matching highway/);
});

test("a large raster sketch retains its full lane table when labels crowd each other",()=>{
    const rows=Array.from({length:53},(_,i)=>({route:"Highway "+i,mode:"road",forward:2,back:1,width:16,structure:"surface",
        curve:[0,10,20,30].map(x=>p(x,i*4))}));
    const site={...town(),center:{x:15,z:100},radius:140};
    const map=renderMap(site,rows);
    const single=renderMap(site,rows.slice(0,1));
    assert.equal(map.height-single.height,laneSchedule(rows).height-laneSchedule(rows.slice(0,1)).height);
    assert.deepEqual(map.landmarks,single.landmarks);
});

test("direct and drafted ramps can keep or remove lanes independently at A and B",async()=>{
    step.parse({kind:"connect",from:{edge:"1.2",t:.2},to:{edge:"3.4",t:.7},balanceA:"keep",balanceB:"remove"});
    const a={...road,id:"a",lanes:3},b={...a,id:"b",from:p(-400,-100),to:p(400,-100)};
    const link={kind:"connect",id:"link",network:"H1-0",from:{route:"a",at:220},to:{route:"b",at:580}};
    const m=await design({routes:[a,b,link]},town());
    assert.deepEqual(roadRuns(m,"a"),[[3,0],[4,0],[3,0]]);
    assert.deepEqual(roadRuns(m,"b"),[[3,0],[4,0],[3,0]]);
    assert.equal(m.laneChecks.length,2);
    assert.ok(m.laneChecks.every(j=>j.balanced));
    const overridden=await design({routes:[a,b,{...link,balanceA:"keep",balanceB:"remove"}]},town());
    assert.deepEqual(roadRuns(overridden,"a"),[[3,0]]);
    assert.deepEqual(roadRuns(overridden,"b"),[[3,0],[2,0],[3,0]]);
});

test("ramps take the outside lane on either face of an asymmetric prefab in either traffic system",async()=>{
    for (const left of [false,true]) for (const reverse of [false,true]) for (const entry of [false,true]) {
        const site=town(left), sign=left?-1:1;
        const offsets=values=>values.map(v=>v*sign).sort((a,b)=>a-b);
        Object.assign(site.catalog[1],{laneOffsets:offsets([.5,4,7.5]),backOffsets:offsets([4,7.5])});
        site.catalog[2].laneOffsets=offsets([.25]);
        const ramp={id:"Ramp",kind:"ramp",network:"H1-0",entry,follow:true,taper:140,
            [entry?"to":"from"]:{route:"Main",at:400,reverse}};
        const model=await design({routes:[road,ramp]},site);
        const mouth=model.routes[1][entry?"end":"start"];
        // Median moves 1.75 m. Line up the driving lanes, 7.5 m and 0.25 m
        // from their respective road centres.
        assert.equal(mouth.z,(reverse?1:-1)*sign*9);
        assert.equal(model.laneChecks[0].balanced,true);
    }
});

test("the chosen lane sets the ramp mouth exactly once, even with a shifted guide",async()=>{
    const main={...road,lanes:2,laneChanges:[{at:300,lanes:3},{at:500,lanes:2}]};
    for (const at of [300,400,500]) for (const entry of [false,true]) {
        const ramp={id:"Ramp",kind:"ramp",network:"H1-0",entry,follow:true,taper:140,
            [entry?"to":"from"]:{route:"Main",at},junction:"standard"};
        const model=await design({routes:[main,ramp]},town());
        const wide=at===400 || (entry?at===300:at===500);
        assert.equal(model.routes[1][entry?"end":"start"].z,wide?-6:-2);
        assert.equal(model.laneChecks[0].balanced,wide && at!==400);
        if (at===400) {
            const joined=await design({routes:[main,{...ramp,junction:"super"}]},town());
            const check=joined.laneChecks[0];
            assert.equal(check.junction,"Ramp");
            // The far mouth is at the lane change. Check its two
            // through lanes and the ramp where the deck actually splits.
            assert.deepEqual(check.forward,{incoming:3,outgoing:3});
        }
    }
});

test("street substitution uses the game's preferred variant and skips special prefabs",async()=>{
    const site=town();
    site.catalog=["Gate","Local","Avenue","Boulevard"].map((network,i)=>({kind:"street",network,
        lanes:i===2?2:3,back:0,width:i===2?12:16,automatic:i!==0,variants:i===2?["Boulevard"]:[]}));
    const a={...road,network:"Avenue",lanes:2,laneChanges:[{at:350,lanes:3}]};
    const m=await design({routes:[a]},site);
    assert.equal(m.sections.at(-1).network,"Boulevard");
    assert.equal((await design({routes:[{...a,network:"street",lanes:3}]},site)).sections[0].network,"Local");
    assert.equal((await design({routes:[{...a,network:"Gate",lanes:3}]},site)).sections[0].network,"Gate");
});

test("Follow tracks the outer edge of a planned widening",async()=>{
    for (const side of ["right","left"]) {
        const a={...road,lanes:2,laneChanges:[{at:340,lanes:3}]};
        const b={id:"Bypass",kind:"follow",network:"H1-0",along:a.id,side,gap:.5};
        const model=await design({routes:[a,b]},town());
        const rail=model.routes[1];
        assert.equal(rail.start.z,side==="right"?-10.5:10.5);
        assert.equal(rail.end.z,side==="right"?-14.5:10.5);
        assert.equal(rail.alignment.minRadius===null,side==="left");
    }
});

test("exit pockets add across successive exits but share a weaving lane between a merge and exit",async()=>{
    const main={...road,lanes:2};
    const off=(id,at,z)=>({id,kind:"connect",network:"H1-0",from:{route:"Main",at},to:p(360,z)});
    const first=off("Outside",300,-140), last=off("Inside",360,-70);
    const two=await design({routes:[main,first,last]},town());
    assert.deepEqual(roadRuns(two),[[2,0],[3,0],[4,0],[3,0],[2,0]]);
    assert.equal(two.laneChecks.length,2);
    assert.ok(two.laneChecks.every(j=>j.balanced));
    assert.deepEqual(two.routes.slice(1).map(r=>r.start.z),[-10,-6]);
    const both=await design({routes:[main,first,off("Other",360,70)]},town());
    assert.deepEqual(both.routes.slice(1).map(r=>r.start.z),[-6,6]);
    assert.ok(both.sections.filter(e=>e.forward===4).every(e=>Math.abs(e.curve[0].z)<.001));
    const enter={...first,from:p(-370,-120),to:{route:"Main",at:300}};
    const weave=await design({routes:[main,enter,last]},town());
    assert.deepEqual(roadRuns(weave),[[2,0],[3,0],[2,0]]);
    assert.ok(weave.laneChecks.every(j=>j.balanced));
    assert.equal(weave.routes[1].end.z,-6);
    assert.equal(weave.routes[2].start.z,-6);
});

for (const left of [false,true]) for (const t of [0,1])
test("a fork continues the retained median, left traffic "+left+", end "+t,async()=>{
    const site=town(left);
    const host={edge:"30.1",network:"H3-2",width:24,mode:"road",structure:"elevated",forward:3,back:2,
        start:"1.1",end:"2.1",curve:(t?[-90,-60,-30,0]:[0,-30,-60,-90]).map(x=>p(x))};
    site.roads=[host];
    const at={edge:host.edge,t};
    const median=site.catalog.find(q=>q.network===host.network).median*(t?1:-1);
    const extra=t?{from:{junction:"Fork",order:1},to:p(350,-45)}:
        {from:{...p(350,45),bearing:270},to:{junction:"Fork",side:"front",order:-1}};
    const model=await design({junctions:[{id:"Fork",at,bearing:90,through:["Main"]}],
        routes:[{...road,from:{junction:"Fork"},to:p(400,-median)},
            {kind:"connect",id:"Ramp",network:"H1-0",...extra}]},site);
    assert.ok(Math.abs(model.routes[0].start.z+median)<.001);
    assert.equal(model.laneChecks[0].balanced,true);
    assert.deepEqual(networkModel.parse(model).laneChecks[0].roads.filter(r=>r.retained).map(r=>r.route),[host.edge]);
    assert.equal(host.curve[t*3].z,0);
});

test("a named fork respects an explicit lane drop or a left-hand branch",async()=>{
    const main={...road,lanes:3,to:{junction:"Fork"}};
    const next={...road,id:"Through",lanes:3,from:{junction:"Fork",order:1}};
    const off={id:"Left",kind:"connect",network:"H1-0",from:{junction:"Fork",order:0},to:p(360,80)};
    const junctions=[{id:"Fork",at:{x:0,y:12,z:0},bearing:90,through:["Main","Through"]}];
    const normal=await design({junctions,routes:[main,next,off]},town());
    assert.deepEqual(roadRuns(normal),[[3,0],[4,0]]);
    assert.equal(normal.routes[0].end.z,2);
    assert.equal(normal.routes[1].start.z,0);
    assert.equal(normal.laneChecks[0].balanced,true);
    const drop=await design({junctions,routes:[main,next,{...off,balanceA:"remove"}]},town());
    assert.deepEqual(roadRuns(drop),[[3,0]]);
    assert.deepEqual(roadRuns(drop,"Through"),[[2,0],[3,0]]);
    assert.equal(drop.laneChecks[0].balanced,true);
});
