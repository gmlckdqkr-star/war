// All game numbers live here. World units are metres, time is seconds.
// x grows to the right, y grows toward the bottom of the screen (south).

export const SIM_DT = 1 / 30;

export const LORD = {
  hp: 260, speed: 6.4, radius: 0.7, respawn: 10, regen: 4,
};

// Lord weapons. Unlocked by player level.
export const WEAPONS = {
  sword: { name: '장검', icon: '🗡️', desc: '주변 적을 한꺼번에 벤다', dmg: 26, cd: 0.55, range: 2.4, arc: true, air: true, unlock: 1 },
  bow:   { name: '장궁', icon: '🏹', desc: '멀리서 한 명씩 쏜다. 하늘도 맞힌다', dmg: 24, cd: 0.45, range: 12, ranged: true, air: true, unlock: 3 },
  lance: { name: '기마창', icon: '🔱', desc: '달리며 찌르면 피해 세 배', dmg: 34, cd: 0.8, range: 3.0, charge: 3, air: false, unlock: 6 },
};

// Soldiers. vsLarge multiplies damage on trolls and bosses, arrowArmor multiplies arrow damage taken.
export const SOLDIER = {
  inf:  { name: '보병', hp: 54,  dmg: 5.4,  cd: 1.0, range: 1.3, speed: 4.9, radius: 0.45, air: false },
  arch: { name: '궁수', hp: 28,  dmg: 4.2,  cd: 1.25, range: 11, speed: 4.9, radius: 0.42, air: true, ranged: true },
  cav:  { name: '기병', hp: 75, dmg: 7.5, cd: 1.1, range: 1.5, speed: 7.0, radius: 0.6, air: false, chargeBonus: 15 },
};

// Building kinds. size = soldiers per level (index = level-1). cost = gold per level.
export const BUILD = {
  farm: {
    name: '농가', icon: '🌾', desc: '새벽마다 금화', cost: [4, 7, 11], income: [4, 7, 10], hp: [160, 220, 300], radius: 1.7,
  },
  barracks: {
    name: '막사', icon: '⚔️', desc: '보병 분대. 적을 막아선다', cost: [8, 12, 20], unit: 'inf', size: [12, 20, 32], hp: [260, 360, 480], radius: 1.9,
    branch: {
      pike:   { name: '창병', icon: '🔱', desc: '트롤·대형에게 피해 3배' },
      shield: { name: '방패병', icon: '🛡️', desc: '체력 1.6배, 화살 피해 1/4' },
    },
  },
  range: {
    name: '사격장', icon: '🏹', desc: '궁수 분대. 하피를 떨군다', cost: [10, 14, 22], unit: 'arch', size: [10, 16, 26], hp: [200, 280, 380], radius: 1.8,
    branch: {
      fire: { name: '불화살', icon: '🔥', desc: '해골이 다시 못 일어난다. 피해 1.4배' },
      long: { name: '장궁병', icon: '🎯', desc: '사거리 +5m' },
    },
  },
  stable: {
    name: '마구간', icon: '🐎', desc: '기병 분대. 빠르고 돌격이 세다', cost: [14, 18, 26], unit: 'cav', size: [6, 10, 16], hp: [240, 330, 440], radius: 2.0,
    branch: {
      lancer: { name: '창기병', icon: '🏇', desc: '돌격 피해 2배, 대형에게 2배' },
      horsearch: { name: '기마궁수', icon: '🏹', desc: '말 위에서 활을 쏜다(8m)' },
    },
  },
  tower: {
    name: '망루', icon: '🗼', desc: '스스로 쏘는 탑', cost: [9, 13, 18], hp: [300, 420, 560], radius: 1.4,
    dmg: [10, 14, 19], cd: 1.0, range: 12,
    branch: {
      ballista: { name: '노포', icon: '🎯', desc: '느리지만 트롤에게 큰 피해' },
      flame: { name: '화염탑', icon: '🔥', desc: '주변을 태운다. 해골에 강함' },
    },
  },
};
export const BUILD_ORDER = ['farm', 'barracks', 'range', 'stable', 'tower'];
// Which building kinds are available in a map is set by map.kinds.

export const KEEP = {
  name: '성', hp: [600, 1000, 1500], cost: [0, 18, 34], income: [6, 8, 10],
  arrows: [{ dmg: 7, cd: 1.0, range: 12, n: 1 }, { dmg: 8, cd: 0.9, range: 13, n: 2 }, { dmg: 9, cd: 0.8, range: 14, n: 3 }],
  radius: 4.2,
};

