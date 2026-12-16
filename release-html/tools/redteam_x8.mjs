// red team 8 B tool = x7 + night 'bot' (dev botNight with the same policy as the build)
// build: good | casual | mono:<kind>:<branch>
// night: lead | follow | guardLast (dev style: banner wherever lord ended up) | guardKeep (banner at gate, lord hunts)
//        guardSmart (banner 9m out toward tonight's main road, lord hunts) | guardHome (banner smart, lord stays within 6m of banner)
//        idle (banner at gate, lord at keep) | casual
const R=new URL('../src/', import.meta.url).href;
const { newRun, step, command, mapOf, plotOpen, DT, mutSum, star3Rule } = await import(R+'sim.js');
const { botDay, botNight } = await import(R+'bot.js');
const { ENEMY } = await import(R+'data.js'); if(process.env.TROLLX){for(const k of ['troll','chief'])ENEMY[k].dmg*=+process.env.TROLLX;} if(process.env.SPLASHR){for(const k of ['troll','chief'])ENEMY[k].splash*=+process.env.SPLASHR;}
const [mi, seedsA, build, night, weapon='sword', perks='', muts=''] = process.argv.slice(2);
let s0=1,s1=+seedsA; if(String(seedsA).includes('-')){[s0,s1]=seedsA.split('-').map(Number);}
const dist=(a,b)=>Math.hypot(a.x-b.x,a.y-b.y);
function entries(st){ return (st.preview||[]).map(p=>{const pts=mapOf(st).lanes[p.lane].pts; const [x,y]=pts[Math.max(0,pts.length-2)]; return {x,y,w:p.list.reduce((a,t)=>a+ENEMY[t].cost,0)};}); }
function near(st,pt){let b=null,bd=1e9;for(const p of st.plots){if(p.b||!plotOpen(st,p))continue;const d=dist(p,pt);if(d<bd){bd=d;b=p;}}return b;}
function monoDay(st,kind,branch){const es=entries(st);let g=0;const cnt=(k)=>st.plots.filter(p=>p.b&&p.b.kind===k).length;
 while(g++<40){let did=false;const unc=es.filter(e=>!st.plots.some(p=>p.b&&p.b.kind===kind&&dist(p,e)<16));
  if(unc.length){const p=near(st,unc[0]);if(p)did=command(st,{type:'build',plot:p.id,kind}).ok;}
  if(!did&&cnt('farm')<Math.min(5,1+Math.floor(st.night*0.7))&&st.night<mapOf(st).nights-1){const p=near(st,mapOf(st).keep);if(p)did=command(st,{type:'build',plot:p.id,kind:'farm'}).ok;}
  if(!did&&st.keep.lv<3&&st.night>=3+(st.keep.lv-1)*3)did=command(st,{type:'keep'}).ok;
  if(!did){const ups=st.plots.filter(p=>p.b&&p.b.lv<3&&p.b.lv<st.keep.lv+1).sort((a,b)=>a.b.lv-b.b.lv||(a.b.kind==='farm')-(b.b.kind==='farm'));for(const p of ups){if(command(st,{type:'upgrade',plot:p.id,branch:p.b.kind==='farm'?undefined:branch}).ok){did=true;break;}}}
  if(!did&&st.gold>20){const p=near(st,es[g%Math.max(1,es.length)]||mapOf(st).keep);if(p)did=command(st,{type:'build',plot:p.id,kind}).ok;}
  if(!did)break;}
 command(st,{type:'night'});
}
function smartSpot(st){const k=mapOf(st).keep;const es=entries(st);let x=0,y=0,w=0;for(const e of es){const dx=e.x-k.x,dy=e.y-k.y,n=Math.hypot(dx,dy)||1;x+=dx/n*e.w;y+=dy/n*e.w;w+=e.w;}
 const n=Math.hypot(x,y); if(n<0.3*w||!w) return {x:k.x,y:k.y+1}; return {x:k.x+x/n*9,y:k.y+y/n*9};}
