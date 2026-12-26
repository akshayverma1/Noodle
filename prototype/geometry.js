// All coordinates and distances are in metres. Paths are immutable once measured.
(() => {
  'use strict';
  const eps = 1e-8;
  const clamp = (x,a=0,b=1) => Math.max(a,Math.min(x,b));
  const order = k => clamp(Math.round(k),2,4);
  const copy = p => ({x:p.x,y:p.y});
  const diff = (a,b) => ({x:a.x-b.x,y:a.y-b.y});
  const move = (p,v,d) => ({x:p.x+d*v.x,y:p.y+d*v.y});
  const mag = v => Math.hypot(v.x,v.y);
  const scale = (v,d) => ({x:v.x*d,y:v.y*d});
  const unit = (v,fallback={x:1,y:0}) => mag(v)>eps ? scale(v,1/mag(v)) : fallback;
  const dot = (u,v) => u.x*v.x+u.y*v.y;
  const cross = (u,v) => u.x*v.y-u.y*v.x;
  const right = u => ({x:-u.y,y:u.x});
  const distance = (a,b) => mag(diff(a,b));
  function smooth(t,k=2) {
    if(t<=0) return 0;
    if(t>=1) return 1;
    // Evaluate the short half for numerical stability at the far end.
    if(t>.5) return 1-smooth(1-t,k);
    switch(order(k)) {
      case 3: return t**4*(35+t*(-84+t*(70-20*t)));
      case 4: return t**5*(126+t*(-420+t*(540+t*(-315+70*t))));
      default: return t**3*(10+t*(-15+6*t));
    }
  }

  // Interpolate by minimizing the integral of squared acceleration (G2)
  // or jerk (G3) over the entire alignment, parameterized by chord length.
  // Every knot has one shared set of derivatives. Unconstrained spans yield
  // natural cubics or quintics. The extra two degrees accommodate prescribed
  // heading, curvature and flat contacts without breaking continuity.
  const choose=Array.from({length:11},(_,n)=>{
    const row=[1];
    for(let i=1;i<=n;i++) row.push(row[i-1]*(n-i+1)/i);
    return row;
  });
  const energyCache=new Map();
  function gram(k,derivative) {
    const key=10*k+derivative;
    if(energyCache.has(key)) return energyCache.get(key);
    const n=2*k+1, degree=n-derivative;
    // Each unit endpoint datum in turn as a Bernstein basis polynomial.
    const basis=Array.from({length:n+1},(_,i)=>{
      const end=i>k, m=i%(k+1);
      let b=new Float64Array(n+1), factor=1;
      for(let j=1;j<=m;j++) factor*=(end?-1:1)/(n-j+1);
      for(let j=m;j<=k;j++) b[end?n-j:j]=choose[j][m]*factor;
      for(let j=n;j>degree;j--) for(let t=0;t<j;t++) b[t]=j*(b[t+1]-b[t]);
      return b;
    });
    // Exact product integrals of Bernstein polynomials on [0,1].
    const G=basis.map(a=>basis.map(b=>{
      let x=0;
      for(let i=0;i<=degree;i++) for(let j=0;j<=degree;j++)
        x+=a[i]*b[j]*choose[degree][i]*choose[degree][j]/choose[2*degree][i+j];
      return x/(2*degree+1);
    }));
    energyCache.set(key,G);
    return G;
  }
  function derivatives(p,k) {
    const last=p.length-1, h=p.slice(1).map((q,i)=>distance(q,p[i]));
    const N=k*p.length, band=2*k-1;
    const fixed=[], jets=p.map((q,i)=>{
      const d=[copy(q)], end=i===0||i===last;
      const ahead=unit(diff(p[Math.min(last,i+1)],p[Math.max(0,i-1)]));
      if(q.dir) d[1]=unit(q.dir,ahead);
      if(q.flat) {
        for(let j=2;j<=k;j++) d[j]={x:0,y:0};
      } else if(Number.isFinite(q.curv)) {
        d[1]??=ahead;
        d[2]=scale(right(d[1]),q.curv);
        if(k>=3) d[3]=scale(d[1],-q.curv*q.curv);
      } else if(end) {
        d[2]={x:0,y:0};
        if(d[1] && k>=3) d[3]={x:0,y:0};
      }
      for(let j=1;j<=k;j++) fixed.push(d[j]);
      return d;
    });
    const G=gram(k,k), B=gram(k,2);
    const rows=Array.from({length:N},()=>new Float64Array(band+1));
    const x=new Float64Array(N), y=new Float64Array(N);
    for(let i=0;i<last;i++){
      // Subtract the current span's origin to avoid cancellation with large
      // absolute map coordinates. Powers of h convert derivatives to [0,1].
      const span=h[i], delta=diff(p[i+1],p[i]);
      const ids=[], powers=[];
      for(let side=0;side<2;side++) for(let j=1;j<=k;j++){
        const id=(i+side)*k+j-1;
        ids.push(id);
        powers.push(span**j);
      }
      const weight=span**(1-2*k);
      // On a long span beside a short one, pure jerk minimization can carry
      // a tight bend much too far. Blend in bending energy at chord ratios
      // over 2:1, using the cubed ratio to balance the velocity coefficients.
      const ratio=span/Math.min(span,h[i-1]??span,h[i+1]??span);
      const stiffness=k===3 ? 2*Math.max(0,ratio-2)**3 : 0;
      for(let s=0;s<ids.length;s++){
        const u=ids[s];
        if(fixed[u]) continue;
        const index=s+1+(s>=k?1:0), row=G[index].map((a,j)=>a+stiffness*B[index][j]), factor=weight*powers[s];
        x[u]-=factor*row[k+1]*delta.x;
        y[u]-=factor*row[k+1]*delta.y;
        for(let t=0;t<ids.length;t++){
          const v=ids[t],a=factor*row[t+1+(t>=k?1:0)]*powers[t];
          if(fixed[v]) {
            x[u]-=a*fixed[v].x;
            y[u]-=a*fixed[v].y;
          } else if(v>=u) rows[u][v-u]+=a;
        }
      }
    }
    // Symmetric band elimination. Each span touches only two adjacent jets.
    for(let i=0;i<N;i++) {
      if(fixed[i]) continue;
      const a=rows[i], width=Math.min(band,N-1-i);
      for(let j=1;j<=width;j++) {
        if(!a[j]) continue;
        const f=a[j]/a[0];
        x[i+j]-=f*x[i]; y[i+j]-=f*y[i];
        for(let l=j;l<=width;l++) rows[i+j][l-j]-=f*a[l];
      }
    }
    for(let i=N-1;i>=0;i--) {
      if(fixed[i]) continue;
      const a=rows[i];
      for(let j=1;j<=Math.min(band,N-1-i);j++){
        x[i]-=a[j]*x[i+j]; y[i]-=a[j]*y[i+j];
      }
      x[i]/=a[0];y[i]/=a[0];
      jets[Math.floor(i/k)][i%k+1]={x:x[i],y:y[i]};
    }
    return jets;
  }
  const exactDirections=new WeakMap();
  function spline(points,k=2,step=2) {
    const p=[];
    for(const a of points) {
      if(!p.length || distance(p[p.length-1],a)>eps) p.push(a);
      else if(a.dir || a.flat || Number.isFinite(a.curv)) p[p.length-1]=a;
    }
    if(p.length<2) return p.map(copy);
    k=Math.min(3,order(k)); // Legacy 4 requests use the G3 fairing model.
    const n=2*k+1, out=[copy(p[0])];
    const jets=derivatives(p,k);
    const tangents=[unit(jets[0][1])];
    for(let i=1;i<p.length;i++) {
      const h=distance(p[i-1],p[i]), controls=new Array(n+1);
      // Convert endpoint derivatives to Bernstein controls. Signed powers of
      // this span's length rescale the same physical derivatives at both ends.
      for(const side of [0,1]) {
        const d=jets[i-1+side], length=side ? -h : h;
        for(let j=0;j<=k;j++) {
          let q=d[0], factor=1;
          for(let m=1;m<=j;m++) {
            factor*=length/(n-m+1);
            q=move(q,d[m],choose[j][m]*factor);
          }
          controls[side ? n-j : j]=q;
        }
      }
      const count=Math.max(4,Math.ceil(h/Math.max(.05,step)));
      for(let j=1;j<count;j++) {
        const t=j/count, s=1-t;
        let x=0,y=0,w=s**n,dx=0,dy=0;
        for(let m=0;m<=n;m++) {
          x+=w*controls[m].x; y+=w*controls[m].y;
          if(m<n) {
            const dw=w*(n-m)/s;
            dx+=dw*(controls[m+1].x-controls[m].x);
            dy+=dw*(controls[m+1].y-controls[m].y);
          }
          w*=t*(n-m)/(s*(m+1));
        }
        out.push({x,y});
        tangents.push(unit({x:dx,y:dy},tangents[tangents.length-1]));
      }
      out.push(copy(p[i]));
      tangents.push(unit(jets[i][1],tangents[tangents.length-1]));
    }
    exactDirections.set(out,tangents);
    return out;
  }

  const cache=new WeakMap();
  function measure(path) {
    if(cache.has(path)) return cache.get(path);
    const d=new Float64Array(path.length), dirs=[];
    for(let i=1;i<path.length;i++) {
      const v=diff(path[i],path[i-1]);
      d[i]=d[i-1]+mag(v);
      dirs.push(unit(v,dirs[i-2]));
    }
    const tangents=exactDirections.get(path)||path.map((_,i)=> i===0 ? dirs[0]||{x:1,y:0} :
      i===dirs.length ? dirs[i-1] : unit(move(dirs[i-1],dirs[i],1),dirs[i]));
    const result={d,tangents,length:d[d.length-1]||0};
    cache.set(path,result);
    return result;
  }
  const len=path=>measure(path).length;
  function at(path,d) {
    const m=measure(path);
    if(m.length<eps) return {x:path[0]?.x??0,y:path[0]?.y??0,tx:1,ty:0};
    d=clamp(d,0,m.length);
    let i=0,j=path.length-1;
    while(j-i>1) {
      const h=(i+j)>>1;
      if(m.d[h]<=d) i=h; else j=h;
    }
    const t=(d-m.d[i])/(m.d[j]-m.d[i]||1);
    const q=move(path[i],diff(path[j],path[i]),t);
    const a=m.tangents[i],b=m.tangents[j],v=unit(move(a,diff(b,a),t),a);
    return {...q,tx:v.x,ty:v.y};
  }
  function near(path,p) {
    const m=measure(path);
    let gap=path.length ? distance(p,path[0]) : Infinity, d=0;
    for(let i=1;i<path.length;i++) {
      const u=path[i-1],v=diff(path[i],u),w=diff(p,u);
      const t=clamp(dot(w,v)/(dot(v,v)||1)), g=Math.hypot(w.x-t*v.x,w.y-t*v.y);
      if(g<gap) {gap=g;d=m.d[i-1]+t*(m.d[i]-m.d[i-1]);}
    }
    return {...at(path,d),d,gap};
  }
  function offset(path,delta) {
    const m=measure(path);
    return path.map((p,i)=>move(p,right(m.tangents[i]),
      typeof delta==='function' ? delta(m.d[i],m.length) : delta));
  }
  function cut(path,start=0,end=len(path)) {
    if(!path.length) return [];
    const m=measure(path);
    start=clamp(start,0,m.length); end=clamp(end,0,m.length);
    if(start>end) return cut(path,end,start).reverse();
    const out=[copy(at(path,start))];
    for(let i=1;i<path.length-1;i++)
      if(m.d[i]>start+eps && m.d[i]<end-eps) out.push(copy(path[i]));
    if(end>start+eps) out.push(copy(at(path,end)));
    return out;
  }

  function withTangents(path,dirs){if(path.length===dirs.length){exactDirections.set(path,dirs);cache.delete(path)}return path}
  // Preserve analytic headings and curvature laws when composing a route.
  function combine(parts) {
    const path=[],tangents=[],pieces=[];
    for(const p of parts) {
      if(!p.length) continue;
      const first=Math.max(0,path.length-1),dirs=measure(p).tangents;
      for(const piece of p.pieces||[])pieces.push({...piece,first:first+piece.first});
      for(let i=path.length?1:0;i<p.length;i++){path.push(p[i]);tangents.push(dirs[i])}
    }
    path.pieces=pieces;path.spiral=parts.every(p=>p.spiral!==false);
    if(parts.some(p=>p.easeFallback))path.easeFallback=true;
    return withTangents(path,tangents);
  }
  function stationAt(path,i){return measure(path).d[i]}
  // Hermite curvature interpolates the boundary rates on curved approach lanes.
  function pieceValue(p,t,derivative=false) {
    const dk=p.end-p.start, h=p.length;
    if(!p.eased)return derivative?dk/h:p.start+dk*t;
    const a=p.rate0||0,b=p.rate1||0;
    if(derivative)return 6*t*(1-t)*dk/h+a*(1-t)*(1-3*t)+b*t*(3*t-2);
    return p.start+dk*t*t*(3-2*t)+h*t*(1-t)*(a*(1-t)-b*t);
  }
  function localCurvature(path,d,derivative=false,side=0) {
    if(!path.pieces?.length)return;
    const m=measure(path);d=clamp(d,0,m.length);
    for(const p of path.pieces) {
      let a=m.d[p.first],b=m.d[p.first+p.count];
      if(a<=d&&d<=b&&b>a){
        if(side>0&&d===b&&b<m.length)continue;
        return pieceValue(p,(d-a)/(b-a),derivative);
      }
    }
  }
  globalThis.Geo={withTangents,combine,localCurvature,stationAt,pieceValue,smooth,spline,at,len,near,offset,cut};
})();
