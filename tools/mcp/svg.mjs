import {drawing} from "./model.mjs";
import {laneCentres,nodeArms} from "./lanes.mjs";
import {radians,turn} from "./curve.mjs";
import {framing} from "./map.mjs";
import {round} from "./site.mjs";
import {paint as color,planInk} from "./plan-ink.mjs";
import {issueMarkers,laneDividers,laneLabels,laneSchedule,laneText} from "./lane-labels.mjs";

const text = value => String(value).replaceAll("&","&amp;").replaceAll("<","&lt;")
    .replaceAll(">","&gt;").replaceAll('"',"&quot;").replaceAll("'","&apos;");

// Rasterise the exported sheet itself so the interactive sketch has
// precisely the same cuts, proportions, arrows and dividers as the SVG.
export async function sheetPng(source) {
    if (Number(source.match(/^<svg [^>]*height="(\d+)"/)?.[1])>16384)
        throw new Error("This sheet is too tall for a PNG. Export as SVG or select fewer junctions.");
    const {createCanvas,loadImage}=await import("@napi-rs/canvas");
    const image=await loadImage(Buffer.from(source));
    const {width,height}=image;
    const canvas=createCanvas(width,height);
    canvas.getContext("2d").drawImage(image,0,0);
    return {width,height,png:canvas.toBuffer("image/png").toString("base64")};
}