// Enemies. cost = wave budget points, gold = coins dropped.
export const ENEMY = {
  goblin:  { name: '고블린', icon: '👺', hp: 28,  dmg: 4,  cd: 0.9, range: 1.1, speed: 4.4, radius: 0.38, cost: 1,   gold: 0.5 },
  orc:     { name: '오크', icon: '👹', hp: 85,  dmg: 11, cd: 1.2, range: 1.3, speed: 3.6, radius: 0.5,  cost: 2.5, gold: 1 },
  orcarch: { name: '오크 궁수', icon: '🏹', hp: 50, dmg: 7, cd: 1.6, range: 9.5, speed: 3.6, radius: 0.45, cost: 2.5, gold: 1, ranged: true },
  skel:    { name: '해골', icon: '💀', hp: 60,  dmg: 9,  cd: 1.1, range: 1.2, speed: 3.4, radius: 0.45, cost: 2.2, gold: 1, arrowResist: 0.35, revive: true },
  harpy:   { name: '하피', icon: '🦅', hp: 48,  dmg: 7,  cd: 1.0, range: 1.2, speed: 5.2, radius: 0.45, cost: 3,   gold: 1.5, fly: true },
  troll:   { name: '트롤', icon: '🧌', hp: 620, dmg: 40, cd: 1.8, range: 2.0, speed: 2.7, radius: 1.1,  cost: 16,  gold: 6, large: true, splash: 2.2 },
  chief:   { name: '트롤 족장', icon: '👑', hp: 2800, dmg: 70, cd: 1.6, range: 2.6, speed: 2.5, radius: 1.6, cost: 70, gold: 40, large: true, boss: true, splash: 3.2 },
  dragon:  { name: '드래곤', icon: '🐉', hp: 5200, dmg: 30, cd: 3.2, range: 9, speed: 3.6, radius: 2.0, cost: 90, gold: 60, large: true, boss: true, fly: true, breath: true },
};

// Perks: picked before a map. Unlocked by player level.
export const PERKS = {
  harvest:  { name: '풍년', icon: '🌾', desc: '농가 수입 +1', unlock: 2 },
  armor:    { name: '강철 갑옷', icon: '🛡️', desc: '병사 체력 +25%', unlock: 2 },
  boots:    { name: '날랜 군화', icon: '👢', desc: '병사 속도 +12%', unlock: 4 },
  horn:     { name: '돌격 나팔', icon: '📯', desc: '돌격 대기시간 절반', unlock: 3 },
  majesty:  { name: '영주의 위엄', icon: '👑', desc: '영주 체력 +60%', unlock: 4 },
  guild:    { name: '상인 조합', icon: '💰', desc: '건설비 -15%', unlock: 5 },
  walls:    { name: '두꺼운 성벽', icon: '🏰', desc: '성 체력 +40%', unlock: 5 },
  loot:     { name: '전리품', icon: '🪙', desc: '처치 금화 +50%', unlock: 7 },
  levy:     { name: '대징병', icon: '📜', desc: '분대 인원 +20%', unlock: 8 },
  rally:    { name: '빠른 귀환', icon: '⏱️', desc: '영주 부활 3초', unlock: 6 },
  marks:    { name: '명사수', icon: '🎯', desc: '궁수·탑 사거리 +2m', unlock: 9 },
  rebuild:  { name: '석공', icon: '🔨', desc: '건물 체력 +40%', unlock: 10 },
};

// Mutators: harder runs for more score and XP.
export const MUTATORS = {
  tough:   { name: '단단한 적', icon: '💪', desc: '적 체력 +35%', score: 0.3, unlock: 3 },
  horde:   { name: '대군', icon: '👥', desc: '적 수 +30%', score: 0.3, unlock: 4 },
  swift:   { name: '빠른 적', icon: '💨', desc: '적 속도 +15%', score: 0.2, unlock: 5 },
  poor:    { name: '가난', icon: '🪙', desc: '시작 금화·새벽 수입 -30%', score: 0.25, unlock: 6 },
  frail:   { name: '나약한 영주', icon: '🩸', desc: '영주 체력 절반', score: 0.2, unlock: 7 },
  ruin:    { name: '폐허', icon: '🏚️', desc: '무너진 건물이 다시 서지 않음', score: 0.4, unlock: 9 },
};

