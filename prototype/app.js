'use strict';
const $=id=>document.getElementById(id),icons={
 undo:'M9 5 3 11l6 6M3 11h11a6 6 0 0 1 6 6v2',redo:'m15 5 6 6-6 6m6-6H10a6 6 0 0 0-6 6v2',
 help:'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0M9 9a3 3 0 1 1 5 2.25c-1.5 1-2 1.25-2 2.65M12 17h.01',
 download:'M12 3v11m-4-4 4 4 4-4M4 15v5h16v-5',chevron:'m6 9 6 6 6-6',
 grid:'M8 3v18M16 3v18M3 8h18M3 16h18',fit:'M4 9V4h5m6 0h5v5m0 6v5h-5m-6 0H4v-5',
 minus:'M5 12h14',plus:'M5 12h14M12 5v14',close:'M5 5l14 14M5 19 19 5',
 move:'M5 3 20 13l-7 1-4 6Z',draw:'m4 16 12-12a2 2 0 0 1 3 0l1 1a2 2 0 0 1 0 3L8 20l-5 1ZM14 6l4 4',
 split:'M6 21V3M6 15C6 9 17 11 17 4V3M3 6l3-3 3 3m5 0 3-3 3 3',
 divide:'M10 21v-5c0-4-5-4-5-9V3M14 21v-5c0-4 5-4 5-9V3M2 6l3-3 3 3M16 6l3-3 3 3',
 connect:'M3 16h5v5H3ZM16 3h5v5h-5ZM6 16C6 10 10 6 16 6',
 slope:'M3 4v16h18M6 15l5-5 3 2 6-7',delete:'M3 6h18M6 6l1 15h10l1-15M9 6V3h6v3M10 10v7m4-7v7',
 reverse:'M4 8h16M8 4 4 8l4 4m8 0 4 4-4 4m4-4H4',tick:'m5 12 4 4L19 6',
};
const icon=k=>'<i><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="'+icons[k]+'"/></svg></i>';
document.querySelectorAll('[data-i]').forEach(el=>el.outerHTML=icon(el.dataset.i));
const map=$('map'),ctx=map.getContext('2d'),chart=$('chart'),cc=chart.getContext('2d'),bg=document.createElement('canvas');
const defs={move:['Move','V'],draw:['Draw','D'],split:['Split lane','S'],divide:['Divide','B'],connect:['Connect','C']};
let state=scene(7),data,sel,armed=false,first=null,draft=[],drag=null,hover=null,cursor=null,station=null,space=false,grid=false,dirty=true;
let undoStack=[],redoStack=[],vw=0,vh=0,cw=0,ch=0,dpr=1,scale=1,cx=0,cy=0,zoom=1,frame=0,graph=null;
let drawing={lanes:2,two:true,grade:0,z:0,k:0};
const orange='#ef6227',ink='#23322f',dim='#68766f',font='-apple-system,BlinkMacSystemFont,"Segoe UI",Arial,sans-serif',mono='SFMono-Regular,Consolas,monospace';
const rnd=(a,n=1)=>Number(a.toFixed(n)),fmt=(a,n=1)=>rnd(a,n).toFixed(n),signed=(a,n=1)=>(rnd(a,n)>0?'+':'')+fmt(a,n);
const xy=(p)=>({x:(p.x-cx)*scale+vw/2,y:(p.y-cy)*scale+vh/2}),world=(p)=>({x:(p.x-vw/2)/scale+cx,y:(p.y-vh/2)/scale+cy});
function pointerAt(e,target=map){let b=target.getBoundingClientRect();return {x:e.clientX-b.left,y:e.clientY-b.top}}
function toast(t){$('toast').textContent=t;$('toast').hidden=false;clearTimeout(toast.t);toast.t=setTimeout(()=>$('toast').hidden=true,2250)}
function req(){if(!frame)frame=requestAnimationFrame(()=>{frame=0;paint();profile()})}
function setSize(){
 dpr=Math.min(window.devicePixelRatio||1,2.5);vw=map.clientWidth;vh=map.clientHeight;cw=chart.clientWidth;ch=chart.clientHeight;
 for(const c of [map,bg,chart]){c.width=Math.round((c===chart?cw:vw)*dpr);c.height=Math.round((c===chart?ch:vh)*dpr)}
 view();
}
function baseScale(){return Math.min(vw/550,vh/312)}
function view(){
 scale=Math.max(.06,baseScale()*zoom);dirty=true;
 $('zoom').textContent=Math.round(zoom*100)+'%';
 const n=[1,2,5,10,20,25,50,100,200,500,1000].filter(n=>n*scale<Math.min(117,vw*.24)).pop()||1;
 $('scale').textContent=n+' m';$('scale').style.width=n*scale+'px';req();
}
function fit(){zoom=1;cx=0;cy=0;if(sel?.r.type==='connect'&&sel.r.shape==='loop'){frameLink(true);return}if(state.preset===6){cy=-4;zoom=.93}
 if(state.preset===4&&state.roads.length){let ps=state.roads.flatMap(r=>r.points||[]),xs=ps.map(p=>p.x),ys=ps.map(p=>p.y),a=Math.min(...xs),b=Math.max(...xs),c=Math.min(...ys),d=Math.max(...ys);cx=(a+b)/2;cy=(c+d)/2;zoom=clamp(Math.min(vw/(b-a+115),vh/(d-c+125))/baseScale(),.35,4)}view()}
