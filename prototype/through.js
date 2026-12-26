// Natural Euler spirals (G²) or eased-curvature spans (G³) through Draw points.
(() => {
  'use strict';
  const PI=Math.PI, TAU=2*PI;
  const point=p=>({x:p.x,y:p.y});
  const direction=angle=>({x:Math.cos(angle),y:Math.sin(angle)});

  // Symmetric Gauss-Legendre rule on [0,1]. Integrate the tangent and
  // its partial derivatives together, even on almost straight spans.
  const t=[],w=[];
  for(const [z,weight] of [
    [.1252334085114689,.2491470458134028], [.3678314989981802,.2334925365383548],
    [.5873179542866175,.2031674267230659], [.7699026741943047,.1600783285433462],
    [.9041172563704749,.1069393259953184], [.9815606342467192,.04717533638651183]
  ]) {
    t.push((1-z)/2,(1+z)/2);
    w.push(weight/2,weight/2);
  }

  // With v = u(1-u), v(1+v) differentiates to 1 - 2 smoothstep(u).
  // Its endpoint slopes are still +1 and -1, but the second derivatives
  // vanish, so d(curvature)/ds is zero on both sides of every join.
  function easedBasis(u) {
    const v=u*(1-u);
    return v*(1+v);
  }
  const standard={nodes:t,weights:w,basis:t.map(u=>u*(1-u))};
  // Twice the quadrature resolution for quartic rather than quadratic angles.
  const halves=t.flatMap(u=>[u/2,(1+u)/2]);
  const smooth={nodes:halves,weights:w.flatMap(q=>[q/2,q/2]),basis:halves.map(easedBasis)};

  // In chord coordinates theta(u) = a(1-u) + bu + h basis(u).
  // Solve for zero transverse displacement. Differentiate that equation
  // implicitly to get the two endpoint curvature derivatives for free.
  function arc(a,b,chord,eased) {
    if(Math.max(Math.abs(a),Math.abs(b))>PI) return null;
    const {nodes,weights,basis}=eased?smooth:standard;
    // First-order solution from the mean angle. The two bases integrate to 1/5 and 1/6.
    let h=(eased?-2.5:-3)*(a+b);
    for(let j=0;j<9;j++) {
      let x=0,y=0,xb=0,yb=0,xh=0,yh=0;
      for(let i=0;i<nodes.length;i++) {
        const u=nodes[i],v=basis[i],angle=a+(b-a)*u+h*v;
        const c=weights[i]*Math.cos(angle),s=weights[i]*Math.sin(angle);
        x+=c; y+=s; xb-=s*u; yb+=c*u; xh-=s*v; yh+=c*v;
      }
      if(yh<1e-6) return null;
      if(Math.abs(y)>1e-13) { h-=y/yh; continue; }
      if(x<.4) return null;
      const ha=(yb-x)/yh,hb=-yb/yh;
      const dxA=(-y-xb+xh*ha)/chord,dxB=(xb+xh*hb)/chord;
      const start=b-a+h,end=b-a-h,inv=x/chord;
      return {
        h,length:1/inv,k0:start*inv,k1:end*inv,
        k0a:(ha-1)*inv+start*dxA, k0b:(hb+1)*inv+start*dxB,
        k1a:(-ha-1)*inv+end*dxA, k1b:(1-hb)*inv+end*dxB
      };
    }
    return null;
  }

  // Each curvature jump depends only on three consecutive point angles.
  // Scale each row locally so very short and very long chords can coexist.
  function equations(theta,bearing,d,eased) {
    const n=theta.length,arcs=[];
    const lo=new Float64Array(n),diag=new Float64Array(n);
    const hi=new Float64Array(n),rhs=new Float64Array(n);
    let norm=0;
    for(let i=0;i<n;i++) {
      const l=arcs[i-1];
      let r;
      if(i<n-1) {
        r=arc(theta[i]-bearing[i],theta[i+1]-bearing[i],d[i],eased);
        if(!r) return null;
        arcs.push(r);
      }
      const scale=Math.min(d[i-1]??Infinity,d[i]??Infinity);
      lo[i]=(l?.k1a??0)*scale;
      hi[i]=-(r?.k0b??0)*scale;
      diag[i]=((l?.k1b??0)-(r?.k0a??0))*scale;
      rhs[i]=((r?.k0??0)-(l?.k1??0))*scale;
      norm=Math.max(norm,Math.abs(rhs[i]));
    }
    return {lo,diag,hi,rhs,norm,arcs};
  }

  function solve({lo,diag,hi,rhs}) {
    const n=diag.length;
    for(let i=0;i<n;i++) {
      if(Math.abs(diag[i])<1e-9) return null;
      if(i===n-1) break;
      const factor=lo[i+1]/diag[i];
      diag[i+1]-=factor*hi[i];
      rhs[i+1]-=factor*rhs[i];
    }
    for(let i=n-1;i>=0;i--) rhs[i]=(rhs[i]-hi[i]*(rhs[i+1]??0))/diag[i];
    return rhs;
  }

  function fit(p,eased=false) {
    const n=p.length,bearing=[],d=[];
    for(let i=0;i<n-1;i++) {
      const x=p[i+1].x-p[i].x,y=p[i+1].y-p[i].y;
      let a=Math.atan2(y,x);
      if(i) {
        a+=TAU*Math.round((bearing[i-1]-a)/TAU);
        if(Math.abs(a-bearing[i-1])>PI-1e-6) return null;
      }
      bearing.push(a);
      d.push(Math.hypot(x,y));
    }
    let theta=[bearing[0]];
    for(let i=1;i<n-1;i++) {
      const f=d[i-1]/(d[i-1]+d[i]);
      theta.push(bearing[i-1]+f*(bearing[i]-bearing[i-1]));
    }
    theta.push(bearing[n-2]);
    let state=equations(theta,bearing,d,eased);
    for(let j=0;state && j<14;j++) {
      if(state.norm<1e-10) {
        // Discard solutions that turn far back against a chord.
        for(let i=0;i<n-1;i++) {
          if(Math.max(Math.abs(theta[i]-bearing[i]),Math.abs(theta[i+1]-bearing[i]))>2.2) return null;
        }
        return {theta,arcs:state.arcs,eased};
      }
      const delta=solve(state);
      if(!delta) return null;
      let next;
      for(let damping=1;damping>=1/64;damping/=2) {
        const trial=theta.map((v,i)=>v+damping*delta[i]);
        const test=equations(trial,bearing,d,eased);
        if(test && test.norm<state.norm) { next=test; theta=trial; break; }
      }
      state=next;
    }
    return null;
  }

  function sample(p,{theta,arcs,eased},step) {
    const out=[point(p[0])],dirs=[direction(theta[0])];out.pieces=[];
    for(let i=0;i<arcs.length;i++) {
      const {h,length,k0,k1}=arcs[i],a=theta[i],turn=theta[i+1]-a;
      const count=Math.max(eased?16:4,Math.ceil(length/step),Math.ceil(length*Math.max(Math.abs(k0),Math.abs(k1))/.05));
      const piece={start:k0,end:k1,length,first:out.length-1,count};
      if(eased) piece.eased=true;
      out.pieces.push(piece);
      const heading=eased ? u=>a+turn*u+h*easedBasis(u) : u=>a+turn*u+h*u*(1-u);
      const half=Math.sqrt(.6)/(2*count),ds=length/(18*count);
      let {x,y}=p[i];
      // Short-step Gaussian integration, retaining the exact input knots.
      for(let j=1;j<count;j++) {
        const m=(j-.5)/count,l=heading(m-half),c=heading(m),r=heading(m+half);
        x+=ds*(5*Math.cos(l)+8*Math.cos(c)+5*Math.cos(r));
        y+=ds*(5*Math.sin(l)+8*Math.sin(c)+5*Math.sin(r));
        out.push({x,y});
        dirs.push(direction(heading(j/count)));
      }
      out.push(point(p[i+1]));
      dirs.push(direction(theta[i+1]));
    }
    Geo.withTangents?.(out,dirs);
    return out;
  }

  Geo.through=function through(points,step=1.25,eased=false) {
    const p=[];
    for(const q of points) {
      const prev=p[p.length-1];
      if(!prev || Math.hypot(q.x-prev.x,q.y-prev.y)>1e-8) p.push(q);
    }
    step=Number.isFinite(step)?Math.max(.05,step):1.25;
    let curve=p.length>1 && fit(p,eased);
    const easeFallback=eased && !curve;
    if(easeFallback && p.length>1) curve=fit(p);
    const out=curve ? sample(p,curve,step) : Geo.spline(points,2,step);
    out.spiral=!!curve;
    if(easeFallback) out.easeFallback=true;
    return out;
  };
})();