function laneSpot(st,rank,D){const k=mapOf(st).keep;const es=entries(st).slice().sort((a,b)=>b.w-a.w);const e=es[Math.min(rank,es.length-1)];if(!e)return{x:k.x,y:k.y+1};const dx=e.x-k.x,dy=e.y-k.y,n=Math.hypot(dx,dy)||1;const d=Math.min(D,n);return{x:k.x+dx/n*d,y:k.y+dy/n*d};}
function spotFor(st,mode){const k=mapOf(st).keep;
 if(mode==='guardSplit'||mode==='guardStay'||mode==='guardSplitN')return laneSpot(st,0,13);
 if(mode==='guardSmart')return smartSpot(st);
 return {x:k.x,y:k.y+1};}
function plant(st,mode){const L=st.lord;
 if(mode==='guardKeep'||mode==='idle'){const k=mapOf(st).keep;L.x=k.x;L.y=k.y+1;command(st,{type:'mode',mode:'guard'});st._planted=true;return;}
 // field plant: start the night in follow, walk there with the army, plant on arrival (see nightAct)
 command(st,{type:'mode',mode:'follow'});st._planted=false;st._spot=spotFor(st,mode);}
function heldFrac(st){const h=st.order.held;if(st.order.mode!=='guard')return 0;if(!h)return 1;const n=st.units.filter(u=>!u.dead).length||1;return st.units.filter(u=>!u.dead&&h[u.plot]).length/n;}
function nightAct(st,mode){st.input.x=0;st.input.y=0;const L=st.lord;if(L.dead)return;const k=mapOf(st).keep;
 if(mode.startsWith('guard')&&mode!=='guardKeep'&&!st._planted){const p=st._spot;const dx=p.x-L.x,dy=p.y-L.y,d=Math.hypot(dx,dy);
  if(d<1.5||st.nightT>15){command(st,{type:'mode',mode:'guard'});st._planted=true;st._hf=heldFrac(st);}else{st.input.x=dx/d;st.input.y=dy/d;return;}}
 if(mode==='idle'){const dx=k.x-L.x,dy=k.y+5-L.y;if(Math.hypot(dx,dy)>1){st.input.x=dx/Math.hypot(dx,dy);st.input.y=dy/Math.hypot(dx,dy);}return;}
 if(mode==='casual'){const e=st.enemies.filter(q=>!q.dead).sort((a,b)=>dist(a,k)-dist(b,k))[0];if(e&&dist(e,k)<20){const dx=e.x-L.x,dy=e.y-L.y,d=Math.hypot(dx,dy);if(d>2){st.input.x=dx/d;st.input.y=dy/d;}}return;}
 let best=null,bd=1e9;for(const e of st.enemies){if(e.dead)continue;const d=dist(e,k)+(ENEMY[e.t].fly?-4:0);if(d<bd){bd=d;best=e;}}
 if(!best)return;
 let tx=best.x,ty=best.y;
 if(mode==='guardHome'){const H=st.order.flag; const dd=dist(best,H); if(dd>10){tx=H.x;ty=H.y;}}
 if(mode==='guardStay'){const H=st.order.flag; if(dist(best,H)>8){tx=H.x;ty=H.y;}}
 if(mode==='guardSplit'||mode==='guardSplitN'){const H=st.order.flag; let b2=null,bd2=1e9; for(const e of st.enemies){if(e.dead||dist(e,H)<16)continue;const d=dist(e,k);if(d<bd2){bd2=d;b2=e;}} if(b2){tx=b2.x;ty=b2.y;} else if(dist(best,H)>10){tx=H.x;ty=H.y;}}
 const dx=tx-L.x,dy=ty-L.y,d=Math.hypot(dx,dy);
 if(d>(mode==='guardStay'?1:3)){st.input.x=dx/d;st.input.y=dy/d;}
 if((mode==='lead'||mode==='guardSplit')&&d<9&&dist(best,L)<9&&st.order.chargeCd<=0)command(st,{type:'charge'});
 if(L.hp<L.maxHp*0.3){st.input.x=(k.x-L.x)/10;st.input.y=(k.y-L.y)/10;}
}
const f=x=>Math.round(x*100);
for(let s=s0;s<=s1;s++){
 const st=newRun(+mi,{seed:s,weapon,perks:perks?perks.split(','):[],muts:muts?muts.split(','):[],diff:process.env.DIFF||'normal'});
 const per=[];let cur=null;let reinf=0,killG=0,dawnG=0;
 while(st.phase!=='won'&&st.phase!=='lost'&&st.t<7000){
  if(st.phase==='day'){
   if(build==='good'||build==='casual')botDay(st,build); else {const[,kind,br]=build.split(':');monoDay(st,kind,br);}
   if(night==='bot'){} else if(night==='lead'||night==='follow'||night==='casualF') command(st,{type:'mode',mode:'follow'}); else plant(st,night);
   cur={n:st.night,km:1,army:st.units.length,t:0,reinf:0,f0:st.stats.fallen||0};per.push(cur);st._hf=st._planted?heldFrac(st):-1;
  }
  if(st.phase==='night'){if(night==='bot')botNight(st,build);else nightAct(st,night==='casualF'?'casual':night);}
  const KP=+(process.env.KP||0); let pre=null;
  if(KP&&st.night===KP&&st.phase==='night'){pre=new Map();for(const u of st.units)if(!u.dead)pre.set(u.id,{x:u.x,y:u.y,t:u.t});}
  step(st,DT);
  if(pre){const now=new Map(st.units.filter(u=>!u.dead).map(u=>[u.id,1]));st._kb=st._kb||{};
   for(const [id,p] of pre){if(now.has(id))continue;let b=null,bd=1e9;for(const e of st.enemies){if(e.dead)continue;const d=Math.hypot(e.x-p.x,e.y-p.y)-(ENEMY[e.t].range||1);if(d<bd){bd=d;b=e;}}
    const k=(b&&bd<6?b.t:'?')+'>'+p.t;st._kb[k]=(st._kb[k]||0)+1;}}
  if(cur&&(st.phase==='night'||st.phase==='won'||st.phase==='lost')){cur.km=Math.min(cur.km,st.keep.hp/st.keep.maxHp);cur.t+=DT;}
  for(const ev of st.events){if(ev.e==='reinf'){reinf++;cur.reinf++;} if(ev.e==='kill')killG+=ev.g; if(ev.e==='dawn')dawnG+=ev.inc;}
  if(cur){cur.fl=(st.stats.fallen||0)-cur.f0;cur.hf=st._hf;}
  st.events.length=0;
 }
 const won=st.phase==='won'; const rule=star3Rule(+mi,st.diff); const s3=won&&st.diff!=='easy'&&mutSum(st)>=rule.need-1e-9&&st.stats.keepMin>=rule.keep; if(st._kb)console.error('KILLS n'+process.env.KP, JSON.stringify(st._kb));
 console.log(`m${mi} ${build}/${night}/${weapon}${perks?'/'+perks:''}${muts?'/'+muts:''}${process.env.DIFF?'/'+process.env.DIFF:''} s${s} ${won?'WIN':'LOSE@'+st.night} keepMin ${f(st.stats.keepMin)}% mut ${f(mutSum(st))} star3 ${s3?'Y':'n'} maxArmy ${st.stats.maxArmy} eng ${f(st.stats.engaged/Math.max(1,st.stats.soldierSec))}% lordD ${st.stats.lordDeaths} reinf ${reinf} killG ${killG.toFixed(0)} dawnG ${dawnG} nk[${per.map(p=>f(p.km)).join(' ')}] dur[${per.map(p=>Math.round(p.t)).join(' ')}] rf[${per.map(p=>p.reinf).join('')}] army[${per.map(p=>p.army).join(' ')}] fl[${per.map(p=>p.fl||0).join(' ')}] hd[${per.map(p=>p.hf==null||p.hf<0?'-':f(p.hf)).join(' ')}]`);
}
