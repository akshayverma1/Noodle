// Draw at real widths in world metres. Each instruction becomes either
// an SVG path or the same Path2D in the MCP raster sketch.
import {at,polar,tangent} from "./curve.mjs";
import {distance,round} from "./site.mjs";
import {offsetCurve} from "./lanes.mjs";
import {laneDividers} from "./lane-labels.mjs";

export const paint={road:"#e4eaec",elevated:"#ffbe78",tunnel:"#c5a7ff",rail:"#69deef",path:"#adf4bf",reference:"#ff83c0"};
const asphalt={road:"#465666",elevated:"#545865",tunnel:"#504d70",rail:"#194857",path:"#458469"};
const xy=p=>round(p.x)+" "+round(p.z);
const cubic=([a,b,c,d])=>"M"+xy(a)+"C"+xy(b)+" "+xy(c)+" "+xy(d);
const strip=({left,right})=>cubic(left)+"L"+xy(right[3])+"C"+xy(right[2])+" "+xy(right[1])+" "+xy(right[0])+"Z";
const boundary=curves=>curves.map((c,i)=>(i?"L":"M")+cubic(c).slice(1)).join("")+"Z";
const straight=(a,b)=>"M"+xy(a)+"L"+xy(b);
const span=c=>distance(c[0],c[3]);
const valid=c=>span(c)>.001 && distance(c[0],c[1])>1e-5 && distance(c[2],c[3])>1e-5;
const level=e=>e.level??(e.curve[0].y+e.curve[3].y)/2;
// Carry solid paint over the small joins between pavement strips.
// Dashes, sleepers and pavement itself end at the measured cut.
const continuous=new Set(["shoulder","median","gore","track"]);

// Turn towards the continuing lane while staying in the lane that ends.
function mergeArrow(p,h,side) {
    const pt=(along,across)=>xy(polar(polar(p,h,along),h+90,side*across));
    return "M"+pt(-4,-.94)+"L"+pt(-4,-.35)+"C"+pt(-.5,-.35)+" "+pt(.45,-.31)+" "+pt(1.9,.34)+
        "L"+pt(1.35,.97)+"L"+pt(4,1.38)+"L"+pt(2.32,-.92)+"L"+pt(2.16,-.22)+
        "C"+pt(.67,-.91)+" "+pt(-.63,-.94)+" "+pt(-4,-.94)+"Z";
}

export function planInk(items,leftHandTraffic,scale) {
    const result=[];
    for (const e of items.slice().sort((a,b)=>level(a)-level(b))) {
        const shapes=[];
        const stroke=(role,d,color,width,dash)=>shapes.push({role,d,color,width,dash,round:continuous.has(role)});
        const fill=(role,d,color)=>shapes.push({role,d,fill:color});
        const kind=e.mode!=="road"?e.mode:e.structure==="tunnel"?"tunnel":!e.structure || e.structure==="surface"?"road":"elevated";
        const edge=e.context?"#a7bbc2":paint[kind], bed=e.context?"#455e69":asphalt[kind];
        const min=Math.min(.86,.62/scale);
        const rim=Math.max(.48,min), ink="#122330";
        const c=e.curve, w=e.width;
        const body=e.strips?.filter(s=>span(s.left)+span(s.right)>.01)??[];
        if (e.perimeter) {
            const d=boundary(e.perimeter);
            stroke("seam",d,bed,.35);
            fill("surface",d,bed);
        } else if (body.length) {
            for (const band of body) {
                const d=strip(band);
                stroke("seam",d,bed,.35);
                fill("surface",d,bed);
            }
        } else if (!e.junction) {
            stroke("surface",cubic(c),bed,w);
        }
        const rims=e.rims??(body.length ? body.flatMap(s=>[s.left,s.right]) :
            valid(c)?[offsetCurve(c,-w/2),offsetCurve(c,w/2)]:[]);
        if (e.perimeter) for (let i=1;i<rims.length;i+=2) {
            const a=rims[i-1][3], b=rims[i][0];
            if (distance(a,b)<.05) continue;
            stroke("edge",straight(a,b),ink,rim+1);
            stroke("shoulder",straight(a,b),edge,rim);
        }
        const sides=rims.filter(side=>span(side)>.01).map(cubic);
        for (const d of sides) stroke("edge",d,ink,rim+1);
        for (const d of sides) stroke("shoulder",d,edge,rim);
        if (kind==="rail") {
            const tracks=e.tracks?.length?e.tracks:e.junction?[]:[c];
            for (const track of tracks) if (valid(track)) {
                stroke("sleepers",cubic(track),"#3e92a3",2.5,[.48,1.22]);
                for (const d of [-.72,.72])
                    stroke("track",cubic(offsetCurve(track,d)),edge,Math.max(.28,min*.87));
            }
        }
        if (e.mode==="road") {
            for (const {curve,median,split} of e.dividers??laneDividers(e,leftHandTraffic)) {
                if (span(curve)<.05) continue;
                if (median) {
                    stroke("median-bed",cubic(curve),"#1d2a36",1.55);
                    stroke("median",cubic(curve),"#ffd16e",Math.max(min,.42));
                } else {
                    stroke(split?"gore":"divider",cubic(curve),split?"#fff4d7":"#f4f6f7",
                        Math.max(split ? .44 : .29,min*.9),split?undefined:[3,4.5]);
                }
            }
            if (!e.junction) for (const l of e.lines??[]) {
                if (!valid(l.curve)) continue;
                const length=span(l.curve);
                if (l.merge ? length<9 : span(c)<=42 || length<36) continue;
                const before=l.merge?Math.min(.5,13/length):.5;
                const t=l.along?1-before:before;
                const p=at(l.curve,t), h=tangent(l.curve,t).bearing+(l.along?0:180);
                if (l.merge) {
                    fill("merge-arrow",mergeArrow(p,h,l.merge),"#ffffff");
                    continue;
                }
                const a=polar(p,h,2.6), b=polar(p,h,-.1);
                const d=straight(polar(b,h-90,.82),a)+"L"+xy(polar(b,h+90,.82))+"Z";
                fill("arrow",d,"#d5dfe5");
                stroke("arrow",straight(b,polar(p,h,-2.3)),"#d5dfe5",.38);
            }
        }
        if (shapes.length) result.push({e,shapes});
    }
    return result;
}
