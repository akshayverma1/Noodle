// World-space cartography. All sampling, including detail placement, is anchored
// in metres so the map stays still when the viewport changes.
(() => {
  'use strict';
  const {PI, sin, cos, sqrt, floor, ceil, max, min, imul} = Math;
  const TAU = 2 * PI;

  function randomAt(x, y) {
    let s = imul(x, 0x3b9aca07) ^ imul(y, 0x85ebca6b) ^ 0x4721ff;
    return () => {
      s = s + 0x6d2b79f5 | 0;
      let v = imul(s ^ s >>> 15, s | 1);
      v ^= v + imul(v ^ v >>> 7, v | 61);
      return ((v ^ v >>> 14) >>> 0) / 4294967296;
    };
  }

  // The river sits in a low, gently undulating valley.
  function river(y) {
    return -200 - .275*y + 32*sin(y*.0184) + 7*cos(y*.0374) + 2*sin(y*.079);
  }
  function radius(y) {
    const slope = (river(y+5)-river(y-5))*.1;
    return (21 + 2.2*sin(y*.051+1) + 2*cos(y*.028) + .8*sin(y*.114))
      * sqrt(1 + .8*slope*slope);
  }

  function contours(c, b, zoom) {
    const step = zoom < .6 ? 8 : zoom < 1.4 ? 5 : zoom < 3 ? 3 : 2;
    const left = floor(b.x0 / step) * step - step;
    const top = floor(b.y0 / step) * step - step;
    const n = ceil((b.x1-left)/step)+2;
    let a = new Float64Array(n), d = new Float64Array(n);
    const minor = new Path2D(), index = new Path2D();
    for (let y = top; y < b.y1+step*2; y += step) {
      const rx = river(y), warp = 16*sin(y*.022) + 4*sin(y*.051);
      for (let i=0; i<n; ++i) {
        const x = left+i*step;
        const u = x + warp + 3*cos(x*.037+y*.044);
        const v = y + 10*cos(x*.025) + 4*sin(x*.039-y*.045);
        const dx = (x-rx)/100;
        const valley = 1 - 1/(1+dx*dx);
        const h = 3.7*sin(.012*u-.006*v-1.3) + 2.85*cos(.016*v+.004*u+1.83)
          + 1.36*cos(.026*u+.013*v+.65) + .88*sin(.028*v-.021*u+1)
          + .18*sin(.055*u+.043*v) + .064*sin(.12*x-.072*y);
        d[i] = .325 + valley*(10.5 + h);
      }

      // Marching squares. One path per line weight avoids drawing darker
      // dots wherever adjacent cells meet.
      if (y > top) for (let i=1; i<n; ++i) {
        const p=a[i-1], q=a[i], r=d[i], s=d[i-1];
        const x = left+(i-1)*step;
        const hi = max(p,q,r,s);
        for (let k=floor(min(p,q,r,s))+1; k<=hi; ++k) {
          const path = k%5 ? minor : index;
          const north = (p<k)!==(q<k), east = (q<k)!==(r<k);
          const south = (r<k)!==(s<k), west = (s<k)!==(p<k);
          if (north) {
            path.moveTo(x + step*(k-p)/(q-p), y-step);
            if (east) path.lineTo(x+step, y-step*(r-k)/(r-q));
            else if (south) path.lineTo(x+step*(k-s)/(r-s),y);
            else path.lineTo(x,y-step*(s-k)/(s-p));
          } else if (east) {
            path.moveTo(x+step, y-step*(r-k)/(r-q));
            if (south) path.lineTo(x+step*(k-s)/(r-s),y);
            else path.lineTo(x,y-step*(s-k)/(s-p));
          }
          if (south && west) {
            path.moveTo(x+step*(k-s)/(r-s),y);
            path.lineTo(x,y-step*(s-k)/(s-p));
          }
        }
      }
      [a,d] = [d,a];
    }
    c.lineWidth = .71/zoom;
    c.strokeStyle = 'rgba(91,124,88,.145)';
    c.stroke(minor);
    c.lineWidth = 1/zoom;
    c.strokeStyle = 'rgba(91,124,88,.202)';
    c.stroke(index);
  }

  // Wooded patches have a diffuse scalloped edge and loose groups of crowns.
  // Leave open meadow across the centre of the initial view.
  const stands = [
    [-307,-103,81,52,-.72],[-232,-157,59,39,-.43],[-297,46,45,26,.22],
    [-107,137,63,34,-.50],[-57,171,39,22,.25],[-85,-88,33,16,-.67],
    [77,-167,88,39,.36],[162,-114,49,26,.48],[238,117,82,39,-.7],
    [310,50,57,56,.06],[120,165,31,16,.22],[283,-129,30,21,-.62],
    [-151,41,21,12,.72],[56,82,22,9,-.36],[240,-14,17,8,.52]
  ];
  function vegetation(c,b,z) {
    const canopy = [new Path2D(),new Path2D(),new Path2D()];
    const bases = new Path2D(), highlights = new Path2D();
    function crown(x,y,r,col) {
      bases.moveTo(x+r,y+r*.15);
      bases.arc(x,y+r*.15,r,0,TAU);
      const p=canopy[col];
      p.moveTo(x+r,y);
      p.arc(x,y,r,0,TAU);
      if (z>1 && r>2) {
        highlights.moveTo(x+.47*r,y-.22*r);
        highlights.arc(x-.19*r,y-.22*r,.66*r,0,TAU);
      }
    }
    for (let ix=floor((b.x0-120)/640); ix<=ceil((b.x1+120)/640); ++ix) {
      for (let iy=floor((b.y0-110)/380); iy<=ceil((b.y1+110)/380); ++iy) {
        const rng=randomAt(ix,iy);
        for (const [x,y,w,h,angle] of stands) {
          const cx=x+ix*640+(ix||iy?rng()*88-44:0);
          const cy=y+iy*380+(ix||iy?rng()*64-32:0);
          const a=angle+(ix||iy?rng()*1.5-.75:0);
          if(cx+w*1.7<b.x0||cx-w*1.7>b.x1||cy+w*1.7<b.y0||cy-w*1.7>b.y1) continue;
          const rnd=randomAt(floor(cx),floor(cy)), phase=rnd()*TAU;
          const ca=cos(a),sa=sin(a);
          const edge=t=>1+.15*sin(3*t+phase)+.12*cos(5*t-phase)+.07*sin(9*t)+.04*cos(15*t+phase)+.022*sin(23*t);
          c.save();
          c.translate(cx,cy);
          c.rotate(a);
          for (const m of [1.07,1,.89]) {
            c.beginPath();
            for (let i=0; i<104; ++i) {
              const t=i*TAU/104, k=edge(t)*m;
              c.lineTo(k*w*cos(t),k*h*sin(t));
            }
            c.closePath();
            c.fillStyle=m>1?'rgba(158,188,142,.08)':m===1?'rgba(149,181,135,.115)':'rgba(155,184,140,.09)';
            c.fill();
          }
          c.restore();
          const groups=ceil(w*h/165);
          for(let g=0;g<groups;++g) {
            const t=TAU*rnd(), k=sqrt(rnd())*edge(t)*1.04;
            const u=cos(t)*k*w,v=sin(t)*k*h;
            const px=cx+ca*u-sa*v, py=cy+sa*u+ca*v;
            const count=2+floor(5*rnd());
            for(let j=0;j<count;j++) {
              const az=rnd()*TAU, dist=3.9*sqrt(j);
              const tx=px+dist*cos(az), ty=py+dist*sin(az);
              const size=1.35+rnd()*2.12, color=floor(rnd()*3);
              if (size*z>.67 && Math.abs(tx-river(ty))>radius(ty)+3) crown(tx,ty,size,color);
            }
          }
        }
      }
    }
    c.fillStyle='rgba(88,122,86,.12)';
    c.fill(bases);
    for(let i=0;i<3;++i) {
      c.fillStyle=['#c6d9bf','#bcd1b7','#ccdcbf'][i];
      c.fill(canopy[i]);
    }
    c.fillStyle='rgba(242,250,216,.23)';
    c.fill(highlights);
  }

  function water(c,b,z) {
    const top=floor(b.y0/2)*2-8, bot=ceil(b.y1/2)*2+8;
    const left=[],right=[];
    for(let y=top;y<=bot;y+=2) {
      const x=river(y), w=radius(y);
      left.push(x-w+.53*sin(.25*y)+.27*cos(.54*y));
      right.push(x+w+.49*cos(.21*y)+.24*sin(.42*y));
    }
    // A pale margin of exposed gravel and two shallow shelves.
    function ribbon(inset,fill) {
      c.beginPath();
      for(let i=0;i<left.length;i++) c.lineTo(left[i]+inset,top+2*i);
      for(let i=right.length-1;i>=0;i--) c.lineTo(right[i]-inset,top+2*i);
      c.closePath();
      c.fillStyle=fill;
      c.fill();
    }
    ribbon(-2.1,'#d4dfcd');
    ribbon(-1.45,'#efedde');
    ribbon(0,'#98c5c3');
    ribbon(.55,'#c2dfd6');
    ribbon(1.9,'#b9dcd5');
    ribbon(4.2,'#afd6d1');

    const streaks = new Path2D();
    for(let j=floor((top-40)/36);j<=ceil(bot/36);j++) {
      const r=randomAt(j,991);
      for(let i=0;i<6;i++) {
        const y=j*36+r()*36, offset=(r()-.5)*1.61;
        const len=3+floor(10*r());
        for(let k=0;k<=len;k++) {
          const ty=y+2*k,tx=river(ty)+offset*radius(ty)+sin(.22*k+i)*.44;
          if(k===0) streaks.moveTo(tx,ty);
          else streaks.lineTo(tx,ty);
        }
      }
    }
    c.lineWidth=min(1.2,.88/z);
    c.strokeStyle='rgba(251,255,241,.37)';
    c.stroke(streaks);

    function islet(y,angle,rx,ry) {
      const x=river(y);
      c.save();
      c.translate(x,y);
      c.rotate(angle);
      for(const [pad,col] of [[2.3,'#c2dfd6'],[.9,'#f1ecd8'],[0,'#d7e3ca']]) {
        c.beginPath();
        for(let i=0;i<64;i++) {
          const t=i*TAU/64, f=1+.15*sin(t*3)+.055*sin(t*5);
          c.lineTo((rx+pad)*cos(t)*f,(ry+pad)*sin(t)*f);
        }
        c.closePath(); c.fillStyle=col; c.fill();
      }
      c.fillStyle='#bfd3b2';
      for(let i=-1;i<2;i++) {
        c.beginPath(); c.arc(i*1.1,i*ry*.23,rx*(i?.33:.5),0,TAU); c.fill();
      }
      c.restore();
    }
    for(let i=floor((top-30)/420);i<=ceil((bot+30)/420);i++) {
      for(const [dy,w,h] of [[-99,5.9,19],[124,3.6,11]]) {
        const y=i*420+dy;
        if(y>top-30&&y<bot+30) islet(y,Math.atan((river(y-9)-river(y+9))/18),w,h);
      }
    }
  }

  globalThis.drawTerrain = function drawTerrain(ctx,bounds,scale) {
    ctx.save();
    ctx.lineJoin='round';
    ctx.lineCap='round';
    ctx.fillStyle='#e4ebdf';
    ctx.fillRect(bounds.x0-1,bounds.y0-1,bounds.x1-bounds.x0+2,bounds.y1-bounds.y0+2);
    vegetation(ctx,bounds,scale);
    contours(ctx,bounds,scale);
    water(ctx,bounds,scale);
    ctx.restore();
  };
})();