// SVG coordinates are in metres, y down. Preserve each cubic exactly, with
// stable route and section identifiers for selection in other drawing tools.
export function svg(model,site,reference=[],junctions) {
    const lines = drawing(model,site);
    if (junctions?.length) return details(model,site,lines,reference,junctions);
    const bounds=lines.concat(reference.map(r=>({curve:r.points})));
    const {center,radius} = bounds.length ? framing(bounds) : site;
    const scale = 1120/(2*radius);
    const point = p=>[600+(p.x-center.x)*scale,top+560-(p.z-center.z)*scale];
    const schedule=laneSchedule(lines,model.routes);
    const top = 88, bottom=top+1120, notes=bottom+72+schedule.height, h=notes+Math.min(16,model.issues.length)*26;
    const ink="#132431", paper="#edf3ef";
    const items=[`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1200 ${h}" width="1200" height="${h}" font-family="Segoe UI,Arial,sans-serif" fill="${paper}">`,
        "<title>Noodle network plan</title>",
        `<desc>${text(JSON.stringify({axes:model.axes,units:model.units,center,scale}))}</desc>`,
        `<rect width="1200" height="${h}" fill="${ink}"/>`,
        '<text x="40" y="55" font-weight="600" font-size="30">Network plan</text>',
        `<text x="1160" y="52" text-anchor="end" fill="#b6c9d5" font-size="18">${model.routes.length} routes  ·  ${model.sections.length} sections  ·  ${model.issues.length} advisories     N ↑</text>`,
        `<defs><clipPath id="map"><rect x="40" y="${top}" width="1120" height="1120"/></clipPath></defs>`,
        `<g clip-path="url(#map)"><rect x="40" y="${top}" width="1120" height="1120" fill="#243c45"/>`,
        `<g transform="translate(600 ${top+560}) scale(${scale} ${-scale}) translate(${-center.x} ${-center.z})">`];
    items.push(world(model,site,lines,reference,scale));
    items.push('</g><g id="lane-counts" display="none" text-anchor="middle" font-size="14" font-weight="600">');
    for (const tag of laneLabels(lines,site.roads,point,[40,top,1160,bottom],model.issues)) {
        const {x,y,w,d,angle,context}=tag;
        const stroke=context ? "#afc4c9" : "#ffdf9e";
        items.push(`<g data-route="${text(tag.id)}" opacity="${context ? .76 : 1}" transform="translate(${round(x)} ${round(y)}) rotate(${round(angle*180/Math.PI)})"><title>${text(tag.id)} · ${tag.text}</title>`);
        if (d) items.push(`<path d="M0 ${-d} V0" stroke="${ink}" stroke-width="3"/><path d="M0 ${-d} V0" stroke="${stroke}"/><circle cy="${-d}" r="3" fill="${ink}"/>`);
        items.push(`<rect x="${-w}" y="-10" width="${w*2}" height="20" rx="6" fill="${ink}" stroke="${stroke}"/><text y="5" fill="${context?stroke:paper}">${tag.text}</text></g>`);
    }
    items.push('</g><g id="markers" text-anchor="middle" font-size="16" font-weight="600">');
    const pins=issueMarkers(model.issues,point,[40,top,1160,bottom]);
    for (const {a,b,x,y} of pins)
        items.push(`<path d="M${round(a)} ${round(b)} L${round(x)} ${round(y)}" stroke="#ff735b" stroke-width="1.6"/><circle cx="${round(a)}" cy="${round(b)}" r="3" fill="#ff735b"/>`);
    for (const {issue,x,y} of pins)
        items.push(`<g transform="translate(${round(x)} ${round(y)})"><title>${text(issue.message)}</title><circle r="14" fill="${ink}" stroke="#ff735b" stroke-width="3"/><text y="6">${issue.number}</text></g>`);
    items.push('</g></g>');
    let x=40;
    const legend=[["Road","road"],["Bridge or quay","elevated"],["Tunnel","tunnel"],["Rail","rail"],["Path","path"]];
    if (reference.length) legend.push(["Reference","reference"]);
    for (const [label,key] of legend) {
        items.push(`<rect x="${x}" y="${bottom+26}" width="22" height="8" fill="${color[key]}"/><text x="${x+32}" y="${bottom+36}" font-size="16">${label}</text>`);
        x+=label.length*8+70;
    }
    const unit = Math.pow(10,Math.floor(Math.log10(170/scale)));
    items.push(`<text x="40" y="${bottom+58}" font-size="15" fill="#b6c9d5">Dashed lines divide lanes   ·   Gold marks opposing traffic   ·   ${model.laneGeometry?"Game surfaces and lane curves":"Junctions are estimates"}</text>`);
    const bar = unit*(unit*scale<34 ? 5 : unit*scale<85 ? 2 : 1);
    items.push(`<text x="${1148-bar*scale}" y="${bottom+36}" text-anchor="end" font-size="16">${bar} m</text><path d="M${1160-bar*scale} ${bottom+30} h${bar*scale}" stroke="${paper}" stroke-width="3"/>`);
    if (schedule.height) {
        items.push(`<g id="lane-schedule" transform="translate(40 ${bottom+72})" font-size="16">`,
            '<text y="20" font-size="18" font-weight="600">Road lanes</text>',
            '<text x="135" y="20" fill="#b6c9d5">From the start of each route   ·   ← back   /   forward →</text>');
        for (const {id,text:lanes,range,x,y} of schedule.rows) {
            const fit=id.length>27?' textLength="287" lengthAdjust="spacingAndGlyphs"':"";
            items.push(`<g transform="translate(${x} ${y})"><text${fit}>${text(id)}</text><text x="447" text-anchor="end" fill="#b6c9d5">${range}</text><text x="535" text-anchor="end" fill="#ffdf9e" font-weight="600">${lanes}</text></g>`);
        }
        items.push('</g>');
    }
    for (const [index,issue] of model.issues.slice(0,16).entries()) {
        const y=notes+14+index*26;
        items.push(`<text x="40" y="${y}" font-size="16"><tspan fill="#ff927e" font-weight="bold">${issue.number}.</tspan>  ${text(issue.message)}</text>`);
    }
    return items.concat("</svg>").join("\n");
}

