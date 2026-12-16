// All game numbers live here. World units are metres, time is seconds.
// x grows to the right, y grows toward the bottom of the screen (south).

export const SIM_DT = 1 / 30;

export const LORD = {
  hp: 260, speed: 6.4, radius: 0.7, respawn: 10, regen: 4,
};

// Lord weapons. Unlocked by player level.
export const WEAPONS = {
  sword: { name: '장검', icon: '🗡️', desc: '곁의 적 넷을 벤다 · 돌격: 회오리 베기', dmg: 18, cd: 0.5, range: 2.4, arc: 4, air: true, unlock: 1,
    skill: { name: '회오리 베기', r: 4.5, dmg: 70 } },
  bow:   { name: '장궁', icon: '🏹', desc: '멀리 한 명씩, 하늘도 · 돌격: 화살비', dmg: 20, cd: 0.45, range: 12, ranged: true, air: true, unlock: 3,
    skill: { name: '화살비', r: 5, dmg: 55, at: 9 } },
  lance: { name: '기마창', icon: '🔱', desc: '달리며 찌르면 세 배 · 돌격: 돌진', dmg: 30, cd: 0.8, range: 3.0, charge: 3, air: false, unlock: 6,
    skill: { name: '돌진', dash: 9, dmg: 110 } },
  axe:   { name: '전투 도끼', icon: '🪓', desc: '느리지만 크게 · 돌격: 땅 울리기(기절)', dmg: 40, cd: 1.0, range: 2.6, arc: 6, air: false, unlock: 11,
    skill: { name: '땅 울리기', r: 6, dmg: 40, stun: 2.5 } },
};

// Soldiers. vsLarge multiplies damage on trolls and bosses, arrowArmor multiplies arrow damage taken.
export const SOLDIER = {
  inf:  { name: '보병', hp: 35,  dmg: 3.5,  cd: 1.0, range: 1.3, speed: 4.9, radius: 0.45, air: false },
  arch: { name: '궁수', hp: 19,  dmg: 3.5,  cd: 1.25, range: 11, speed: 4.9, radius: 0.42, air: true, ranged: true },
  cav:  { name: '기병', hp: 53, dmg: 6.7, cd: 1.1, range: 1.5, speed: 7.0, radius: 0.6, air: false, chargeBonus: 10 },
};

// Building kinds. size = soldiers per level (index = level-1). cost = gold per level.
export const BUILD = {
  farm: {
    name: '농가', icon: '🌾', desc: '새벽마다 금화', cost: [6, 9, 13], income: [4, 6, 9], max: 6, hp: [160, 220, 300], radius: 1.7,
  },
  barracks: {
    name: '막사', icon: '⚔️', desc: '보병 분대. 적을 막아선다', cost: [6, 10, 16], unit: 'inf', size: [24, 39, 60], hp: [260, 360, 480], radius: 1.9,
    branch: {
      pike:   { name: '창병', icon: '🔱', desc: '트롤·대형에게 피해 3배' },
      shield: { name: '방패병', icon: '🛡️', desc: '체력 1.6배, 화살 피해 1/4' },
    },
  },
  range: {
    name: '사격장', icon: '🏹', desc: '궁수 분대. 하피를 떨군다', cost: [7, 10, 15], unit: 'arch', size: [18, 30, 48], hp: [200, 280, 380], radius: 1.8,
    branch: {
      fire: { name: '불화살', icon: '🔥', desc: '해골·망령이 다시 못 일어난다. 그들에게 피해 1.8배' },
      long: { name: '장궁병', icon: '🎯', desc: '사거리 +5m' },
    },
  },
  stable: {
    name: '마구간', icon: '🐎', desc: '기병 분대. 빠르고 돌격이 세다', cost: [10, 14, 20], unit: 'cav', size: [12, 20, 30], hp: [240, 330, 440], radius: 2.0,
    branch: {
      lancer: { name: '창기병', icon: '🏇', desc: '돌격 피해 2배, 대형에게 2배' },
      horsearch: { name: '기마궁수', icon: '🏹', desc: '말 위에서 활을 쏜다(8m)' },
    },
  },
  tower: {
    name: '망루', icon: '🗼', desc: '탑 위 궁수들이 멀리 쏜다', cost: [9, 13, 18], hp: [300, 420, 560], radius: 1.4,
    dmg: [46, 66, 90], cd: 1.0, range: 12,
    branch: {
      ballista: { name: '노포', icon: '🎯', desc: '느리지만 트롤에게 큰 피해' },
      flame: { name: '화염탑', icon: '🔥', desc: '10m 안을 태운다. 해골·망령에 강함' },
    },
  },
};
export const BUILD_ORDER = ['farm', 'barracks', 'range', 'stable', 'tower'];
// Which building kinds are available in a map is set by map.kinds.

