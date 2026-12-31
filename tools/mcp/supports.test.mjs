import test from "node:test";
import assert from "node:assert/strict";
import { flat } from "./model.mjs";
import { checkColumns, seatColumns } from "./supports.mjs";

const line=(x,z,y,dx,dz)=>[0,1,2,3].map(i=>({x:x+dx*i/3,z:z+dz*i/3,y}));
const plan={sections:[{id:0,route:"Overpass"},{id:1,route:"Rail"}],junctions:[]};
const deck={width:12,part:0,mode:"road",curve:line(-50,0,20,100,0)};
const rail={width:8,part:1,mode:"rail",curve:line(0,-100,4,0,200)};
const column=(x,z)=>({sections:[0],role:"vertical",size:{x:3,z:3,y:17},at:{x,z,y:0}});
test("the measured preview reports a column inside a clear rail underpass once per post",()=>{
    const issues=[{number:1,kind:"grade"}];
    const result=checkColumns(plan,flat(),[deck,rail],[column(5,0),column(6,0),{...column(0,0),role:"horizontal"}],issues);
    assert.deepEqual(result,{columns:2,conflicts:1});
    assert.equal(issues.length,2);
    assert.deepEqual(issues[1].below,["Rail"]);
    assert.equal(issues[1].number,2);
    assert.equal(issues[1].at.y,4);
    assert.equal(issues[1].route,"Overpass");
});
test("support checks include retained streets, skip deep tunnels and respect the actual end face",()=>{
    const road={...rail,edge:"12.3",name:"Walnut",mode:"road",curve:line(0,0,0,0,60)};
    const site={...flat(),roads:[road,{...road,edge:"8.3",curve:line(0,-80,-15,0,160)}]};
    const issues=[];
    const result=checkColumns(plan,site,[deck],[column(0,-2),column(0,0)],issues);
    assert.equal(result.conflicts,1);
    assert.deepEqual(issues[0].below,["12.3"]);
    assert.match(issues[0].message,/Walnut/);
});

const falling=[
    {...deck,curve:line(-45,0,20,45,0).map((p,i)=>({...p,y:20-.45*i}))},
    {...deck,curve:line(0,0,18.65,45,0).map((p,i)=>({...p,y:18.65-.45*i}))},rail];
const bench=[
    {...column(0,0),sections:[0,1],object:"1.1",owner:"11.2",size:{x:3,z:3,y:15.65},yaw:90},
    {role:"horizontal",owner:"11.2",object:"2.1",sections:[0,1],size:{x:10,y:2,z:3},at:{x:0,y:15.65,z:0},yaw:90}];
test("the old hillside cannot hide a new cutting from a bridge support",()=>{
    for (const mode of ["road","rail"]) {
        const cut={...rail,mode,structure:"surface",curve:line(0,-100,-5,0,200)};
        const spans=[...falling.slice(0,2),cut];
        const {changes,proposed}=seatColumns(plan,flat(),spans,bench);
        assert.equal(changes.length,1);
        assert.ok(Math.abs(proposed[1].at.x)>5.5);
        // After construction the foot is lowered to the new surface.
        const post={...proposed[0],at:{...proposed[0].at,y:-5},size:{...proposed[0].size,y:proposed[0].size.y+5}};
        assert.equal(checkColumns(plan,flat(),spans,[post],[]).conflicts,0);
        spans[2]={...cut,structure:"tunnel"};
        assert.deepEqual(seatColumns(plan,flat(),spans,bench).changes,[]);
    }
});
test("a sloping deck carries the whole assembly to a clear station without changing its curves",()=>{
    const before=JSON.stringify([falling,bench]);
    const {changes,proposed}=seatColumns(plan,flat(),falling,bench);
    assert.equal(changes.length,1);
    assert.equal(changes[0].length,2);
    assert.equal(checkColumns(plan,flat(),falling,proposed,[]).conflicts,0);
    const [leg,cap]=proposed;
    assert.ok(Math.abs(cap.at.x)>5.5);
    assert.equal(leg.at.x,cap.at.x);
    assert.ok(Math.abs(cap.at.y+cap.at.x*.03-15.65)<1e-6);
    assert.equal(leg.size.y,cap.at.y);
    assert.equal(JSON.stringify([falling,bench]),before);
});
test("an offset native cap keeps the shared node's seat depth on a grade",()=>{
    const shifted=bench.map(o=>({...o,at:{...o.at,x:9,z:2}}));
    const spans=[...falling.slice(0,2),{...rail,curve:line(9,-100,4,0,200)}];
    const {changes,proposed}=seatColumns(plan,flat(),spans,shifted);
    assert.equal(changes.length,1);
    assert.equal(checkColumns(plan,flat(),spans,proposed,[]).conflicts,0);
    const cap=proposed[1];
    assert.equal(cap.at.z,0);
    assert.ok(Math.abs(cap.at.y+cap.at.x*.03-15.65)<1e-6);
});
test("a width change keeps the native cap fixed and slides legs away from a lower track",()=>{
    const spans=[{...falling[0],structure:"elevated"},
        {...falling[1],width:16,structure:"elevated",curve:falling[1].curve.map(p=>({...p,z:p.z+2}))},
        {...rail,width:4,curve:line(-50,-3,4,100,0)}];
    const {changes,proposed}=seatColumns(plan,flat(),spans,bench);
    assert.equal(changes.length,1);
    assert.deepEqual(proposed[1].at,bench[1].at);
    assert.ok(Math.abs(proposed[0].at.x)<1e-8);
    assert.ok(proposed[0].at.z>.5);
    assert.equal(checkColumns(plan,flat(),spans,proposed,[]).conflicts,0);
});

