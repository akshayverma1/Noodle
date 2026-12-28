const fs=require('fs'), path=require('path');
const sharp=require('sharp');
const {rad,plus,minus,mul,len,unit,perp,reverse,join,last,trans,norm,offset,cum,slice,seg,align,hit,extent}=require('./geometry.cjs');
const {trumpet,roads,sweeps}=require('./alignments.cjs');
const {stroke:S,pt,group:G,tr:T,marked,car,grove,round,ramp}=require('./artist.cjs');
const {PI,sin,cos,hypot,abs,sqrt}=Math;
process.chdir(__dirname);
const button=fs.readFileSync('button.svg','utf8').replace(/<svg[^>]*>/,'').split('</svg>')[0];
const names=['Charlotte-inspired turbine','Freehand','Connect','Parallel','Split and merge','Ramps','Best-fit loop','Move','Smooth'];
let rand=1;const r=()=>((rand=(Math.imul(1664525,rand)+1013904223)>>>0)/4294967296);
const circ=([x,y],rr,fill,s='none',sw=0,o=1)=>'<circle cx="'+x+'" cy="'+y+'" r="'+rr+'" fill="'+fill+'" stroke="'+s+'" stroke-width="'+sw+'" opacity="'+o+'"/>';
const box=(x,y,w,h,rx,f,a=1)=>'<rect x="'+x+'" y="'+y+'" width="'+w+'" height="'+h+'" rx="'+rx+'" fill="'+f+'" opacity="'+a+'"/>';
const text=(x,y,str,size=23,color='#ffffff',anc='start',bold=600)=>'<text font-family="Helvetica Neue, Arial, sans-serif" font-size="'+size+'" font-weight="'+bold+'" text-anchor="'+anc+'" fill="'+color+'" x="'+x+'" y="'+y+'">'+str+'</text>';
const dark='#142432',sky='#3acdfd',ice='#defaff',gold='#ffcf47';
const dash=(a,n,col,pat,op=1)=>S(a,n,col,op,'stroke-dasharray="'+pat+'"');
const knob=(p,rr=11)=>circ(p,rr+3,dark,'none',0,.54)+circ(p,rr,sky,'#fff',3)+circ(p,rr*.3,'#fff');
const pointer=([x,y])=>T('<path d="M0 0L7 31L13 23L21 35L27 31L19 19L29 17Z" fill="white" stroke="#112334" stroke-width="2.3"/>',x+4,y+5);
const ui=(tool,caption='',size=151,val=0)=>{
 const w=size+70,h=caption?104:60;
 let u=box(0,4,w,h,13,'#101e20',.26)+box(0,0,w,h,13,dark,.96)+G(button,'transform="translate(9 9) scale(0.0335)"')+text(64,39,tool,24);
 if(caption) u+=S([[14,57],[w-14,57]],1,'#95a8bb',.4)+text(16,87,caption,19,'#e7f3ff','start',500)+text(w-16,87,val,19,sky,'end');
 return T(u,22,22);
};
const dist=a=>last(cum(a));
const styl=(a,w=31,n=2)=>({a,w,n});
const cars=['#fff3dd','#e6f0ee','#e25233','#ebc04f','#90c5d0','#e4dfdb','#334654','#d5e2e3'];
function pave(routes){
 let h='';
 for(let [dx,dy,pad,o] of [[3,5,11,.13],[2,4,7,.24],[1,2,5,.32]])for(let {a,w} of routes)h+=T(S(a,w+pad,'#22321b',o),dx,dy);
 for(let [col,add] of [['#484834',5.4],['#cac3a6',4],['#484d4a',1.3],['#676b6a',0]])for(let {a,w} of routes)h+=S(a,w+add,col);
 const near=routes.map(({a})=>a.filter((p,i)=>i%5===0));
 for(let [i,{a,w,n}] of routes.entries()){
  const l=w-5.6;
  for(let k=0;k<n;k++){
   const mid=(k+.5-n/2)*l/n;
   for(let j of [-1,1])h+=S(offset(a,mid+j*l/n*.215),l/n*.21,'#353b42',.115);
  }
  for(let k=0;k<=n;k++){
   let edge=k===0||k===n, chunk=[];
   const flush=()=>{if(chunk.length>1)h+=edge?S(chunk,1.52,k===0&&n>1?'#fff0bd':'#fffee8',.9):dash(chunk,1.35,'#fffdf1','11 17',.94);chunk=[]};
   let edgePath=offset(a,l*(k/n-.5));
   if(edge && routes[i].bend){
    const [enter,leave]=routes[i].bend;
    const before=offset(enter,l*(k/n-.5)),after=offset(leave,l*(k/n-.5));
    if(!k){
     const cut=hit(before,after)[0];
     if(cut)edgePath=[...slice(before,0,cut.s),cut.p,...slice(after,cut.t,dist(after))];
    }else edgePath=join(before,align(last(before),0,[[-79,l/2*rad(79),0]]),after);
   }
   for(let p of edgePath){
    if(edge && near.some((arr,j)=>j!==i && arr.some(q=>(p[0]-q[0])**2+(p[1]-q[1])**2<(routes[j].w/2-2.8)**2)))flush();else chunk.push(p);
   }
   flush();
  }
 }
 return h;
}
function preview(a,w=31){
 let h=S(a,w+6,'#083954',.56)+S(a,w+3,ice,.98)+S(a,w,'#14baf4',.97)+S(a,w-8,'#169edb',.94)+dash(a,1.6,'#eafdff','10 16',.94);
 return h;
}
function plot(x0,x1,f,step=.8){
 let n=Math.ceil((x1-x0)/step);
 return Array.from({length:n+1},(_,i)=>{let x=x0+(x1-x0)*i/n;return [x,f(x)]});
}
const smooth=t=>(t=Math.max(0,Math.min(1,t)),t**3*(10+t*(-15+6*t)));
const place=(a,c=[480,270],d=0,z=1)=>a.map(trans(c,d,z));
const axis=([x,y],deg=0)=>seg([x-1100,y-1100*Math.tan(rad(deg))],[x+1100,y+1100*Math.tan(rad(deg))]);
let treeDefs;
function woods(routes,list,seed){
 rand=seed;
 let all=[],ex=routes.map(({a,w})=>({a:a.filter((p,i)=>i%6===0),w:w/2+3}));
 for(let [cx,cy,rx,ry,n,rs=12] of list)for(let i=0;i<n;i++){
  let a=r()*PI*2,d=sqrt(r()),x=cx+rx*cos(a)*d,y=cy+ry*sin(a)*d,sz=rs*(.5+r()*.8);
  if(x<-35||x>995||y<-35||y>575)continue;
  if(ex.some(u=>u.a.some(([j,k])=>(j-x)**2+(k-y)**2<(u.w+sz*1.6)**2)))continue;
  if(all.some(([j,k,s])=>(j-x)**2+(k-y)**2<((s+sz)*.46)**2))continue;
  all.push([x,y,sz,Math.floor(r()*8)]);
 }
 return all.sort((a,b)=>a[1]-b[1]).map(([x,y,sz,i])=>'<use xlink:href="#oak'+i+'" transform="translate('+round(x)+' '+round(y)+') scale('+round(sz/10)+')"/>').join('');
}
const extent0=[[-20,530,190,125,42],[973,1,170,100,32],[703,525,104,59,13]];
let surfaces={};
function draw(no,rs,plants,h,over='',auto=true){
 const key=String(no).padStart(2,'0');
 const body=(auto?woods(rs,plants,5003+no*678):'')+h+over;
 surfaces[key]={name:names[no-1],alignments:rs.map(({a,w,n,tag})=>({width:w,lanes:n,role:tag,points:a.filter((p,i)=>i%5===0||i===a.length-1).map(p=>p.map(round))}))};
 return {key,body};
}
function turbine(){
 const f=trans([480,270],26,2.25);
 const axes=[seg([-395,0],[395,0]),seg([0,-360],[0,360])].map(roads);
 const fan=a=>[0,90,180,270].map(rot=>place(a,[0,0],rot));
 const inner=fan(sweeps.innerSweep),outer=fan(sweeps.outerSweep);
 const trunk=a=>({a,w:11.8,main:true});
 const base=[...axes.flat().map(trunk),...outer.map(a=>ramp(a,6.5)),...inner.map(a=>ramp(a,6.5))];
 let h=marked(base);
 for(let [k,a] of axes.flat().entries()){
  let c=dist(a)/2;
  for(let [i,x] of [-193,-155,-114,-89,-65,-21,5,36,85,111,164,197].entries()){
    if(abs(x)<51)continue;
    h+=car(a,c+x+(k*6+i*2)%14,cars[(k+i)%8],6.25,(i%2?1:-1)*2.5);
  }
 }
 h+=marked(axes[1].map(a=>({...trunk(a.filter(p=>len(p)<24)),phase:336})),true);
 for(let a of inner)h+=marked([ramp(slice(a,191,239),6.5)],true);
 for(let a of inner)h+=marked([ramp(slice(a,60,160),6.5)],true);
 for(let [i,a] of inner.entries())h+=car(a,[89,131,121,74][i],cars[3+i],6.6,0)+car(a,213+2*i,cars[i+1],6.6,0);
 for(let [i,a] of outer.entries())h+=car(a,[107,191,140,176][i],cars[i],6.4,0);
 h+=car(axes[1][0],353,cars[0],6.3,2.5)+car(axes[1][1],369,cars[2],6.4,-2.4);
 const banks=[[79,190,180,240,330,11],[847,338,188,290,393,11],[517,8,456,89,173,9],[451,521,428,85,201,9],[404,234,266,219,133,7.2],[570,240,250,169,109,6.3]];
 return draw(1,base.map(({a,w,main})=>({a:a.map(f),w:w*2.25,n:main?2:1})),banks,G(h,'transform="translate(480 270) rotate(26) scale(2.25)"'));
}
function freehand(){
 const a=align([-10,410],0,[[0,60],[-81,186,78],[116,246,92],[-111,205,81],[118,240,88],[0,100]]);
 const path0=a.map(([x,y])=>[1.22*x+2,y+19]);
 const pre=slice(path0,0,503),tail=slice(path0,502,2000),rs=[styl(pre),{...styl(tail),tag:'preview'}];
 return draw(2,rs,[[167,6,195,111,48],[499,524,220,123,55],[957,433,110,173,50],[836,72,80,63,9],[89,204,60,54,8]],pave([rs[0]])+preview(tail)+knob(tail[0],9)+knob(last(tail))+pointer(last(tail)),ui('Freehand','',123));
}
function connect(){
 const a=align([229,390],8,[[0,15],[-82,288,98],[67,251,84],[0,10]]);
 const rs=[styl(axis(a[0],8),36),styl(axis(last(a),-7),36),{...styl(a),tag:'preview'}];
 return draw(3,rs,[[74,230,109,88,39],[835,477,156,89,34],[513,533,104,58,17],[920,181,104,65,25]],pave(rs.slice(0,2))+car(rs[0].a,1574,cars[2],16,-7)+car(rs[1].a,922,cars[0],16,7)+preview(a)+knob(a[0])+knob(last(a))+pointer(last(a)),ui('Connect','',119));
}
function parallel(){
 const a=align([-30,312],-5,[[0,35],[-22,120,48],[54,226,79],[-27,158,58],[0,178]]),corner=last(a);
 const b=align(corner,-79,[[0,490]]);
 const d=109,outer=align(plus(corner,[0,d]),0,[[-79,d*rad(79),0]]);
 const base=join(a,b),parallel=join(offset(a,d),outer,offset(b,d));
 const rs=[{...styl(base),bend:[a,b]},{...styl(parallel),tag:'preview'}];
 const dim=T(G(S([[507,343],[507,410]],2,ice)+S([[500,351],[507,last(a)[1]+22],[514,351]],2,ice)+S([[500,402],[507,410],[514,402]],2,ice)+box(518,360,72,32,7,dark,.91)+text(554,383,'32 m',19,ice,'middle')),0,last(a)[1]-321.5);
 return draw(4,rs,[[350,78,156,84,46],[959,416,140,186,71],[249,541,208,82,52],[67,164,63,53,11]],pave(rs.slice(0,1))+preview(parallel)+dim,ui('Parallel','Offset',144,'32 m'));
}
function split(){
 const main=plot(-620,620,x=>17.8+97*smooth((403-abs(x))/337));
 const a=place(main,[480,270],-11),b=reverse(place(main.map(([x,y])=>[x,-y]),[480,270],-11));
 const rs=[styl(a,33),styl(b,33)],islet=[[480,270,208,73,190,16],[491,273,155,62,22,24],[346,305,100,34,25,13],[618,233,105,42,25,12]];
 let h=pave(rs);
 for(let [i,p] of [a,b].entries())for(let [j,x] of (i?[206,394,637,732,782,918,1024]:[252,282,411,692,894,939,1104]).entries())h+=car(p,x,cars[(i*3+j)%8],16,j%3===0?-6.5:6.5);
 return draw(5,rs,[...islet,[-5,28,290,137,87],[881,548,234,126,81],[618,1,94,43,15],[199,506,60,55,9]],h);
}
function ramps(){
 const R=a=>place(a,[480,270],-10);
 const base=R(seg([-620,0],[620,0]));
 const on=R(plot(-560,-10,x=>15+26*smooth((-10-x)/150)+211*(Math.max(0,(-x-209)/303)**2.25)));
 const off=R(plot(10,560,x=>-15-26*smooth((x-10)/150)-211*(Math.max(0,(x-209)/303)**2.25)));
 const rs=[styl(base,54,3),styl(on,22,1),styl(off,22,1)];
 let h=pave(rs);
 for(let [i,x] of [208,263,343,426,465,582,670,733,760,932,1038].entries())h+=car(base,x,cars[(2*i+1)%8],19,[-16,0,16,0,-16][i%5]);
 h+=car(on,315,cars[0],18,0)+car(off,248,cars[2],19,0)+car(off,373,cars[1],19,0);
 return draw(6,rs,[[60,45,243,123,64],[315,191,90,48,11],[852,535,249,152,63],[613,464,80,61,12]],h);
}
function loop(){
 const {inner}=trumpet(),cx=340,cy=379,factor=2.38;
 const entry=reverse(inner.map(([x,y])=>[cx-x*factor,cy+y*factor]));
 const corner=entry.slice(entry.findIndex(p=>p[1]<=cy-93));
 const feed=seg([cx+6.8*factor,590],corner[0]);
 const west=reverse(seg([-40,cy-19],[1010,cy-19])),east=seg([-40,cy+19],[1010,cy+19]);
 const pair=[styl(west,31),styl(east,31)];
 const oblique=seg([392,-129],[1142,621]);
 const left=align([cx-6.8*factor,600],-90,[[0,295],[-90,282,78],[0,200]]);
 const spans=[styl(left,23,1),styl(feed,23,1)];
 const rs=[...pair,...spans,styl(oblique,27),{...styl(corner,22,1),tag:'preview'}];
 let h=pave(pair)+car(east,177,cars[0],15,6)+car(east,756,cars[2],16,-6)+car(west,225,cars[1],16,-6);
 const crossing=a=>a.filter(p=>p[1]>313&&p[1]<450);
 for(let {a,w}of [...spans,rs[4]])h+=T(S(crossing(a),w+17,'#1f251a',.39),7,10)+T(S(crossing(a),w+9,'#1f251a',.46),6,8);
 h+=pave(spans)+pave([rs[4]])+car(oblique,380,cars[5],14,5)+car(left,380,cars[6],14,0);
 for(let {a,w}of [...spans,rs[4]])for(let d of [-1,1])h+=S(offset(crossing(a),d*(w/2+1)),2.8,'#eff1df');
 h+=preview(corner,22)+knob(corner[0])+knob(last(corner))+pointer(last(corner));
 return draw(7,rs,[[915,54,185,143,71],[428,530,122,64,28],[37,289,143,58,30],[696,120,86,62,12],[75,490,117,62,20]],h,ui('Best-fit loop','',155));
}
function move(){
 const fy=x=>342-220*smooth((x-480)/449)-76*smooth((x-51)/349)+76*smooth((x-411)/309);
 const old=plot(-40,1000,fy),fresh=plot(-40,1000,x=>fy(x)-170*Math.exp(-((x-438)**2)/34450)*smooth((x-14)/155)*smooth((890-x)/155));
 let rs=[styl(fresh,36),{...styl(old,36),tag:'before'}];
 const a=[438,fy(438)],b=[438,fy(438)-170],arrow=[[438,a[1]-14],[438,b[1]+26]];
 const head=[[426,b[1]+40],[438,b[1]+25],[450,b[1]+40]];
 let h=S(old,40,'#0b3637',.34)+S(old,34,'#eaf4fa',.31)+dash(old,3.5,'#fff','12 11',.93);
 h+=S(fresh,47,'#0e5469',.83)+S(fresh,44,sky)+pave(rs.slice(0,1));
 for(let u of [arrow,head])h+=S(u,8,'#22303a',.52);
 for(let u of [arrow,head])h+=S(u,4.6,'#ffffff');
 h+=circ(a,9,'#385868','#fff',3)+knob(b,13)+pointer([b[0]+5,b[1]-4]);
 return draw(8,rs,[[23,19,160,144,39],[524,523,237,98,42],[912,314,111,106,31],[826,-9,112,63,24],[152,456,40,44,6]],h,ui('Move','Stiffness',152,'60%'));
}
function smoothRoad(){
 const knots=[[-30,176],[98,176],[169,146],[210,70],[258,38],[303,75],[351,72],[363,104],[449,202],[504,185],[558,208],[608,125],[660,77],[700,79],[757,34],[783,81],[821,79],[896,168],[1000,165]];
 const base=plot(-30,1000,x=>{
 const k=Math.max(1,knots.findIndex(p=>p[0]>=x)),[u,v]=knots[k-1],[p,q]=knots[k];return v+(x-u)/(p-u)*(q-v)});
 function blur(z){
 const wt=Array.from({length:z*6+1},(_,i)=>Math.exp(-.5*((i-3*z)/z)**2)),sum=wt.reduce((a,b)=>a+b);
 return base.map(([x],i)=>[x,wt.reduce((s,w,j)=>s+w*base[Math.max(0,Math.min(base.length-1,i+j-3*z))][1],0)/sum]);
 }
 const before=blur(6),after=blur(47),plant=[[56,-10,182,92,51,10],[263,248,145,40,19,9],[536,22,98,39,14,9],[743,231,85,44,14,10],[979,3,100,79,28,10]];
 const trees=woods([styl(before,26),styl(after,26)],plant,562);
 let h='<defs><clipPath id="half"><rect width="960" height="267"/></clipPath></defs>';
 for(let [k,a]of [before,after].entries())h+=T(G(trees+pave([styl(a,26)])+box(19,17,k?88:104,42,9,dark,.96)+text(k?63:71,46,k?'After':'Before',22,'#fff','middle'),'clip-path="url(#half)"'),0,k*273);
 h+=box(0,267,960,6,0,'#102f27');
 return draw(9,[{...styl(before,26),tag:'before'},{...styl(after,26),tag:'after'}],[],h,'',false);
}
async function main(){
 const cachedTrees=[];
 for(let t=0;t<8;t++){
  const s='<svg xmlns="http://www.w3.org/2000/svg" width="144" height="144" viewBox="-13 -13 37 37">'+grove(0,0,[[0,0,10]],456+t*432)+'</svg>';
  const texture=await sharp(Buffer.from(s)).png().toBuffer();
  cachedTrees.push('<image id="oak'+t+'" x="-13" y="-13" height="37" width="37" xlink:href="data:image/png;base64,'+texture.toString('base64')+'"/>');
 }
 treeDefs='<defs>'+cachedTrees.join('')+'</defs>';
 fs.mkdirSync('out',{recursive:true});
 fs.mkdirSync('raw',{recursive:true});
 const meadow=await sharp('meadow.png').extract({left:293,top:160,width:1088,height:612}).resize(1440,810).modulate({saturation:.77,brightness:.98}).toBuffer();
 const ground=await sharp(meadow).resize(1920,1080).png().toBuffer();
 const background=await sharp(meadow).extract({left:0,top:207,width:1440,height:400}).resize(1920,534).png().toBuffer();
 for(let [i,fn]of [turbine,freehand,connect,parallel,split,ramps,loop,move,smoothRoad].entries()){
 const {key,body}=fn();
 if(process.argv.length>2&&!process.argv.slice(2).includes(key))continue;
 const svg='<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="1920" height="1080" viewBox="0 0 960 540"><title>'+names[i]+'</title><g fill="none" stroke-linejoin="round">'+treeDefs+body+'</g></svg>';
 const base=await sharp(ground).flop(i%2===0).flip(i%3===1).png().toBuffer();
 const layers=i===8?[{input:background,top:0,left:0},{input:background,top:546,left:0}]:[];
 const comp=await sharp(base).composite([...layers,{input:Buffer.from(svg),left:0,top:0}]).png().toBuffer();
 await sharp(comp).resize(960).removeAlpha().png().toFile('out/'+key+'.png');
 console.log(key,names[i]);
 }
 fs.writeFileSync('out/shot-plans.json',JSON.stringify({description:'Approximate centreline coordinates in 960 by 540 screen pixels, positive Y down. The Smooth views each use a local 960 by 267 frame. Plan references only. No elevation or game metadata.',frames:surfaces}));
}
main().catch(e=>{console.error(e);process.exitCode=1});