export const KEEP = {
  name: '성', hp: [600, 1000, 1500], cost: [0, 18, 34], income: [8, 10, 13],
  arrows: [{ dmg: 7, cd: 1.0, range: 12, n: 1 }, { dmg: 8, cd: 0.9, range: 13, n: 2 }, { dmg: 9, cd: 0.8, range: 14, n: 3 }],
  radius: 4.2,
};

// Enemies. cost = wave budget points, gold = coins dropped.
export const ENEMY = {
  goblin:  { name: '고블린', vs: '누구나', icon: '👺', hp: 22,  dmg: 4,  cd: 0.9, range: 1.1, speed: 4.4, radius: 0.38, cost: 0.77, gold: 0.5 },
  orc:     { name: '오크', vs: '보병', icon: '👹', hp: 66,  dmg: 10, cd: 1.2, range: 1.3, speed: 3.6, radius: 0.5,  cost: 1.9, gold: 1, arrowResist: 0.8 },
  orcarch: { name: '오크 궁수', vs: '기병·방패병', icon: '🏹', hp: 40, dmg: 7, cd: 1.6, range: 9.5, speed: 3.6, radius: 0.45, cost: 1.9, gold: 1, ranged: true },
  skel:    { name: '해골', vs: '불화살·화염탑', icon: '💀', hp: 48,  dmg: 9,  cd: 1.1, range: 1.2, speed: 3.4, radius: 0.45, cost: 1.7, gold: 1, arrowResist: 0.4, meleeResist: 0.7, revive: true },
  harpy:   { name: '하피', vs: '궁수·망루', icon: '🦅', hp: 38,  dmg: 7,  cd: 1.0, range: 1.2, speed: 5.2, radius: 0.45, cost: 2.3, gold: 1.5, fly: true },
  wraith:  { name: '망령 기사', vs: '기병·불화살', icon: '👻', hp: 80, dmg: 12, cd: 1.1, range: 1.4, speed: 5.6, radius: 0.6, cost: 3.6, gold: 2, meleeResist: 0.5, revive: true },
  troll:   { name: '트롤', vs: '창병·노포', icon: '🧌', hp: 480, dmg: 40, cd: 1.8, range: 2.0, speed: 2.7, radius: 1.1,  cost: 12,  gold: 6, large: true, splash: 2.2, arrowResist: 0.65 },
  chief:   { name: '트롤 족장', vs: '창병·노포', icon: '👑', hp: 20000, dmg: 90, cd: 1.6, range: 2.6, speed: 2.5, radius: 1.6, cost: 60, gold: 40, large: true, boss: true, splash: 3.2, arrowResist: 0.65 },
  lich:    { name: '해골 왕', vs: '창병·기병', icon: '☠️', hp: 30000, dmg: 22, cd: 1.6, range: 9, speed: 2.6, radius: 1.3, cost: 60, gold: 40, large: true, boss: true, ranged: true, summon: 6 },
  dragon:  { name: '드래곤', vs: '궁수·망루', icon: '🐉', hp: 54000, dmg: 60, cd: 2.2, range: 9, speed: 3.6, radius: 2.0, cost: 90, gold: 60, large: true, boss: true, fly: true, breath: true },
};

