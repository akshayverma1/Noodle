// Label one continuous run of each cross-section, including short auxiliary
// lanes. Both output formats use the same screen coordinates and arrow order.
import {at} from "./curve.mjs";
import {laneRuns,offsetCurve} from "./lanes.mjs";

export function laneText({forward,back},reverse=false) {
    if (reverse) [forward,back]=[back,forward];
    return [back && "←"+back,forward && forward+"→"].filter(Boolean).join("  ");
}

// Schematic markings for the surrounding roads in the survey.
export function laneDividers(e,leftHandTraffic) {
    const count=e.forward+e.back, lines=[];
    if (e.mode!=="road" || e.junction || !(count>1)) return lines;
    const step=Math.min(4,e.width/count);
    for (let i=1;i<count;i++) {
        const curve=offsetCurve(e.curve,(i-count/2)*step*(leftHandTraffic?-1:1));
        lines.push({curve,median:i===e.back});
    }
    return lines;
}

// An overlapping group of clearance checks is often exactly where the
// driver wants to see the paint. Leave a small dot at the measured point.
export function issueMarkers(issues,project,[x0,y0,x1,y1]) {
    const pins=issues.map(issue=>{
        const [a,b]=project(issue.at);
        return {a,b,issue};
    }).filter(({a,b})=>a>=x0 && a<=x1 && b>=y0 && b<=y1);
    const marks=[];
    for (const pin of pins) {
        let chosen;
        for (const radius of [34,55,78,102]) {
            for (let k=0;k<12;k++) {
                const theta=(k-1)*Math.PI/6;
                const x=pin.a+radius*Math.cos(theta),y=pin.b+radius*Math.sin(theta);
                if (x<x0+16 || x>x1-16 || y<y0+16 || y>y1-16 ||
                    pins.some(q=>Math.hypot(q.a-x,q.b-y)<22) ||
                    marks.some(q=>Math.hypot(q.x-x,q.y-y)<33)) continue;
                chosen={...pin,x,y};
                break;
            }
            if (chosen) break;
        }
        marks.push(chosen??{...pin,x:pin.a,y:pin.b});
    }
    return marks;
}

// A short weaving lane can be hidden under a bridge or a neighbouring
// label. Include the full list in route order below the drawing as well.
export function laneSchedule(lines,routes=[]) {
    // A planned route can be a retained street. Its curves are already
    // drawn as context and it has no new sections, but its direction and
    // every change of lanes still belong in the plan.
    const runsByRoad=new Map(routes.filter(r=>r.mode==="road" && r.laneRuns?.length)
        .map(r=>[r.id,r.laneRuns]));
    const roads=new Map();
    for (const e of lines) {
        if (!e.route || e.junction || e.mode!=="road" || runsByRoad.has(e.route) || !(e.forward+e.back)) continue;
        if (!roads.has(e.route)) roads.set(e.route,[]);
        roads.get(e.route).push(e);
    }
    for (const [id,edges] of roads) runsByRoad.set(id,laneRuns(edges));
    const rows=[];
    for (const [id,runs] of runsByRoad) {
        for (const r of runs) {
            const metres=n=>Math.round(n*10)/10;
            const range=runs.length>1?metres(r.start)+"–"+metres(r.end)+" m":"";
            rows.push({id,range,text:laneText(r)});
        }
    }
    const depth=Math.ceil(rows.length/2);
    return {height:depth?depth*25+61:0,rows:rows.map((r,i)=>({...r,x:i<depth?0:576,y:53+i%depth*25}))};
}