// Player level thresholds (total XP to reach level L is XP_LEVEL[L-1]).
export const XP_LEVEL = [0, 60, 150, 280, 450, 660, 920, 1230, 1600, 2050, 2600, 3300, 4100, 5000, 6000];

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
    id: 'meadow', hard: 1.35, name: '푸른 들판', sub: '첫 번째 영지', nights: 7, w: 96, h: 72, keep: { x: 48, y: 38 },
    ground: '#6f8f4e', ground2: '#668748', startGold: 14,
    kinds: ['farm', 'barracks', 'range', 'stable', 'tower'],
    obstacles: [
      ...forest(14, 14, 16, 9, 11), ...forest(82, 60, 14, 8, 23), ...forest(84, 12, 10, 6, 37), ...forest(12, 62, 10, 6, 41),
      { x: 66, y: 26, r: 2.2, k: 'rock' }, { x: 30, y: 52, r: 1.8, k: 'rock' },
    ],
    lanes: [
      { name: '동쪽 길', pts: [[96, 34], [74, 36], [56, 38]], from: 1 },
      { name: '서쪽 길', pts: [[0, 44], [22, 42], [40, 39]], from: 3 },
      { name: '북쪽 길', pts: [[50, 0], [49, 16], [48, 30]], from: 5 },
    ],
    pool: (n) => n <= 2 ? { goblin: 1 } : n <= 4 ? { goblin: 0.6, orc: 0.4 } : { goblin: 0.4, orc: 0.45, orcarch: 0.15 },
    budget: (n) => 5 + n * 3.2 + n * n * 0.9,
    boss: {},
  },
  {
    id: 'river', hard: 1.7, name: '갈대 강가', sub: '해골이 강을 건너온다', nights: 9, w: 110, h: 78, keep: { x: 52, y: 42 },
    ground: '#728f52', ground2: '#6a874c', startGold: 18,
    kinds: ['farm', 'barracks', 'range', 'stable', 'tower'],
    obstacles: [
      // a river of round pools down the east side, with two fords
      ...[4, 11, 18, 25, 40, 47, 54, 61, 68, 75].map((y) => ({ x: 86 + Math.sin(y * 0.3) * 3, y, r: 4.2, k: 'water' })),
      ...forest(20, 14, 14, 9, 5), ...forest(18, 66, 16, 10, 9), ...forest(60, 8, 8, 5, 13),
      { x: 38, y: 58, r: 2.0, k: 'rock' }, { x: 66, y: 60, r: 2.4, k: 'rock' },
    ],
    lanes: [
      { name: '여울목', pts: [[110, 32], [88, 32], [70, 38], [58, 41]], from: 1 },
      { name: '남쪽 여울', pts: [[110, 34], [96, 33], [87, 33], [76, 50], [60, 46]], from: 4 },
      { name: '서쪽 숲길', pts: [[0, 40], [24, 40], [45, 42]], from: 2 },
      { name: '북쪽 언덕', pts: [[44, 0], [46, 20], [50, 34]], from: 6 },
    ],
    pool: (n) => n <= 2 ? { goblin: 0.5, orc: 0.5 } : n <= 5 ? { goblin: 0.25, orc: 0.35, skel: 0.4 } : { goblin: 0.2, orc: 0.25, skel: 0.4, orcarch: 0.15 },
    budget: (n) => 9 + n * 4.2 + n * n * 1.15,
    boss: {},
  },
  {
    id: 'forest', hard: 1.9, name: '검은 숲', sub: '하늘에서 하피가 온다', nights: 10, w: 112, h: 84, keep: { x: 56, y: 44 },
    ground: '#5f7d45', ground2: '#587541', startGold: 20,
    kinds: ['farm', 'barracks', 'range', 'stable', 'tower'],
    obstacles: [
      ...forest(16, 16, 22, 12, 3), ...forest(96, 16, 20, 11, 7), ...forest(16, 70, 20, 11, 17), ...forest(98, 70, 20, 11, 19),
      ...forest(56, 76, 8, 5, 29), { x: 34, y: 34, r: 2.0, k: 'rock' }, { x: 78, y: 54, r: 2.0, k: 'rock' },
    ],
    lanes: [
      { name: '북쪽 길', pts: [[56, 0], [56, 20], [56, 36]], from: 1 },
      { name: '동쪽 길', pts: [[112, 42], [86, 44], [64, 44]], from: 2 },
      { name: '서쪽 길', pts: [[0, 46], [28, 44], [48, 44]], from: 4 },
      { name: '남서 길', pts: [[30, 84], [40, 64], [52, 50]], from: 7 },
    ],
    pool: (n) => n <= 1 ? { goblin: 0.6, orc: 0.4 } : n <= 4 ? { goblin: 0.3, orc: 0.35, harpy: 0.35 } : { orc: 0.3, skel: 0.2, harpy: 0.35, orcarch: 0.15 },
    budget: (n) => 12 + n * 4.8 + n * n * 1.5,
    boss: {},
  },
  {
    id: 'pass', hard: 2.0, name: '바위 고개', sub: '트롤과 그 족장', nights: 11, w: 116, h: 84, keep: { x: 58, y: 48 },
    ground: '#7d8657', ground2: '#757e51', startGold: 22,
    kinds: ['farm', 'barracks', 'range', 'stable', 'tower'],
    obstacles: [
      ...[[20, 20, 5], [30, 12, 4], [12, 34, 4.5], [92, 18, 5], [104, 30, 4], [84, 10, 4], [22, 70, 5], [96, 72, 5], [80, 76, 3.5], [36, 78, 3.5]]
        .map(([x, y, r]) => ({ x, y, r, k: 'rock' })),
      ...forest(58, 78, 8, 6, 31), ...forest(110, 50, 6, 4, 33), ...forest(6, 52, 6, 4, 35),
    ],
    lanes: [
      { name: '북쪽 고개', pts: [[58, 0], [58, 22], [58, 40]], from: 1 },
      { name: '동쪽 고개', pts: [[116, 52], [90, 50], [66, 48]], from: 2 },
      { name: '서쪽 고개', pts: [[0, 50], [26, 50], [50, 48]], from: 3 },
      { name: '남쪽 골짜기', pts: [[58, 84], [60, 66], [58, 56]], from: 6 },
    ],
    pool: (n) => n <= 2 ? { goblin: 0.3, orc: 0.5, orcarch: 0.2 } : { goblin: 0.15, orc: 0.35, orcarch: 0.15, skel: 0.1, harpy: 0.1, troll: 0.15 },
    budget: (n) => 16 + n * 5.4 + n * n * 1.6,
    boss: { 11: ['chief'] },
  },
  {
    id: 'ash', hard: 2.1, name: '잿빛 성채', sub: '용이 깨어났다', nights: 12, w: 120, h: 88, keep: { x: 60, y: 46 },
    ground: '#7a7458', ground2: '#726c52', startGold: 24,
    kinds: ['farm', 'barracks', 'range', 'stable', 'tower'],
    obstacles: [
      ...[[16, 16, 4], [104, 16, 4], [16, 74, 4], [104, 74, 4], [40, 12, 3], [80, 80, 3]].map(([x, y, r]) => ({ x, y, r, k: 'rock' })),
      ...[[30, 70, 4], [90, 24, 4]].map(([x, y, r]) => ({ x, y, r, k: 'water' })),
      ...forest(60, 84, 6, 5, 43), ...forest(116, 46, 6, 5, 47), ...forest(4, 40, 6, 5, 53),
    ],
    lanes: [
      { name: '북쪽 길', pts: [[60, 0], [60, 20], [60, 38]], from: 1 },
      { name: '동쪽 길', pts: [[120, 40], [94, 42], [68, 45]], from: 1 },
      { name: '서쪽 길', pts: [[0, 50], [26, 48], [52, 46]], from: 3 },
      { name: '남쪽 길', pts: [[62, 88], [60, 68], [60, 54]], from: 5 },
      { name: '북동 길', pts: [[118, 4], [96, 16], [74, 32], [66, 40]], from: 8 },
    ],
    pool: (n) => n <= 3 ? { goblin: 0.2, orc: 0.35, orcarch: 0.2, skel: 0.25 } : { goblin: 0.1, orc: 0.25, orcarch: 0.15, skel: 0.2, harpy: 0.15, troll: 0.15 },
    budget: (n) => 20 + n * 6 + n * n * 1.8,
    boss: { 8: ['chief'], 12: ['dragon'] },
  },
];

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
