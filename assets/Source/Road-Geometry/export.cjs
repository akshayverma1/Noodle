const fs=require('fs'), pathLib=require('node:path');
const {rad,plus,minus,mul,len,unit,rot,perp,reverse,join,last,shift,trans,norm,offset,cum,slice,seg,align,hit,extent,minGap}=require('./geometry.cjs');
const {turbine,trumpet,roads,g,w}=require('./alignments.cjs');
const round=x=>Math.round(x*1000)/1000,pt=p=>p.map(round).join(',');
const path=a=>'M'+a.map(pt).join(' ');
const group=(s,o='')=>'<g '+o+'>'+s+'</g>';
const tr=(s,x,y)=>group(s,'transform="translate('+x+' '+y+')"');
const stroke=(a,width,col,op=1,extra='')=>a.length<2?'':'<path d="'+path(a)+'" stroke-width="'+width+'" stroke="'+col+'" opacity="'+op+'" '+extra+'/>';
const ink='#172011',char='#3e423a',shoulder='#bcb396',concrete='#d8d1be',asphalt='#666968',rim='#f8efcf',white='#fffeec';
function shadow(a,w,high=false){
 let h='';const n=high?1:.43;
 for(let [a0,off,dx,dy]of [[.079,9,3,5],[.12,4.9,2.7,4.4],[.22,2,2.5,4.1],[.24,0,1.5,3.1]])
  h+=tr(stroke(a,w+off*n,ink,a0),n*dx,n*dy);
 return h;
}
const trunk=a=>({a,w,main:true}),ramp=(a,w=7.7)=>({a,w,main:false});
function layers(rs,isBridge=false){
 let h='';
 for(const {a,w}of rs)h+=shadow(isBridge?slice(a,6,last(cum(a))-6):a,w+1.8,isBridge);
 for(const {a,w}of rs)h+=stroke(a,w+3,char,.82)+stroke(a,w+2.1,isBridge?concrete:shoulder)+stroke(a,w+.5,isBridge?'#6e6e63':'#555a51');
 for(const {a,w}of rs)h+=stroke(a,w,isBridge?'#707371':asphalt);
 return h;
}
function marked(rs,isBridge=false){
 const grid=new Map;
 rs.forEach(({a,w},k)=>{
  for(const [x,y]of a){
   let id=Math.floor(x/12)+4096*Math.floor(y/12);
   if(!grid.has(id))grid.set(id,[]);
   grid.get(id).push([x,y,k,(w/2-.87)**2]);
  }
 });
 function clear([x,y],id){
  let X=Math.floor(x/12),Y=Math.floor(y/12);
  for(let i=X-1;i<=X+1;i++)for(let j=Y-1;j<=Y+1;j++){
    let points=grid.get(i+4096*j);if(!points)continue;
    for(let [px,py,k,rr]of points)if(id!==k&&(px-x)**2+(py-y)**2<rr)return false;
  }
  return true;
 }
 let h=layers(rs,isBridge);
 rs.forEach(({a,w,main,phase=0},id)=>{
  for(let m of [-1,1]){
   let col=main&&m<0?rim:white;
   let chunk=[];
   const end=()=>{if(chunk.length>1&&len(minus(chunk[0],last(chunk)))>1)h+=stroke(chunk,main?.76:.69,col,main?.80:.79);chunk=[];};
   for(let p of offset(a,m*(w/2-.84))){
    if(isBridge||clear(p,id))chunk.push(p);else end();
   }
   end();
   if(isBridge)h+=stroke(offset(a,m*(w/2+.57)),.76,'#fcf5d9',.88);
  }
  if(main)h+=stroke(a,.88,white,.86,'stroke-dasharray="4.9 6.9" stroke-dashoffset="'+phase+'"');
  if(isBridge)for(let i of [2,a.length-3]){
    const n=mul(norm(a,i),w/2+.75);
    h+=stroke([plus(a[i],n),minus(a[i],n)],.76,'#383733',.46);
  }
 });
 return h;
}
function car(a,d,c='#e1ede5',w=11.4,dist=2.5){
 let ds=cum(a),i=ds.findIndex(x=>x>=d); if(i<=0)return '';
 let p=plus(a[i],mul(norm(a,i),dist)),q=minus(a[i],a[i-1]);
 const body='<rect x="-5.9" y="-2.65" width="11.8" height="5.3" rx="1.5" fill="#131811" opacity=".57" transform="translate(.9 1.45)"/><rect x="-5.6" y="-2.52" width="11.2" height="5.04" rx="1.3" fill="'+c+'"/><rect x="-3.62" y="-2.09" width="7.15" height="4.18" rx="1.13" fill="#344449"/><rect x="-2.45" y="-2.09" width="4.03" height="4.18" rx=".55" fill="'+c+'"/><path d="M-4 -1.83H3.4" stroke="#fff" opacity=".74" stroke-width=".62"/><path d="M4.65 -1.6V1.6" stroke="#fff8d7" stroke-width=".77"/><path d="M-5 -1.8V1.8" stroke="#b3311a" stroke-width=".65"/>';
 return group(body,'transform="translate('+pt(p)+') rotate('+round(Math.atan2(q[1],q[0])*180/Math.PI)+') scale('+(w/11.2)+')"');
}
function grove(x,y,rad,seed){
 let u=seed;
 const rand=()=>{u=(Math.imul(1664525,u)+1013904223)>>>0;return u/4294967296};
 const dot=(x,y,r,c,a=1)=>'<circle cx="'+round(x)+'" cy="'+round(y)+'" r="'+round(r)+'" fill="'+c+'" opacity="'+a+'"/>';
 let h='',pack=[];
 for(let [cx,cy,r]of rad){
  const shade='#11270e';let t='';
  for(let [dx,dy,s,al]of[[.84,.76,1.45,.09],[.84,.76,1.27,.16],[.86,.74,1.06,.28],[.29,.36,1.14,.26]])h+=dot(x+cx+r*dx,y+cy+r*dy,r*s,shade,al);
  t+=dot(0,0,.9*r,'#24410e');
  for(let k=0;k<84;k++){
    const a=rand()*6.283,d=Math.sqrt(rand())*(k<33?.86:.77),xx=d*Math.cos(a),yy=d*Math.sin(a),sz=(k<33?.17:.07)+.17*rand();
    let l=Math.max(0,Math.min(1,.51-.34*(xx+yy)+(rand()-.50)*.7-.17*d));
    const pal=['#193610','#25460f','#325314','#496414','#587717','#68851c','#809921','#93a02d','#a3ad34'];
    t+=dot(xx*r,yy*r,sz*r,pal[Math.floor(l*8)],.94);
    if(rand()<.3)t+=dot((xx-.35*sz)*r,(yy-.40*sz)*r,sz*r*.62,'#b4bc32',.38);
  }
  pack.push(tr(t,x+cx,y+cy));
 }
 return h+pack.join('');
}
function draw(){
 const top=turbine(),bot=trumpet(),H=roads(top.X),V=roads(top.Y),B=roads(bot.X);
 let h=grove(470,747,[[0,0,9],[14,-6,6],[-9,9,5],[22,9,3.2]],405)+grove(503,763,[[0,0,5],[8,0,3.1]],53)+grove(268,853,[[0,0,7.7],[17,4,5.6],[7,15,4],[-17,10,3.6]],145)+grove(655,898,[[0,0,8.3],[15,-5,6],[19,7,4],[-3,13,3.5]],311)+grove(434,117,[[0,0,8.1],[9,-7,5],[21,-2,3.7]],529)+grove(114,207,[[0,0,6],[4,12,3.8]],586);
 const trees=h;h=marked([...H,...V].map(trunk).concat([...top.direct,...top.fly].map(a=>ramp(a))));
 let vSpan=V.map(a=>{const phase=cum(a)[a.findIndex(p=>len(minus(p,top.origin))<=24)];return {...trunk(a.filter(p=>len(minus(p,top.origin))<=24)),phase}});
 h+=marked(vSpan,true);
 for(let a of top.fly)h+=marked([ramp(slice(a,191,239))],true);
 for(let a of top.fly)h+=marked([ramp(slice(a,60,160))],true);
 h+=car(H[0],163,'#f44028',11.9)+car(H[1],472,'#f5f6ee',11.6)+car(V[0],416,'#51a9df',11.6)+car(H[1],252,'#ffdb62',11.4);
 const topR=h;h=marked(B.map(trunk).concat(bot.fly.map(a=>ramp(a,9.15)),bot.direct.map(a=>ramp(a,7.8))));
 const decks=[-1,1].map(m=>ramp(seg(bot.f([6.8*m,-37]),bot.f([6.8*m,38])),9.15));
 h+=marked(decks,true);
 h+=car(B[0],210,'#79b8e8',11.7)+car(B[1],897,'#f24328',12.2)+car(B[0],1518,'#f5f5e6',12)+car(B[1],281,'#82bede',11.1)+car(bot.fly[0],291,'#efefdc',11.2,0);
 return [trees,topR,h];}
const namespace='xmlns="http://www.w3.org/2000/svg" xmlns:inkscape="http://www.inkscape.org/namespaces/inkscape" xmlns:xlink="http://www.w3.org/1999/xlink"';
const groupNames=['Tree clusters','Turbine','Trumpet'];
const layersOut=draw().map((body,i)=>'<g id="'+groupNames[i].replaceAll(' ','-')+'" inkscape:groupmode="layer" inkscape:label="'+groupNames[i]+'" fill="none" stroke-linejoin="round">'+body+'</g>');
const svg='<svg '+namespace+' width="1672" height="941" viewBox="0 0 1672 941" >'+layersOut.join('')+'</svg>';
const target=pathLib.resolve(process.argv[2]||'Roads-new.svg');
fs.writeFileSync(target, svg, {flag:'wx'});
console.log('Created '+target);
