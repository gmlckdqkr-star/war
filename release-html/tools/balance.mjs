// node tools/balance.mjs [seeds] [policies] [maps] [muts]
// Plays every map with each bot policy and prints win rates and per-night health.
import { newRun } from '../src/sim.js';
import { playRun } from '../src/bot.js';
import { MAPS } from '../src/data.js';

const seeds = +(process.argv[2] || 10);
const policies = (process.argv[3] || 'none,turtle,good').split(',');
const maps = process.argv[4] ? process.argv[4].split(',').map(Number) : MAPS.map((_, i) => i);
const muts = process.argv[5] ? process.argv[5].split(',') : [];
const out = [];
const log = (s) => { out.push(s); console.log(s); };
log(`# balance ${new Date().toISOString()} seeds=${seeds} muts=${muts.join('+') || '-'}`);
for (const mi of maps) {
  for (const pol of policies) {
    let wins = 0; let durs = []; const reached = []; let keepMin = 0, army = 0, eng = 0, sp = [], maxA = 0, idle = 0, ss = 0, deaths = 0, simT = 0;
    const t0 = Date.now();
    for (let s = 1; s <= seeds; s++) {
      const st = newRun(mi, { seed: s, weapon: 'sword', perks: [], muts, diff: process.env.DIFF || 'normal' });
      const r = playRun(st, pol, 5000);
      if (r.won) wins++;
      reached.push(r.won ? 'W' : r.night);
      keepMin += st.stats.keepMin; army += st.units.length; idle += st.stats.idleNear; ss += st.stats.soldierSec;
      durs.push(...st.stats.nightDur); eng += st.stats.engaged; maxA += st.stats.maxArmy; if (st.stats.spread) sp.push(...st.stats.spread); deaths += st.stats.lordDeaths; simT += st.t;
    }
    log(`${MAPS[mi].id.padEnd(7)} ${pol.padEnd(6)} win ${wins}/${seeds}  reached [${reached.join(' ')}]  keepMin ${(keepMin / seeds * 100).toFixed(0)}%  army ${(army / seeds).toFixed(0)}/max ${(maxA / seeds).toFixed(0)}  engaged ${(eng / Math.max(1, ss) * 100).toFixed(0)}%  spread90 ${sp.length ? sp.sort((a,b)=>a-b)[Math.floor(sp.length*0.9)].toFixed(1) : '-'}m  idleNear ${(idle / Math.max(1, ss) * 100).toFixed(2)}%  lordDeaths ${(deaths / seeds).toFixed(1)}  night ${(durs.reduce((a,b)=>a+b,0)/Math.max(1,durs.length)).toFixed(0)}s(max ${Math.max(0,...durs)})  (${((Date.now() - t0) / 1000).toFixed(1)}s)`);
  }
}
if (process.env.OUT) (await import('fs')).writeFileSync(process.env.OUT, out.join('\n') + '\n');
