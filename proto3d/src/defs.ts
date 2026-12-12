// Unit types, stats and the historical framing for chapter 1 (the Mongol invasion of 1241).
export const enum T { MInf = 0, MHA = 1, MLancer = 2, DSpear = 3, DXbow = 4, DSword = 5, Knight = 6, Cmdr = 7 }
export const NTYPES = 8;
export const enum S { Idle = 0, Move = 1, Climb = 2, Wall = 3, Ragdoll = 4, Dead = 5, Flee = 6, Charge = 7, Ring = 8, Slot = 9, Crew = 10, Wait = 11, Gone = 12 }

export interface Stat { name: string; hp: number; speed: number; dmg: number; range: number; cd: number; mounted: boolean; ranged: boolean; team: 0 | 1 }
export const STATS: Stat[] = [
  { name: '징집 보병', hp: 55, speed: 2.6, dmg: 9, range: 1.3, cd: 1.1, mounted: false, ranged: false, team: 1 },
  { name: '몽골 궁기병', hp: 70, speed: 6.5, dmg: 11, range: 62, cd: 2.6, mounted: true, ranged: true, team: 1 },
  { name: '몽골 중기병', hp: 150, speed: 7.5, dmg: 20, range: 1.8, cd: 1.2, mounted: true, ranged: false, team: 1 },
  { name: '창병', hp: 95, speed: 2.4, dmg: 15, range: 1.9, cd: 1.0, mounted: false, ranged: false, team: 0 },
  { name: '석궁병', hp: 70, speed: 2.4, dmg: 28, range: 80, cd: 3.3, mounted: false, ranged: true, team: 0 },
  { name: '검방패병', hp: 130, speed: 2.7, dmg: 17, range: 1.4, cd: 0.9, mounted: false, ranged: false, team: 0 },
  { name: '기사단 기병', hp: 260, speed: 11, dmg: 70, range: 1.9, cd: 0.6, mounted: true, ranged: false, team: 0 },
  { name: '성주', hp: 400, speed: 2.6, dmg: 30, range: 1.5, cd: 0.8, mounted: false, ranged: false, team: 0 },
];

export interface WaveDef { title: string; inf: number; ha: number; lancer: number; trebuchets: number; rams: number; note: string }
export const WAVES: WaveDef[] = [
  { title: '1차 공격 · 정찰과 사다리', inf: 260, ha: 70, lancer: 0, trebuchets: 0, rams: 0, note: '포로로 끌려온 징집병이 사다리를 들고 앞장선다. 몽골군의 실제 전법이다.' },
  { title: '2차 공격 · 투석기와 충차', inf: 420, ha: 130, lancer: 30, trebuchets: 2, rams: 1, note: '한족·페르시아 기술자들이 만든 투석기가 성벽을 두드린다.' },
  { title: '3차 공격 · 바투의 본대', inf: 600, ha: 180, lancer: 70, trebuchets: 4, rams: 2, note: '본대가 도착했다. 성벽이 무너지는 순간 중기병이 돌입한다.' },
];

export const STORY = [
  { t: '1241년 봄', s: '바투와 수부타이가 이끄는 몽골군이 카르파티아 산맥을 넘었다.' },
  { t: '헝가리 동쪽 국경', s: '고갯길 아래, 작은 요새 하르벤이 길을 막고 서 있다. (하르벤은 가상의 성이다)' },
  { t: '역사의 교훈', s: '이 원정에서 목책과 흙성은 대부분 불탔고, 돌로 쌓은 성은 대부분 버텼다.' },
  { t: '성주여', s: '그대의 성은 얼마나 버틸 것인가.' },
];