function zoomAt(f,p={x:vw/2,y:vh/2}){let v=world(p);zoom=clamp(zoom*f,.22,7);view();let w=world(p);cx+=v.x-w.x;cy+=v.y-w.y}
function resetContext(c){c.setTransform(dpr,0,0,dpr,0,0)}
function transform(c){resetContext(c);c.translate(vw/2,vh/2);c.scale(scale,scale);c.translate(-cx,-cy)}
function backdrop(){
 if(!dirty)return;let c=bg.getContext('2d');transform(c);
 let a=world({x:0,y:0}),b=world({x:vw,y:vh});
 c.save();c.fillStyle='#e4ebdf';c.fillRect(a.x,a.y,b.x-a.x,b.y-a.y);
 drawTerrain(c,{x0:a.x,y0:a.y,x1:b.x,y1:b.y},scale);
 c.restore();
 if(grid){
  const step=scale>1.2?10:50;c.beginPath();
  for(let x=Math.floor(a.x/step)*step;x<=b.x;x+=step){c.moveTo(x,a.y);c.lineTo(x,b.y)}
  for(let y=Math.floor(a.y/step)*step;y<=b.y;y+=step){c.moveTo(a.x,y);c.lineTo(b.x,y)}
  c.strokeStyle='#45695330';c.lineWidth=.8/scale;c.stroke()
 }dirty=false;
}
function line(c,ps,color,width,dash=[],cap='butt'){
 if(ps.length<2)return;
 c.beginPath();ps.forEach((p,i)=>i?c.lineTo(p.x,p.y):c.moveTo(p.x,p.y));
 c.lineWidth=width;c.strokeStyle=color;c.lineCap=cap;c.lineJoin='round';c.setLineDash(dash);c.stroke();c.setLineDash([]);
}
function dot(c,p,r,color,edge,w=1){c.beginPath();c.arc(p.x,p.y,r,0,Math.PI*2);c.fillStyle=color;c.fill();if(edge){c.lineWidth=w;c.strokeStyle=edge;c.stroke()}}
function arrow(p,s,active){
 ctx.save();ctx.translate(p.x,p.y);ctx.rotate(Math.atan2(p.ty*s,p.tx*s));ctx.beginPath();
 ctx.moveTo(-3.7,-.36);ctx.lineTo(.55,-.36);ctx.lineTo(.25,-1.18);ctx.lineTo(3.5,0);ctx.lineTo(.25,1.18);ctx.lineTo(.55,.36);ctx.lineTo(-3.7,.36);ctx.fillStyle=active?'#fff':'#f2f4eff2';ctx.fill();ctx.restore()
}
function pavement(path,lanes,active,dir=1,shadow=1,offsetBy=0,inside=0){
 if(path.length<2)return;
 let center=offsetBy?offset(path,offsetBy):path,w=lanes*W+2*verge,edge=active?orange:'#424b4d',asphalt=active?'#df5920':'#50595b';
 if(active)line(ctx,center,'#fa672034',w+8/scale);
 if(shadow){ctx.save();ctx.translate(.8,Math.max(1.45,shadow));line(ctx,center,'#20363136',w+1.25);ctx.restore()}
 line(ctx,center,active?'#fff8ee':'#344141',w+.8);line(ctx,center,edge,w+.25);line(ctx,center,asphalt,w-1.15);
 for(let i=0;i<=lanes;i++){
   let x=(i-lanes/2)*W,side=i===0||i===lanes;
   line(ctx,offset(center,x),side?(inside*(i-lanes/2)<0?'#f1cd83':active?'#fff4cf':'#fbfaf3'):'#ffffffd8',Math.max(.19,(side?1.05:.95)/scale),side?[]:[3.4,5.1]);
 }
 let l=len(center),s=clamp(134/scale,52,110);
 for(let t=Math.min(34,l*.4);t<l-6;t+=s){
  let p=at(center,t);if(Math.abs(p.x-cx)*scale>vw*.5+60||Math.abs(p.y-cy)*scale>vh*.5+60)continue;
  for(let j=0;j<lanes;j++)arrow(shift(p,(j-(lanes-1)*.5)*W),dir,active)
 }
}
function renderRoad(g){
 let {path,r,L}=g,active=sel===g;
 if(r.type==='road'){
  let kids=[...data.values()].filter(d=>d.src===g),split=kids.find(d=>d.r.type==='divide');
  let left=split&&split.sign<0?split.D:g.startTrim??0,right=split&&split.sign>0?split.D:g.endTrim??L;
  if(active){left=split&&split.sign<0?split.D:0;right=split&&split.sign>0?split.D:L}
  let main=cut(path,left,right),w=r.lanes*W+verge*2;
  if(r.two)line(ctx,main,'#77817b',2*half(r));
  for(let side of r.two?[-1,1]:[1]){
   const center=r.two?side*(median/2+w/2):0;
   const cuts=[left,...g.drops.filter(h=>!r.two||h.side===side).map(h=>h.D).filter(d=>d>left&&d<right),right].sort((a,b)=>a-b);
   for(let i=1;i<cuts.length;i++){
     const a=cuts[i-1],b=cuts[i],drop=removedLanes(g,(a+b)/2,side);
     const shiftBy=drop.reduce((sum,k)=>sum+(k===1?1:-1)*W/2,0);
     pavement(cuts.length===2?main:cut(path,a,b),r.lanes-drop.length,active,side,r.z<0?0:1.6,center+shiftBy,r.two?side:0);
   }
  }
 }else if(r.type==='divide'){
   for(let sg of [-1,1])pavement(sg>0?g.right:g.left,g.src.r.lanes,active,sg*g.sign,2,0,sg);
 }else pavement(path,r.lanes||1,active,1,clamp((g.handleZ-g.z0)*.42+1.5,.6,8))
}
function tag(p,text,kind='dark'){
 ctx.save();ctx.font='550 12px '+font;let w=ctx.measureText(text).width+19,h=26;
 let x=p.x-w/2,y=p.y-h/2;
 if(x<2||x+w>vw-3||y<3||y+h>vh-3){ctx.restore();return}
 ctx.shadowColor='#283e3230';ctx.shadowBlur=6*dpr;ctx.shadowOffsetY=1.4*dpr;
 ctx.beginPath();ctx.roundRect(x,y,w,h,6);ctx.fillStyle=kind==='white'?'#fffffffa':kind==='accent'?'#ca4c16':ink;ctx.fill();ctx.shadowColor='transparent';
 ctx.fillStyle=kind==='white'?ink:'#fff';ctx.textAlign='center';ctx.textBaseline='middle';ctx.fillText(text,p.x,p.y+.3);ctx.restore();
}
function handle(h,main=false){
 const p=xy(h),over=!!h.kind&&(hover?.kind===h.kind&&h.i===hover?.i||drag?.kind===h.kind&&drag?.i===h.i);
 ctx.save();ctx.shadowColor='#29373156';ctx.shadowBlur=4*dpr;ctx.shadowOffsetY=1*dpr;
 let radius=over?9:main?7.5:6.25;
 dot(ctx,p,radius,'white',orange,2.2);ctx.shadowColor='transparent';
 if(main||over)dot(ctx,p,over?4.4:3.4,orange);ctx.restore()
}
function callout(a,b,value,off=40){
 let w=dist(a,b);if(w<62)return;
 let u=(b.x-a.x)/w,v=(b.y-a.y)/w;
 const pos=(q,t)=>({x:q.x+v*t,y:q.y-u*t}),a1=pos(a,off),b1=pos(b,off);
 for(let q of [a,b])line(ctx,[pos(q,Math.sign(off)*10),pos(q,off+Math.sign(off)*6)],'#384c49a6',1,[3,3]);
 line(ctx,[a1,b1],'#44554fbe',1);
 for(let q of [a1,b1])line(ctx,[pos(q,-4),pos(q,4)],ink,1.3);
 tag({x:(a1.x+b1.x)/2,y:(a1.y+b1.y)/2},value,'white')
}
function annotations(g){
 let {r,hs:hh,L}=g;
 if(r.type==='split'){
   let a=xy(hh[0]),b=xy(hh[1]),t=xy(hh[2]);
   callout(a,b,r.run+' m',r.side<0&&g.sign===1?-67:Math.max(60,30*scale+21));
   if(dist(b,t)>94){let q=at(g.path,r.level?g.mark*.61:(L+g.mark)*.5),s=xy(q),p={x:s.x+(r.level?-36:42)*q.ty,y:s.y-(r.level?-36:42)*q.tx};tag(p,signed(r.grade)+'%')}
   let q=xy(g.gapPoint);if(dist(q,b)>34&&dist(q,a)>50){
    let mid=at(g.path,g.mark*.69);ctx.save();ctx.translate(q.x,q.y);ctx.rotate(Math.atan2(mid.ty,mid.tx));ctx.beginPath();ctx.roundRect(-4,-8,8,16,3);ctx.fillStyle='white';ctx.fill();ctx.strokeStyle=orange;ctx.lineWidth=2;ctx.stroke();ctx.restore()
   }
 }else if(r.type==='divide'){
   callout(xy(hh[0]),xy(hh[1]),r.run+' m',Math.max(38,(r.gap/2+half(g.src.r))*scale+21));
   const pos=xy(hh[1]);tag({x:pos.x+40,y:pos.y},r.gap+' m','white')
 }else if(r.type==='connect'){
   laneTags(g.A,'A',drag?.kind==='a');laneTags(g.B,'B',drag?.kind==='b');
   if(g.path.circle)radiusGuide(g.path);
   const crossing=g.path.crossing;
   if(crossing){
     const x=xy(crossing);
     dot(ctx,x,5,'#fff',ink,1.8);
     if(vw>455)tag({x:x.x,y:x.y+26},'Δ '+fmt(Math.abs(g.z(crossing.from)-g.z(crossing.to)))+' m')
   }
   let p=xy(g.path.grip||at(g.path,L/2));
   if(!g.path.circle&&vw>460&&dist(xy(g.A),p)>85&&dist(xy(g.B),p)>85)tag({x:p.x,y:p.y-31},r.shape==='loop'?'R '+r.radius+' m':signed(g.handleZ)+' m')
 }
 for(let h of hh)handle(h,['start','end','a','b'].includes(h.kind));
}
function paint(){
 if(!vw||!vh||!data)return;
 backdrop();ctx.resetTransform();ctx.drawImage(bg,0,0);transform(ctx);
 let roads=[...data.values()];
 roads.sort((a,b)=>a.r.type==='road'&&b.r.type==='road'?a.z0-b.z0:a.r.type==='road'?-1:b.r.type==='road'?1:a===sel?1:b===sel?-1:0);
 for(let g of roads)renderRoad(g);
 const next=previewTargets();
 if(sel?.r.comb&&!armed&&sel.r.shape!=='straight'){
  const paths=sel.r.type==='divide'?[sel.left,sel.right]:[sel.path];
  for(const path of paths)drawComb(path)
 }
 if(draft.length){
   let ps=draft.concat(cursor?[world(cursor)]:[]);
   let guide=drawPath(ps,drawing.k);line(ctx,guide,'#e66225b3',half({type:'road',...drawing})*2);line(ctx,guide,'white',1/scale,[4,4])
 }
 resetContext(ctx);
 if(sel&&!armed)annotations(sel);
 if(first){laneTags(first,'A');handle(first,true)}
 if(next){laneTags(next,first?'B':'A',true);dot(ctx,xy(next),5,orange,'white',2)}
 draft.forEach(p=>handle(p));
 if(cursor&&!drag&&!hover&&(state.tool==='split'||state.tool==='divide')){
    let h=pick(world(cursor));if(h)dot(ctx,xy(h),5,orange,'white',2)
 }
 if(station!==null&&sel){let p=xy(at(sel.path,station));dot(ctx,p,8,'#ffffff',ink,2);dot(ctx,p,4,orange)}
}
function profile(){
 setProbe();
 if(!cw||!ch)return;
 resetContext(cc);cc.clearRect(0,0,cw,ch);graph=null;
 if(!sel){$('summary').innerHTML='';cc.font='14px '+font;cc.textAlign='center';cc.fillStyle=dim;cc.fillText('Select or draw a road to edit its grade.',cw/2,ch*.48);return}
 let {L,z0,z1,z,r,handleD,handleZ}=sel,conn=r.type==='connect',n=cw>540?5:3;
 let vals=[z0,z1,handleZ,0];if(conn){for(let a=0;a<40;a++)vals.push(z(L*a/40))}
 let lo=Math.min(...vals),hi=Math.max(...vals);
 let span=hi-lo,step=[1,2,2.5,5,10,20,25,50,100,200,500,1000].find(k=>k>=span/3)||1000;
 lo=Math.floor(lo/step)*step;hi=Math.ceil(hi/step)*step;if(hi-lo<step*2)hi=lo+step*2;
 if(drag?.kind==='elev')({hi,lo,step}=drag.graph);
 let left=52,right=cw-32,top=11,bottom=ch-28;
 let X=d=>left+(right-left)*d/L,Y=m=>bottom-(bottom-top)*(m-lo)/(hi-lo),fromY=y=>lo+(bottom-y)*(hi-lo)/(bottom-top);
 graph={left,right,top,bottom,X,Y,fromY,lo,hi,step};
 cc.font='11px '+mono;cc.fillStyle=dim;cc.textAlign='right';cc.textBaseline='middle';
 for(let m=lo;m<hi+.001;m+=step){
  let y=Y(m);line(cc,[{x:left,y},{x:right,y}],m===0?'#cbd4ce':'#e3e9e5',1);cc.fillText(rnd(m)+' m',left-9,y)
 }
 cc.textAlign='center';cc.textBaseline='alphabetic';
 for(let i=0;i<=n;i++){
  let x=X(L*i/n);line(cc,[{x,y:top},{x,y:bottom}],'#e0e5e2',1,[3,4]);cc.fillText(Math.round(L*i/n)+' m',x,ch-8)
 }
 const ps=Array.from({length:121},(_,i)=>({x:X(L*i/120),y:Y(z(L*i/120))}));
 let grad=cc.createLinearGradient(0,top,0,bottom);grad.addColorStop(0,'#f277342e');grad.addColorStop(1,'#f2773406');
 cc.save();cc.beginPath();cc.rect(0,0,cw,ch);cc.clip();
 cc.beginPath();cc.moveTo(left,bottom);ps.forEach(p=>cc.lineTo(p.x,p.y));cc.lineTo(right,bottom);cc.fillStyle=grad;cc.fill();
 line(cc,ps,orange,2.5);dot(cc,ps[0],4,'white',orange,2);if(conn)dot(cc,ps.at(-1),4,'white',orange,2);
 if(sel.mark&&sel.mark<L-3){let x=X(sel.mark),y=Y(z(sel.mark));line(cc,[{x,y:top},{x,y:bottom}],'#65736b9e',1,[3,3]);dot(cc,{x,y},3.8,'white',orange,1.8)}
 let q={x:X(handleD),y:Y(handleZ)};dot(cc,q,6,orange,'white',2);dot(cc,q,6.5,'transparent',orange,1);
 if(station!=null){
   let p={x:X(station),y:Y(z(station))};line(cc,[{x:p.x,y:0},{x:p.x,y:bottom}],ink,1,[3,3]);dot(cc,p,4,ink,'white',1.4);
   let lx=clamp(p.x,77,cw-77);cc.fillStyle=ink;cc.beginPath();cc.roundRect(lx-65,Math.max(1,p.y-30),130,21,5);cc.fill();cc.fillStyle='white';cc.fillText(Math.round(station)+' m  ·  '+signed(z(station))+' m',lx,Math.max(15,p.y-16))
 }
 cc.restore();
 $('summary').innerHTML='<span>Length<b>'+Math.round(L)+' m</b></span><span>'+(conn?'Midpoint':'Rise')+'<b>'+signed(conn?handleZ:z1-z0)+' m</b></span><span>'+(conn?'In / out':'Grade')+'<b>'+signed(r.grade)+(conn?' / '+signed(200*(z1-z0)/L-r.grade):'')+'%</b></span>';
}
const sections=(...ss)=>ss.map(s=>'<section>'+s+'</section>').join('');
const sub=t=>'<div class="sub">'+t+'</div>';
const seg=(r,key,label,options)=>'<div class="field"><label>'+label+'</label><div class="seg">'+options.map(([v,t])=>'<button data-key="'+key+'" data-val="'+v+'" class="'+(r[key]===v?'active':'')+'" aria-pressed="'+(r[key]===v)+'">'+t+'</button>').join('')+'</div></div>';
function range(r,key,name,min,max,step=1,unit='m'){
 let val=r[key],percent=100*(val-min)/(max-min||1);
 return '<div class="field '+key+'"><div class="labelrow"><label for="r-'+key+'">'+name+'</label><div class="counter"><input type="number" aria-label="'+name+' value" step="'+step+'" min="'+min+'" max="'+max+'" value="'+val+'" data-key="'+key+'"><span>'+unit+'</span></div></div><input type="range" id="r-'+key+'" data-key="'+key+'" value="'+val+'" min="'+min+'" max="'+max+'" step="'+step+'" style="--progress:'+percent+'%"></div>'
}
const helpByTool={split:'Click a highway to split off an outer lane. Drag along the road to set the parallel run.',divide:'Select a two-way road to separate opposing traffic into two one-way roads.',connect:'Choose the departing lane, then the receiving lane. The highlighted strip shows which way traffic flows.',move:'Select a road to adjust its shape. Double-click to add a node.',draw:'Click to place points. Double-click or press Enter to finish the road.'};
function showPanel(keep=false){
 let h=$('inspector'),scroll=keep?h.scrollTop:0,r=sel?.r,tool=state.tool;
 $('title').textContent=scenes[state.preset];
 $('tools').innerHTML=Object.entries(defs).map(([k,[name,short]])=>'<button data-tool="'+k+'" aria-label="'+name+'" aria-pressed="'+(k===tool)+'" title="'+name+' ('+short+')" class="'+(k===tool?'on':'')+'">'+icon(k)+'<span>'+name+'</span></button>').join('');
 let action='',body='',desc='',label='',hint='';
 const slope=(r)=>range(r,'grade',r.type==='connect'?'Approach grade':'Grade',-12,12,.1,'%');
 const comb=r=>'<div class="comb"><button data-key="comb" data-val="'+(!r.comb)+'" aria-pressed="'+!!r.comb+'"><span></span>Curvature comb</button></div>'+(r.comb?'<div id="combplot"></div>':'')+'<div class="note warn" role="status" id="fitnote" hidden></div>';
 const isOpen=keep&&$('curveOptions')?.open;
 const continuity=r=>comb(r)+'<details class="options" id="curveOptions" '+(isOpen?'open':'')+'><summary>Advanced'+(r.k===3?' · G3':'')+'</summary>'+seg(r,'k','Transition curve',[[0,'Clothoid · G2'],[3,'Eased · G3']])+'</details>';
 let direction=r=>seg(r,'two','Direction',[[true,'Two-way'],[false,'One-way']])+seg(r,'lanes',r.two?'Lanes per direction':'Lanes',[[1,1],[2,2],[3,3],[4,4]]);
 const btn=(id,t,i='plus',cl='primary')=>'<button class="'+cl+'" data-action="'+id+'">'+(i?icon(i):'')+t+'</button>';
 if(!r||armed||tool==='draw'){
  label=tool==='draw'?'Draw road':tool==='move'?'Move nodes':defs[tool][0];
  desc=helpByTool[tool];hint=tool==='connect'?(first?'Choose the arrival lane':'Choose the departure lane'):tool==='draw'?(draft.length?'Click to continue · Enter to finish':'Click to place the first point'):tool==='divide'?'Choose a two-way highway':tool==='split'?'Choose a highway lane':'';
  body=sections('<h2>'+label+'</h2><p>'+desc+'</p>',tool==='draw'?direction(drawing)+slope(drawing)+continuity(drawing):'<h3>Quick start</h3><p>Try an example from the project menu. Use the scroll wheel to zoom and drag the map to pan.</p>');
  action=tool==='draw'?btn('finish','Finish road','tick')+btn('cancel','Cancel',null,'secondary'):tool==='move'?btn('draw','Draw road'):btn('cancel','Cancel','close');
 }else{
  let section='',last='',tip='';
  if(r.type==='road'){
    label=r.two?'Two-way highway':'One-way highway';desc='Drag a node to reshape the road. Double-click the road to insert another node.';
    section=direction(r)+continuity(r);last=sub('Elevation')+slope(r)+range(r,'z','Start height',-40,40,1);
    action=btn('draw','Draw another road')
  }
  if(r.type==='split'){
    label='Parallel exit';desc='Move the split, set the parallel run and steer the exit with the three round handles.';
    section=seg(r,'side','Split side',[[-1,'Left'],[1,'Right']])+range(r,'run','Parallel run',25,350)+range(r,'gap','Separation',2,55)+continuity(r);
    last=sub('Elevation')+slope(r)+seg({level:!!r.level},'level','Apply grade to',[[true,'Parallel run'],[false,'Full ramp']])+'<div class="note" id="rise"></div>';
    action=btn('again','New lane split');
  }
  if(r.type==='divide'){
    label='Divide highway';desc='Drag along the road to set the transition. Pull either carriageway out to change the separation.';
    section=seg(r,'side','Extend towards',[[-1,'Start'],[1,'End']])+range(r,'run','Transition',30,380)+range(r,'gap','Added separation',4,135)+continuity(r);
    last=sub('Elevation')+slope(r)+'<div class="note">The grade follows the split from the fork outwards on both carriageways.</div>';action=btn('again','New division')
  }
  if(r.type==='connect'){
    label=r.shape==='loop'?'Loop ramp':'Connect lanes';desc=r.shape==='loop'?'Drag the round handle to resize the loop. Drag A or B to change lanes.':'Drag either end across the road to switch lanes. '+(r.shape==='straight'?'The profile controls the height.':'Drag the middle handle to bend the ramp.');
    section='<div id="lanes">'+laneMenus(sel)+'</div>'+seg(r,'shape','Alignment',[['straight','Straight'],['curve','Curve'],['loop','Loop']]);
    if(r.shape==='loop'){
      const l=sel.layout;
      section+=seg({loopSide:r.loopSide||-1},'loopSide','Loop direction',[[-1,'Left turn'],[1,'Right turn']]);
      section+=range(l,'radius','Loop radius',l.minRadius,150);
      if(l.fit){
        const w=spiralBounds(l);
        section+=range({spiralLength:w.val},'spiralLength','Spiral length',w.lo,w.hi,.1);
        if(l.fixed<=150&&l.fixed>l.free)section+=seg({fixedEnds:!!r.fixedEnds},'fixedEnds','Join points',[[false,'Slide on lanes'],[true,'Fixed']]);
        section+='<div class="note" id="slideinfo"></div>';
      }
      if(l.unavailable)section+=seg({fixedEnds:true},'fixedEnds','Join points',[[false,'Slide on lanes'],[true,'Fixed']]);
      section+=continuity(r)+'<div id="arcinfo" class="note"></div>';
    }else if(r.shape==='curve'){
      section+=continuity(r)+range({transition:r.transition??26},'transition','End transitions',10,44,1,'%')+range(r,'bend','Bend offset',-150,150);
    }
    last=sub('Vertical curve')+slope(r)+'<div class="note" id="rise"></div>';action=btn('again','New connection')
  }
  body=sections('<div class="labelrow"><h2>'+label+'</h2><button aria-label="Delete selection" title="Delete selection" data-action="delete">'+icon('delete')+'</button></div><p>'+desc+'</p>',section,last);
 }
 h.innerHTML=body;h.scrollTop=scroll;$('foot').innerHTML=action;
 $('instructions').hidden=!hint;$('instructions').textContent=hint;
 sync();buttons();
}
function spiralBounds(l){
 if(l.bounds)return l.bounds;
 const val=rnd(l.fit.ratio*l.radius);
 let lo=l.fit.ratio,hi=l.fit.maxRatio;
 // Avoid changing the radius while editing the length of the spirals.
 const ok=w=>l.radius*Geo.simpleLoop(l.from,l.to,l.k,l.side,w).f>=l.required-1e-8;
 if(!ok(hi)){
   for(let n=0;n<17;n++){
     const m=(lo+hi)/2;
     if(ok(m))lo=m;else hi=m;
   }
   hi=lo;
 }
 return l.bounds={val,lo:rnd(.1*l.radius),hi:Math.max(val,Math.floor(hi*l.radius*10+1e-7)/10)};

}
function sync(){
 let target=state.tool==='draw'?drawing:sel?.r;if(!target)return;
 document.querySelectorAll('#inspector input').forEach(el=>{
  let v=target[el.dataset.key];
  if(sel?.layout&&el.dataset.key==='radius'){v=sel.layout.radius;el.min=sel.layout.minRadius}
  if(sel?.layout?.fit&&el.dataset.key==='spiralLength'){
    const bounds=spiralBounds(sel.layout);v=bounds.val;el.min=bounds.lo;el.max=bounds.hi
  }
  if(v==null)return;
  if(el.valueAsNumber!==v&&(document.activeElement!==el||el.type==='range'))el.value=v;
  if(el.type==='range')el.style.setProperty('--progress',100*(v-el.min)/(el.max-el.min||1)+'%')
 });
 if(sel&&target.type==='connect'&&$('lanes')&&!armed){
   const key=[sel.A.id,sel.B.id,laneTitle(sel.A),laneTitle(sel.B),...sel.A.choices.map(x=>x.id),0,...sel.B.choices.map(x=>x.id)].join(',');
   if($('lanes').dataset?.signature!==key){
    $('lanes').innerHTML=laneMenus(sel);
    if($('lanes').dataset)$('lanes').dataset.signature=key
   }
 }
 if($('slideinfo')&&sel?.layout?.fit){
   const {shiftA,shiftB,minRadius,fixed}=sel.layout;
   const shifts=[shiftA>.05?'A back '+fmt(shiftA)+' m':'',shiftB>.05?'B ahead '+fmt(shiftB)+' m':''].filter(Boolean);
   $('slideinfo').textContent=target.fixedEnds?'Minimum radius with fixed joins · '+minRadius+' m':shifts.length?shifts.join(' · '):'Joins remain at the selected points.';
 }
 if(sel&&target.comb&&target.shape!=='straight')combPlot(sel);
 if($('fitnote')&&sel){
   const failed=sel.path.spiral===false||sel.left?.spiral===false;
   const fallback=sel.path.easeFallback||sel.left?.easeFallback;
   const cross=sel.path.crossing;
   const noArc=target.shape==='loop'&&!sel.path.circle;
   const message=noArc?'No circular fit here. Move an endpoint or reverse the turn.':failed?'Spline preview only. Move the handles apart to fit a spiral.':fallback?'Showing G2 clothoids. Give the transition more room for G3.':cross?'Ramp crosses itself. Height difference '+fmt(Math.abs(sel.z(cross.from)-sel.z(cross.to)))+' m.':sel.layout?.unavailable?'Fixed points need a wider loop. Showing a compound turn.':sel.layout&&!sel.path.simple&&sel.path.circle?'This fit uses extra bends to reach the selected lanes.':'';
   $('fitnote').hidden=!message;
   $('fitnote').textContent=message;
   if($('arcinfo')){
     const c=sel.path.circle;
     $('arcinfo').textContent=c?'Circular arc · '+fmt(Math.abs(c.sweep)*180/Math.PI,1)+'° · '+Math.round(c.r*Math.abs(c.sweep))+' m':''
   }
 }
 if($('rise')&&sel){
   if(target.type==='split')$('rise').textContent=signed(sel.z(sel.mark)-sel.z0)+' m at the turn · '+signed(sel.z1-sel.z0)+' m at the end';
   if(target.type==='connect')$('rise').textContent='Midpoint '+signed(sel.handleZ)+' m · Exit grade '+signed(200*(sel.z1-sel.z0)/sel.L-target.grade)+'%';
 }
}
function buttons(){$('undo').disabled=!undoStack.length&&!draft.length;$('redo').disabled=!redoStack.length}
const snap=()=>JSON.stringify(state);
function rebuild(panel=true,keep=false){
 state.geometryVersion=4;
 for(let road of state.roads){if(road.k===4)road.k=3;if(road.k===2)road.k=0;if(road.type==='connect'){road.transition??=26;road.loopSide??=-1}}
 data=compute(state.roads);sel=data.get(state.sel);station=null;hover=null;
 if(panel)showPanel(keep);else sync();req()
}
function remember(before){if(before===snap())return;undoStack.push(before);if(undoStack.length>90)undoStack.shift();redoStack=[];buttons()}
function modify(f){let before=snap();f();remember(before);rebuild(true,true)}
function clearEntry(){armed=false;first=null;draft=[];hover=null;drag=null;station=null;cursor=null}
function restore(stack,other){
 if(draft.length){draft.pop();showPanel();req();return}
 if(!stack.length)return;clearEntry();other.push(snap());state=JSON.parse(stack.pop());rebuild()
}
function select(g){
 state.sel=g?.r.id??null;clearEntry();state.tool=!g||g.r.type==='road'?'move':g.r.type;rebuild()
}
function choose(tool){
 clearEntry();state.tool=tool;
 if(tool==='move'&&sel?.r.parent)state.sel=sel.r.parent;
 if(tool==='move'&&sel?.r.type==='connect')state.sel=sel.r.a;
 if(tool!=='move'){state.sel=null;armed=true}
 rebuild();
}
function del(){
 if(!sel)return;
 let gone=dependents(state.roads,sel.r.id);
 if(gone.size>1&&del.guard!==sel.r.id){del.guard=sel.r.id;toast('Delete again to remove this road and its connections.');setTimeout(()=>del.guard=null,3200);return}del.guard=null;
 modify(()=>{state.roads=state.roads.filter(r=>!gone.has(r.id));state.sel=null;state.tool='move'})
}
function finish(){
 if(draft.length<2)return toast('Place at least two points.');
 let before=snap(),id=state.next++;state.roads.push({id,type:'road',...drawing,points:draft});clearEntry();state.sel=id;state.tool='move';remember(before);rebuild()
}
function cancel(){clearEntry();state.tool='move';state.sel=null;rebuild()}
$('tools').onclick=e=>{let k=e.target.closest('button')?.dataset.tool;if(k)choose(k)};
document.querySelector('aside').onclick=e=>{
 let b=e.target.closest('button');if(!b)return;
 let {key,val,action}=b.dataset;
 if(action)({draw:()=>choose('draw'),again:()=>choose(state.tool),delete:del,finish,cancel})[action]();
 if(!key)return;let r=state.tool==='draw'?drawing:sel.r;
 if(key==='side'&&r.type==='divide'&&(val==='-1'?sel.D:sel.src.L-sel.D)<30)return toast('Move the fork further from the end of this road.');
 if(key==='two'&&val==='false'&&state.roads.some(x=>x.parent===r.id&&x.type==='divide'))return toast('Remove the division before switching to one-way.');
 if(key==='side'&&r.type==='split'&&state.roads.some(x=>x!==r&&x.parent===r.parent&&x.side===+val))return toast('That side already has an exit.');
 modify(()=>{
   if(key==='loopSide'&&r.loopSide!==+val&&sel.layout){
     if(r.otherSide){
       const saved=r.otherSide;
       r.otherSide={ta:r.ta,tb:r.tb};r.ta=saved.ta;r.tb=saved.tb
     }else if(sel.layout.shiftA>.0001||sel.layout.shiftB>.0001){
       r.otherSide={ta:r.ta,tb:r.tb};r.ta=sel.A.t;r.tb=sel.B.t
     }
   }
   r[key]=['true','false'].includes(val)?val==='true':isNaN(+val)?val:+val
 });
 if(key==='loopSide'||key==='shape'||key==='fixedEnds'||r.shape==='loop'&&key==='comb')frameLink(r.shape==='loop');
 if(r.shape==='loop'&&key==='k')frameLink()
};
let inputStart;
function changeInput(e,commit){
 const key=e.target.dataset.lane;
 if(key){
   if(!commit||!sel)return;
   let r=sel.r;
   modify(()=>{r['lane'+key]=Number(e.target.value)});
   frameLink();return
 }
 let el=e.target;if(!el.dataset.key||el.tagName!=='INPUT')return;
 if(!inputStart)inputStart=snap();
 let r=state.tool==='draw'?drawing:sel.r;
 const field=el.dataset.key;
 if(el.value!==''&&Number.isFinite(+el.value)){
   const value=rnd(clamp(+el.value,+el.min,+el.max),el.step==='1'?0:1);
   if(field==='spiralLength'&&sel?.layout?.fit){
      r.radius=sel.layout.radius;
      r.spiralRatio=clamp(value/r.radius,.1,sel.layout.fit.maxRatio)
   }else r[field]=value;
 }
 rebuild(false);
 if(r.shape==='loop'&&(field==='radius'||field==='spiralLength')&&(commit||el.type==='range'))frameLink();
 if(commit){
   el.value=field==='spiralLength'&&sel?.layout?.fit?spiralBounds(sel.layout).val:field==='radius'&&sel?.layout?sel.layout.radius:r[field];
   remember(inputStart);inputStart=null;

 }
}
$('inspector').oninput=e=>changeInput(e,false);$('inspector').onchange=e=>changeInput(e,true);
$('undo').onclick=()=>restore(undoStack,redoStack);$('redo').onclick=()=>restore(redoStack,undoStack);

