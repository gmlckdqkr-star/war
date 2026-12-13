// Headless comparison: 가만히 / 배치만 / 직접 조작 (좋은·성급한·늦은 타이밍). Usage: node test.mjs [seeds]
import { Battle, scoutDeploy, evenDeploy } from './sim.js';
import { HandBot } from './bots.js';

const N = +(process.argv[2] || 200), S0 = +(process.argv[3] || 101), dt = 1 / 30;   // tuned on seeds 1-30; reported on unseen seeds 101+
const modes = [
  { k: 'idle', name: '가만히 (기본 배치, 입력 없음)', dep: () => evenDeploy(), bot: null },
  { k: 'deploy', name: '배치만 (정찰 보고 배치, 손 조작 없음)', dep: s => scoutDeploy(s), bot: null },
  { k: 'hasty', name: '직접 조작: 성급 (보이면 바로 밀기)', dep: s => scoutDeploy(s), bot: 'hasty' },
  { k: 'late', name: '직접 조작: 늦음 (꼭대기 직전까지 기다림)', dep: s => scoutDeploy(s), bot: 'late' },
  { k: 'good', name: '직접 조작: 좋은 타이밍', dep: s => scoutDeploy(s), bot: 'good' },
  { k: 'goodEven', name: '직접 조작(좋음) + 배치 안 함', dep: () => evenDeploy(), bot: 'good' },
];
const res = {};
for (const m of modes) {
  const a = { win: 0, time: 0, actions: 0, k: { archer: 0, wall: 0, push: 0, oil: 0, rock: 0 }, combos: [], c2: 0, c1: 0, tot: 0, gate: 0, def: 0, rockHit: 0, rockThrown: 0 };
  for (let s = S0; s < S0 + N; s++) {
    const b = new Battle(s, m.dep(s)); const bot = m.bot ? new HandBot(b, m.bot, s) : null;
    while (!b.over) { if (bot) bot.tick(dt); b.step(dt); }
    if (b.win) a.win++; a.time += b.t; a.actions += b.st.actions;
    for (const x in a.k) a.k[x] += b.st.kills[x];
    a.combos.push(...b.st.combos); a.c2 += b.st.crisisT[2]; a.c1 += b.st.crisisT[1]; a.tot += b.t; a.gate += Math.max(0, b.gate); a.def += b.st.defLost;
    a.rockHit += b.st.rockHits; a.rockThrown += b.st.rocksThrown;
  }
  res[m.k] = a;
  const kills = Object.values(a.k).reduce((x, y) => x + y, 0);
  const hand = a.k.push + a.k.oil + a.k.rock;
  const cm = a.combos.length ? a.combos.reduce((x, y) => x + y, 0) / a.combos.length : 0;
  const big = a.combos.filter(c => c >= 3).length;
  console.log(`| ${m.name} | ${Math.round(100 * a.win / N)}% | ${(a.time / N).toFixed(0)} s | ${(60 * a.actions / a.tot).toFixed(1)} | ${kills ? Math.round(100 * hand / kills) : 0}% | ${cm.toFixed(1)} (${a.combos.length ? Math.round(100 * big / a.combos.length) : 0}%) | ${Math.round(100 * a.c1 / a.tot)}% / ${Math.round(100 * a.c2 / a.tot)}% | ${(a.def / N).toFixed(1)} |`);
}
let fails = 0; const C = (ok, s) => { console.log((ok ? 'PASS ' : 'FAIL ') + s); if (!ok) fails++; };
const w = k => res[k].win / N;
console.log();
C(w('idle') === 0, '가만히 있으면 전패');
C(w('deploy') <= 0.2, '배치만으로는 20% 이하 (손이 필요함)');
C(w('good') >= 0.8, '좋은 타이밍의 손 조작은 80% 이상');
C(w('good') - w('hasty') >= 0.25, '성급하게 밀면 25%p 이상 덜 이긴다 (타이밍이 실력)');
C(w('good') - w('late') >= 0.25, '너무 기다리면 25%p 이상 덜 이긴다 (욕심의 대가)');
C(w('good') - w('goodEven') >= 0.1, '배치도 여전히 중요 (배치 안 하면 10%p 이상 손해)');
const g = res.good, apm = 60 * g.actions / g.tot;
C(apm >= 15 && apm <= 45, `손 조작 빈도 분당 15~45회 (실측 ${apm.toFixed(1)})`);
C(g.c2 / g.tot >= 0.1, `위기 2곳 이상 동시 발생 시간 10% 이상 (실측 ${Math.round(100 * g.c2 / g.tot)}%)`);
console.log(`\n결과: ${fails ? fails + '개 실패' : '모두 통과'}`);
process.exit(fails ? 1 : 0);
