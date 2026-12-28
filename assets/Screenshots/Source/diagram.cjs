const sharp=require('sharp'),fs=require('fs'),assert=require('node:assert/strict');
const W=1800,H=980;
const ink='#08392F',cream='#FFF4DB',gold='#FFC529',faded='#B9D2C5',mint='#80A799',line='#406A5D';
const round=n=>+n.toFixed(3);const xy=(x,y)=>round(x)+' '+round(y);
const path=(d,c,t,attrs='')=>'<path d="'+d+'" fill="none" stroke="'+c+'" stroke-width="'+t+'" '+attrs+'/>';
const text=(x,y,txt,size,c=cream,weight=400,align='start',attrs='')=>'<text x="'+x+'" y="'+y+'" font-size="'+size+'" fill="'+c+'" font-weight="'+weight+'" text-anchor="'+align+'" '+attrs+'>'+txt+'</text>';
const trace=a=>a.map(([x,y],i)=>(i?'L':'M')+xy(x,y)).join('');
const dot=(x,y,r,c,stroke,t=2.5)=>'<circle cx="'+round(x)+'" cy="'+round(y)+'" r="'+r+'" fill="'+c+'" stroke="'+stroke+'" stroke-width="'+t+'"/>';
// Both paths are 400 m long, turn through pi/2, and have the same peak curvature.
// Their unit tangents are integrated by Simpson quadrature in travel order.
const S=400,R=100,F=Math.PI/2,peak=106,Y=306,px=2.21,chartY=763;
function panel(cx,L){
 const plateau=R*F-L, A=(S-plateau-2*L)/2,B=A+L,C=B+plateau,D=C+L;
 const K=s=>s<A||s>D?0:!L?1:Math.min(1,(s-A)/L,(D-s)/L);
 function theta(s){const x=s-A;
 return -F/2 + (x<=0?0:s>=D?F:x<L?x*x/(2*L*R):s<=C?(x-L/2)/R:F-(D-s)**2/(2*L*R));}
 const tangent=(s,k)=>k===0?Math.cos(theta(s)):Math.sin(theta(s));
 function pos(s){const n=Math.max(2,2*Math.ceil(Math.abs(s-S/2)/.8)),h=(s-S/2)/n;
 return [0,1].map(k=>{let sum=0;for(let j=0;j<=n;j++)sum+=(j===0||j===n?1:j%2?4:2)*tangent(S/2+h*j,k);return (k?Y:cx)+px*h/3*sum;});}
 function out(s){let [x,y]=pos(s),angle=theta(s);return [x+peak*K(s)*Math.sin(angle),y-peak*K(s)*Math.cos(angle)];}
 const sample=(a,b,n,func)=>Array.from({length:n+1},(_,i)=>func(i===n?b:a+(b-a)*i/n));
 const change=L?[A,B,C,D]:[A,D],xs=s=>cx-348+s*696/S;
 const road=[pos(0),...sample(A,D,400,pos),pos(S)],rim=sample(A,D,400,out);
 const tip=pos(S/2);
 assert(Math.abs(theta(S)-theta(0)-F)<1e-12);assert(Math.abs((L+plateau)/R-F)<1e-12);
 assert(Math.abs(pos(0)[1]-pos(S)[1])<1e-7);
 assert(Math.abs(tip[1]-out(S/2)[1]-peak)<1e-6);
 const left=cx-363;
 let fig='<g id="'+(L?'Clothoid-transitions':'Circular-corner')+'">';
 fig+=text(left,85,L?'Clothoid transitions':'Circular corner',48,cream,650,'start','letter-spacing="-1.65"');
 fig+=text(left,133,L?'The bend tightens and unwinds gradually.':'The bend starts and ends abruptly.',29,faded);
 let grid='';for(let i=-9;i<=9;i++)for(let j=-4;j<=7;j++)grid+=dot(cx+i*39,Y+j*36,1.55,mint,'none',0);
 fig+='<g opacity=".33">'+grid+'</g>';
 const plot=L?[[0,0],[A,0],[B,1],[C,1],[D,0],[S,0]]:[[0,0],[A,0],[A,1],[D,1],[D,0],[S,0]];
 const pts=plot.map(([s,k])=>[xs(s),chartY-k*peak]);
 // Fine dashed guides tie each phase boundary to its true station on the plot.
 for(let s of change){let [x,y]=pos(s),x1=xs(s),y1=chartY-peak*K(s);fig+=path('M'+xy(x,y+11)+'L'+xy(x1,y1-10),mint,1.9,'stroke-dasharray="5 8" opacity=".7"');}
 const hull=[...sample(A,D,400,pos),...rim.slice().reverse()];fig+='<path d="'+trace(hull)+'Z" fill="'+gold+'" fill-opacity=".102"/>';
 let teeth='';for(let [a,b] of (L?[[A,B],[B,C],[C,D]]:[[A,D]])){const n=Math.round((b-a)/5);for(let i=0;i<=n;i++){let s=i===n?b:a+(b-a)*i/n;if(K(s)>0)teeth+='M'+xy(...pos(s))+'L'+xy(...out(s));}}
 fig+=path(teeth,gold,2.45)+path(trace(rim),gold,2.5);
 fig+=path(trace(road),cream,8,'stroke-linejoin="round" stroke-linecap="round"');
 for(let s of change)fig+=dot(...pos(s),6.8,ink,cream,3.3);
 fig+=text(left,614,'Curvature',27,cream,550);
 fig+=path('M'+xy(xs(0),chartY-peak)+'H'+xs(S)+'M'+xy(xs(0),chartY)+'H'+xs(S),line,1.8);
 for(let s=0;s<=S;s+=100){let x=xs(s);fig+=path('M'+xy(x,chartY)+'v11',mint,2);fig+=text(x,809,s+(s===400?' m':''),23,faded,400,'middle');}
 fig+='<path d="'+trace(pts)+'Z" fill="'+gold+'" fill-opacity=".115"/>';
 fig+=path(trace(pts),gold,5,'stroke-linejoin="round"');
 for(let s of change)fig+=dot(xs(s),chartY-peak*K(s),5.9,ink,gold,3);
 fig+='</g>';
 console.log({L,A,B,C,D,span:pos(S)[0]-pos(0)[0],y:pos(0)[1]});
 return fig;
}
let art='<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 '+W+' '+H+'" width="'+W+'" height="'+H+'" font-family="Helvetica Neue, Helvetica, Arial, sans-serif" role="img" aria-labelledby="diagramTitle diagramDescription"><title id="diagramTitle">Circular corner and clothoid transitions</title><desc id="diagramDescription">Each 400 m path turns 90 degrees and reaches a minimum radius of 100 m. The left plot jumps from zero curvature to 0.01 per metre at the circle, then back to zero at the exit. The right has a 100 m clothoid at either end of a shorter circular arc. Its curvature ramps linearly up and down. Teeth on the curves indicate the same curvature as the plots below.</desc>';
art+='<rect width="'+W+'" height="'+H+'" fill="'+ink+'"/>'+path('M900 56V816M80 857H1720',line,1.7);
art+=panel(448,0)+panel(1352,100);
art+=text(84,927,'Both turns are 90° with a minimum radius of 100 m.',28,cream,500);
let teeth='';for(let i=0;i<=7;i++)teeth+='M'+(1059+i*8)+' 927v-'+(4+3.4*i);art+=path(teeth,gold,2.7)+path('M1057 928H1117',cream,3.6);
art+=text(1143,927,'Longer teeth indicate a tighter bend.',28,cream,500);
art+='</svg>';
fs.writeFileSync('Noodle-Clothoids.svg',art);
(async()=>{const file=await sharp(Buffer.from(art),{density:144}).png().toBuffer();fs.writeFileSync('Noodle-Clothoids.png',file);await sharp(file).resize(1000).png().toFile('check.png')})()
