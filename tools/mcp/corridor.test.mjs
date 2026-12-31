import test from "node:test";
import assert from "node:assert/strict";
import {z} from "zod/v4";
import {brief,design,drawing,flat,mergeIntent,operation} from "./model.mjs";
import {networkModel,reference} from "./design-schema.mjs";
import {registerTraces} from "./reference.mjs";
import {at,measure,station,tangent,turn} from "./curve.mjs";
import {distance} from "./site.mjs";
import {laneGraph,lanePaths} from "./lane-paths.mjs";
import {deckSlice} from "./footprint.mjs";
import {measuredModel} from "./native-review.mjs";
import {sheetPng,svg} from "./svg.mjs";

const p=(x,z,y=0)=>({x,z,y});
const join=junction=>({junction});
const route=(id,from,to,network="highway-2")=>({id,from,to,kind:"connect",network});
const a={...p(0,0),bearing:90}, b={...p(580,-240),bearing:135};
const example=network=>({
    routes:[route("west",a,join("fork"),network),
        route("arc",join("fork"),join("merge"),network),
        route("east",join("merge"),b,network)],
    junctions:[{id:"fork",at:p(180,54),length:42},{id:"merge",at:p(440,-178),length:45}],
    corridors:[{id:"main",routes:["west","arc","east"]}]
});
for (const type of ["highway-2","Double Train Track","path"]) test("one continuous line across two curved junctions, "+type,async()=>{
    const spec=example(type),m=networkModel.parse(await design(spec));
    const q=m.corridors[0];
    assert.deepEqual(q.junctions,["fork","merge"]);
    assert.equal(q.reversals,0);
    assert.ok(q.counterTurn<.05);
    assert.ok(q.minRadius>180);
    assert.ok(distance(m.junctions[0].at,spec.junctions[0].at)>20);
    for (const j of m.junctions) {
        const span=measure(j.axis);
        assert.ok(Math.abs(span.length-j.length)<.01);
        assert.ok(Math.abs(turn(station(span,0).bearing,station(span,"end").bearing))>.2);
        const incoming=m.sections.find(e=>distance(e.curve[3],j.axis[0][0])<.01);
        const outgoing=m.sections.find(e=>distance(e.curve[0],j.axis.at(-1)[3])<.01);
        assert.ok(Math.abs(turn(tangent(incoming.curve,1).bearing,station(span,0).bearing))<.001);
        assert.ok(Math.abs(turn(station(span,"end").bearing,tangent(outgoing.curve,0).bearing))<.001);
    }
    assert.equal(operation(m).sections.length,m.sections.length);
    assert.equal(brief(m).junctions[0].axis,undefined);
});
test("a reversed arm preserves the station line and the far tangent",async()=>{
    const spec=example("Double Train Track");
    spec.routes[1]=route("arc",{junction:"merge",side:"back"},{junction:"fork",side:"front"},"Double Train Track");
    Object.assign(spec.corridors[0],{runIn:95,runOut:95});
    const m=await design(spec);
    const start=measure(m.routes[0].sections.map(k=>m.sections[k].curve));
    const end=measure(m.routes[2].sections.map(k=>m.sections[k].curve));
    assert.ok(Math.abs(station(start,91).bearing-a.bearing)<.001);
    assert.ok(Math.abs(station(end,-91).bearing-b.bearing)<.001);
    assert.ok(m.corridors[0].counterTurn<.1);
    assert.ok(Math.abs(turn(m.routes[1].startBearing,m.junctions[1].bearing))>160);
    assert.deepEqual(mergeIntent(spec,{corridors:[{id:"main",routes:["west","arc"]}]}).corridors[0].routes,["west","arc"]);
    assert.deepEqual(mergeIntent(spec,{},["main"]).corridors,[]);
});
test("reference import carries a continuous line and its lane counts through to the mockup",async()=>{
    const pt=(u,v)=>({u,v});
    const ref=z.strictObject(reference).parse({landmarks:[{...pt(0,0),world:{x:0,z:0}},{...pt(600,0),world:{x:600,z:0}}],
        traces:[{id:"in",network:"highway",lanes:2,points:[pt(0,0),pt(275,40)],to:join("j")},
            {id:"out",network:"highway",lanes:2,points:[pt(325,40),pt(600,0)],from:join("j")}],
        junctions:[{id:"j",back:pt(275,40),front:pt(325,40)}],corridors:[{id:"line",routes:["in","out"]}]});
    const {steps,draft}=registerTraces(ref);
    assert.equal(steps.length,0);
    const m=await design(draft);
    assert.ok(Math.abs(m.junctions[0].at.z)<.01);
    assert.equal(m.sections[0].forward,2);
    assert.equal(m.corridors[0].counterTurn,0);
});
test("a curved exit keeps its mainline and paints the physical mouths without a spoke to the node",async()=>{
    const spec=example("highway-2");
    spec.routes.push(route("branch",{junction:"fork",order:2},p(480,-320),"highway-1"));
    const m=await design(spec);
    const line=drawing(m).find(r=>r.route==="fork");
    assert.equal(line.dividers.length,2);
    assert.equal(line.dividers.filter(d=>d.split).length,1);
    assert.ok(line.strips.every(band=>[band.left,band.right].every(c=>distance(c[0],c[3])>35)));
    assert.equal(m.routes[0].laneRuns.at(-1).forward,3);
    const output=svg(m,flat());
    assert.match(output,/class="divider".*stroke-dasharray/);
    assert.match(output,/class="gore"/);
    assert.match(output,/id="lane-counts" display="none"/);
});
test("lane paths follow actual directed node links, including a multi-piece switch",()=>{
    const curve=[p(0,0),p(1,0),p(2,0),p(3,0)];
    const edge=(section,from,to)=>({section,from,to,curve,mode:"rail"});
    const link=(from,to)=>({node:0,from,to,curve,mode:"rail",twoWay:true});
    const graph=laneGraph({lanes:[edge(0,0,1),edge(0,2,3),link(1,4),link(4,5),link(3,6),edge(1,5,7),edge(2,6,8)]});
    assert.deepEqual(lanePaths(graph,[0,1]).map(path=>path.map(l=>l.index)),[[0,2,3,5]]);
    assert.deepEqual(lanePaths(graph,[0,2]).map(path=>path.map(l=>l.index)),[[1,4,6]]);
    assert.deepEqual(lanePaths(graph,[1,0]),[]);
});

