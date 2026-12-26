// G2 and G3 lane fitting in chord coordinates with total length normalised
// to one. Curvature is linear on clothoids, cubic on eased transitions.
// Integrated heading gives an exact constraint on the two interior knots.
(() => {
 'use strict';
 const pi=Math.PI,angle=(x)=>Math.atan2(Math.sin(x),Math.cos(x));
 // Eight-point Gauss-Legendre on the unit interval.
 const u=[.0198550717512319,.101666761293187,.237233795041836,.408282678752175,.591717321247825,.762766204958164,.898333238706813,.980144928248768];
 const w=[.0506142681451881,.111190517226687,.156853322938944,.181341891689181,.181341891689181,.156853322938944,.111190517226687,.0506142681451881];
 // Integral of linear or cubic Hermite curvature over [0,t] in one piece.
 function turnAt(t,c,e,h,eased,m=0,n=0){
   if(!eased)return h*t*(c+.5*t*(e-c));
   return h*t*(c+(e-c)*t*t*(1-.5*t)+h*t*(m*(.5+t*(-2/3+t*.25))+n*t*(-1/3+t*.25)));
 }
 function integrate(start,from,to,h,eased,m,n,lo=0,hi=1){
   let x=0,y=0;
   const N=lo===0&&hi===1&&eased?3:1,du=(hi-lo)/N;
   for(let j=0;j<N;j++)for(let i=0;i<u.length;i++){
     let t=lo+(j+u[i])*du,a=start+turnAt(t,from,to,h,eased,m,n);
     x+=w[i]*Math.cos(a);y+=w[i]*Math.sin(a);
   }
   return [x*h*du,y*h*du];
 }
 function solve(d,a,turn,ka,kb,f,eased,ra,rb){
   const spans=[f,1-2*f,f];
   function evalEnd(logL,p){
     const L=Math.exp(logL),k0=ka*L,k3=kb*L;
     const rates=eased?[ra*L*L,0,0,rb*L*L]:[0,0,0,0];
     const v=(turn-.5*f*(k0+k3)-f*f*(rates[0]-rates[3])/12)/(1-f);
     const k=[k0,v+p,v-p,k3];
     let theta=a,x=0,y=0;
     for(let i=0;i<3;i++){
       const h=spans[i],z=integrate(theta,k[i],k[i+1],h,eased,rates[i],rates[i+1]);
       x+=z[0];y+=z[1];theta+=turnAt(1,k[i],k[i+1],h,eased,rates[i],rates[i+1]);
     }
     x=x*L/d-1;y=y*L/d;
     return {k,L,x,y,cost:x*x+y*y,spans,rates,eased};
   }
   let l=Math.log(d*(1+Math.min(1.5,turn*turn/22+(a+.5*turn)**2*.13)));
   // First-order estimate of the required average heading in the chord frame.
   function mean(p){
     let sol=evalEnd(l,p),a0=a,int=0;
     for(let i=0;i<3;i++){
       let h=spans[i],c=sol.k[i],e=sol.k[i+1];
       const m=sol.rates[i],n=sol.rates[i+1];
       int+=a0*h+h*h*(eased?(.35*c+.15*e+h*(m/20-n/30)):(2*c+e)/6);
       a0+=turnAt(1,c,e,h,eased,m,n);
     }return int;
   }
   let baseline=mean(0),p=-baseline/(mean(1)-baseline),v=evalEnd(l,p);
   for(let i=0;i<14&&v.cost>2e-20;i++){
     const e=1e-5,U=evalEnd(l+e,p),V=evalEnd(l,p+e);
     const a=(U.x-v.x)/e,b=(V.x-v.x)/e,c=(U.y-v.y)/e,d1=(V.y-v.y)/e,det=a*d1-b*c;
     if(!Number.isFinite(det)||Math.abs(det)<1e-11)return null;
     const dl=(b*v.y-d1*v.x)/det,dp=(c*v.x-a*v.y)/det;
     let ok=false;
     for(let h=1;h>.001;h*=.5){
       let l1=l+dl*h,p1=p+dp*h;
       if(l1>Math.log(d*5)||l1<Math.log(d*.68)||Math.abs(p1)>50)continue;
       let next=evalEnd(l1,p1);
       if(next.cost<v.cost){l=l1;p=p1;v=next;ok=true;break}
     }
     if(!ok)break;
   }
   if(!Number.isFinite(v.cost)||v.cost>1e-14||v.L>4.7*d)return null;
   v.theta=a;v.energy=0;
   for(let i=0;i<3;i++){
     let [s,t]=[v.k[i],v.k[i+1]];
     v.energy+=spans[i]*(s*s+s*t+t*t)/3;
   }
   v.score=v.energy*d/v.L+3*(v.L/d-1);
   return v;
 }
 function emit(A,B,sol,heading){
   const {L,k,spans,rates,eased}=sol,path=[{x:A.x,y:A.y}],pieces=[],dirs=[A.dir];
   let x=A.x,y=A.y,theta=sol.theta+heading;
   for(let i=0;i<3;i++){
     let start=k[i]/L,end=k[i+1]/L,s=spans[i]*L;
     const count=Math.max(6,Math.ceil(s/.83),Math.ceil(Math.max(Math.abs(start),Math.abs(end))*s/.018));
     const rate0=rates[i]/(L*L),rate1=rates[i+1]/(L*L),origin=theta;
     pieces.push({start,end,length:s,first:path.length-1,count,eased,rate0,rate1});
     for(let j=0;j<count;j++){
       const [dx,dy]=integrate(origin,start,end,s,eased,rate0,rate1,j/count,(j+1)/count);
       x+=dx;y+=dy;theta=origin+turnAt((j+1)/count,start,end,s,eased,rate0,rate1);
       path.push({x,y});dirs.push({x:Math.cos(theta),y:Math.sin(theta)});
     }
   }
   if(Math.hypot(x-B.x,y-B.y)>.001)return null;
   path[path.length-1]={x:B.x,y:B.y};path.spiral=true;path.pieces=pieces;Geo.withTangents(path,dirs);
   return path;
 }
 function fit(A,B,f=.26,eased=false){
   let x=B.x-A.x,y=B.y-A.y,d=Math.hypot(x,y);
   if(d<.1)return null;
   let h=Math.atan2(y,x),a=angle(Math.atan2(A.dir.y,A.dir.x)-h),b=angle(Math.atan2(B.dir.y,B.dir.x)-h);
   let candidates=[b-a];
   if(Math.abs(b-a)>pi-.18)candidates.push(angle(b-a));
   let best=null;
   for(let turn of candidates){
     for(let v of [f,.18,.35,.43,.10]){
       let q=solve(d,a,turn,A.curv||0,B.curv||0,v,eased,A.curvRate||0,B.curvRate||0);
       if(q&&(!best||q.score<best.score))best=q;
       if(q)break;
     }
   }
   return best?emit(A,B,best,h):null;
 }
 // Curvature of a constant offset, using the tangent field of the centre line.
 function curvature(path,d){
   const exact=Geo.localCurvature(path,d);if(exact!=null)return exact;
   const L=Geo.len(path);
   if(L<.001)return 0;
   const radius=Math.min(1.9,L/5),center=Math.max(radius,Math.min(L-radius,d));
   const a=Geo.at(path,center-radius),b=Geo.at(path,center+radius);
   return Math.atan2(a.tx*b.ty-a.ty*b.tx,a.tx*b.tx+a.ty*b.ty)/(2*radius);
 }
 function rate(path,d,side=0) {
   const exact=Geo.localCurvature(path,d,true,side);if(exact!=null)return exact;
   const a=Math.max(0,d-1.5),b=Math.min(d+1.5,Geo.len(path));
   return b-a>.01?(curvature(path,b)-curvature(path,a))/(b-a):0;
 }
 function join(A,B,k=0,bend=0,f=.26){
   const eased=k===3,base=fit(A,B,f,eased);
   if(base&&(Math.abs(bend)<.01||Geo.len(base)<1))return base;
   if(!base&&eased){
     const fallback=join(A,B,0,bend,f);fallback.easeFallback=true;return fallback;
   }
   const guide=base||Geo.spline([A,B],2,.9);
   if(!base)guide.spiral=false;
   if(Math.abs(bend)<.01||Geo.len(guide)<1)return guide;
   const l=Geo.len(guide),m=Geo.at(guide,l*.5);
   const mid={x:m.x-m.ty*bend,y:m.y+m.tx*bend,dir:{x:m.tx,y:m.ty},
     curv:curvature(guide,l*.5)-15*bend/(l*l+bend*bend*6),curvRate:rate(guide,l*.5)};
   const a=fit(A,mid,f,eased),b=fit(mid,B,f,eased);
   if(a&&b){const path=Geo.combine([a,b]);path.grip=mid;return path}
   if(eased){const fallback=join(A,B,0,bend,f);fallback.easeFallback=true;return fallback}
   const path=Geo.spline([A,mid,B],2,.9);path.grip=mid;path.spiral=false;
   return path;
 }
 Geo.eulerFit=fit;Geo.join=join;Geo.curvature=curvature;Geo.rate=rate;
})();
