// Pure site operations also usable by a block or landscaping client. Coordinates
// are Unity metres. Heights are absolute. The survey grid runs along X, then Z.
export const distance = (a,b) => Math.hypot(b.x-a.x,b.z-a.z);
export const lerp = (a,b,t) => a+(b-a)*t;
export const round = n => Math.round(n*1000)/1000 + 0; // Canonicalise -0 on rotated axes.

// Two points establish a similarity for a plan view. Four can also undo
// perspective on a single ground plane, independent of the type of project.
export function imageFrame(marks) {
    if (marks?.length!==2 && marks?.length!==4) throw new Error("Use two or four landmarks, or a game capture.");
    const [a,b] = marks;
    const point = (dx,dz) => ({x:round(a.world.x+dx),z:round(a.world.z+dz)});
    if (marks.length===2) {
        // The image's vertical coordinate grows down. Map +Z points up.
        const u = b.u-a.u, v = a.v-b.v;
        const dx = b.world.x-a.world.x, dz = b.world.z-a.world.z;
        const norm = u*u+v*v;
        if (!norm || !Math.hypot(dx,dz)) throw new Error("Pick two distinct landmarks.");
        const c = (u*dx+v*dz)/norm, s = (u*dz-v*dx)/norm;
        return {metresPerPixel:Math.hypot(c,s),project:p=>
            point(c*(p.u-a.u)+s*(p.v-a.v),s*(p.u-a.u)-c*(p.v-a.v))};
    }
    // Put the first correspondence at the origin on both planes. The other
    // three each constrain two coefficients of the six remaining unknowns.
    const rows = [];
    for (const p of marks.slice(1)) {
        const u = p.u-a.u, v = p.v-a.v, x = p.world.x-a.world.x, z = p.world.z-a.world.z;
        rows.push([u,v,0,0,-u*x,-v*x,x],[0,0,u,v,-u*z,-v*z,z]);
    }
    const choose = "Pick four distinct points spread around the site, with no three in a straight line.";
    for (let i=0;i<6;i++) {
        let best = i;
        for (let j=i+1;j<6;j++) if (Math.abs(rows[j][i])>Math.abs(rows[best][i])) best=j;
        [rows[i],rows[best]] = [rows[best],rows[i]];
        const pivot = rows[i][i];
        if (Math.abs(pivot)<1e-10) throw new Error(choose);
        for (let k=i;k<=6;k++) rows[i][k]/=pivot;
        for (let j=0;j<6;j++) if (i!==j) {
            const factor = rows[j][i];
            for (let k=i;k<=6;k++) rows[j][k]-=factor*rows[i][k];
        }
    }
    const [xx,xv,zx,zv,g,h] = rows.map(r=>r[6]);
    if (Math.abs(xx*zv-xv*zx)<1e-12) throw new Error(choose);
    const project = p=>{
        const u = p.u-a.u, v = p.v-a.v, denominator = 1+g*u+h*v;
        if (!(denominator>1e-9)) throw new Error("Use marks on the ground below the horizon.");
        return point((xx*u+xv*v)/denominator,(zx*u+zv*v)/denominator);
    };
    for (const p of marks) if (distance(project(p),p.world)>.001) throw new Error(choose);
    return {project};
}

export function sample({center,radius,heights}, p, grid = heights) {
    const last = grid.length - 1;
    const index = t => Math.min(last, Math.max(0, (t / radius + 1) * last / 2));
    const x = index(p.x - center.x), z = index(p.z - center.z);
    const i = Math.min(last - 1, Math.floor(x)), j = Math.min(last - 1, Math.floor(z));
    const row = k => lerp(grid[k][i], grid[k][i+1], x-i);
    return lerp(row(j), row(j+1), z-j);
}

export const depth = (site,p) => site.waterDepths ? sample(site,p,site.waterDepths) : 0;

// Bilinear interpolation can miss a peak between samples. For a bridge use
// the highest surveyed water surface in the cell crossed by each station.
export function waterSurface(site,p) {
    const grid = site.waterDepths;
    const last = grid.length-1;
    const index = delta => Math.max(0,Math.min(last-1,Math.floor((delta/site.radius+1)*last/2)));
    const i = index(p.x-site.center.x), j = index(p.z-site.center.z);
    let surface = -Infinity;
    for (const z of [j,j+1]) for (const x of [i,i+1])
        if (grid[z][x]>.1) surface = Math.max(surface,grid[z][x]+sample(site,{
            x:site.center.x+site.radius*(2*x/last-1), z:site.center.z+site.radius*(2*z/last-1)
        }));
    return surface;
}