test("junction sheets follow the requested order, keep both directions and export a matching raster",async()=>{
    const spec=example("highway-2");
    spec.routes.push(route("branch",{junction:"fork",order:2},p(480,-320),"highway-1"));
    const m=await design(spec),site=flat();
    const output=svg(m,site,[],["merge","fork"]);
    assert.ok(output.indexOf('data-junction="merge"')<output.indexOf('data-junction="fork"'));
    assert.ok(output.includes("3 → 2 + 1"));
    assert.match(output,/Junctions are estimates/);
    assert.equal(output.match(/id="network"/g)?.length,1);
    assert.equal(output.match(/xlink:href="#world"/g)?.length,2);
    const result=await sheetPng(output);
    const png=Buffer.from(result.png,"base64");
    assert.equal(png.readUInt32BE(16),result.width);
    assert.equal(png.readUInt32BE(20),result.height);
    assert.ok(result.width>1000 && result.height>600);
    assert.throws(()=>svg(m,site,[],["absent"]),/absent/);
    const tracks=svg(await design(example("Double Train Track")),site,[],["fork"]);
    assert.ok(tracks.includes("2 tracks"));
    const quad=await design(example("Quad Train Track"));
    assert.ok(quad.sections.every(e=>e.forward===2 && e.back===2));
    assert.ok(svg(quad,site,[],["merge"]).includes("4 tracks"));
});
test("measured surfaces, section splits and exact lane paths survive export in design order",async()=>{
    const spec={routes:[route("east",p(0,0),p(80,0))]};
    const site=flat(),m=await design(spec),section=m.sections[0];
    const span=(x,z)=>[0,10,20,30].map(dx=>p(x+dx,z));
    const alignment=[...m.sections].reverse().map(s=>({...s,part:s.id,reversed:true,curve:s.curve.slice().reverse()}));
    const k=alignment.length-1;
    const band={left:span(50,-6),right:span(50,6)};
    const geometry={nodes:[{at:p(80,0),sections:[k]}],surfaces:[{section:k,body:[band],end:[band]}],
        lanes:[0,1].map(i=>({mode:"road",from:i,to:i+2,curve:span(50,2-4*i),section:k}))};
    const native=networkModel.parse(measuredModel(m,alignment,{routes:[],crossings:[],issues:[]},undefined,"built",geometry));
    assert.equal(native.laneGeometry.nodes[0].sections[0],section.id);
    assert.equal(native.laneGeometry.lanes[0].section,section.id);
    assert.ok(native.laneGeometry.surfaces[0].start);
    assert.equal(brief(native).laneGeometry,undefined);
    const out=svg(native,site);
    assert.match(out,/id="lane-paths"/);
    assert.match(out,/data-from="0" data-to="2"/);
    assert.ok(Math.abs(at(drawing(native)[0].dividers[0].curve,.5).z)<.01);
});
test("a broken corridor gives a useful error before any building",async()=>{
    const spec=example("highway-2");
    spec.corridors[0].routes=["west","east"];
    await assert.rejects(()=>design(spec),/one shared junction/);
    spec.corridors[0].routes=["east","arc","west"];
    spec.junctions[0].length=700;
    await assert.rejects(()=>design(spec),/further apart/);
});

