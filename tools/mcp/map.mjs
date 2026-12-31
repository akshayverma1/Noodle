// Diagram of actual Cities II curves. Draw everything in the same map frame
// so a mark on a preview is also a valid location for a subsequent edit.
import { createCanvas, Path2D } from "@napi-rs/canvas";
import { distance, sample, depth, round } from "./site.mjs";
import { planInk,paint } from "./plan-ink.mjs";
import { issueMarkers,laneDividers,laneLabels,laneSchedule } from "./lane-labels.mjs";

const width = 1200, size = 1152, x0 = 24, y0 = 80, bottom = y0+size+90;
const ink = "#0e1c26", paper = "#edf3ef", muted = "#a7b8bf";
const palette = {
    ...paint,
    existing:"#546a72", building:"#8e8979", prop:"#918a7f", tree:"#395e42"
};

export function framing(curves) {
    let x0 = Infinity, x1 = -Infinity, z0 = Infinity, z1 = -Infinity;
    for (const line of curves) {
        if (line.context) continue;
        for (const {x,z} of line.curve) {
            x0 = Math.min(x0,x); x1 = Math.max(x1,x);
            z0 = Math.min(z0,z); z1 = Math.max(z1,z);
        }
    }
    return {center:{x:(x0+x1)/2,z:(z0+z1)/2},radius:Math.max(x1-x0,z1-z0)*.56+30};
}

function interval(length) {
    const base = 10**Math.floor(Math.log10(length));
    return (length/base>=5 ? 5 : length/base>=2 ? 2 : 1)*base;
}

function terrainLayer(site,center,radius) {
    const n = size/2;
    const layer = createCanvas(n,n), ctx = layer.getContext("2d");
    const image = ctx.createImageData(n,n), data = image.data;
    const heights = new Float32Array(n*n);
    const wet = new Uint8Array(n*n);
    let min = Infinity, max = -Infinity;
    const resolution = 2*radius/n;
    for (let z=0;z<n;z++) for (let x=0;x<n;x++) {
        const p = {x:center.x-radius+(x+.5)*resolution,z:center.z+radius-(z+.5)*resolution};
        const index = z*n+x;
        const h = heights[index] = sample(site,p);
        min = Math.min(min,h); max = Math.max(max,h);
        wet[index] = depth(site,p)>.1 ? 1 : 0;
    }
    const contour = interval(Math.max(1,(max-min)/8));
    for (let i=0;i<heights.length;i++) {
        const h = heights[i];
        const dx = i%n===0 ? 0 : heights[i-1]-h, dz = i<n ? 0 : heights[i-n]-h;
        const crosses = d=>Math.floor((h+d)/contour)!==Math.floor(h/contour);
        const hill = 25*(h-min)/Math.max(max-min,4) + Math.max(-15,Math.min(15,45*(dx+dz)/resolution));
        const shade = hill + ((crosses(dx)||crosses(dz)) ? 16 : 0);
        data[4*i] = wet[i]?26:36+shade;
        data[4*i+1] = wet[i]?83:63+shade;
        data[4*i+2] = wet[i]?117:60+shade;
        data[4*i+3] = 255;
    }
    ctx.putImageData(image,0,0);
    return {layer,min:round(min),max:round(max),contour};
}