function world(model,site,lines,reference,scale,parts) {
    const ink="#132431",items=[];
    function path({curve}) {
        const [start,...rest]=curve.map(p=>p.x+" "+p.z);
        return "M"+start+" C"+rest.join(" ");
    }
    items.push('<g id="context" fill="none" stroke="#546c75">');
    const counts=e=>e.mode==="road" && e.forward+e.back ?
        ` data-forward="${e.forward}" data-back="${e.back}"` : "";
    const directions=e=>counts(e)?" · "+laneText(e)+" lanes":"";
    for (const e of site.roads) {
        items.push(`<path data-edge="${text(e.edge)}"${counts(e)} d="${path(e)}" stroke-width="${e.width}"><title>${text(e.name??e.edge)}${directions(e)}</title></path>`);
        for (const line of laneDividers(e,model.leftHandTraffic))
            items.push(`<path d="${path(line)}" stroke="#93a9b0" ${line.median?'stroke-width=".72"':'stroke-width=".52" stroke-dasharray="3 4.5"'}/>`);
    }
    items.push('</g><g id="structures" fill="#69716f">');
    for (const o of site.objects) if (o.kind==="building")
        items.push(`<rect transform="translate(${o.at.x} ${o.at.z}) rotate(${-o.yaw})" x="${-o.size.x/2}" y="${-o.size.z/2}" width="${o.size.x}" height="${o.size.z}"/>`);
    items.push('</g><g id="network" fill="none" stroke-linecap="butt">');
    for (const {e,shapes} of planInk(lines,model.leftHandTraffic,scale)) {
        const id=e.context?`data-edge="${text(e.edge)}"`:`data-route="${text(e.route)}" data-section="${e.id ?? "junction"}"`;
        if (parts) parts.set(e,"part-"+parts.size);
        const ref=parts?` id="${parts.get(e)}"`:"";
        items.push(`<g ${id}${ref} data-mode="${e.mode}"${counts(e)}><title>${text(e.route??e.name??e.edge)}${directions(e)} · ${round(e.level??e.curve[0].y)} m</title>`);
        for (const s of shapes) {
            const style=s.fill?`fill="${s.fill}"`:`stroke="${s.color}" stroke-width="${s.width}"`;
            const cap=s.round?' stroke-linecap="round"':"";
            items.push(`<path class="${s.role}" d="${s.d}" ${style}${cap}${s.dash?' stroke-dasharray="'+s.dash.join(" ")+'"':""}/>`);
        }
        items.push("</g>");
    }
    // Retain the exact design cubics and the vehicle trajectories on
    // independent layers, without covering the road markings by default.
    items.push('</g><g id="centrelines" display="none" stroke="#ff83c0" fill="none">');
    for (const e of model.sections)
        items.push(`<path data-section="${e.id}" data-route="${text(e.route)}" d="${path(e)}"/>`);
    items.push('</g>');
    if (model.laneGeometry) {
        items.push('<g id="lane-paths" display="none" fill="none" stroke="#53fbc5" stroke-width=".58">');
        for (const [id,l] of model.laneGeometry.lanes.entries()) {
            const flag=l.unsafe?' data-unsafe="true" stroke="#ff9c77"':"";
            items.push(`<path data-lane="${id}" data-from="${l.from}" data-to="${l.to}"${flag} d="${path(l)}"/>`);
        }
        items.push('</g>');
    }
    if (!parts && model.supports?.length) {
        items.push('<g id="supports" fill="#243c45" stroke="#f5e6ba" stroke-width=".55">');
        for (const o of model.supports) {
            if (o.role!=="vertical" && o.role!=="standalone") continue;
            items.push(`<circle cx="${o.at.x}" cy="${o.at.z}" r="${Math.max(o.size.x,o.size.z)/2}"><title>Support · ${round(o.size.y)} m</title></circle>`);
        }
        items.push('</g>');
    }
    if (reference.length) {
        items.push(`<g id="reference" fill="none" stroke="${color.reference}" stroke-width="${1.75/scale}">`);
        for (const {id,points} of reference) {
            const coords=points.map(p=>p.x+","+p.z).join(" ");
            items.push(`<g data-route="${text(id)}"><title>${text(id)}</title><polyline points="${coords}" stroke-dasharray="${6/scale} ${5/scale}"/>`);
            for (const p of points) items.push(`<circle cx="${p.x}" cy="${p.z}" r="${2.35/scale}" fill="${ink}"/>`);
            items.push("</g>");
        }
        items.push("</g>");
    }
    return items.join("\n");
}

