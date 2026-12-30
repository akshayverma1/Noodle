// A game's entity numbers are session-local. Save only the surveyed sections
// named by the author and preserve their direction (t, reverse and side depend
// on it). A different street name after a reload is harmless.
function mapReferences(input, map) {
    const spec=structuredClone(input);
    const names=new Set([...spec.routes,...spec.junctions??[]].map(r=>r.id));
    const point=p=>{ if (p?.edge) p.edge=map(p.edge); };
    for (const j of spec.junctions??[]) point(j.at);
    for (const r of spec.routes) {
        point(r.from);
        point(r.to);
        if (r.edges) r.edges=r.edges.map(map);
        for (const key of ["over","under"]) {
            if (r[key]) r[key]=r[key].map(id=>names.has(id) ? id : map(id));
        }
    }
    return spec;
}

export function exportIntent(input,site) {
    const roads=new Map(site.roads.map(e=>[e.edge,e]));
    const used=new Map();
    const spec=mapReferences(input,id=>{
        const e=roads.get(id);
        if (!e) throw new Error("Survey the area containing "+id+" first.");
        used.set(id,{edge:id,network:e.network,curve:e.curve});
        return id;
    });
    if (used.size) spec.bindings=[...used.values()];
    return spec;
}

export function bindIntent(input,site) {
    const {bindings,...spec}=input;
    if (!bindings?.length) return spec;
    const byId=new Map(bindings.map(b=>[b.edge,b]));
    if (bindings.length!==byId.size) throw new Error("Each saved section needs a unique binding.");
    const resolved=new Map();
    return mapReferences(spec,id=>{
        if (!byId.has(id)) return id;
        if (resolved.has(id)) return resolved.get(id);
        const {network,curve}=byId.get(id);
        const matches=site.roads.filter(e=>e.network===network && e.curve.every((p,i)=>
            Math.hypot(p.x-curve[i].x,p.y-curve[i].y,p.z-curve[i].z)<.05));
        if (matches.length!==1) {
            const reason=matches.length ? "Several sections match" : "No section matches";
            throw new Error(reason+" "+network+" ("+id+"). Survey the site and check this connection.");
        }
        resolved.set(id,matches[0].edge);
        return matches[0].edge;
    });
}