export function frame({center,yaw}) {
    const a = yaw * Math.PI / 180, c = Math.cos(a), s = Math.sin(a);
    return (x, z, offset = 0) => ({
        x: round(center.x + x * c - z * s), z: round(center.z + x * s + z * c), offset
    });
}

// Index oriented lots and the occupied width along each cubic. Ignore a
// crossing in another layer where its vertical clearance is sufficient.
export function obstacles(site, margin, {roads=true,trees=false} = {}) {
    const buckets = new Map();
    const broad = [];
    const index = n => Math.floor(n/64);
    const key = (i,j) => i*65536+j;
    function insert(at,radius,id,hit) {
        const left = index(at.x-radius), right = index(at.x+radius);
        const bottom = index(at.z-radius), top = index(at.z+radius);
        // A very wide margin can make indexing more expensive than just
        // checking the footprint once at each station.
        if (![left,right,bottom,top].every(Number.isSafeInteger) || (right-left+1)*(top-bottom+1)>256) {
            broad.push({id,hit});
            return;
        }
        const entry = {id,hit};
        for (let x=left;x<=right;x++)
        for (let z=bottom;z<=top;z++) {
            const k = key(x,z);
            if (!buckets.has(k)) buckets.set(k,[]);
            buckets.get(k).push(entry);
        }
    }
    for (const o of site.objects) {
        if (!trees && o.kind === "tree") continue;
        const yaw = o.yaw * Math.PI / 180, c = Math.cos(yaw), s = Math.sin(yaw);
        const w = o.size.x/2 + margin, h = o.size.z/2 + margin;
        insert(o.at,Math.hypot(w,h),o.object,p => {
            const dx = p.x-o.at.x, dz = p.z-o.at.z;
            return Math.abs(dx*c-dz*s)<w && Math.abs(dx*s+dz*c)<h &&
                p.y>o.at.y-8 && p.y<o.at.y+o.size.y+6;
        });
    }
    if (roads) for (const {edge,curve:[a,b,c,d],width,structure} of site.roads ?? []) {
        const r = width/2 + margin;
        const n = Math.max(1,Math.ceil((distance(a,b)+distance(b,c)+distance(c,d))/Math.max(3,r*.6)));
        for (let i=0;i<=n;i++) {
            const t = i/n, u = 1-t;
            const f = k => u*u*u*a[k]+3*t*u*u*b[k]+3*t*t*u*c[k]+t*t*t*d[k];
            const at = {x:f("x"),z:f("z"),y:f("y")};
            // Keep trees off open cuts and underpasses. The game can put
            // the mouth of a tunnel more than 10 m below the surface.
            insert(at,r,edge,p=>((trees && structure!=="tunnel") || Math.abs(at.y-p.y)<9) && distance(p,at)<r);
        }
    }
    function check(list,p,hits) {
        let blocked = false;
        for (const {id,hit} of list) if (hit(p)) {
            if (!hits) return true;
            hits.add(id);
            blocked = true;
        }
        return blocked;
    }
    return (p,hits) => {
        const list = buckets.get(key(index(p.x),index(p.z)));
        const local = !!list && check(list,p,hits);
        return broad.length ? check(broad,p,hits) || local : local;
    };
}

export function planting(spec,site) {
    const {radius,spacing,assets,pattern,margin} = spec;
    const n = Math.ceil(radius/spacing);
    // Each placement needs an asset, action, position and rotation in the
    // mailbox. Reject a pathological grid before allocating millions of items.
    if (n>90) throw new Error("Split this planting area into smaller batches or increase spacing.");
    const at = frame(spec);
    const occupied = obstacles(site,margin,{trees:true});
    let seed = spec.seed >>> 0;
    const random = () => (seed = (Math.imul(seed,1664525)+1013904223) >>> 0) / 4294967296;
    const jitter = () => pattern==="rows" ? 0 : (random()-.5)*.55;
    const items = [];
    for (let j=-n;j<=n;j++) for (let i=-n;i<=n;i++) {
        const p = at((i+jitter())*spacing,(j+jitter())*spacing);
        if (distance(p,spec.center)>radius || depth(site,p)>.1 || occupied({...p,y:sample(site,p)})) continue;
        items.push({action:"add",asset:assets[Math.floor(random()*assets.length)],at:p,yaw:round(360*random())});
    }
    if (!items.length) throw new Error("No clear, dry planting spots here. Try a different area or margin.");
    return {kind:"objects",planting:true,items};
}