// Perks: picked before a map. Unlocked by player level.
export const PERKS = {
  harvest:  { name: '풍년', icon: '🌾', desc: '농가 수입 +1', unlock: 2 },
  armor:    { name: '강철 갑옷', icon: '🛡️', desc: '병사 체력 +25%', unlock: 2 },
  horn:     { name: '돌격 나팔', icon: '📯', desc: '돌격 대기시간 절반', unlock: 3 },
  boots:    { name: '날랜 군화', icon: '👢', desc: '병사 속도 +12%', unlock: 4 },
  standard: { name: '큰 깃발', icon: '🚩', desc: '깃발 아래 범위 +50%', unlock: 4 },
  majesty:  { name: '영주의 위엄', icon: '👑', desc: '영주 체력 +60%', unlock: 5 },
  guild:    { name: '상인 조합', icon: '💰', desc: '건설비 -15%', unlock: 5 },
  veteran:  { name: '노련한 교관', icon: '🎖️', desc: '새 병사가 고참 1단계로 옴', unlock: 6 },
  walls:    { name: '두꺼운 성벽', icon: '🏰', desc: '성 체력 +40%', unlock: 6 },
  rally:    { name: '빠른 귀환', icon: '⏱️', desc: '영주 부활 3초, 벌점 없음', unlock: 7 },
  loot:     { name: '전리품', icon: '🪙', desc: '처치 금화 2배', unlock: 7 },
  bulwark:  { name: '방벽', icon: '🧱', desc: '지키는 병사 받는 피해 -30%', unlock: 8 },
  levy:     { name: '대징병', icon: '📜', desc: '분대 인원 +20%', unlock: 8 },
  reserve:  { name: '예비대', icon: '🔁', desc: '밤 중간에 쓰러진 병사 한 번 보충', unlock: 9 },
  marks:    { name: '명사수', icon: '🎯', desc: '궁수·탑 사거리 +2m', unlock: 10 },
  knights:  { name: '기사단', icon: '🐎', desc: '기병 속도 +20%, 돌격 피해 +50%', unlock: 11 },
  rebuild:  { name: '석공', icon: '🔨', desc: '건물 체력 +40%', unlock: 12 },
  warlord:  { name: '전쟁군주', icon: '⚔️', desc: '깃발 아래 병사 피해 +20% 추가', unlock: 13 },
};

// Mutators: harder runs for more score and XP.
export const MUTATORS = {
  tough:   { name: '단단한 적', icon: '💪', desc: '적 체력 +80%', score: 0.3, unlock: 3 },
  horde:   { name: '대군', icon: '👥', desc: '2밤부터 적 수 +60%', score: 0.3, unlock: 4 },
  swift:   { name: '빠른 적', icon: '💨', desc: '적 속도 +30%', score: 0.3, unlock: 5 },
  poor:    { name: '가난', icon: '🪙', desc: '새벽 수입 -40%', score: 0.25, unlock: 6 },
  frail:   { name: '나약한 영주', icon: '🩸', desc: '영주 체력 절반, 깃발 범위 -40%, 부활 20초', score: 0.25, unlock: 7 },
  ruin:    { name: '폐허', icon: '🏚️', desc: '무너진 건물이 다시 서지 않음', score: 0.4, unlock: 9 },
  bossy:   { name: '강철 우두머리', icon: '👑', desc: '보스·트롤 체력 2배, 2밤마다 트롤 한 마리 더', score: 0.3, unlock: 12 },
  greedy:  { name: '굶주린 군대', icon: '🍖', desc: '새벽에 병사 절반만 보충', score: 0.35, unlock: 14 },
  dark:    { name: '그믐밤', icon: '🌑', desc: '적 예고가 보이지 않고 적 +15%', score: 0.25, unlock: 15 },
};

// ★★★ per land (calibrated by bot runs, results/star3_v9.txt): a mutator that barely touches this land
// (no trolls for 강철 우두머리, a big army shrugging off 굶주린 군대, ...) counts only 30 % here, and the
// last two lands, where any one mutator is already a real fight, need one mutator instead of two (★★★ keep never below the ★★ line of 50 %).
export const WEAK_MUT = 0.3;
export const STAR3 = {
  meadow: { need: 0.55, keep: 0.55, weak: ['tough', 'swift', 'frail', 'bossy', 'greedy', 'dark'] },
  river:  { need: 0.55, keep: 0.7, weak: ['greedy'] },
  forest: { need: 0.55, keep: 0.7, weak: ['horde', 'bossy', 'greedy', 'dark'] },
  hills:  { need: 0.55, keep: 0.7, weak: ['bossy', 'greedy', 'dark'] },
  pass:   { need: 0.55, keep: 0.7, weak: ['greedy', 'frail'] },
  marsh:  { need: 0.55, keep: 0.6, weak: ['bossy', 'dark', 'greedy'] },
  frost:  { need: 0.3, keep: 0.55, weak: ['swift', 'greedy'] },
  ash:    { need: 0.3, keep: 0.5, weak: ['greedy'] },
};