function runs(lines,context) {
    const groups=[];
    const ends=new Map();
    for (const e of lines) {
        if (e.junction || e.context || e.mode!=="road" || !(e.forward+e.back)) continue;
        const id=e.route??e.name??"";
        const key=JSON.stringify([id,e.forward,e.back]);
        // Native subdivisions need not be delivered in route order. Merge
        // at ordinary nodes only. Each exit still gets its own annotation.
        const endKey=(start)=>{
            if ((start?e.startDegree:e.endDegree)>2) return;
            const node=start?e.start:e.end;
            const p=e.curve[start?0:3];
            return key+"@"+(node??[p.x,p.z,p.y].map(x=>Math.round(x*10)).join(","));
        };
        const start=endKey(true), end=endKey(false);
        const prev=ends.get(start), next=ends.get(end);
        const group=prev??next??{id,context,edges:[],forward:e.forward,back:e.back};
        if (!prev && !next) groups.push(group);
        if (start) ends.set(start,group);
        if (end) ends.set(end,group);
        if (prev && next && prev!==next) {
            for (const [k,v] of ends) if (v===next) ends.set(k,prev);
            prev.edges.push(...next.edges);
            next.edges=[];
        }
        group.edges.push(e);
    }
    return groups.filter(g=>g.edges.length);
}

const between=(a,b)=>Math.hypot(a[0]-b[0],a[1]-b[1]);
export function laneLabels(lines,context,point,box,issues=[]) {
    const placed=[];
    const busy=issues.map(i=>{const [x,y]=point(i.at);return {x,y,w:17,h:17};});
    const prepare=g=>{
        const choices=[];
        let total=0;
        for (const e of g.edges) {
            const c=e.curve, p=c.map(point);
            const size=(between(p[0],p[3])+between(p[0],p[1])+between(p[1],p[2])+between(p[2],p[3]))/2;
            if (size<.5 || [0,1].some(k=>p.every(q=>q[k]<box[k])||p.every(q=>q[k]>box[k+2]))) continue;
            for (const t of [.5,.25,.75,.1,.9]) {
                const [x,y]=point(at(c,t)), a=point(at(c,t-.01)), b=point(at(c,t+.01));
                if (x<box[0] || x>box[2] || y<box[1] || y>box[3]) continue;
                let angle=Math.atan2(b[1]-a[1],b[0]-a[0]);
                const flip=Math.cos(angle)<0;
                if (flip) angle+=angle<0?Math.PI:-Math.PI;
                choices.push({x,y,angle,text:laneText(g,flip),s:total+size*t});
            }
            total+=size;
        }
        return {...g,total,choices};
    };
    function place(g) {
        if (!g.choices.length || g.context && g.total<36) return;
        const w=g.forward && g.back ? 31 : 19;
        let best;
        for (const p of g.choices) {
            const cos=Math.cos(p.angle),sin=Math.sin(p.angle);
            const halfX=Math.abs(cos)*w+Math.abs(sin)*11, halfY=Math.abs(sin)*w+Math.abs(cos)*11;
            const order=Math.abs(g.total/2-p.s)/Math.max(1,g.total);
            for (const d of g.context?[0]:[0,31,-31,54,-54,78,-78,104,-104]) {
                const cost=order+Math.abs(d)/26;
                if (best && best.cost<=cost) break;
                const x=p.x-d*sin, y=p.y+d*cos;
                if (x-halfX<box[0]+3 || x+halfX>box[2]-3 || y-halfY<box[1]+3 || y+halfY>box[3]-3) continue;
                if (busy.some(r=>Math.abs(x-r.x)<halfX+r.w+3 && Math.abs(y-r.y)<halfY+r.h+3)) continue;
                best={...p,x,y,d,cost,halfX,halfY};
            }
        }
        if (!best) return;
        const {x,y,angle,text,d,halfX,halfY}=best;
        busy.push({x,y,w:halfX,h:halfY});
        placed.push({x,y,angle,text,d,w,id:g.id,context:g.context,forward:g.forward,back:g.back});
    }
    for (const [edges,muted] of [[lines,false],[context,true]]) {
        const groups=runs(edges,muted).map(prepare);
        // Short turn pockets have fewer possible placements. Keep space
        // for those first. Context roads give priority to long runs.
        const seen=new Set();
        for (const g of groups.sort((a,b)=>muted?b.total-a.total:a.total-b.total)) {
            // A street in a grid can have a new edge at every block. Keep
            // the counts at changes without repeating a badge at each block.
            const key=JSON.stringify([g.id,g.forward,g.back]);
            if (g.context && g.id && seen.has(key)) continue;
            const before=placed.length;
            place(g);
            if (placed.length>before) seen.add(key);
        }
    }
    return placed;
}
