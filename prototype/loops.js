// A loop always has a single prescribed-radius circular core. Adjust the
// approach and departure independently, never flatten or stretch the circle.
(() => {
  'use strict';
  const {sin,cos,atan2,abs,PI,min,max,ceil,hypot}=Math, TAU=PI*2, deg=PI/180;
  const wrap=t=>atan2(sin(t),cos(t));
  const clamp=(x,a,b)=>min(b,max(a,x));

  // Arc length is the parameter. Integrate the curvature exactly for heading
  // and use Gauss-Legendre quadrature only for the changing-curvature spans.
  // A circular span is traced directly from its centre, without accumulated
  // integration error. In fit mode only its endpoint is needed.
  function section(p,L,c0,c1,rate0=0,rate1=0,core=false) {
    if(L<1e-10) return;
    const constant=c0===c1 && !rate0 && !rate1;
    const eased=!constant && p.eased;
    const theta=p.t,change=c1-c0;
    const heading=eased
      ? u=>theta+L*u*(c0+u*(change*u*(1-.5*u)+L*(rate0*(.5+u*(.25*u-2/3))+rate1*u*(.25*u-1/3))))
      : u=>theta+L*u*(c0+.5*u*change);
    const x=p.x,y=p.y;
    const circle=constant && c0!==0;
    const cx=circle ? x-sin(theta)/c0 : 0;
    const cy=circle ? y+cos(theta)/c0 : 0;
    const n=p.out ? max(constant?1:5,ceil(L/.85),ceil(L*max(abs(c0),abs(c1))/.023))
      : constant?1:8;
    const ds=L/n;
    if(p.out) {
      const piece={start:c0,end:c1,first:p.out.length-1,count:n,length:L};
      if(eased) Object.assign(piece,{eased:true,rate0,rate1});
      p.out.pieces.push(piece);
      if(core) p.out.circle={x:cx,y:cy,r:abs(1/c0),sweep:c0*L,first:piece.first,count:n};
    }
    for(let j=1;j<=n;++j) {
      const t=heading(j/n);
      if(circle) {
        p.x=cx+sin(t)/c0;
        p.y=cy-cos(t)/c0;
      } else if(constant) {
        p.x=x+j*ds*cos(t);
        p.y=y+j*ds*sin(t);
      } else {
        const u=(j-.5)/n,d=.3872983346207417/n;
        const a=heading(u-d),b=heading(u),c=heading(u+d);
        p.x+=ds*(5*cos(a)+8*cos(b)+5*cos(c))/18;
        p.y+=ds*(5*sin(a)+8*sin(b)+5*sin(c))/18;
      }
      if(p.out) {
        p.out.push({x:p.x,y:p.y});
        p.dirs.push({x:cos(t),y:sin(t)});
      }
    }
    p.t=heading(1);
    p.length+=L;
  }

  function turn(p,t,r,core=false,ratio=.39) {
    if(abs(t)<1e-8) return;
    const q=Math.sign(t)/r;
    // Small corrective bends can be a pair of easing spirals with no arc.
    const w=min(abs(t),core ? ratio : .86),l=w*r;
    section(p,l,0,q);
    section(p,(abs(t)-w)*r,q,q,0,0,core);
    section(p,l,q,0);
  }

  // Unit-radius turns scale exactly with radius. Their endpoint displacement
  // is along the angle bisector by symmetry. Reuse it for candidate fits.
  const turns=new Map();
  function unit(t,eased,core,ratio=.39) {
    if(abs(t)<1e-8) return {span:0,length:0};
    const u=abs(t),key=(core?1:0)+(eased?2:0)+':'+u.toFixed(10)+':'+(core?ratio:0);
    if(!turns.has(key)) {
      const p={x:0,y:0,t:-u/2,length:0,eased};
      turn(p,u,1,core,ratio);
      if(turns.size>4500) turns.clear();
      turns.set(key,{span:p.x,length:p.length});
    }
    return turns.get(key);
  }

  // Project the displacement onto the two oriented lane tangents. By
  // symmetry a spiral-arc-spiral has identical offsets on both tangents.
  // A negative residual is a missing length of lane, never a second turn.
  function directFit(U,V,x,y,side,eased,ratio){
    const sweep=side*((side*wrap(V-U)+TAU)%TAU),arc=abs(sweep);
    if(arc<209*deg||arc>330*deg)return null;
    const maxRatio=min(1.25,arc-PI-.03,.82*(TAU-arc));
    const w=clamp(ratio,.1,maxRatio);
    const f=-unit(sweep,eased,true,w).span/(2*cos(sweep*.5));
    if(f<.01)return null;
    const det=sin(sweep);
    return {sweep,f,ratio:w,maxRatio,x:(x*sin(V)-y*cos(V))/det,y:(y*cos(U)-x*sin(U))/det};
  }
  Geo.simpleLoop=function(a,b,k,side,ratio=.39){
    if(abs(a.curv)>1e-9||abs(b.curv)>1e-9)return null;
    if(k===3&&(abs(a.curvRate)>1e-9||abs(b.curvRate)>1e-9))return null;
    return directFit(atan2(a.dir.y,a.dir.x),atan2(b.dir.y,b.dir.x),b.x-a.x,b.y-a.y,side,k===3,ratio);
  };
  function solve(g,r,side,ratio) {
    const direct=directFit(g.U1,g.V1,g.x,g.y,side,g.eased,ratio);
    if(direct){
      const u=direct.x+r*direct.f,v=direct.y+r*direct.f;
      if(min(u,v)>=-1e-7)return {sweep:direct.sweep,u:max(0,u),v:max(0,v),
        a:0,b:0,A:r,B:r,ratio:direct.ratio,simple:true};
    }
    const bearing=atan2(g.y,g.x),unitLen=max(g.D,2*r),net=side*wrap(g.V1-g.U1);
    const natural=net<0?net+TAU:net;
    let best=Infinity,result;
    function consider(start,arc) {
      if(arc<209*deg || arc>330*deg) return;
      const sweep=side*arc,end=start+sweep;
      const a=wrap(start-g.U1),b=wrap(g.V1-end);
      const aa=abs(a),bb=abs(b);
      if(max(aa,bb)>165*deg) return;
      const mid=unit(sweep,g.eased,true),first=unit(a,g.eased,false),last=unit(b,g.eased,false);
      const x=g.x-mid.span*r*cos(start+sweep/2),y=g.y-mid.span*r*sin(start+sweep/2);
      const ax=first.span*cos(start-a/2),ay=first.span*sin(start-a/2);
      const bx=last.span*cos(end+b/2),by=last.span*sin(end+b/2);
      const det=sin(sweep),sx=cos(start),sy=sin(start),ex=cos(end),ey=sin(end);
      // Solve for the remaining tangent lengths. The loop itself is rigid.
      const u0=(x*ey-y*ex)/det,v0=(sx*y-sy*x)/det;
      const ua=(ax*ey-ay*ex)/det,va=(sx*ay-sy*ax)/det;
      const ub=(bx*ey-by*ex)/det,vb=(sx*by-sy*bx)/det;
      const base=min(max(14,.34*g.D),hypot(min(g.D*.17,44),r*.71));
      const ra=base*max(1,sqrtRatio(aa)),rb=base*max(1,sqrtRatio(bb));
      // For acute contacts prefer the counter-turn before the loop. This
      // avoids swapping the loop across the chord as its radius changes.
      const reversal=net>0 && net<120*deg && a*side> -90*deg;
      const baseCost=(reversal?3:0)+.43*(aa+bb)+.14*((aa>.001)+(bb>.001))+
        1.38*abs(arc-293*deg)+.27*max(0,max(aa,bb)-1.9);

      const du=ua*ra+ub*rb,dv=va*ra+vb*rb;
      const lo=max(.35,du<0?u0/du:0,dv<0?v0/dv:0);
      const hi=min(2.7,du>0?u0/du:3,dv>0?v0/dv:3);
      if(lo>hi) return;
      // Intersect the two admissible radius intervals before clamping.
      // This permits a continuous transition when a straight vanishes.
      {
        const factor=clamp(1,lo,hi);
        const A=ra*factor,B=rb*factor;
        const u=u0-ua*A-ub*B,v=v0-va*A-vb*B;
        if(u<-.0000001 || v<-.0000001) return;
        const l1=first.length*A+u,l2=last.length*B+v;
        const length=l1+l2+mid.length*r;
        // Wider loops benefit from balanced approaches. Penalise tiny
        // corrective turns and abrupt steering near either fixed endpoint.
        const score=baseCost+length/unitLen+.61*abs(l1-l2)/unitLen+
          abs(1-factor)*(factor<1?2.5:.80)+.32*max(0,r/max(base*factor,9)-1.3);
        if(score<best) {
          best=score;
          result={sweep,start,a,b,A,B,u:max(u,0),v:max(v,0)};
        }
      }
    }
    function sqrtRatio(t){return Math.sqrt(.85/max(t,.01));}
    const sweeps=[215,225,235,245,255,265,275,285,293,305,315,325].map(d=>d*deg);
    if(natural>=209*deg&&natural<=330*deg) sweeps.push(natural);
    for(const t of sweeps) {
      consider(g.U1,t);
      consider(g.V1-side*t,t);
      // Aim the two approach tangents along the chord, then scan both
      // flanks to accommodate contact directions facing away from the loop.
      const center=bearing+side*(TAU-t)/2;
      for(let i=-18;i<=18;i++) consider(center+i*9*deg,t);
    }
    for(const d of [4,2,1,.5,.25]) {
      if(!result) break;
      const {start,sweep}=result;
      for(const i of [-1,0,1]) {
        const t=abs(sweep)+d*deg*i;
        consider(g.U1,t);
        consider(g.V1-side*t,t);
        for(const j of [-1,0,1]) consider(start+j*d*deg,t);
      }
    }
    return result;
  }

  // Find crossings on the finished centreline for the grade-clearance
  // indicator. Skip disjoint runs by bounding box before testing segments.
  function crossing(path) {
    const d=[0],runs=[];
    for(let i=1;i<path.length;i++) {
      const a=path[i-1],b=path[i];
      if((i-1)%16===0)runs.push({i,x0:a.x,x1:a.x,y0:a.y,y1:a.y});
      const s=runs[runs.length-1];
      s.j=i;s.x0=min(s.x0,b.x);s.x1=max(s.x1,b.x);s.y0=min(s.y0,b.y);s.y1=max(s.y1,b.y);
      d.push(d[i-1]+hypot(b.x-a.x,b.y-a.y));
    }
    for(let k=0;k<runs.length;k++) for(let l=k+1;l<runs.length;l++) {
      const P=runs[k],Q=runs[l];
      if(P.x0>Q.x1||Q.x0>P.x1||P.y0>Q.y1||Q.y0>P.y1)continue;
      for(let i=P.i;i<=P.j;i++) for(let j=max(i+2,Q.i);j<=Q.j;j++) {
        const a=path[i-1],b=path[i],c=path[j-1],e=path[j];
        const dx=b.x-a.x,dy=b.y-a.y,rx=c.x-a.x,ry=c.y-a.y,ux=e.x-c.x,uy=e.y-c.y;
        const det=dx*uy-dy*ux;
        if(abs(det)<1e-10) continue;
        const s=(rx*uy-ry*ux)/det,t=(rx*dy-ry*dx)/det;
        if(s>=0&&s<=1&&t>=0&&t<=1)
          return {x:a.x+s*dx,y:a.y+s*dy,from:d[i-1]+s*(d[i]-d[i-1]),to:d[j-1]+t*(d[j]-d[j-1])};
      }
    }
  }

  const cache=new Map();
  globalThis.Geo.directedLoop=function directedLoop(a,b,r,k=2,side=1,ratio=.39) {
    const chord=atan2(b.y-a.y,b.x-a.x);
    const U=a.dir?atan2(a.dir.y,a.dir.x):chord,V=b.dir?atan2(b.dir.y,b.dir.x):chord;
    const D=hypot(b.y-a.y,b.x-a.x),eased=k===3;
    const ca=a.curv||0,cb=b.curv||0,fa=eased?a.curvRate||0:0,fb=eased?b.curvRate||0:0;
    r=max(1,abs(r)||1);
    const key=[a.x,a.y,b.x,b.y,U,V,ca,cb,fa,fb,side,eased,r,ratio].join(',');
    if(cache.has(key)) return cache.get(key);
    const lead=(q,z)=>abs(q)>1e-9||abs(z)>1e-10
      ? min(12,max(2,D*.09),.26/max(abs(q),1e-8),Math.sqrt(.5/max(abs(z),1e-8))) : 0;
    const la=lead(ca,fa),lb=lead(cb,fb);
    const p={x:a.x,y:a.y,t:U,length:0,eased,out:[{x:a.x,y:a.y}],dirs:[{x:cos(U),y:sin(U)}]};
    p.out.pieces=[];
    const q={x:b.x,y:b.y,t:V+PI,length:0,eased};
    section(p,la,ca,0,fa,0);
    // Reversing a path negates curvature but preserves d(curvature)/ds.
    section(q,lb,-cb,0,fb,0);
    const h=solve({U1:p.t,V1:q.t-PI,x:q.x-p.x,y:q.y-p.y,D,eased},r,side<0?-1:1,ratio);
    if(!h) {const fallback=Geo.spline([a,b],k,.8);fallback.spiral=false;return fallback}
    turn(p,h.a,h.A);
    section(p,h.u,0,0);
    turn(p,h.sweep,r,true,h.ratio);
    section(p,h.v,0,0);
    turn(p,h.b,h.B);
    section(p,lb,0,cb,0,fb);
    const path=p.out;
    path[path.length-1]={x:b.x,y:b.y};
    path.spiral=true;path.simple=!!h.simple;
    const cross=crossing(path);
    if(cross)path.crossing=cross;
    Geo.withTangents(path,p.dirs);
    if(cache.size>32) cache.clear();
    cache.set(key,path);
    return path;
  };
})();