export function renderMap(site,curves=[],frame=site,issues=[],routes=[]) {
    const {center,radius} = frame;
    if (!Number.isFinite(2*radius) || !Number.isFinite(size/radius) || radius<=0)
        throw new Error("Choose a map with a positive width.");
    const scale = size/(2*radius);
    const point = p=>[x0+size/2+(p.x-center.x)*scale,y0+size/2-(p.z-center.z)*scale];
    const schedule=laneSchedule(curves,routes);
    // Keep every lane change, including runs hidden under another road.
    // For city-scale imports beyond a raster canvas, SVG keeps all rows.
    const height=bottom+schedule.height<=16384 ? bottom+schedule.height : bottom;
    const canvas = createCanvas(width,height), ctx = canvas.getContext("2d");
    function label(text,x,y,font=16,fill=paper,align="left") {
        ctx.font = (font>18?"bold ":"")+font+"px Segoe UI, sans-serif";
        ctx.fillStyle = fill; ctx.textAlign = align; ctx.fillText(text,x,y);
    }
    ctx.fillStyle = ink;
    ctx.fillRect(0,0,width,height);
    const {layer,min,max,contour} = terrainLayer(site,center,radius);
    ctx.drawImage(layer,x0,y0,size,size);
    ctx.save();
    ctx.beginPath(); ctx.rect(x0,y0,size,size); ctx.clip();
    const grid = interval(radius/3);
    ctx.fillStyle = "#eafcff16";
    for (let k=0;k<=2*radius;k+=grid) {
        const first = v=>Math.ceil((v-radius)/grid)*grid+k;
        const [x,y] = point({x:first(center.x),z:first(center.z)});
        ctx.fillRect(x,y0,1,size); ctx.fillRect(x0,y,size,1);
    }
    for (const o of site.objects) {
        ctx.save();
        ctx.translate(...point(o.at));
        ctx.rotate(o.yaw*Math.PI/180);
        ctx.fillStyle = palette[o.kind] ?? palette.prop;
        const w = Math.max(2,o.size.x*scale), h = Math.max(2,o.size.z*scale);
        ctx.fillRect(-w/2,-h/2,w,h);
        if (o.kind==="building") {
            ctx.strokeStyle = ink; ctx.lineWidth=1.3;
            ctx.strokeRect(-w/2,-h/2,w,h);
        }
        ctx.restore();
    }
    ctx.lineJoin = "round"; ctx.lineCap = "round";
    function networks(lines,existing) {
        const sorted = lines.map(r=>({...r,level:(r.curve[0].y+r.curve[3].y)/2})).sort((a,b)=>a.level-b.level);
        const stroke = (line,color,thickness,dashes=[])=>{
            const [a,b,c,d] = line.curve.map(point);
            ctx.beginPath(); ctx.moveTo(...a); ctx.bezierCurveTo(...b,...c,...d);
            ctx.lineCap = color===ink ? "butt" : "round";
            ctx.lineWidth = thickness; ctx.strokeStyle = color; ctx.setLineDash(dashes); ctx.stroke();
        };
        for (const r of sorted) {
            const w = Math.max(3,r.width*scale);
            const color = existing ? palette.existing :
                r.mode==="rail" || r.mode==="path" ? palette[r.mode] :
                r.structure.startsWith("quay") ? palette.elevated : palette[r.structure] ?? palette.road;
            stroke(r,ink,w+2.6);
            if (r.structure==="tunnel") {
                stroke(r,color+"55",w);
                stroke(r,color,Math.max(2,w*.56),[7,8]);
            } else stroke(r,color,w);
            for (const line of laneDividers(r,site.leftHandTraffic))
                stroke(line,existing?"#93a9b0":ink+"9e",line.median?1.05:.64,line.median?[]:[4,5]);
            if (existing || r.structure==="tunnel" || Boolean(r.forward)===Boolean(r.back) ||
                distance(r.curve[0],r.curve[3])*scale<Math.max(32,w*4) || w<5) continue;
            const [a,b,c,d] = r.curve.map(point);
            const axis = i=>d[i]+c[i]-b[i]-a[i];
            const at = i=>(a[i]+3*b[i]+3*c[i]+d[i])/8;
            ctx.save(); ctx.translate(at(0),at(1)); ctx.rotate(Math.atan2(axis(1),axis(0))+(r.forward?0:Math.PI));
            const t = Math.min(5,w*.35);
            ctx.fillStyle=ink; ctx.beginPath(); ctx.moveTo(t*1.3,0);ctx.lineTo(-t,-t);ctx.lineTo(-t,t);ctx.fill();
            ctx.restore();
        }
    }
    networks(site.roads,curves.length!==0);
    ctx.save();
    ctx.translate(x0+size/2,y0+size/2);
    ctx.scale(scale,-scale);
    ctx.translate(-center.x,-center.z);
    for (const {shapes} of planInk(curves,site.leftHandTraffic,scale)) for (const s of shapes) {
        const path=new Path2D(s.d);
        if (s.fill) {
            ctx.fillStyle=s.fill;
            ctx.fill(path);
        } else {
            ctx.lineCap=s.round?"round":"butt";
            ctx.lineWidth=s.width;
            ctx.strokeStyle=s.color;
            ctx.setLineDash(s.dash??[]);
            ctx.stroke(path);
        }
    }
    ctx.restore();
    if (site.selection?.strokes) for (const stroke of site.selection.strokes) {
        const path=stroke.points.map(point);
        if (!path.length) continue;
        ctx.beginPath(); ctx.moveTo(...path[0]);
        for (const p of path) ctx.lineTo(...p);
        ctx.lineTo(path.at(-1)[0]+.01,path.at(-1)[1]);
        ctx.lineWidth=2*stroke.radius*scale;
        ctx.lineCap="round"; ctx.setLineDash([]); ctx.strokeStyle="#4dcdff51"; ctx.stroke();
    }
    if (!curves.length) for (const tag of laneLabels(curves,site.roads,point,[x0,y0,x0+size,y0+size],issues)) {
        const {x,y,w,angle,d,text,context}=tag;
        ctx.save();
        if (context && curves.length) ctx.globalAlpha=.76;
        ctx.translate(x,y); ctx.rotate(angle);
        ctx.setLineDash([]);
        const stroke=context ? "#afc4c9" : "#ffdf9e";
        if (d) {
            ctx.beginPath(); ctx.moveTo(0,-d); ctx.lineTo(0,0);
            ctx.strokeStyle=ink; ctx.lineWidth=3; ctx.stroke();
            ctx.strokeStyle=stroke; ctx.lineWidth=1.25; ctx.stroke();
            ctx.fillStyle=ink; ctx.beginPath(); ctx.arc(0,-d,3,0,Math.PI*2); ctx.fill();
        }
        ctx.beginPath(); ctx.roundRect(-w,-10,w*2,20,6);
        ctx.fillStyle=ink; ctx.fill();
        ctx.strokeStyle=stroke; ctx.lineWidth=1; ctx.stroke();
        label(text,0,5,14,context?stroke:paper,"center");
        ctx.restore();
    }
    const pins=issueMarkers(issues,point,[x0,y0,x0+size,y0+size]);
    for (const {a,b,x,y} of pins) {
        ctx.setLineDash([]); ctx.beginPath(); ctx.moveTo(a,b); ctx.lineTo(x,y);
        ctx.strokeStyle=ink; ctx.lineWidth=3; ctx.stroke();
        ctx.strokeStyle="#ff7463"; ctx.lineWidth=1.5; ctx.stroke();
        ctx.fillStyle="#ff7463"; ctx.beginPath(); ctx.arc(a,b,3,0,2*Math.PI); ctx.fill();
    }
    for (const {issue,x,y} of pins) {
        ctx.beginPath(); ctx.arc(x,y,13,0,2*Math.PI);
        ctx.fillStyle=ink; ctx.fill(); ctx.setLineDash([]); ctx.lineWidth=3; ctx.strokeStyle="#ff7463"; ctx.stroke();
        label(String(issue.number),x,y+5,15,"#fff","center");
    }
    ctx.restore();
    label(curves.length ? "Network preview" : "Site survey",x0,49,29);
    label("Ground  "+min.toFixed(1)+"–"+max.toFixed(1)+" m     /     Contours  "+contour+" m",width/2,46,17,muted,"center");
    label("N ↑     E →",width-x0,47,19,paper,"right");
    const baseline = y0+size+32;
    let left = x0;
    for (const [name,key] of [["Road","road"],["Bridge / quay","elevated"],["Tunnel","tunnel"],["Rail","rail"],
            ["Path","path"],["Building","building"],...(curves.length ? [["Existing","existing"]] : [])]) {
        ctx.fillStyle=palette[key]; ctx.fillRect(left,baseline-9,17,7);
        label(name,left+24,baseline);
        left+=ctx.measureText(name).width+48;
    }
    label(curves.length?"Dashed lines divide lanes    ·    Gold marks opposing traffic":"←2  3→   Lanes in each direction      ·      Dashed lines run underground",x0,baseline+31,15,muted);
    label("Centre   "+round(center.x)+"   /   "+round(center.z),width-x0,baseline+31,15,muted,"right");
    const end = width-x0, start = end-grid*scale;
    ctx.fillStyle=paper; ctx.fillRect(start,baseline-7,end-start,3);
    ctx.fillRect(start,baseline-13,2,9); ctx.fillRect(end-2,baseline-13,2,9);
    label(grid+" m",start-8,baseline,16,paper,"right");
    if (height>bottom) {
        label("Road lanes",x0,bottom+20,19);
        label("From the start of each route   ·   ← back   /   forward →",x0+135,bottom+20,16,muted);
        for (const {id,text,range,x,y} of schedule.rows) {
            ctx.font="16px Segoe UI, sans-serif";
            ctx.textAlign="left"; ctx.fillStyle=paper;
            ctx.fillText(id,x0+x,bottom+y,287);
            label(range,x0+x+447,bottom+y,16,muted,"right");
            label(text,x0+x+535,bottom+y,16,"#ffdf9e","right");
        }
    }
    const landmarks = [
        {u:x0,v:y0,world:{x:center.x-radius,z:center.z+radius}},
        {u:x0+size,v:y0+size,world:{x:center.x+radius,z:center.z-radius}}
    ];
    return {png:canvas.toBuffer("image/png").toString("base64"),width,height,landmarks};
}
