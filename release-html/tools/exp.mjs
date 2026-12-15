// node exp.mjs <map> <seeds> <build> <night> [weapon] [perks,] [muts,]
// build: good | casual | mono:<kind>:<branch> | towerlord | farmonly
// night: lead (follow+charge, good bot) | follow (no charge) | guard (lord hunts, army guards, no charge) | guardcharge | idle (lord at keep, guard) | casual
import { newRun, step, command, mapOf, plotOpen, costOf, DT } from '../src/sim.js';
import { botDay } from '../src/bot.js';
import { BUILD, KEEP, ENEMY } from '../src/data.js';
const [mi, seeds, build, night, weapon='sword', perks='', muts=''] = process.argv.slice(2);
const dist = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);
function entries(st){ return (st.preview||[]).map(p=>{const pts=mapOf(st).lanes[p.lane].pts; const [x,y]=pts[Math.max(0,pts.length-2)]; return {x,y};}); }
function near(st, pt){ let b=null,bd=1e9; for(const p of st.plots){ if(p.b||!plotOpen(st,p))continue; const d=dist(p,pt); if(d<bd){bd=d;b=p;} } return b; }
function monoDay(st, kind, branch, farms=true){
  const es = entries(st); let g=0;
  const cnt=(k)=>st.plots.filter(p=>p.b&&p.b.kind===k).length;
  while(g++<40){
    let did=false;
    const unc = kind==='none'?[]:es.filter(e=>!st.plots.some(p=>p.b&&p.b.kind===kind&&dist(p,e)<16));
    if(unc.length){ const p=near(st,unc[0]); if(p) did=command(st,{type:'build',plot:p.id,kind}).ok; }
    const nf = cnt('farm');
    if(!did && farms && nf < Math.min(5,1+Math.floor(st.night*0.7)) && st.night < mapOf(st).nights-1){ const p=near(st,mapOf(st).keep); if(p) did=command(st,{type:'build',plot:p.id,kind:'farm'}).ok; }
    if(!did && st.keep.lv<3 && st.night>=3+(st.keep.lv-1)*3) did=command(st,{type:'keep'}).ok;
    if(!did){ const ups=st.plots.filter(p=>p.b&&p.b.lv<3&&p.b.lv<st.keep.lv+1).sort((a,b)=>a.b.lv-b.b.lv||(a.b.kind==='farm')-(b.b.kind==='farm')); for(const p of ups){ if(command(st,{type:'upgrade',plot:p.id,branch:p.b.kind==='farm'?undefined:branch}).ok){did=true;break;} } }
    if(!did && kind!=='none' && st.gold>20){ const p=near(st, es[g%Math.max(1,es.length)]||mapOf(st).keep); if(p) did=command(st,{type:'build',plot:p.id,kind}).ok; }
    if(!did) break;
  }
  command(st,{type:'night'});
}
function nightAct(st, mode){
  st.input.x=0; st.input.y=0;
  const L=st.lord; if(L.dead) return; const k=mapOf(st).keep;
  if(mode==='idle') return;
  if(mode==='casual'){ const e=st.enemies.filter(q=>!q.dead).sort((a,b)=>dist(a,k)-dist(b,k))[0]; if(e&&dist(e,k)<20){const dx=e.x-L.x,dy=e.y-L.y,d=Math.hypot(dx,dy); if(d>2){st.input.x=dx/d;st.input.y=dy/d;}} return; }
  let best=null,bd=1e9; for(const e of st.enemies){ if(e.dead)continue; const d=dist(e,k)+(ENEMY[e.t].fly?-4:0); if(d<bd){bd=d;best=e;} }
  if(!best) return;
  const dx=best.x-L.x,dy=best.y-L.y,d=Math.hypot(dx,dy);
  if(d>3){st.input.x=dx/d;st.input.y=dy/d;}
  if((mode==='lead'||mode==='guardcharge') && d<9 && st.order.chargeCd<=0){ command(st,{type:'charge'}); if(mode==='guardcharge') command(st,{type:'mode',mode:'guard'}); }
  if(L.hp<L.maxHp*0.3){st.input.x=(k.x-L.x)/10;st.input.y=(k.y-L.y)/10;}
}
const res=[];
for(let s=1;s<=+seeds;s++){
  const st=newRun(+mi,{seed:s,weapon,perks:perks?perks.split(','):[],muts:muts?muts.split(','):[],diff:process.env.DIFF||'normal'});
  const per=[]; let cur=null; let empty=0, tot=0, lordFar=0, killG=0, dawnG=0;
  while(st.phase!=='won'&&st.phase!=='lost'&&st.t<6000){
    if(st.phase==='day'){
      if(build==='good'||build==='casual') botDay(st,build);
      else if(build==='towerlord') monoDay(st,'tower','ballista');
      else if(build==='farmonly') monoDay(st,'none',undefined);
      else if(build==='nothing') command(st,{type:'night'});
      else { const [,kind,br]=build.split(':'); monoDay(st,kind,br); }
      const m = (night==='guard'||night==='idle'||night==='guardcharge'||night==='casual')?'guard':'follow';
      command(st,{type:'mode',mode:m});
      cur={n:st.night,keepMin:1,army:st.units.length,t:0,empty:0,gold0:st.gold};
      per.push(cur);
    }
    if(st.phase==='night'){ nightAct(st,night); }
    const g0=st.gold;
    step(st,DT);
    if(st.phase==='night'||st.phase==='won'||st.phase==='lost'){
      for(const ev of st.events) if(ev.e==='kill') killG+=ev.g;
      cur.keepMin=Math.min(cur.keepMin,st.keep.hp/st.keep.maxHp); cur.t+=DT;
      if(!st.enemies.some(e=>!e.dead)) cur.empty+=DT;
    }
    for(const ev of st.events) if(ev.e==='dawn') dawnG+=ev.inc;
    st.events.length=0;
  }
  const won=st.phase==='won';
  res.push({s,won,reach:st.night,keepMin:st.stats.keepMin,maxArmy:st.stats.maxArmy,deaths:st.stats.lordDeaths,per,killG,dawnG,eng:st.stats.engaged/Math.max(1,st.stats.soldierSec),dur:st.stats.nightDur});
}
const f=(x)=>Math.round(x*100);
for(const r of res){
  const emp=r.per.reduce((a,p)=>a+p.empty,0), tt=r.per.reduce((a,p)=>a+p.t,0);
  console.log(`map${mi} ${build}/${night}/${weapon}${perks?'/'+perks:''}${muts?'/'+muts:''} seed${r.s} ${r.won?'WIN':'LOSE@'+r.reach} keepMin ${f(r.keepMin)}% maxArmy ${r.maxArmy} deaths ${r.deaths} eng ${f(r.eng)}% empty ${f(emp/Math.max(1,tt))}% killG ${r.killG.toFixed(0)} dawnG ${r.dawnG} nightKeep[${r.per.map(p=>f(p.keepMin)).join(' ')}] dur[${r.dur.join(' ')}] army[${r.per.map(p=>p.army).join(' ')}]`);
}
