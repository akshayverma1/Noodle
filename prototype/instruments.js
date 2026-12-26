// Lane readouts follow the driver's direction, even on a reversed branch.
function laneMenus(g){
 return ['A','B'].map(end=>{
    let m=g[end];
    const options=m.choices.map(l=>{
      const angle=Math.atan2(m.ty*l.dir,m.tx*l.dir);
      const heading=['E','SE','S','SW','W','NW','N','NE'][(Math.round(angle*4/Math.PI)+8)%8];
      return '<option value="'+l.id+'" '+(m.id===l.id?'selected':'')+'>Lane '+l.i+' · '+heading+'</option>';
    }).join('');
    return '<label class="target"><span>'+(end==='A'?'A · From':'B · To')+'</span><select aria-label="'+(end==='A'?'Starting lane':'Destination lane')+'" data-lane="'+end+'">'+options+'</select>'+icon('chevron')+'</label>'
 }).join('')
}
function laneFind(g,p,endSnap=true){
 const q=near(g.path,p);let d=q.d;
 if(endSnap&&g.startTrim!=null)d=Math.max(d,g.startTrim);
 if(endSnap&&g.endTrim!=null)d=Math.min(d,g.endTrim);
 if(endSnap){
   if(d*scale<15&&d<g.L*.5)d=g.startTrim??0;
   else if((g.L-d)*scale<15)d=g.endTrim??g.L;
 }
 const m=anchor(g,d,0,p);m.gap=dist(m,p);return m
}
function guideLane(m,role,hot){
 const span=clamp(80/scale,20,72),sgn=m.direction;
 const col=hot?'#ffb183':'#ffdbaf',p=m.g.path;
 let start=role==='A'?m.d-span*sgn:m.d;
 let end=role==='A'?m.d:m.d+span*sgn;
 start=clamp(start,0,m.g.L);end=clamp(end,0,m.g.L);
 if(Math.abs(start-end)<span*.16){
   start=Math.max(0,m.d-span*.6);end=Math.min(m.g.L,m.d+span*.6);
   if(sgn<0)[start,end]=[end,start]
 }
 const path=[];
 for(let i=0;i<=38;i++)path.push(shift(at(p,start+(end-start)*i/38),m.offset));
 line(ctx,path,'#2136306b',W+.6/scale,[],'round');line(ctx,path,col,W*.9,[],'round');
 let q=at(path,len(path)*.55),size=clamp(4.6/scale,2.5,6);
 let tip=shift(q,0,size),tail=shift(q,0,-size);
 line(ctx,[tail,tip],ink,1.5/scale,[],'round');
 line(ctx,[shift(q,-size*.65,.18*size),tip,shift(q,size*.65,.18*size)],ink,1.5/scale,[],'round')
}
function laneTags(m,role,full=false){
 const p=xy(m),sgn=m.offset<0?-1:1;
 const distance=(m.g.r.two?half(m.g.r):2)*scale+22;
 const vx=-m.ty*sgn,vy=m.tx*sgn;
 const label=role+' · '+(full?laneTitle(m):'L'+m.i);
 let pos={x:p.x+vx*distance,y:p.y+vy*distance};
 if(pos.y<83||pos.y>vh-36)pos={x:p.x-vx*distance,y:p.y-vy*distance};
 if(Math.abs(vx)>.7)pos.x+=vx*17;
 pos.x=clamp(pos.x,full?65:33,vw-(full?65:33));
 pos.y=clamp(pos.y,77,vh-27);
 if(p.x<-10||p.y<-10||p.x>vw+10||p.y>vh+10)return;
 line(ctx,[p,pos],'#4d554ea6',1,[2.5,2.5]);
 tag(pos,label,full?'dark':'white')
}
function previewTargets(){
 let m=cursor&&!drag&&!hover&&state.tool==='connect'&&(!sel||armed)?pick(world(cursor)):null;
 if(first&&m&&dist(first,m)>14){
   const arc=Geo.join(first,m,0);
   line(ctx,arc,'#fff9',5.6);line(ctx,arc,'#eb5f21',2.8,[9/scale,4/scale])
 }
 if(sel?.r.type==='connect'&&!armed){guideLane(sel.A,'A');guideLane(sel.B,'B')}
 if(first)guideLane(first,'A',false);
 if(m)guideLane(m,first?'B':'A',true);
 return m
}
// Include every change of curvature law, even on very short transitions.
function stations(path,stride,detail=0){
 const l=len(path),s=[0,l];
 for(let d=stride;d<l;d+=stride)s.push(d);
 for(const p of path.pieces||[]){
   const start=Geo.stationAt(path,p.first),end=Geo.stationAt(path,p.first+p.count);
   s.push(start,end);
   if(detail&&Math.abs(p.end-p.start)>1e-8){
     for(let i=1;i<detail;i++)s.push(start+i/detail*(end-start))
   }
 }
 return s.sort((a,b)=>a-b)
}
function drawComb(path){
 const l=len(path),envelope=[],rib=9/scale;
 if(l<.01)return;
 const samples=stations(path,Math.max(.2,2.2/scale),12);
 const ks=samples.map(d=>Geo.curvature(path,d));
 let peak=.000001;
 for(const k of ks)peak=Math.max(peak,Math.abs(k));
 // A common scale for the whole alignment, so a tight turn never clips flat.
 const gain=Math.min(2850,Math.min(82,vh*.132,vw*.115)/peak)/scale;
 const visible=q=>Math.abs(q.x-cx)*scale<=vw/2+95&&Math.abs(q.y-cy)*scale<=vh/2+95;
 const flush=()=>{line(ctx,envelope,'#094f45',1.42/scale,[],'round');envelope.length=0};
 for(let d=rib*.5;d<l;d+=rib){
    const q=at(path,d);
    if(visible(q))line(ctx,[q,shift(q,-Geo.curvature(path,d)*gain)],'#08534998',1/scale)
 }
 for(let i=0;i<samples.length;i++){
   const q=at(path,samples[i]);
   if(!visible(q)){if(envelope.length)flush();continue}
   envelope.push(shift(q,-ks[i]*gain))
 }
 flush();
}
function radiusGuide(path){
 const c=path.circle;if(!c)return;
 const start=xy(c),mid=xy(loopGrip(path)),distPx=dist(start,mid);
 if(distPx<31)return;
 const a=Math.atan2(mid.y-start.y,mid.x-start.x);
 const point=t=>({x:start.x+Math.cos(a)*t,y:start.y+Math.sin(a)*t});
 // A small centre cross and one radius, anchored to the actual arc.
 const stroke='#284841ba';
 line(ctx,[{x:start.x-5,y:start.y},{x:start.x+5,y:start.y}],stroke,1.1);
 line(ctx,[{x:start.x,y:start.y-5},{x:start.x,y:start.y+5}],stroke,1.1);
 line(ctx,[point(6),point(distPx-7)],stroke,1,[4,3]);
 if(distPx>87)tag(point(distPx*.50),'R '+Math.round(c.r)+' m','white')
}
function combPlot(g){
 const el=$('combplot');if(!el)return;
 const ds=stations(g.path,Math.max(.05,g.L/240),18);
 const k=ds.map(d=>Geo.curvature(g.path,d));
 let peak=.00000001;for(const v of k)peak=Math.max(peak,Math.abs(v));
 const pts=k.map((v,i)=>(ds[i]*220/g.L).toFixed(2)+','+(23-19*v/peak).toFixed(2)).join(' ');
 const radius=peak<.00001?'Straight':(1/peak).toFixed(peak>.1?1:0)+' m min. radius';
 let shade='';
 if(g.path.circle){
   const c=g.path.circle, x=220*Geo.stationAt(g.path,c.first)/g.L, y=220*Geo.stationAt(g.path,c.first+c.count)/g.L;
   shade='<rect x="'+x+'" width="'+(y-x)+'" y="0" height="46" fill="currentColor" opacity=".075"/>';
 }
 el.innerHTML='<div class="labelrow"><span>Curvature</span><span id="kvalue">'+radius+'</span></div><svg role="img" aria-label="Curvature along the road. The shaded interval marks the circular arc." viewBox="0 0 220 46" preserveAspectRatio="none">'+shade+'<line x2="220" y1="23" y2="23" stroke="currentColor" opacity=".36" stroke-dasharray="3 2"/><polyline points="'+pts+'" stroke="currentColor" stroke-width="1.7" stroke-linejoin="round" fill="none" vector-effect="non-scaling-stroke"/><line id="probe" x1="0" x2="0" y1="0" y2="46" visibility="hidden" stroke="#ef6326" stroke-width="1.3"/></svg>';
 el.defaultText=radius;
 el.onpointermove=e=>{
   if(drag||!sel)return;
   const bounds=el.getBoundingClientRect();
   station=clamp((e.clientX-bounds.left)/Math.max(1,bounds.width),0,1)*sel.L;req()
 };
 el.onpointerdown=el.onpointermove;
 el.onpointerleave=()=>{if(!drag){station=null;req()}};
}
function setProbe(){
 const el=$('probe');if(!el||!sel||!sel.r.comb)return;
 el.setAttribute('visibility',station===null?'hidden':'visible');
 el.setAttribute('transform','translate('+(220*(station||0)/sel.L)+' 0)');
 const value=$('kvalue');
 if(value){
    const k=Math.abs(Geo.curvature(sel.path,station||0));
    value.textContent=station==null?$('combplot').defaultText:Math.round(station)+' m · '+(k<1e-5?'Straight':'R '+(1/k).toFixed(1)+' m')
 }
}
function frameLink(force=false){
 if(!sel||sel.r.type!=='connect')return;
 let left=Infinity,right=-Infinity,top=Infinity,bottom=-Infinity;
 sel.path.forEach(p=>{left=Math.min(left,p.x);right=Math.max(right,p.x);top=Math.min(top,p.y);bottom=Math.max(bottom,p.y)});
 const circle=sel.path.circle,offset=circle&&sel.r.comb?Math.min(2850/circle.r,vh*.132,vw*.115):0;
 const sidePad=Math.min(48+offset,vw*.23),cap=Math.min(vh*.32,73+offset),foot=Math.min(vh*.27,54+offset);
 const fitScale=Math.min((vw-2*sidePad)/Math.max(1,right-left),(vh-cap-foot)/Math.max(1,bottom-top));
 if(!force&&xy({x:left,y:top}).x>=sidePad&&xy({x:right,y:bottom}).x<=vw-sidePad&&xy({x:left,y:top}).y>=cap&&xy({x:right,y:bottom}).y<=vh-foot)return;
 zoom=clamp(fitScale/baseScale(),.22,force?(circle?4:1.25):zoom);
 cx=(left+right)/2;cy=(top+bottom)/2-(cap-foot)/(2*zoom*baseScale());view()
}
function radiusVector(g){
 const {from,to,radius:r,minRadius:minR}=g.layout;
 const q=r>147&&r-minR>=3?-3:3;
 const trial={...g.r,radius:r+q},s=resolveLoop(from,to,trial);
 const p=fitBetween(s.A,s.B,{...trial,radius:s.radius}),m=loopGrip(p),orig=loopGrip(g.path);
 let x=(m.x-orig.x)/q,y=(m.y-orig.y)/q,w=Math.max(.4,x*x+y*y);
 return {x,y,w}
}
