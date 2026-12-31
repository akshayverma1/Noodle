import { distance, lerp } from "./site.mjs";

export const mix = (a,b,t) => ({x:lerp(a.x,b.x,t),z:lerp(a.z,b.z,t),y:lerp(a.y,b.y,t)});
export const flip = curves => curves.slice().reverse().map(c => c.slice().reverse());
export const heading = (a,b) => (Math.atan2(b.x-a.x,b.z-a.z)*180/Math.PI+360)%360;
export const radians = angle => angle*Math.PI/180;
export const polar = (p,angle,d) => ({x:p.x+Math.sin(radians(angle))*d,z:p.z+Math.cos(radians(angle))*d,y:p.y});
export const turn = (a,b) => ((b-a)%360+540)%360-180;
// Estimate a path between two oriented contacts until the game supplies
// the actual lane curves. Both the sketch and the branch fit use it.
export function bridge(a,b) {
    const third=distance(a,b)/3;
    return [a,polar(a,a.bearing,third),polar(b,b.bearing,-third),b];
}
export function split([a,b,c,d],t) {
    const ab = mix(a,b,t), bc = mix(b,c,t), cd = mix(c,d,t);
    const u = mix(ab,bc,t), v = mix(bc,cd,t), m = mix(u,v,t);
    return [[a,ab,u,m],[m,v,cd,d]];
}
export function cut(c,a,b) {
    if (b<1) c = split(c,b)[0];
    return a>0 ? split(c,a/b)[1] : c;
}
export function at(c,t) {
    const u = 1-t, b = 3*u*u*t, d = 3*t*t*u;
    const axis = k => u*u*u*c[0][k] + b*c[1][k] + d*c[2][k] + t*t*t*c[3][k];
    return {x:axis("x"),z:axis("z"),y:axis("y")};
}
export function tangent(c,t) {
    const u = 1-t;
    const diff = k => 3*(u*u*(c[1][k]-c[0][k])+2*u*t*(c[2][k]-c[1][k])+t*t*(c[3][k]-c[2][k]));
    const second = k => 6*(u*(c[0][k]-2*c[1][k]+c[2][k])+t*(c[1][k]-2*c[2][k]+c[3][k]));
    const x = diff("x"), z = diff("z"), speed = Math.hypot(x,z);
    if (speed < 1e-7) throw new Error("A section has a zero-length tangent.");
    return {bearing:heading({x:0,z:0},{x,z}),grade:diff("y")*100/speed,curvature:(z*second("x")-x*second("z"))/speed**3};
}

// Measure horizontal station, not 3D arc length. Grade and bridge runs are
// defined against plan distance. Adaptive subdivision also covers tight turns.
export function length(c, depth=0) {
    const chord = distance(c[0],c[3]), bounds = distance(c[0],c[1])+distance(c[1],c[2])+distance(c[2],c[3]);
    if (bounds-chord<.0002 || depth>=12) return (chord+bounds)/2;
    const [l,r] = split(c,.5);
    return length(l,depth+1)+length(r,depth+1);
}
export function measure(curves) {
    const stations = [0];
    for (const c of curves) stations.push(stations.at(-1)+length(c));
    return {curves,stations,length:stations.at(-1)};
}
export function station(path,s) {
    if (s==="start") s = 0;
    if (s==="end") s = path.length;
    if (s<0) s += path.length;
    if (!(s>=-.005 && s<=path.length+.005))
        throw new Error("Station outside the " + path.length.toFixed(1) + " m route.");
    s = Math.min(path.length,Math.max(0,s));
    const i = path.stations.findIndex((v,i) => i>0 && s<=v+.005)-1;
    const c = path.curves[i], local = s-path.stations[i];
    let t;
    if (local <= .005) { t = 0; s=path.stations[i]; }
    else if (path.stations[i+1]-s <= .005) { t = 1; s=path.stations[i+1]; }
    else {
        let lo = 0, hi = 1;
        for (let n=0;n<22;n++) {
            const mid = (lo+hi)/2;
            if (length(split(c,mid)[0])<local) lo = mid;
            else hi = mid;
        }
        t = (lo+hi)/2;
    }
    return {i,t,s,...at(c,t),...tangent(c,t)};
}
export function portion(path, start, end, indices) {
    const a = station(path,start), b = station(path,end);
    if (a.s>b.s) {
        const curves=portion(path,end,start,indices);
        indices?.reverse();
        return flip(curves);
    }
    if (b.s-a.s < .01) throw new Error("The selected stretch is empty.");
    const result = [];
    for (let i=a.i;i<=b.i;i++) {
        const t0 = i===a.i ? a.t : 0, t1 = i===b.i ? b.t : 1;
        if (t1>t0) {
            result.push(cut(path.curves[i],t0,t1));
            indices?.push(i);
        }
    }
    return result;
}

export function nearest(path, p) {
    let best = Infinity, index, t;
    for (const [i,c] of path.curves.entries()) {
        const n = Math.max(8, Math.ceil((path.stations[i+1]-path.stations[i])/4));
        for (let j=0;j<=n;j++) {
            const d = distance(at(c,j/n),p);
            if (d<best) { best=d; index=i; t=j/n; }
        }
    }
    const c = path.curves[index];
    let low = Math.max(0,t-.15), high = Math.min(1,t+.15);
    for (let k=0;k<38;k++) {
        const a = lerp(low,high,1/3), b = lerp(low,high,2/3);
        if (distance(at(c,a),p)<distance(at(c,b),p)) high = b;
        else low = a;
    }
    t = (low+high)/2;
    return path.stations[index]+length(split(c,t)[0]);
}
