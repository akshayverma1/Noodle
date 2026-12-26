// A signed number identifies the lane relative to a road's original
// direction. Positive and negative lanes are on opposite carriageways.
// Within each carriageway count from the driver's left to right.
function removedLanes(g,d,dir){
 const n=g.r.lanes, both=g.r.two;
 const drops=(g.drops||[]).filter(x=>(d-x.D)*x.sign>.001&&(!both||x.sign===dir));
 return drops.sort((a,b)=>a.D-b.D).slice(0,n-1).map(x=>both||x.side>0?n:1);
}
function lanesAt(g,d){
 const r=g.r,base=r.type==='road',div=r.type==='divide';
 const n=div?g.src.r.lanes:(r.lanes||1),both=base&&r.two;
 const lanes=[];
 for(const dir of both?[1,-1]:[div?g.track*g.sign:1]){
   for(let i=1;i<=n;i++){
     let gap=(i-(n+1)/2)*W;
     if(both)gap=median/2+verge+(i-.5)*W;
     if(base&&removedLanes(g,d,dir).includes(i))continue;
     lanes.push({id:i*dir,dir,i,offset:dir*gap})
   }
 }
 return lanes
}
function laneFrame(g,d,id,mouse){
 d=clamp(d,0,g.L);
 const q=at(g.path,d),choices=lanesAt(g,d);
 const y=mouse?sideOf(q,mouse):0;
 const score=a=>mouse?Math.abs(a.offset-y):Math.abs(a.id-id)+(a.dir===Math.sign(id)?0:100);
 const spec=choices.reduce((a,b)=>score(b)<score(a)?b:a);
 return {...offsetPose(g.path,d,spec.offset,spec.dir),...spec,g,d,t:d/g.L,choices}
}
function offsetPose(path,d,offset,dir=1){
 let p=getFrame(path,d),v=Geo.curvature(path,d);
 const factor=Math.max(.2,1-offset*v),c=dir*v/factor;
 const curvRate=d<0||d>len(path)?0:Geo.rate(path,d)/(factor**3);
 return {...shift(p,offset),tx:p.tx,ty:p.ty,curv:d<0||d>len(path)?0:clamp(c,-.15,.15),curvRate,dir:{x:dir*p.tx,y:dir*p.ty}}
}
function anchor(g,d,id,mouse){
 const v=laneFrame(g,d,id,mouse);
 v.direction=v.dir;v.dir={x:v.tx*v.direction,y:v.ty*v.direction};
 return v
}
function attach(g,frac,track,id,legacyDir){
 const base=branch(g,track);let d=base.L*frac;
 if(g.fork&&(d-g.fork.D)*g.fork.sign>0){
   const alternative=branch(g.fork,Math.sign(id||legacyDir||1));
   const p=at(g.path,d);
   return anchor(alternative,near(alternative.path,p).d,id||legacyDir||1);
 }
 return anchor(base,d,id||legacyDir||1)
}
function laneTitle(m){
 const a=Math.atan2(m.dir.y,m.dir.x);
 return 'Lane '+m.i+' · '+['E','SE','S','SW','W','NW','N','NE'][(Math.round(a/(Math.PI/4))+8)%8]
}
// Find how far a contact can move along a continuous straight lane, without
// passing a fork, a split or a change of curvature. Derive it afresh for each
// frame so dragging back restores the original stations exactly.
function runway(m,sign){
 const g=m.g,dir=sign*m.direction;
 if(g.r.type!=='road'||!g.path.pieces?.length)return 0;
 let limit=dir>0?g.L:0;
 for(const p of g.path.pieces){
   if(Math.abs(p.start)+Math.abs(p.end)<1e-9)continue;
   const a=Geo.stationAt(g.path,p.first),b=Geo.stationAt(g.path,p.first+p.count);
   if(dir>0&&b>m.d+1e-7)limit=Math.min(limit,a);
   if(dir<0&&a<m.d-1e-7)limit=Math.max(limit,b);
 }
 for(const x of [...g.drops,g.fork].filter(Boolean)){
    if((x.D-m.d)*dir>=-1e-7)limit=dir>0?Math.min(limit,x.D):Math.max(limit,x.D)
 }
 return Math.max(0,dir*(limit-m.d)-.01)
}
function resolveLoop(from,to,r){
 const k=r.k===3?3:2,side=r.loopSide||-1,ratio=r.spiralRatio??.39;
 const fit=Geo.simpleLoop(from,to,k,side,ratio);
 const base={from,to,A:from,B:to,radius:r.radius,minRadius:15,shiftA:0,shiftB:0};
 if(!fit||from.g.r.id===to.g.r.id)return base;
 const {x,y,f}=fit;
 const minR=(u,v)=>Math.max(15,Math.ceil(Math.max(-x-u,-y-v)/f-1e-8));
 const sa=runway(from,-1),sb=runway(to,1),fixed=minR(0,0),free=minR(sa,sb);
 if(free>150)return base;
 const locked=!!r.fixedEnds;
 if(locked&&fixed>150)return {...base,unavailable:true};
 const minRadius=locked?fixed:free,radius=Math.max(minRadius,r.radius);
 const shiftA=Math.max(0,-x-f*radius),shiftB=Math.max(0,-y-f*radius);
 const A=shiftA>1e-7?anchor(from.g,from.d-shiftA*from.direction,from.id):from;
 const B=shiftB>1e-7?anchor(to.g,to.d+shiftB*to.direction,to.id):to;
 if(A.id!==from.id||B.id!==to.id)return base;
 const required=Math.max(-x-(locked?0:sa),-y-(locked?0:sb));
 return {from,to,A,B,shiftA,shiftB,radius,minRadius,fixed,free,fit,required,k,side};
}
function fitBetween(a,b,r){
 if(r.shape==='straight')return [a,b];
 if(r.shape==='loop')return Geo.directedLoop(a,b,r.radius,r.k===3?3:2,r.loopSide||-1,r.spiralRatio??.39);
 return Geo.join(a,b,r.k,r.bend||0,(r.transition??26)*.01)
}
function drawPath(points,k,step=1.2){
 if(points.length<2)return points.map(p=>({x:p.x,y:p.y}));
 return Geo.through(points,step,k===3)
}
function loopGrip(p){
 const c=p.circle;
 if(!c)return at(p,len(p)*.5);
 const a=Geo.stationAt(p,c.first),b=Geo.stationAt(p,c.first+c.count);
 return at(p,(a+b)/2)
}
function stitch(paths){
 return Geo.combine(paths);
}