test("a generated split can be crossed only along the same continuous elevated deck",()=>{
    const span=(x,d)=>({...deck,structure:"elevated",curve:line(x,0,18.65,d,0)});
    const first=span(0,-4),last=span(0,4),next=span(48,-44);
    for (const [extra,count] of [
        [[next],1],[[{...next,width:18}],0],[[{...next,structure:"surface"}],0],
        [[{...next,part:1}],0],[[next,{...next,curve:line(4,0,18.65,29,20)}],0]
    ]) {
        const spans=[first,last,...extra,rail];
        const {changes,proposed}=seatColumns(plan,flat(),spans,bench);
        assert.equal(changes.length,count);
        if (count) {
            assert.ok(proposed[0].at.x>5.5);
            assert.equal(checkColumns(plan,flat(),spans,proposed,[]).conflicts,0);
        }
    }
});
test("support search reaches the far side of a wide rail yard without stacking caps",()=>{
    const span=(x,d)=>({...deck,structure:"elevated",curve:line(x,0,18.65,d,0)});
    const spans=[span(-40,40),span(0,40),span(40,60),{...rail,width:132}];
    const fixed={...bench[1],object:"3.1",owner:"12.2",at:{x:68,y:15.65,z:0},retained:true};
    for (const other of [[],[fixed]]) {
        const {proposed,changes}=seatColumns(plan,flat(),spans,[...bench,...other]);
        assert.equal(changes.length,1);
        assert.equal(checkColumns(plan,flat(),spans,proposed,[]).conflicts,0);
        assert.ok(proposed[1].at.x>67.5 && proposed[1].at.x<=80);
        if (other.length) {
            assert.deepEqual(proposed[2],fixed);
            assert.ok(proposed[1].at.x>fixed.at.x+3);
        } else assert.ok(proposed[1].at.x<69);
    }
});

test("outdoor lots can need a support adjustment even when the deck passes far overhead",()=>{
    const site={...flat(),objects:[{object:"12.9",kind:"building",name:"Tennis Court",at:{x:0,z:0,y:0},size:{x:14,z:20,y:2},yaw:18}]};
    const spans=falling.slice(0,2);
    const issues=[];
    assert.equal(checkColumns(plan,site,spans,bench,issues).conflicts,1);
    assert.match(issues[0].message,/Tennis Court/);
    const {changes,proposed}=seatColumns(plan,site,spans,bench);
    assert.equal(changes.length,1);
    assert.equal(checkColumns(plan,site,spans,proposed,[]).conflicts,0);
});
test("a retained support, an incomplete assembly or a wholly occupied span stays unchanged",()=>{
    for (const [spans,assembly] of [
        [falling,bench.map(p=>({...p,retained:true}))],
        [falling,[bench[0]]],
        [[...falling.slice(0,2),{...rail,width:110}],bench]
    ]){
        const {changes,proposed}=seatColumns(plan,flat(),spans,assembly);
        assert.deepEqual(changes,[]);
        assert.deepEqual(proposed,assembly);
        assert.equal(checkColumns(plan,flat(),spans,proposed,[]).conflicts,1);
    }
});