// Player level thresholds (total XP to reach level L is XP_LEVEL[L-1]).
export const XP_LEVEL = [0, 60, 150, 270, 420, 600, 820, 1080, 1380, 1720, 2100, 2550, 3050, 3600, 4200, 4900, 5700, 6600, 7600, 8700];

// ---------- Maps ----------
// Obstacles are circles {x,y,r,k} with k = 'tree' | 'rock' | 'water'.
// Lanes are polylines from the map edge to the keep. Plots are generated around the keep in rings;
// ring 0 opens at keep level 1, ring 1 at level 2, ring 2 at level 3.
// waves(night) returns the composition weights for that night.

function forest(cx, cy, n, spread, seed) {
  const out = [];
  let s = seed;
  const rnd = () => ((s = (s * 16807) % 2147483647) / 2147483647);
  for (let i = 0; i < n; i++) {
    const a = rnd() * Math.PI * 2, d = Math.sqrt(rnd()) * spread;
    out.push({ x: cx + Math.cos(a) * d, y: cy + Math.sin(a) * d, r: 1.0 + rnd() * 0.9, k: 'tree' });
  }
  return out;
}

export const MAPS = [
  {
    id: 'meadow', layout: { rings: [10.5, 16.5, 22.5] }, hard: 1.35, name: '푸른 들판', sub: '첫 번째 영지', nights: 7, w: 96, h: 72, keep: { x: 48, y: 38 },
    ground: '#6f8f4e', ground2: '#668748', startGold: 14,
    kinds: ['farm', 'barracks', 'range'],
    obstacles: [
      ...forest(14, 14, 16, 9, 11), ...forest(82, 60, 14, 8, 23), ...forest(84, 12, 10, 6, 37), ...forest(12, 62, 10, 6, 41),
      { x: 66, y: 26, r: 2.2, k: 'rock' }, { x: 30, y: 52, r: 1.8, k: 'rock' },
    ],
    hills: [[70, 50, 6]],
    lanes: [
      { name: '동쪽 길', pts: [[96, 34], [74, 36], [56, 38]], from: 1 },
      { name: '서쪽 길', pts: [[0, 44], [22, 42], [40, 39]], from: 3 },
      { name: '북쪽 길', pts: [[50, 0], [49, 16], [48, 30]], from: 5 },
    ],
    pool: (n) => n <= 2 ? { goblin: 1 } : n <= 4 ? { goblin: 0.6, orc: 0.4 } : { goblin: 0.4, orc: 0.45, orcarch: 0.15 },
    budget: (n) => 4 + n * 3 + n * n * 1.0,
    boss: {}, special: [],
  },
  {
    id: 'river', layout: { rings: [10.5, 16.5, 22.5, 28.5], roadFrom: 2, gateD: 28 }, hard: 1.5, name: '갈대 강가', sub: '해골이 강을 건너온다', nights: 9, w: 110, h: 78, keep: { x: 52, y: 42 },
    ground: '#728f52', ground2: '#6a874c', startGold: 18,
    kinds: ['farm', 'barracks', 'range', 'stable'],
    obstacles: [
      ...[4, 11, 18, 25, 40, 47, 54, 61, 68, 75].map((y) => ({ x: 86 + Math.sin(y * 0.3) * 3, y, r: 4.2, k: 'water' })),
      ...forest(20, 14, 14, 9, 5), ...forest(18, 66, 16, 10, 9), ...forest(60, 8, 8, 5, 13),
      { x: 38, y: 58, r: 2.0, k: 'rock' }, { x: 66, y: 60, r: 2.4, k: 'rock' },
    ],
    hills: [[72, 26, 5]],
    lanes: [
      { name: '여울목', pts: [[110, 32], [88, 32], [70, 38], [58, 41]], from: 1 },
      { name: '남쪽 여울', pts: [[110, 34], [96, 33], [87, 33], [76, 50], [60, 46]], from: 4 },
      { name: '서쪽 숲길', pts: [[0, 40], [24, 40], [45, 42]], from: 2 },
      { name: '북쪽 언덕', pts: [[44, 0], [46, 20], [50, 34]], from: 6 },
    ],
    pool: (n) => n <= 2 ? { goblin: 0.5, orc: 0.5 } : n <= 5 ? { goblin: 0.3, orc: 0.35, skel: 0.35 } : { goblin: 0.15, orc: 0.35, skel: 0.5 },
    budget: (n) => 6 + n * 3.6 + n * n * 1.35,
    boss: {}, special: [[5, 'rush'], [8, 'elite']],
  },
  {
    id: 'forest', layout: { rings: [10.5, 16.5, 23], roadFrom: 1, roadW: 8, gateD: 30 }, hard: 2.0, name: '검은 숲', sub: '하늘에서 하피가 온다', nights: 10, w: 112, h: 84, keep: { x: 56, y: 44 },
    ground: '#5f7d45', ground2: '#587541', startGold: 20,
    kinds: ['farm', 'barracks', 'range', 'stable', 'tower'],
    obstacles: [
      ...forest(16, 16, 22, 12, 3), ...forest(96, 16, 20, 11, 7), ...forest(16, 70, 20, 11, 17), ...forest(98, 70, 20, 11, 19),
      ...forest(56, 76, 8, 5, 29), { x: 34, y: 34, r: 2.0, k: 'rock' }, { x: 78, y: 54, r: 2.0, k: 'rock' },
    ],
    hills: [[40, 58, 5], [74, 28, 5]],
    lanes: [
      { name: '북쪽 길', pts: [[56, 0], [56, 20], [56, 36]], from: 1 },
      { name: '동쪽 길', pts: [[112, 42], [86, 44], [64, 44]], from: 2 },
      { name: '서쪽 길', pts: [[0, 46], [28, 44], [48, 44]], from: 4 },
      { name: '남서 길', pts: [[30, 84], [40, 64], [52, 50]], from: 7 },
    ],
    pool: (n) => n <= 1 ? { goblin: 0.6, orc: 0.4 } : n <= 4 ? { goblin: 0.25, orc: 0.3, harpy: 0.45 } : { orc: 0.3, skel: 0.15, harpy: 0.45, orcarch: 0.1 },
    budget: (n) => 8 + n * 3.8 + n * n * 1.6,
    boss: {}, special: [[3, 'air'], [6, 'rush'], [9, 'air']],
  },
  {
    id: 'hills', layout: { rings: [11, 19], gateD: 24 }, hard: 2.15, name: '바람 언덕', sub: '오크 궁수 부대', nights: 10, w: 118, h: 84, keep: { x: 59, y: 44 },
    ground: '#869356', ground2: '#7d8a50', startGold: 22,
    kinds: ['farm', 'barracks', 'range', 'stable', 'tower'],
    obstacles: [
      ...forest(10, 10, 8, 6, 61), ...forest(108, 74, 8, 6, 67), { x: 30, y: 24, r: 3, k: 'rock' }, { x: 88, y: 64, r: 3, k: 'rock' },
      { x: 92, y: 20, r: 2.5, k: 'rock' }, { x: 26, y: 66, r: 2.5, k: 'rock' },
    ],
    hills: [[42, 30, 6], [78, 58, 6], [80, 28, 5], [38, 60, 5]],
    lanes: [
      { name: '북서 언덕길', pts: [[20, 0], [34, 18], [52, 38]], from: 1 },
      { name: '동쪽 들길', pts: [[118, 46], [92, 46], [67, 45]], from: 2 },
      { name: '남동 언덕길', pts: [[100, 84], [84, 66], [66, 50]], from: 4 },
      { name: '서쪽 들길', pts: [[0, 44], [26, 44], [51, 44]], from: 6 },
    ],
    pool: (n) => n <= 2 ? { goblin: 0.4, orc: 0.3, orcarch: 0.3 } : { goblin: 0.2, orc: 0.3, orcarch: 0.4, harpy: 0.1 },
    budget: (n) => 9 + n * 4 + n * n * 1.7,
    boss: {}, special: [[4, 'elite'], [7, 'rush'], [10, 'elite']],
  },
  {
    id: 'pass', layout: { rings: [10.5, 15.5], gateD: 34 }, hard: 2.3, name: '바위 고개', sub: '트롤과 그 족장', nights: 11, w: 116, h: 84, keep: { x: 58, y: 48 },
    ground: '#7d8657', ground2: '#757e51', startGold: 24,
    kinds: ['farm', 'barracks', 'range', 'stable', 'tower'],
    obstacles: [
      ...[[20, 20, 5], [30, 12, 4], [12, 34, 4.5], [92, 18, 5], [104, 30, 4], [84, 10, 4], [22, 70, 5], [96, 72, 5], [80, 76, 3.5], [36, 78, 3.5]]
        .map(([x, y, r]) => ({ x, y, r, k: 'rock' })),
      ...forest(58, 78, 8, 6, 31), ...forest(110, 50, 6, 4, 33), ...forest(6, 52, 6, 4, 35),
    ],
    hills: [[44, 32, 5], [74, 64, 5]],
    lanes: [
      { name: '북쪽 고개', pts: [[58, 0], [58, 22], [58, 40]], from: 1 },
      { name: '동쪽 고개', pts: [[116, 52], [90, 50], [66, 48]], from: 2 },
      { name: '서쪽 고개', pts: [[0, 50], [26, 50], [50, 48]], from: 3 },
      { name: '남쪽 골짜기', pts: [[58, 84], [60, 66], [58, 56]], from: 6 },
    ],
    pool: (n) => n <= 2 ? { goblin: 0.3, orc: 0.5, orcarch: 0.2 } : { goblin: 0.15, orc: 0.35, orcarch: 0.15, skel: 0.1, harpy: 0.1, troll: 0.15 },
    budget: (n) => 9 + n * 4.2 + n * n * 1.85,
    boss: { 11: ['chief'] }, special: [[4, 'siege'], [8, 'rush']],
  },
  {
    id: 'marsh', layout: { rings: [10.5, 17, 24], roadFrom: 1, roadW: 10, gateD: 20 }, hard: 2.4, name: '안개 늪', sub: '망령 기사와 해골 왕', nights: 11, w: 116, h: 86, keep: { x: 58, y: 44 },
    ground: '#5d7552', ground2: '#566d4c', startGold: 24,
    kinds: ['farm', 'barracks', 'range', 'stable', 'tower'],
    obstacles: [
      ...[[22, 20, 5], [36, 70, 5], [90, 18, 5], [98, 64, 6], [14, 50, 4], [70, 78, 4]].map(([x, y, r]) => ({ x, y, r, k: 'water' })),
      ...forest(50, 10, 8, 5, 71), ...forest(108, 40, 8, 5, 73), ...forest(8, 80, 8, 5, 79),
    ],
    hills: [[76, 34, 5]],
    lanes: [
      { name: '북쪽 둑길', pts: [[62, 0], [62, 18], [60, 36]], from: 1 },
      { name: '서쪽 둑길', pts: [[0, 34], [24, 36], [50, 42]], from: 2 },
      { name: '남쪽 둑길', pts: [[54, 86], [56, 66], [58, 52]], from: 4 },
      { name: '동쪽 둑길', pts: [[116, 50], [90, 46], [66, 44]], from: 6 },
    ],
    pool: (n) => n <= 2 ? { goblin: 0.3, skel: 0.5, harpy: 0.2 } : { skel: 0.35, wraith: 0.25, harpy: 0.2, orc: 0.2 },
    budget: (n) => 10 + n * 4.4 + n * n * 1.9,
    boss: { 11: ['lich'] }, special: [[3, 'air'], [6, 'elite'], [9, 'rush']],
  },
  {
    id: 'frost', layout: { rings: [12, 20, 28], roadFrom: 2, roadW: 11, gateD: 26 }, hard: 1.7, name: '서리 요새', sub: '얼어붙은 길로 온 대군', nights: 12, w: 120, h: 86, keep: { x: 60, y: 46 },
    ground: '#8f9a8c', ground2: '#879285', startGold: 26,
    kinds: ['farm', 'barracks', 'range', 'stable', 'tower'],
    obstacles: [
      ...[[16, 16, 5], [104, 16, 5], [16, 76, 5], [104, 76, 5], [60, 8, 4], [60, 84, 3]].map(([x, y, r]) => ({ x, y, r, k: 'rock' })),
      ...forest(36, 14, 8, 5, 83), ...forest(86, 76, 8, 5, 89),
    ],
    hills: [[40, 60, 6], [82, 32, 6]],
    lanes: [
      { name: '북서 길', pts: [[0, 6], [22, 22], [52, 40]], from: 1 },
      { name: '북동 길', pts: [[120, 6], [98, 22], [68, 40]], from: 2 },
      { name: '남서 길', pts: [[0, 86], [22, 70], [52, 52]], from: 4 },
      { name: '남동 길', pts: [[120, 86], [98, 70], [68, 52]], from: 6 },
    ],
    pool: (n) => n <= 3 ? { goblin: 0.3, orc: 0.45, orcarch: 0.25 } : { goblin: 0.1, orc: 0.3, orcarch: 0.15, wraith: 0.15, harpy: 0.15, troll: 0.15 },
    budget: (n) => 11 + n * 4.6 + n * n * 1.95,
    boss: { 12: ['chief'] }, special: [[4, 'rush'], [7, 'siege'], [9, 'air']],
  },
  {
    id: 'ash', layout: { rings: [10.5, 16.5, 22.5, 28.5], roadFrom: 3, gateD: 24 }, hard: 2.3, name: '잿빛 성채', sub: '용이 깨어났다', nights: 12, w: 120, h: 88, keep: { x: 60, y: 46 },
    ground: '#7a7458', ground2: '#726c52', startGold: 26,
    kinds: ['farm', 'barracks', 'range', 'stable', 'tower'],
    obstacles: [
      ...[[16, 16, 4], [104, 16, 4], [16, 74, 4], [104, 74, 4], [40, 12, 3], [80, 80, 3]].map(([x, y, r]) => ({ x, y, r, k: 'rock' })),
      ...[[30, 70, 4], [90, 24, 4]].map(([x, y, r]) => ({ x, y, r, k: 'water' })),
      ...forest(60, 84, 6, 5, 43), ...forest(116, 46, 6, 5, 47), ...forest(4, 40, 6, 5, 53),
    ],
    hills: [[44, 30, 5], [78, 62, 5]],
    lanes: [
      { name: '북쪽 길', pts: [[60, 0], [60, 20], [60, 38]], from: 1 },
      { name: '동쪽 길', pts: [[120, 40], [94, 42], [68, 45]], from: 1 },
      { name: '서쪽 길', pts: [[0, 50], [26, 48], [52, 46]], from: 3 },
      { name: '남쪽 길', pts: [[62, 88], [60, 68], [60, 54]], from: 5 },
      { name: '북동 길', pts: [[118, 4], [96, 16], [74, 32], [66, 40]], from: 8 },
    ],
    pool: (n) => n <= 3 ? { goblin: 0.2, orc: 0.35, orcarch: 0.2, skel: 0.25 } : { goblin: 0.1, orc: 0.2, orcarch: 0.15, skel: 0.15, wraith: 0.1, harpy: 0.15, troll: 0.15 },
    budget: (n) => 10 + n * 4.8 + n * n * 2.1,
    boss: { 8: ['chief'], 12: ['dragon'] }, special: [[4, 'air'], [6, 'siege'], [10, 'rush']],
  },
];

