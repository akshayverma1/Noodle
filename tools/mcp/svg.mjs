import {drawing} from "./model.mjs";
import {framing} from "./map.mjs";
import {round} from "./site.mjs";

const color = {road:"#e8e5d9",rail:"#61d1ed",path:"#94dcac",elevated:"#f7b56e",tunnel:"#cbabff",reference:"#ff83c0"};
const text = value => String(value).replaceAll("&","&amp;").replaceAll("<","&lt;")
    .replaceAll(">","&gt;").replaceAll('"',"&quot;").replaceAll("'","&apos;");

// SVG coordinates are in metres, y down. Preserve each cubic exactly, with
// stable route and section identifiers for selection in other drawing tools.
export function svg(model,site,reference=[]) {
    const lines = drawing(model);
    const bounds=lines.concat(reference.map(r=>({curve:r.points})));
    const {center,radius} = bounds.length ? framing(bounds) : site;
    const scale = 1120/(2*radius);
    const top = 88, bottom=top+1120, h=bottom+72+Math.min(16,model.issues.length)*26;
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
    function path({curve}) {
        const [start,...rest]=curve.map(p=>p.x+" "+p.z);
        return "M"+start+" C"+rest.join(" ");
    }
    const sorted = group => group.slice().sort((a,b)=>a.curve[0].y+a.curve[3].y-b.curve[0].y-b.curve[3].y);
    items.push('<g id="context" fill="none" stroke="#546c75">');
    for (const e of site.roads) items.push(`<path data-edge="${text(e.edge)}" d="${path(e)}" stroke-width="${e.width}"/>`);
    items.push('</g><g id="structures" fill="#69716f">');
    for (const o of site.objects) if (o.kind==="building")
        items.push(`<rect transform="translate(${o.at.x} ${o.at.z}) rotate(${-o.yaw})" x="${-o.size.x/2}" y="${-o.size.z/2}" width="${o.size.x}" height="${o.size.z}"/>`);
    items.push('</g><g id="network" fill="none" stroke-linecap="butt">');
    for (const e of sorted(lines)) {
        const d=path(e);
        const paint=color[e.mode==="road" ? e.structure.startsWith("quay") ? "elevated" : e.structure : e.mode] ?? color.road;
        items.push(`<g data-route="${text(e.route)}" data-section="${e.id ?? "junction"}" data-mode="${e.mode}"><title>${text(e.route)} · ${round(e.curve[0].y)} m</title>`,
            `<path d="${d}" stroke="${ink}" stroke-width="${e.width+2/scale}"/>`,
            `<path d="${d}" stroke="${paint}" stroke-width="${e.width}"${e.structure==="tunnel"?' stroke-dasharray="10 6" opacity=".72"':""}/>`,
            '</g>');
    }
    items.push('</g>');
    if (model.supports?.length) {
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
    items.push('</g><g id="markers" text-anchor="middle" font-size="16" font-weight="600">');
    for (const issue of model.issues) items.push(`<g transform="translate(${round(600+(issue.at.x-center.x)*scale)} ${round(top+560-(issue.at.z-center.z)*scale)})"><title>${text(issue.message)}</title><circle r="14" fill="${ink}" stroke="#ff735b" stroke-width="3"/><text y="6">${issue.number}</text></g>`);
    items.push('</g></g>');
    let x=40;
    const legend=[["Road","road"],["Bridge or quay","elevated"],["Tunnel","tunnel"],["Rail","rail"],["Path","path"]];
    if (reference.length) legend.push(["Reference","reference"]);
    for (const [label,key] of legend) {
        items.push(`<rect x="${x}" y="${bottom+26}" width="22" height="8" fill="${color[key]}"/><text x="${x+32}" y="${bottom+36}" font-size="16">${label}</text>`);
        x+=label.length*8+70;
    }
    const unit = Math.pow(10,Math.floor(Math.log10(170/scale)));
    const bar = unit*(unit*scale<34 ? 5 : unit*scale<85 ? 2 : 1);
    items.push(`<text x="${1148-bar*scale}" y="${bottom+36}" text-anchor="end" font-size="16">${bar} m</text><path d="M${1160-bar*scale} ${bottom+30} h${bar*scale}" stroke="${paper}" stroke-width="3"/>`);
    for (const issue of model.issues.slice(0,16)) {
        const y=bottom+44+issue.number*26;
        items.push(`<text x="40" y="${y}" font-size="16"><tspan fill="#ff927e" font-weight="bold">${issue.number}.</tspan>  ${text(issue.message)}</text>`);
    }
    return items.concat("</svg>").join("\n");
}
