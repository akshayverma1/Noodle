// Local interaction harness. Canvas and browser elements are stubbed.
const fs=require('fs'),vm=require('vm'),assert=require('node:assert/strict');
const noop=()=>{};
const context=new Proxy({createLinearGradient:()=>({addColorStop:noop}),measureText:t=>({width:t.length*6})},{get:(t,p)=>p in t?t[p]:noop});
const elems=new Map()
function elem(id){
 if(!elems.has(id))elems.set(id,{id,clientWidth:1060,clientHeight:id==='chart'?142:590,getContext:()=>context,style:{},setAttribute:noop,focus:noop,setPointerCapture:noop,classList:{toggle:noop},getBoundingClientRect:()=>({left:0,top:0}),addEventListener:noop});
 return elems.get(id)
}
const env=vm.createContext({console,document:{getElementById:elem,createElement:elem,querySelectorAll:()=>[],querySelector:elem,addEventListener:noop},Path2D:class{constructor(){return context}},requestAnimationFrame:()=>1,matchMedia:()=>({matches:false}),window:{devicePixelRatio:1},ResizeObserver:class{observe(){}},setTimeout:noop,clearTimeout:noop,assert,confirm:()=>true})
for(let f of ['geometry','through','euler','loops','lanes','instruments','terrain','model','app'])vm.runInContext(fs.readFileSync(require('node:path').join(__dirname,'../../prototype',f+'.js'),'utf8'),env,{filename:f+'.js'})

module.exports=function exercise(test,fixtures){
 if(fixtures)env.projectFiles=fixtures;
 vm.runInContext(`
function evt(p){return {clientX:p.x,clientY:p.y,pointerId:1,button:0,preventDefault:()=>{}}}
function action(from,to=from){down(evt(xy(from)));if(from!==to)move(evt(xy(to)));up(evt(xy(to)));paint();profile()}

(${test.toString()})()`,env)
}
