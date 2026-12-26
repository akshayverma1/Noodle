'use strict';
const {at,len,cut,offset,near}=Geo, W=4.1, verge=1.1, median=3.0;
const clamp=(n,l,h)=>Math.max(l,Math.min(h,n)), dist=(a,b)=>Math.hypot(a.x-b.x,a.y-b.y);
const shift=(p,v,u=0)=>({x:p.x-p.ty*v+p.tx*u,y:p.y+p.tx*v+p.ty*u});
const sideOf=(a,p)=>(p.y-a.y)*a.tx-(p.x-a.x)*a.ty;
const proj=(a,p)=>(p.x-a.x)*a.tx+(p.y-a.y)*a.ty;
const point=([x,y])=>({x,y});
const makeRoad=(id,ps,lanes=2,two=true,z=0)=>({id,type:'road',points:ps.map(point),lanes,two,k:0,z,grade:0});
const scenes=['Asterholm junction','Divided highway','Flyover','Loop ramp','Blank canvas','Curve study','Braided ramps','Loop study'];
const mainPts=[[-800,123],[-370,99],[-80,0],[155,-25],[375,-122],[780,-190]];
const crossPts=[[16,-460],[108,-157],[153,60],[244,211],[265,460]];
function scene(i=0){
 let a=makeRoad(1,mainPts,3,true),b=makeRoad(2,crossPts,2,true,-6);
 let s={geometryVersion:4,preset:i,tool:'split',sel:3,roads:[b,a],next:4};
 let pos=(r,x,y)=>{let p=drawPath(r.points,r.k);return near(p,{x,y}).d/len(p)};
 if(i===0)s.roads.push({id:3,type:'split',parent:1,t:pos(a,-147,20),side:1,run:148,gap:9,forward:108,out:89,grade:4,k:0,level:true});
 if(i===1){s.roads=[a,{id:3,type:'divide',parent:1,t:pos(a,-113,7),run:190,gap:58,grade:0,k:0,side:1}];s.tool='divide'}
 if(i===2||i===3){
   s.tool='connect';let loop=i===3;
   if(loop){a.points=[[-710,72],[-115,72],[520,72]].map(point);b.points=[[104,-500],[104,100],[104,440]].map(point)}
   else {a.points=[[-650,154],[-245,114],[-100,94]].map(point);b.points=[[111,-67],[238,-95],[509,-81]].map(point);b.z=0;
    s.roads.unshift(makeRoad(4,[[-95,-415],[-28,-100],[19,95],[126,360]],2,true));s.next=5}
   s.roads.push({id:3,type:'connect',a:1,b:2,ta:loop?pos(a,5,72):1,tb:loop?pos(b,104,-21):0,
     laneA:loop?2:1,laneB:loop?1:2,loopSide:-1,transition:26,comb:true,shape:loop?'loop':'curve',radius:53,bend:0,k:0,grade:loop?1:5,lanes:1});
 }
 if(i===4){s.roads=[];s.tool='draw';s.sel=null;s.next=1}
 if(i===5){
   s.roads=[makeRoad(1,[[-387,64],[-175,57],[-59,-27],[70,7],[180,-50],[356,-90]],2,false)];
   s.tool='move';s.sel=1;s.roads[0].comb=true;
 }
 if(i===6){
   const west=makeRoad(1,[[-540,104],[-245,84],[-135,81]],3,false);
   const east=makeRoad(2,[[139,-61],[243,-74],[520,-87]],3,false);
   const north=makeRoad(3,[[-145,-365],[-97,-141],[-73,-96]],2,false,-2);
   const south=makeRoad(4,[[139,85],[229,124],[445,198]],2,false,-2);
   const link=(id,a,b,laneA,laneB,grade)=>({id,type:'connect',a,b,ta:1,tb:0,laneA,laneB,shape:'curve',loopSide:-1,transition:26,k:0,lanes:1,radius:48,bend:0,grade,comb:id===5});
   s.roads=[west,east,north,south,link(6,3,4,1,2,-1),link(7,3,2,2,3,2),link(8,1,4,3,1,0),link(5,1,2,2,1,5)];
   s.tool='connect';s.sel=5;s.next=9;
 }
 if(i===7){
   const start=makeRoad(1,[[-480,-70],[-189,-70],[5,-70]],3,false);
   const finish=makeRoad(2,[[-34,-29],[-34,-215],[-34,-440]],2,false,8);
   s.roads=[start,finish,{id:3,type:'connect',a:1,b:2,ta:1,tb:0,laneA:2,laneB:1,
      loopSide:1,transition:26,comb:true,shape:'loop',radius:40,bend:0,k:0,grade:3,lanes:1}];
   s.tool='connect';s.sel=3
 }
 return s;
}
const half=r=>r.type==='road'&&r.two?r.lanes*W+2*verge+median/2:(r.lanes||1)*W/2+verge;
function getFrame(path,d,sign=1){
 let q=at(path,d),ex=d-clamp(d,0,len(path));
 return {...shift(q,0,ex),tx:q.tx*sign,ty:q.ty*sign};
}
// Reserve a constant grade on the approaches, then blend the two grades
// linearly through the central 16% so a crest has no vertical kink.
function crest(t){
 const w=.08,u=Math.abs(t-.5);
 return u>w?.5-u:.5-w/2-u*u/(2*w);
}
function sampleOffset(path,origin,sign,run,delta){
 const pts=[],dirs=[];let n=Math.max(4,Math.ceil(run/.8));
 for(let i=0;i<=n;i++){let d=run*i/n,q=getFrame(path,origin+d*sign);pts.push(shift(q,delta(d)));dirs.push({x:q.tx*sign,y:q.ty*sign})}
 return Geo.withTangents(pts,dirs);
}
function compute(roads){
 const all=new Map();
 for(let r of [...roads.filter(r=>r.type==='road'),...roads.filter(r=>r.type==='split'||r.type==='divide'),...roads.filter(r=>r.type==='connect')]){
  let g={r,hs:[]},path,z0=0,z1=0;
  if(r.type==='road'){
    path=drawPath(r.points,r.k);z0=r.z;
    g.drops=roads.filter(x=>x.type==='split'&&x.parent===r.id).map(x=>({D:len(path)*x.t,side:x.side,sign:r.two?x.side:1}));
    g.hs=r.points.map((p,i)=>({...p,kind:'node',i}));
  }else if(r.type==='split'||r.type==='divide'){
    let src=all.get(r.parent);if(!src)continue;
    let p=src.path,D=src.L*r.t,side=r.side,sign=src.r.two?side:1;
    let run=r.run,w=half(src.r)-verge-W/2;
    Object.assign(g,{src,D,sign,w});z0=src.z(D);
    if(r.type==='split'){
      // The first segment moves out of the mainline, the next follows its
      // exact offset and the last gradually changes heading.
      let lead=Math.min(run*.66,Math.max(66,Math.min(140,46+r.gap*4)));
      let parallel,tail;
      {
        const lane=side*(w+r.gap+verge*2);
        const start=offsetPose(p,D,side*w,sign);
        const inter=offsetPose(p,D+sign*lead,lane,sign);
        const depart=offsetPose(p,D+sign*run,lane,sign);
        const end=offsetPose(p,D+sign*(run+r.forward),lane+side*r.out,sign);
        const arc=side*sign*1.65*Math.atan2(r.out,r.forward);
        const {x,y}=end.dir;
        end.dir={x:x*Math.cos(arc)-y*Math.sin(arc),y:y*Math.cos(arc)+x*Math.sin(arc)};
        end.curv=0;end.curvRate=0;
        const taper=Geo.join(start,inter,r.k,0,.234);
        const along=sampleOffset(p,D+sign*lead,sign,run-lead,()=>lane);
        parallel=stitch([taper,along]);
        tail=Geo.join(depart,end,r.k,0,.29);
      }
      path=stitch([parallel,tail]);g.mark=len(parallel);g.lead=lead;
      g.hs=[{...path[0],kind:'start'},{...parallel.at(-1),kind:'run'},{...path.at(-1),kind:'end'}];
      g.gapPoint=at(path,g.mark*.69);
    }else{
      let total=Math.max(2,sign>0?src.L-D:D);
      {
       g.track=sg=>{
         const base=sg*((half(src.r)-median/2)/2+median/2),end=base+sg*r.gap*.5,m=Math.min(run,total);
         const a=offsetPose(p,D,base,sign),b=offsetPose(p,D+sign*m,end,sign);
         const lead=Geo.join(a,b,r.k,0,.24);
         return m>=total?lead:stitch([lead,sampleOffset(p,D+sign*m,sign,total-m,()=>end)])
       }
      }
      g.left=g.track(-1);g.right=g.track(1);path=g.right;
      src.fork=g;
      g.mid=sampleOffset(p,D,sign,total,()=>0);
      g.mark=near(path,at(g.mid,run)).d;
      g.hs=[{...at(g.mid,0),kind:'start'},{...at(g.mid,run),kind:'run'},
        {...at(g.right,g.mark),kind:'gap',sg:1},{...at(g.left,g.mark),kind:'gap',sg:-1}];
    }
  }else if(r.type==='connect'){
    if(!all.has(r.a)||!all.has(r.b))continue;
    const from=attach(all.get(r.a),r.ta,r.trackA,r.laneA,r.da);
    const to=attach(all.get(r.b),r.tb,r.trackB,r.laneB,r.db);
    const layout=r.shape==='loop'?resolveLoop(from,to,r):null;
    const A=layout?.A||from,B=layout?.B||to,a=A.g,b=B.g;
    z0=a.z(A.d);z1=b.z(B.d);
    path=fitBetween(A,B,layout?{...r,radius:layout.radius}:r);
    if(layout){
      g.layout=layout;
      // Only trim a free, singly connected terminal in the preview.
      // Underlying road nodes and the saved contact stations stay intact.
      const terminal=m=>!m.g.r.two&&m.g.r.type==='road'&&
        !roads.some(q=>q!==r&&[q.parent,q.a,q.b].includes(m.g.r.id));
      if(layout.shiftA>1e-6&&from.t>.999999&&terminal(from))a.endTrim=A.d;
      if(layout.shiftB>1e-6&&to.t<.000001&&terminal(to))b.startTrim=B.d;
    }
    let l=dist(A,B)||1,q={x:(A.x+B.x)/2,y:(A.y+B.y)/2,tx:(B.x-A.x)/l,ty:(B.y-A.y)/l};
    Object.assign(g,{a,b,q,A,B});
    g.hs=[{x:A.x,y:A.y,kind:'a'},{x:B.x,y:B.y,kind:'b'}];
    let mid=path.grip||at(path,len(path)/2);
    if(r.shape==='curve'){
      const normal=r.bend?Geo.join(A,B,r.k,0,(r.transition??26)*.01):path;
      g.steer=at(normal,len(normal)*.5);g.hs.push({...mid,kind:'bend'})
    }
    if(r.shape==='loop')g.hs.push({...loopGrip(path),kind:'radius'});
  }else continue;
  let L=Math.max(.0001,len(path)),connect=r.type==='connect';
  g.path=path;g.L=L;g.z0=z0;g.z1=connect?z1:z0+L*r.grade/100;
  g.z=d=>connect?z0+(z1-z0)*d/L+(L*r.grade/100-(z1-z0))*crest(d/L):z0+d*r.grade/100;
  g.handleD=connect?L*.5:L;g.handleZ=g.z(g.handleD);
  g.gradeAt=z=>100*(connect?((z-(z0+z1)*.5)/crest(.5)+z1-z0)/L:(z-z0)/L);
  if(r.type==='split'&&r.level){
    const run=g.mark, blend=Math.min(run*.12,18,(L-run)*.65);
    // Smoothly flatten the ramp over the end of the parallel leg.
    const climb=d=>d<=run-blend?d:d>=run+blend?run:run-(run+blend-d)**2/(4*blend);
    g.z=d=>z0+climb(d)*r.grade/100;
    g.z1=g.z(L);g.handleD=run+blend;g.handleZ=g.z1;
    g.gradeAt=z=>(z-z0)*100/run;
  }
  all.set(r.id,g);
 }
 return all;
}
function dependents(roads,id){
 let gone=new Set([id]);
 for(const r of roads)if([r.parent,r.a,r.b].some(k=>gone.has(k)))gone.add(r.id);
 return gone;
}

function branch(g,track){
 if(!g||g.r.type!=='divide')return g;
 let path=track===-1?g.left:g.right;
 return {...g,path,L:len(path),track:track||1};
}