// Show the same pavement in a local frame for each junction. The drawing
// is stored once. In particular, a fork on an existing street can extend
// far beyond the logical node, so frame the physical cuts on both sides.
function detailFrame(item,arms,transitions,catalog) {
    const h=item.bearing, bearing=Math.sin(radians(h))<-.707 ? (h+180)%360 : h;
    const s=Math.sin(radians(bearing)), c=Math.cos(radians(bearing));
    const sides=[[],[]];
    for (const a of arms) sides[+(Math.abs(turn(bearing,a.away))<90)].push(a);
    const [left,right]=sides;
    const sum=(arms,key)=>arms.map(a=>a[key]).filter(Boolean).sort((a,b)=>b-a).join(" + ");
    const pair=(a,b,arrow)=>a||b?(a||"0")+" "+arrow+" "+(b||"0"):"";
    let label="";
    if (arms.every(a=>a.edge.mode==="road" && a.incoming!=null && a.outgoing!=null)) {
        label=[pair(sum(left,"incoming"),sum(right,"outgoing"),"→"),
            pair(sum(left,"outgoing"),sum(right,"incoming"),"←")].filter(Boolean).join("     /     ");
    } else if (arms.every(a=>a.edge.mode==="rail")) {
        const count=side=>side.map(a=>{
            const lines=laneCentres(a.edge,catalog.get(a.edge.network));
            return lines?new Set(lines.map(l=>l.d)).size:a.incoming+a.outgoing;
        }).filter(Boolean).sort((a,b)=>b-a).join(" + ");
        const tracks=n=>n+(n==="1"?" track":" tracks");
        const a=count(left), b=count(right);
        if (a && b) label=tracks(a)+"   /   "+tracks(b);
    }
    const rims=item.perimeter??item.rims;
    const pts=[...item.mark?.mouths??[],...rims.flatMap(q=>[q[0],q[3]])];
    if (!pts.length) pts.push(item.mark?.at??item.curve[0]);
    // Include the taper at the far end of a short auxiliary lane so
    // the driver can see where to merge in the same view as the ramp.
    if (item.mark) for (const a of arms) {
        const e=a.edge;
        if (e.id==null || e.endStation-e.station>140) continue;
        const transition=transitions.get(a.start?e.end:e.start);
        if (transition) pts.push(...transition.rims.flatMap(q=>[q[0],q[3]]));
    }
    const range=f=>{
        const values=pts.map(f),lo=Math.min(...values),hi=Math.max(...values);
        return [(lo+hi)/2,hi-lo];
    };
    const [u,w]=range(p=>p.x*s+p.z*c),[v,d]=range(p=>p.x*c-p.z*s);
    const width=Math.max(145,35+w*1.55,(d+11)*4.7);
    const at=item.transition?arms.find(a=>a.edge.route===item.route):null;
    const name=at?item.route+" · "+Math.round(at.start?at.edge.station:at.edge.endStation)+" m":item.route;
    return {id:name,node:item.node,label,bearing,x:u*s+v*c,z:u*c-v*s,scale:1404/width};
}