function handles(){
 if(armed||!sel)return [];
 let hs=sel.hs.slice();
 if(sel.r.type==='split')hs.push({...sel.gapPoint,kind:'sep'});
 return hs;
}
function pick(p,all=false){
 let best=null;
 for(let g of data.values()){
   if(!all&&state.tool!=='connect'&&g.r.type!=='road')continue;
   if(state.tool==='divide'&&!g.r.two&&!all)continue;
   if(!all&&state.tool==='connect'&&g.r.type==='connect')continue;
   let track=1;
   let h=near(g.path,p);
   if(sel!==g&&((g.startTrim!=null&&h.d<g.startTrim)||(g.endTrim!=null&&h.d>g.endTrim))){
     const d=clamp(h.d,g.startTrim??0,g.endTrim??g.L),q=at(g.path,d);h={...q,gap:dist(q,p),d}
   }
   if(g.r.type==='divide'){
    let other=near(g.left,p);if(other.gap<h.gap){h=other;track=-1}
   }
   if(g.r.type==='road'&&[...data.values()].some(x=>x.r.type==='divide'&&x.src===g&&(h.d-x.D)*x.sign>0))continue;
   let picked=branch(g,track);
   if(h.gap>(g.r.type==='divide'?half(g.src.r)/2:half(g.r))+Math.max(3,9/scale)||best&&(all||state.tool!=='connect')&&h.gap>best.gap)continue;
   if(!all&&state.tool==='connect'){
      const m=laneFind(picked,p);
      if(!best||m.gap<best.gap)best=m;
      continue
   }
   best={...h,g:picked,t:h.d/picked.L};
 }return best;
}
function hit(p){
 let found=null,m=matchMedia('(pointer:coarse)').matches?22:13;
 for(let h of handles()){let d=dist(p,xy(h));if(d<m){found=h;m=d}}
 return found
}
let prevPinch=null;const touches=new Map();
function pinch(){
 let [a,b]=[...touches.values()];return {center:{x:(a.x+b.x)/2,y:(a.y+b.y)/2},distance:dist(a,b)}
}
function down(e){
 e.preventDefault();map.focus({preventScroll:true});map.setPointerCapture(e.pointerId);
 const p=pointerAt(e),v=world(p),tool=state.tool;
 if(e.pointerType==='touch'){
  touches.set(e.pointerId,p);
  if(touches.size>1){if(drag?.before)remember(drag.before);drag=null;prevPinch=pinch();return}
 }
 if(e.button===2){cancel();return}
 let h=hit(p),before=snap();cursor=p;
 const start=extra=>{drag={p,v,cx,cy,before,...extra};map.style.cursor='grabbing'};
 if(space||e.button===1){start({kind:'pan'});return}
 if(h){
  let o=sel.r;start({...h,origin:JSON.parse(JSON.stringify(o)),original:sel});return
 }
 if(tool==='draw'){start({kind:'place'});return}
 let any=pick(v,true),m=pick(v);
 if(tool==='move'){
   if(!any){start({kind:'pan'});return}
   select(any.g);return
 }
 if(!armed&&any&&any.g.r.type!=='road'&&!(tool==='connect'&&any.g.r.type!=='connect')){
   select(any.g);return
 }
 if(!m){
   if(any&&tool==='divide')return toast('Choose a two-way highway.');
   start({kind:'pan'});return
 }
 if(tool==='connect'){
   if(!first){first=m;armed=true;state.sel=null;sel=null;showPanel();req();return}
   if(dist(m,first)<14)return toast('Choose points at least 14 m apart.');
   let A=first,B=m,id=state.next++;
   let r={id,type:tool,a:A.g.r.id,b:B.g.r.id,ta:A.t,tb:B.t,trackA:A.g.track,trackB:B.g.track,laneA:A.id,laneB:B.id,loopSide:-1,transition:26,shape:'curve',radius:45,bend:0,k:0,lanes:1,grade:0};
   r.grade=rnd(clamp(100*(B.g.z(B.d)-A.g.z(A.d))/Math.max(1,len(fitBetween(A,B,r))),-12,12));
   state.roads.push(r);state.sel=id;clearEntry();remember(before);rebuild();frameLink();return
 }
 let parent=m.g.r,side=sideOf(m,v)<0?-1:1;
 if(tool==='divide')side=m.t>.6?-1:1;
 let old=state.roads.find(r=>r.parent===parent.id&&(r.type==='divide'||tool==='divide'||r.side===side));
 if(old){
  if(old.type===tool&&tool==='split'&&armed&&!state.roads.some(r=>r.parent===parent.id&&r.side===-side))side*=-1;
  else {select(data.get(old.id));toast(old.type===tool?'Adjust the existing split with its handles.':'Use a different road or remove its current split.');return}
 }
 let room=parent.two&&side===-1?m.d:m.g.L-m.d;
 if(room<32)return toast('Leave at least 32 m in the direction of the split.');
 let id=state.next++,r={id,type:tool,parent:parent.id,side,t:m.t,k:0,run:Math.round(Math.min(110,room*.72)),gap:tool==='split'?12:50,grade:tool==='split'?3:parent.grade*side};
 if(tool==='split')Object.assign(r,{forward:95,out:78});
 state.roads.push(r);state.sel=id;armed=false;rebuild();
 start({kind:'new',origin:{...r},original:sel})
}
function move(e){
 let p=pointerAt(e),v=world(p);cursor=p;
 if(touches.has(e.pointerId)){
   touches.set(e.pointerId,p);
   if(touches.size>=2){let next=pinch();if(prevPinch){cx-=(next.center.x-prevPinch.center.x)/scale;cy-=(next.center.y-prevPinch.center.y)/scale;zoomAt(next.distance/Math.max(1,prevPinch.distance),next.center)}prevPinch=next;return}
 }
 if(!drag){
   hover=hit(p);map.style.cursor=space?'grab':hover?'grab':state.tool==='draw'?'crosshair':pick(v,true)?(state.tool==='move'?'pointer':'crosshair'):'grab';req();return
 }
 let {kind,original:g,origin:o}=drag;
 if(kind==='pan'||kind==='place'){
   if(kind==='pan'||dist(p,drag.p)>5){drag.kind='pan';cx=drag.cx-(p.x-drag.p.x)/scale;cy=drag.cy-(p.y-drag.p.y)/scale;view()}return
 }
 if(dist(p,drag.p)<2&&!drag.moved)return;drag.moved=true;
 let r=sel.r;
 if(kind==='node')r.points[drag.i]={x:o.points[drag.i].x+v.x-drag.v.x,y:o.points[drag.i].y+v.y-drag.v.y};
 if(['split','divide'].includes(r.type)){
   let u=near(g.src.path,v),s=sideOf(u,v);
   if(kind==='start'){
     const space=Math.min(g.src.L-1,r.type==='divide'?r.run:25)/g.src.L;
     r.t=clamp(u.d/g.src.L,g.sign<0?space:0,g.sign>0?1-space:1)
   }
   else if(kind==='new'||kind==='run'){
     let d=(u.d-g.D)*g.sign;
     if(kind==='new'&&r.type==='divide'&&Math.abs(d)>3){r.side=g.sign*Math.sign(d);d=Math.abs(d)}
     if(kind!=='new'||Math.abs(d)>7)r.run=Math.round(clamp(d,r.type==='split'?25:30,r.type==='split'?350:380));
   }else if(kind==='end'){
     r.forward=Math.round(clamp((u.d-g.D)*g.sign-r.run,22,360));r.out=Math.round(clamp(s*r.side-g.w-r.gap-verge*2,0,250));
   }else if(kind==='sep')r.gap=Math.round(clamp(s*r.side-g.w-verge*2,2,55));
   else if(kind==='gap')r.gap=Math.round(clamp(Math.abs(s)*2-half(g.src.r)-median/2,4,135));
 }
 if(kind==='a'||kind==='b'){
    let target=g[kind],m=near(target.path,v);
    if(target.r.type==='divide'){
      let track=kind==='a'?'trackA':'trackB',alt=branch(target,-target.track),h=near(alt.path,v);
      if(h.gap<m.gap){r[track]=alt.track;target=alt;m=h}
    }
    const key=kind.toUpperCase(),snapped=laneFind({...target,startTrim:undefined,endTrim:undefined},v);
    if(dist(snapped,kind==='a'?g.B:g.A)>6){
      delete r.otherSide;r[kind]=target.r.id;r['t'+kind]=snapped.t;r['lane'+key]=snapped.id;r['track'+key]=target.track;
    }
 }
 if(kind==='bend')r.bend=Math.round(clamp(o.bend+sideOf(g.steer,v)-sideOf(g.steer,drag.v),-150,150));
 if(kind==='radius'){
   const dir=drag.vector||(drag.vector=radiusVector(g));
   r.radius=Math.round(clamp(g.layout.radius+((v.x-drag.v.x)*dir.x+(v.y-drag.v.y)*dir.y)/dir.w,g.layout.minRadius,150))
 }
 rebuild(false)
}
function up(e){
 if(touches.delete(e.pointerId)&&touches.size<2)prevPinch=null;
 if(!drag)return;
 if(drag.kind==='place'){
   let v=world(pointerAt(e));if(!draft.length||dist(draft.at(-1),v)>4)draft.push(v);
   showPanel(true)
 }else if(drag.kind!=='pan'){remember(drag.before);showPanel(true);if(sel?.r.shape==='loop')frameLink()}
 drag=null;map.style.cursor='grab';req()
}
map.ondblclick=e=>{
 if(state.tool==='draw'){if(draft.length>=2)finish();return}
 if(state.tool!=='move')return;
 let pickAt=pick(world(pointerAt(e)),true);
 if(!pickAt||pickAt.g.r.type!=='road')return;
 let road=pickAt.g.r,ix=road.points.findIndex(pt=>near(pickAt.g.path,pt).d>pickAt.d);
 if(ix>0&&road.points.every(pt=>dist(pickAt,pt)>5))modify(()=>{road.points.splice(ix,0,{x:pickAt.x,y:pickAt.y});state.sel=road.id})
};
map.onpointerdown=down;map.onpointermove=move;map.onpointerup=up;map.onpointercancel=up;map.oncontextmenu=e=>e.preventDefault();
map.onpointerleave=()=>{if(!drag){cursor=hover=null;req()}};
map.addEventListener('wheel',e=>{e.preventDefault();zoomAt(Math.exp(-clamp(e.deltaY,-120,120)*(e.ctrlKey?.012:.0025)),pointerAt(e))},{passive:false});
chart.onpointerdown=e=>{
 if(!graph||!sel)return;chart.setPointerCapture(e.pointerId);let p=pointerAt(e,chart);
 drag={kind:'elev',before:snap(),graph,p,z:sel.handleZ,near:dist(p,{x:graph.X(sel.handleD),y:graph.Y(sel.handleZ)})<24};
 station=sel.handleD;req()
};
chart.onpointermove=e=>{
 if(!graph||!sel)return;let p=pointerAt(e,chart),{left,right}=graph;
 if(drag?.kind==='elev'){
   let a=drag.graph;
   let next=drag.z+a.fromY(p.y)-a.fromY(drag.p.y);
   sel.r.grade=rnd(clamp(sel.gradeAt(next),-12,12));rebuild(false);station=sel.handleD
 }else station=clamp((p.x-left)/(right-left),0,1)*sel.L;
 chart.style.cursor='ns-resize';req()
};
chart.onpointerup=chart.onpointercancel=()=>{if(drag?.kind==='elev'){remember(drag.before);drag=null;station=null;req()}};
chart.onpointerleave=()=>{if(!drag){station=null;req()}};
$('charttoggle').onclick=()=>{let b=$('profile').classList.toggle('collapsed');$('charttoggle').setAttribute('aria-expanded',!b);setSize()};
$('fit').onclick=fit;$('minus').onclick=()=>zoomAt(.8);$('plus').onclick=()=>zoomAt(1.25);$('zoom').onclick=()=>zoomAt(1/zoom);
$('grid').onclick=()=>{grid=!grid;$('grid').classList.toggle('on',grid);$('grid').setAttribute('aria-pressed',grid);view()};
$('guide').onclick=e=>{if(e.target===$('guide'))$('guide').close()};$('help').onclick=()=>$('guide').showModal();$('close').onclick=()=>$('guide').close();
function menus(){for(let [p,m] of [['project','presets'],['save','files']]){$(p).setAttribute('aria-expanded',false);$(m).hidden=true}}
for(let [p,m] of [['project','presets'],['save','files']])$(p).onclick=e=>{let b=$(m).hidden;menus();$(m).hidden=!b;$(p).setAttribute('aria-expanded',b);e.stopPropagation()};
document.addEventListener('click',menus);
$('presets').innerHTML=sub('Example layouts')+scenes.map((s,i)=>'<button data-id="'+i+'">'+s+'</button>').join('')+'<hr><button data-id="-1">Reset current layout</button>';
$('presets').onclick=e=>{
 let b=e.target.closest('button');if(!b)return;
 let before=snap();clearEntry();let i=+b.dataset.id;state=scene(i<0?state.preset:i);remember(before);rebuild();fit()
};
function download(url,name){let a=document.createElement('a');a.href=url;a.download=name;a.click();setTimeout(()=>URL.revokeObjectURL(url),1000)}
$('download').onclick=()=>download(URL.createObjectURL(new Blob([snap()],{type:'application/json'})),'Noodle.json');
$('picture').onclick=()=>{paint();map.toBlob(b=>download(URL.createObjectURL(b),'Noodle.png'))};
$('upload').onclick=()=>$('opener').click();
function valid(s){
 const is=(n,a,b)=>Number.isFinite(n)&&n>=a&&n<=b;
 if(!s||!Array.isArray(s.roads)||s.roads.length>300||!Number.isInteger(s.preset)||!scenes[s.preset]||!Object.hasOwn(defs,s.tool)||!Number.isSafeInteger(s.next))return false;
 let ids=new Set();
 for(let r of s.roads){
  if(!Number.isSafeInteger(r.id)||r.id>=s.next||ids.has(r.id)||![0,2,3,4].includes(r.k)||!is(r.grade,-12,12))return false;
  if(r.type==='road'){
    if(!Array.isArray(r.points)||r.points.length<2||r.points.length>500||!r.points.every(p=>is(p.x,-15000,15000)&&is(p.y,-15000,15000))||![1,2,3,4].includes(r.lanes)||!is(r.z,-40,40)||typeof r.two!=='boolean')return false
  }else if(r.type==='connect'){
    if(!ids.has(r.a)||!ids.has(r.b)||!['loop','curve','straight'].includes(r.shape)||!['A','B'].every(k=>{const v=r['lane'+k]??r['d'+k.toLowerCase()];return Number.isInteger(v)&&Math.abs(v)>=1&&Math.abs(v)<=4})||!is(r.transition??26,10,44)||![-1,1].includes(r.loopSide??-1)||!is(r.ta,0,1)||!is(r.tb,0,1)||(r.otherSide!=null&&(!is(r.otherSide.ta,0,1)||!is(r.otherSide.tb,0,1)))||!is(r.spiralRatio??.39,.1,1.25)||(r.fixedEnds!=null&&typeof r.fixedEnds!=='boolean')||!is(r.radius,15,150)||!is(r.bend,-150,150)||r.lanes!==1)return false
  }else if(['divide','split'].includes(r.type)){
    if(!ids.has(r.parent)||!is(r.t,0,1)||!is(r.run,15,380)||!is(r.gap,2,135)||![-1,1].includes(r.side))return false;
    if(r.type==='split'&&(!is(r.forward,22,360)||!is(r.out,0,250)))return false
  }else return false;ids.add(r.id)
 }return s.sel==null||ids.has(s.sel)
}
$('opener').onchange=async e=>{
 let file=e.target.files[0];if(!file)return;
 try{if(file.size>1500000)throw Error();let s=JSON.parse(await file.text());if(!valid(s))throw Error();compute(s.roads);let before=snap(),legacy=s.geometryVersion!==4;clearEntry();state=s;remember(before);rebuild();fit();toast(legacy?'Project opened. Previous geometry has been refitted.':'Project opened')}
 catch{toast('Choose a valid Noodle project file.')}finally{e.target.value=''}
};
document.onkeydown=e=>{
 if($('guide').open)return;
 const input=e.composedPath?.()[0]||e.target;
 if(input.tagName==='SELECT'||input.tagName==='INPUT'){if(e.key==='Enter'&&input.type==='number')input.blur();return}
 let k=e.key.toLowerCase();
 if(e.metaKey||e.ctrlKey){
  if(k==='z'){e.preventDefault();$(e.shiftKey?'redo':'undo').click()}else if(k==='s'){e.preventDefault();$('download').click()}return
 }
 if(e.key==='Escape'){menus();if(drag?.before){state=JSON.parse(drag.before);clearEntry();rebuild()}else cancel();return}
 if(drag)return;
 if(k===' '&&input.tagName!=='BUTTON'){e.preventDefault();space=true;return}
 let tool=Object.keys(defs).find(t=>defs[t][1].toLowerCase()===k);
 if(tool)choose(tool);
 if(k==='f')fit();if(k==='g')$('grid').click();if(k==='?')$('guide').showModal();
 if(k==='enter'&&state.tool==='draw'&&input.tagName!=='BUTTON')finish();
 if(k==='delete'||k==='backspace'){e.preventDefault();if(draft.length){draft.pop();req()}else del()}
};
document.onkeyup=e=>{if(e.key===' ')space=false};window.onblur=()=>space=false;
new ResizeObserver(setSize).observe($('viewport'));window.onresize=setSize;rebuild();setSize();fit();