// Special nights: a twist announced in the preview.
export const SPECIAL = {
  rush:  { name: '기습', desc: '모든 적이 한꺼번에 몰려온다', icon: '⚡' },
  elite: { name: '정예', desc: '수는 적지만 모두 체력 1.6배', icon: '🛡️' },
  air:   { name: '하늘 습격', desc: '하피 떼가 온다', icon: '🦅' },
  siege: { name: '공성', desc: '트롤이 건물을 노린다', icon: '🧌' },
};

// Keep roads clear: drop any tree or rock that sits on a lane (or on the last stretch to the keep).
function segDist(px, py, ax, ay, bx, by) {
  const dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy || 1;
  const t = Math.max(0, Math.min(1, ((px - ax) * dx + (py - ay) * dy) / l2));
  return Math.hypot(px - ax - dx * t, py - ay - dy * t);
}
for (const m of MAPS) {
  m.obstacles = m.obstacles.filter((o) => {
    if (o.k === 'water') return true;
    for (const l of m.lanes) {
      const pts = [...l.pts, [m.keep.x, m.keep.y]];
      for (let i = 0; i + 1 < pts.length; i++) {
        if (segDist(o.x, o.y, pts[i][0], pts[i][1], pts[i + 1][0], pts[i + 1][1]) < o.r + 2.8) return false;
      }
    }
    return true;
  });
}