function details(model,site,lines,reference,ids) {
    const arms=nodeArms(model,site);
    const catalog=new Map(site.catalog?.map(t=>[t.network,t]));
    const transitions=new Map(lines.filter(e=>e.transition).map(e=>[e.node,e]));
    const frames=ids.flatMap(id=>{
        const join=lines.find(e=>e.mark && e.route===id);
        const selected=join?[join]:[...transitions.values()].filter(e=>e.route===id);
        if (!selected.length) throw new Error("Choose a junction or a road with a lane change. "+id+" was not found.");
        return selected.map(e=>detailFrame(e,arms.get(e.node),transitions,catalog));
    });
    const height=170+frames.length*386,parts=new Map();
    const items=[`<svg width="1500" height="${height}" viewBox="0 0 1500 ${height}" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" font-family="Segoe UI,Arial,sans-serif" fill="#eef5f4">`,
        "<title>Noodle junction details</title>",
        `<desc>${text(JSON.stringify({axes:model.axes,units:model.units,frames}))}</desc>`,
        '<defs><g id="world">',world(model,site,lines,reference,3,parts),
        '</g><clipPath id="crop"><rect x="48" width="1404" height="300" rx="9"/></clipPath></defs>',
        `<rect fill="#101f29" width="1500" height="${height}"/>`,
        '<text x="48" y="48" font-size="18" letter-spacing="3" fill="#68ded5">NOODLE   /   NETWORK PLAN</text>',
        '<text x="48" y="104" font-size="42" font-weight="600">Lanes through the junctions</text>',
        `<text x="1452" y="50" text-anchor="end" font-size="19" fill="#b4c6ce">${model.laneGeometry?"Game surfaces and paths   /   Schematic markings":"Draft   /   Junctions are estimates"}</text>`,
        '<g transform="translate(822 92)" font-size="19"><path d="M0 0H51" stroke="white" stroke-width="3" stroke-dasharray="8 6"/><text x="62" y="6">Lane</text><path d="M151 0H195" stroke="#fff4d7" stroke-width="4"/><text x="208" y="6">Split</text><path d="M298 0H342" stroke="#ffd16e" stroke-width="4"/><text x="354" y="6">Median</text><path d="M468 -3H510M468 3H510" stroke="#69deef" stroke-width="3"/><text x="522" y="6">Rail</text></g>'];
    for (const [i,{id,node,label,bearing,x,z,scale}] of frames.entries()) {
        const bar=scale>7?10:scale>2.5?20:scale>1?50:100, w=bar*scale;
        const fit=id.length>34?' textLength="620" lengthAdjust="spacingAndGlyphs"':"";
        // A higher deck can hide the junction completely. Lift just
        // the selected arms over the faded context in this diagram.
        const routes=new Set(arms.get(node).map(a=>a.edge.route??a.edge.edge));
        const focus=[];
        for (const [e,part] of parts)
            if (e.node===node || routes.has(e.route??e.edge))
                focus.push(`<use xlink:href="#${part}"/>`);
        items.push(`<g data-junction="${text(id)}" transform="translate(0 ${190+386*i})">`,
            `<text x="48" y="-22" fill="#68ded5" font-size="23">${String(i+1).padStart(2,"0")}</text>`,
            `<text x="106" y="-22" font-size="28" font-weight="600"${fit}>${text(id)}</text>`,
            `<text x="1452" y="-22" font-size="23" text-anchor="end" fill="#d0dee3">${text(label)}</text>`,
            '<g clip-path="url(#crop)"><rect x="48" fill="#213741" width="1404" height="300"/>',
            `<g transform="translate(750 150) rotate(${90-bearing}) scale(${scale} ${-scale}) translate(${-x} ${-z})"><use xlink:href="#world" opacity=".24"/>`,
            '<g fill="none">',...focus,'</g>',reference.length?'<use xlink:href="#reference"/>':"","</g></g>",
            `<g transform="translate(1429 34)"><rect x="${-w-73}" y="-20" width="${w+85}" height="32" rx="4" fill="#101f29" fill-opacity=".82"/>`,
            `<path d="M0 -6V0H${-w}V-6" stroke="#eef5f4" fill="none" stroke-width="2"/><text x="${-w-12}" y="4" text-anchor="end" font-size="17">${bar} m</text></g></g>`);
    }
    items.push(`<text x="48" y="${height-25}" fill="#b4c6ce" font-size="19">Each view follows the road or track. Straight arrows show travel direction. Bent arrows show where a lane merges.</text></svg>`);
    return items.join("\n");
}