test("a double track branching off a through pair adds width only on that side",async()=>{
    const type="Double Train Track";
    const m=await design({routes:[
        route("in",p(0,0),join("points"),type),
        route("out",join("points"),p(480,0),type),
        route("branch",{junction:"points",order:1},p(430,-90),type)],
        junctions:[{id:"points",at:p(195,24),length:80,gap:.5}],
        corridors:[{id:"main",routes:["in","out"]}]});
    const [a,b,c]=m.junctions[0].mouths;
    assert.ok(Math.abs(a.z)+Math.abs(b.z)<.01);
    assert.ok(c.z<b.z-5);
    assert.equal(m.corridors[0].reversals,0);
    const east={x:1,z:0};
    const routeBounds={length:10,bounds:[{left:5,right:5},{left:4,right:16}]};
    const corners=deckSlice({a:p(0,0),b:p(10,0),da:east,db:east,s:0,length:10,route:routeBounds},0);
    assert.deepEqual(corners.map(pt=>pt.z),[5,-5,-16,4]);
});

test("a lane ending at the opposite edge can't double back inside the junction",()=>{
    const curve=[p(0,0),p(1,0),p(2,0),p(3,0)], lane={mode:"road",curve};
    const graph=laneGraph({lanes:[
        {...lane,section:0,from:1,to:2},{...lane,section:0,from:3,to:4},
        {...lane,node:0,from:2,to:3,unsafe:true},{...lane,node:0,from:3,to:5,unsafe:true},
        {...lane,section:1,from:5,to:6}]});
    assert.equal(lanePaths(graph,[0,1]).length,0);
});

test("a through path avoids optional crossovers even when the sharp option is first or shorter",()=>{
    const straight=(x,z=0)=>[p(x,z),p(x,z),p(x+2,z),p(x+3,z)];
    const graph=unsafe=>laneGraph({lanes:[
        {section:0,mode:"road",from:1,to:2,curve:straight(0)},
        {node:0,mode:"road",from:2,to:4,curve:[p(3,0),p(4,5),p(8,-5),p(9,0)]},
        {node:0,mode:"road",from:2,to:3,curve:straight(3),unsafe},
        {node:0,mode:"road",from:3,to:4,curve:straight(6)},
        {section:1,mode:"road",from:4,to:5,curve:straight(9)}]});
    const paths=bad=>lanePaths(graph(bad),[0,1]).map(path=>path.map(l=>l.index));
    assert.deepEqual(paths(false),[[0,2,3,4]]);
    assert.deepEqual(paths(true),[[0,1,4]]);
});

test("a retained mouth completes the measured road surface and a lane gain tapers inside it",async()=>{
    const m=await design({routes:[route("road",p(0,0),p(60,0))]});
    function side(x,z,end,edge) {
        return [0,1/3,2/3,1].map(t=>p(x+(end-x)*t,z+(edge-z)*t));
    }
    const left={left:side(51,6,60,6),right:side(51,0,60,2)};
    const right={left:side(51,0,60,-2),right:side(51,-6,60,-6)};
    const outer={left:side(70,-8,60,-6),right:side(70,0,60,-2)};
    const inner={left:side(70,0,60,2),right:side(70,8,60,6)};
    const site=flat();
    site.roads=[{curve:side(60,0,120,0),edge:"7.3",width:16,forward:3,back:0,mode:"road",network:"highway-3"}];
    const e=m.sections.at(-1);
    m.nodes[e.end].anchor={edge:"7.3",t:0,point:p(60,0)};
    m.laneGeometry={surfaces:[{section:e.id,body:[],end:[left,right]}],lanes:[],
        nodes:[{sections:[e.id],at:p(60,0),retained:[{at:p(60,0),strips:[outer,inner]}]}]};
    const before=structuredClone(site.roads);
    const items=drawing(networkModel.parse(m),site);
    const join=items.find(r=>r.junction);
    assert.equal(join.perimeter.length,4);
    assert.equal(join.dividers.length,2);
    assert.ok(join.dividers.some(d=>d.curve[0].x>60));
    const arm=items.find(r=>r.context);
    assert.equal(arm.curve[0].x,70);
    assert.equal(arm.lines.length,3);
    assert.equal(arm.rims[0][0].z,8);
    assert.deepEqual(arm.dividers.map(line=>line.curve[0].z),join.dividers.map(line=>line.curve[3].z));
    assert.deepEqual(site.roads,before);
    assert.match(svg(m,site),/class="surface" d="M51 6C[^"]+Z"/);
});
