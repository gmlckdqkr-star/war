using System;
using System.Collections.Generic;

// Headless, deterministic wall-defense battle over 5 wall sections. It is the rules model for class counters,
// commanders and veterancy; the 3D BattleSim can read the same tables (see unity/ARMY.md).
namespace GG.Army
{
    public class Deployment
    {
        public int[] squadSection, cmdSection;   // -1 = reserve in the courtyard / commander not appointed
        public static Deployment Empty(Army a)
        {
            var d = new Deployment { squadSection = new int[a.squads.Count], cmdSection = new int[a.cmds.Count] };
            for (int k = 0; k < d.squadSection.Length; k++) d.squadSection[k] = -1;
            for (int k = 0; k < d.cmdSection.Length; k++) d.cmdSection[k] = -1;
            return d;
        }
    }

    public interface IController { void Tick(WallBattle b); }

    public class BattleResult
    {
        public bool win; public float time, keepHp; public int attStart, attKilled, defStart, defLost;
        public int cmdWounded, cmdKilled; public List<string> log = new List<string>();
    }

    public class WallBattle
    {
        public const float Dt = .25f, MaxT = 900f, Approach = 120f, Range = 110f;
        const int S = ArmyDefs.Sections, T = ArmyDefs.Threats;

        public class G { public Threat t; public int sec; public float hp, hpPer, men0, spawnT, dist = Approach; public byte st; public float Men => hp / hpPer; } // st 0 wait, 1 approach, 2 wall foot, 3 dead, 4 fled
        public class Sq
        {
            public SquadRecord rec; public DefStat s; public int sec, charges, rank; public float pool, morale, maxMorale, routT, oilCd, kills, lostTick;
            public float Men => pool / s.hp; public bool Active => routT <= 0f && pool > .5f;
        }

        public readonly Army army; public readonly Scenario sc; public float t, keep; public bool labNoRout;   // labNoRout: lab tests only (enemy never routs)
        public readonly List<G> gs = new List<G>(); public readonly List<Sq> sq = new List<Sq>();
        public readonly float[] wall = new float[S], push = new float[S], ladT = new float[S], ironT = new float[S], volleyT = new float[S];
        public readonly int[] ladUp = new int[S], cmdSec; public readonly bool[] usedActive, overrunHit;
        public readonly float[,] top = new float[S, T]; public readonly float[] inside = new float[T];
        Rng rng; readonly IController ctl; readonly BattleResult res = new BattleResult(); bool done;

        public WallBattle(Army a, Scenario s, Deployment d, IController c, uint seed)
        {
            army = a; sc = s; ctl = c; rng = new Rng(seed ^ 0x9E3779B9u); keep = s.keepHp;
            for (int k = 0; k < S; k++) wall[k] = ArmyDefs.WallMax[k];
            foreach (var g in s.groups) { var st = ArmyDefs.T(g.t); gs.Add(new G { t = g.t, sec = g.section, hpPer = st.hp, hp = st.hp * g.men, men0 = g.men, spawnT = g.spawnT }); res.attStart += g.men; }
            cmdSec = (int[])d.cmdSection.Clone(); usedActive = new bool[a.cmds.Count]; overrunHit = new bool[a.cmds.Count];
            for (int k = 0; k < cmdSec.Length; k++) if (!a.cmds[k].Available) cmdSec[k] = -1;
            for (int k = 0; k < a.squads.Count; k++)
            {
                var r = a.squads[k]; if (r.men <= 0) continue; var st = ArmyDefs.Def(r.cls); int rk = r.Rank;
                var q = new Sq { rec = r, s = st, sec = d.squadSection[k], rank = rk, pool = st.hp * r.men, charges = st.charges };
                if (q.charges > 0 && q.sec >= 0 && CmdAt(q.sec, CmdKind.Builder) >= 0) q.charges += 2;
                q.maxMorale = 70f + ArmyDefs.RankMorale(rk); q.morale = q.maxMorale; sq.Add(q); res.defStart += r.men;
            }
        }

        // --- queries for controllers and the UI ---
        public int CmdAt(int s, CmdKind k) { for (int c = 0; c < cmdSec.Length; c++) if (cmdSec[c] == s && army.cmds[c].kind == k) return c; return -1; }
        public float TopAt(int s) { float n = 0; for (int k = 0; k < T; k++) n += top[s, k]; return n; }
        public float InsideMen() { float n = 0; for (int k = 0; k < T; k++) n += inside[k]; return n; }
        public float WallFrac(int s) => wall[s] / ArmyDefs.WallMax[s];
        public float EnemiesInRange(int s) { float n = 0; foreach (var g in gs) if ((g.st == 1 && g.dist <= Range || g.st == 2) && Math.Abs(g.sec - s) <= 1 && g.t != Threat.Ram) n += g.Men; return n; }
        public float FootMen(int s) { float n = 0; foreach (var g in gs) if (g.st == 2 && g.sec == s) n += g.t == Threat.Ram ? 30f : g.Men; return n; }

        public bool UseActive(int c)
        {
            int s = cmdSec[c]; if (s < 0 || usedActive[c]) return false; usedActive[c] = true;
            var cm = army.cmds[c];
            switch (cm.kind)
            {
                case CmdKind.Iron: ironT[s] = 15f; foreach (var q in sq) if (q.sec == s && q.Active) q.morale = Math.Min(q.maxMorale + 25f, q.morale + 25f); break;
                case CmdKind.Marksman: for (int k = Math.Max(0, s - 1); k <= Math.Min(S - 1, s + 1); k++) volleyT[k] = 12f; break;
                default: wall[s] = Math.Min(ArmyDefs.WallMax[s], wall[s] + 500f * cm.Bonus); break;
            }
            res.log.Add($"{t:0}s {cm.name} 능력 사용 ({ArmyDefs.SectionName[s]})"); return true;
        }

        public BattleResult Run()
        {
            while (!done) Step();
            return res;
        }

        void Step()
        {
            ctl?.Tick(this);
            for (int s = 0; s < S; s++) { ironT[s] -= Dt; volleyT[s] -= Dt; }
            foreach (var q in sq) { q.lostTick = 0; if (q.routT > 0 && (q.routT -= Dt) <= 0) q.morale = 35f; q.oilCd -= Dt; }

            // movement and enemy rout
            foreach (var g in gs)
            {
                if (g.st == 0 && t >= g.spawnT) g.st = 1;
                if (g.st == 1)
                {
                    var ts = ArmyDefs.T(g.t);
                    g.dist = Math.Max(ts.stopAt, g.dist - ts.speed * Dt);
                    if (g.dist <= 0f) g.st = 2;
                }
                if (!labNoRout && (g.st == 1 || g.st == 2) && g.t != Threat.Ram && g.Men < .3f * g.men0) { g.st = 4; res.log.Add($"{t:0}s {ArmyDefs.ThreatName[(int)g.t]} 퇴각 ({ArmyDefs.SectionName[g.sec]})"); }
                if (g.hp <= .5f && g.st < 3) g.st = 3;
            }

            Ranged(); EnemyArchers(); Oil(); Foot(); Push(); Melee(); Inside(); Repair(); Morale(); CmdRisk();

            t += Dt;
            bool clear = true; foreach (var g in gs) if (g.st < 3 && g.t != Threat.Archers) clear = false;
            float topAll = InsideMen(); for (int s = 0; s < S; s++) topAll += TopAt(s);
            if (keep <= 0f || (clear && topAll < .5f) || t >= MaxT)
            {
                done = true; res.win = keep > 0f; res.time = t; res.keepHp = Math.Max(0f, keep);
                float alive = 0; foreach (var g in gs) if (g.st < 3) alive += g.Men; foreach (var g in gs) if (g.st == 4) alive += g.Men;
                res.attKilled = (int)Math.Round(res.attStart - alive - topAll);
                float left = 0; foreach (var q in sq) left += (float)Math.Ceiling(q.Men - .01f);
                res.defLost = res.defStart - (int)left;
            }
        }

        float Suppress(int s) { float n = 0; foreach (var g in gs) if (g.t == Threat.Archers && g.st == 1 && g.sec == s && g.dist <= ArmyDefs.T(Threat.Archers).stopAt + .1f) n += g.Men; return 1f - Math.Min(.5f, n / 150f); }

        void Ranged()
        {
            foreach (var q in sq)
            {
                if (!q.Active || q.sec < 0 || q.s.ranged <= 0f) continue;
                G best = null; float bm = 0;
                foreach (var g in gs)
                {
                    if (!(g.st == 1 && g.dist <= Range || g.st == 2) || Math.Abs(g.sec - q.sec) > 1) continue;
                    float m = ArmyDefs.Ranged(q.rec.cls, g.t) * (g.sec == q.sec ? 1f : .5f) * (g.st == 2 ? .7f : 1f);
                    if (m > bm + 1e-4f || (Math.Abs(m - bm) < 1e-4f && best != null && g.dist < best.dist)) { bm = m; best = g; }
                }
                if (best == null) continue;
                float mult = bm * ArmyDefs.RankDmg(q.rank) * Suppress(q.sec);
                int mk = CmdAt(q.sec, CmdKind.Marksman); if (mk >= 0) mult *= 1.3f * army.cmds[mk].Bonus;
                if (volleyT[q.sec] > 0) mult *= 2f;
                float dmg = Math.Min(best.hp, q.s.ranged * q.Men * Dt * mult);
                best.hp -= dmg; q.kills += dmg / best.hpPer;
            }
        }

        void Hurt(Sq q, float dmg)
        {
            float arm = q.s.armor + (q.sec >= 0 && CmdAt(q.sec, CmdKind.Iron) >= 0 ? .15f : 0f);
            float d = Math.Min(q.pool, dmg * (1f - arm)); q.pool -= d; q.lostTick += d / q.s.hp;
        }

        void HurtSection(int s, float dmg, bool rangedFirst)
        {
            float tot = 0, rt = 0;
            foreach (var q in sq) if (q.sec == s && q.Active) { tot += q.Men; if (q.s.ranged > 0) rt += q.Men; }
            if (tot <= 0) return;
            foreach (var q in sq)
            {
                if (q.sec != s || !q.Active) continue;
                float share = rangedFirst && rt > 0 ? (q.s.ranged > 0 ? .7f * q.Men / rt : 0f) + (.3f * q.Men / tot) : q.Men / tot;
                Hurt(q, dmg * share);
            }
        }

        void EnemyArchers()
        {
            foreach (var g in gs)
                if (g.t == Threat.Archers && g.st == 1 && g.dist <= ArmyDefs.T(g.t).stopAt + .1f)
                    HurtSection(g.sec, ArmyDefs.T(g.t).ranged * g.Men * Dt, true);
        }

        void Oil()
        {
            foreach (var q in sq)
            {
                if (!q.Active || q.sec < 0 || q.charges <= 0 || q.oilCd > 0) continue;
                int s = q.sec; G ram = null; float foot = 0;
                foreach (var g in gs) if (g.st == 2 && g.sec == s) { if (g.t == Threat.Ram) ram = g; else foot += g.Men; }
                if (ram == null && foot < 12f) continue;
                float hole = s == ArmyDefs.Gate ? 1.3f : 1f;
                if (ram != null) { float d = Math.Min(ram.hp, ArmyDefs.OilRam * hole); ram.hp -= d; q.kills += d / ram.hpPer * 20f; }
                if (foot > 0)
                {
                    float hit = Math.Min(foot, ArmyDefs.OilMen * hole);
                    foreach (var g in gs) if (g.st == 2 && g.sec == s && g.t != Threat.Ram)
                    {
                        float d = Math.Min(g.hp, hit * (g.Men / foot) * ArmyDefs.OilDmg * hole * ArmyDefs.OilMult(g.t));
                        g.hp -= d; q.kills += d / g.hpPer;
                    }
                }
                q.charges--; q.oilCd = ArmyDefs.OilCd;
            }
        }

        void ToTop(G g, float m) { m = Math.Min(m, g.Men); if (m <= 0) return; g.hp -= m * g.hpPer; top[g.sec, (int)g.t] += m; }

        void Foot()
        {
            for (int s = 0; s < S; s++)
            {
                float climbers = 0;
                foreach (var g in gs) if (g.st == 2 && g.sec == s && ArmyDefs.T(g.t).climbs) climbers += g.Men;
                bool open = wall[s] <= 0f;
                if (open)
                {   // breach or broken gate: everyone at the foot walks in, 4 men/s per group
                    foreach (var g in gs) if (g.st == 2 && g.sec == s && g.t != Threat.Ram && g.t != Threat.Archers) ToTop(g, 4f * Dt);
                    continue;
                }
                int want = Math.Min(6, (int)Math.Ceiling(climbers / 12f));
                if (ladUp[s] < want) { ladT[s] += Dt; if (ladT[s] >= 8f) { ladT[s] = 0; ladUp[s]++; } } else ladT[s] = 0;
                if (ladUp[s] > 0 && climbers > 0)
                {
                    float flow = ladUp[s] * .45f * Dt;
                    foreach (var g in gs) if (g.st == 2 && g.sec == s && ArmyDefs.T(g.t).climbs) ToTop(g, flow * g.Men / climbers);
                }
            }
            foreach (var g in gs)
            {
                if (g.st != 2) continue; var ts = ArmyDefs.T(g.t);
                if (ts.gateDps > 0 && g.sec == ArmyDefs.Gate && wall[g.sec] > 0) wall[g.sec] = Math.Max(0, wall[g.sec] - ts.gateDps * Dt);
                if (ts.wallDps > 0 && wall[g.sec] > 0) wall[g.sec] = Math.Max(0, wall[g.sec] - ts.wallDps * g.Men * Dt);
            }
        }

        void Push()
        {
            for (int s = 0; s < S; s++)
            {
                float spear = 0, rate = 0;
                foreach (var q in sq) if (q.sec == s && q.Active && q.rec.cls == DefClass.Spear && q.Men >= 8f) { spear += q.Men; rate += 1f + .1f * q.rank; }
                if (rate <= 0 || ladUp[s] == 0) { push[s] = Math.Min(push[s], 6f); continue; }
                push[s] += rate * Dt;
                if (push[s] >= 6f && TopAt(s) < spear * .8f)
                {
                    push[s] -= 6f; ladUp[s]--;
                    G big = null; foreach (var g in gs) if (g.st == 2 && g.sec == s && ArmyDefs.T(g.t).climbs && (big == null || g.Men > big.Men)) big = g;
                    if (big != null) big.hp -= Math.Min(big.hp, 2f * big.hpPer);
                    foreach (var q in sq) if (q.sec == s && q.Active && q.rec.cls == DefClass.Spear) { q.kills += 2f / Math.Max(1f, rate); }
                }
            }
        }

        void Fight(int s, float[] pool, float atkMul, float defMul, bool keepSide)
        {
            float tot = 0; for (int k = 0; k < T; k++) tot += pool[k];
            if (tot <= .01f) return;
            float dm = 0; float men = 0;
            foreach (var q in sq) if (q.sec == s && q.Active) men += q.Men;
            if (men <= 0) return;
            float atk = 0; for (int k = 0; k < T; k++) atk += pool[k] * ArmyDefs.T((Threat)k).melee;
            foreach (var q in sq)
            {
                if (q.sec != s || !q.Active) continue;
                float mul = ArmyDefs.RankDmg(q.rank) * defMul * (s >= 0 && ironT[s] > 0 ? 1.6f : 1f);
                for (int k = 0; k < T; k++)
                {
                    if (pool[k] <= 0) continue;
                    float hpPer = ArmyDefs.T((Threat)k).hp;
                    float d = q.s.melee * q.Men * Dt * mul * ArmyDefs.Melee(q.rec.cls, (Threat)k) * pool[k] / tot;
                    float kill = Math.Min(pool[k], d / hpPer); pool[k] -= kill; q.kills += kill; dm += kill;
                }
            }
            float hit = atk * Dt * atkMul;
            foreach (var q in sq) if (q.sec == s && q.Active) Hurt(q, hit * q.Men / men);
        }

        void Melee()
        {
            var p = new float[T];
            for (int s = 0; s < S; s++)
            {
                for (int k = 0; k < T; k++) p[k] = top[s, k];
                Fight(s, p, 1f, 1f, false);
                for (int k = 0; k < T; k++) top[s, k] = p[k];
                float tp = TopAt(s); if (tp < .01f) continue;
                float men = 0; foreach (var q in sq) if (q.sec == s && q.Active) men += q.Men;
                if (men > .5f) continue;
                // overrun: the wall walk is lost, attackers drop into the courtyard
                float mv = Math.Min(tp, 5f * Dt);
                for (int k = 0; k < T; k++) { float m = top[s, k] / tp * mv; top[s, k] -= m; inside[k] += m; }
                for (int c = 0; c < cmdSec.Length; c++)
                {
                    if (cmdSec[c] != s || overrunHit[c]) continue; overrunHit[c] = true; var cm = army.cmds[c]; float r = rng.F();
                    if (r < .3f) { cm.state = CmdState.Dead; res.cmdKilled++; res.log.Add($"{t:0}s {cm.name} 전사 ({ArmyDefs.SectionName[s]} 함락)"); }
                    else if (r < .8f) { Wound(cm); res.log.Add($"{t:0}s {cm.name} 중상 ({ArmyDefs.SectionName[s]} 함락)"); }
                    else res.log.Add($"{t:0}s {cm.name} 탈출 ({ArmyDefs.SectionName[s]} 함락)");
                    cmdSec[c] = -1;
                }
            }
        }

        void Wound(Commander cm) { cm.state = CmdState.Wounded; cm.woundLeft = Commanders.WoundBattles + 1; cm.wounds++; res.cmdWounded++; }

        void Inside()
        {
            float n = InsideMen(); if (n < .01f) return;
            Fight(-1, inside, 1f, .35f, true);   // reserve fights loose and unformed in the courtyard
            n = InsideMen(); keep -= n * 2f * Dt;
            if (n >= 15f && wall[ArmyDefs.Gate] > 0f) { wall[ArmyDefs.Gate] = 0f; res.log.Add($"{t:0}s 안뜰에 들어온 적이 성문을 안에서 열었다"); }
        }

        void Repair()
        {
            foreach (var q in sq)
            {
                if (!q.Active || q.sec < 0 || q.s.repair <= 0 || TopAt(q.sec) > 3f) continue;
                int b = CmdAt(q.sec, CmdKind.Builder); float mul = (1f + .08f * q.rank) * (b >= 0 ? 1.8f * army.cmds[b].Bonus : 1f);
                bool sapped = false; foreach (var g in gs) if (g.st == 2 && g.sec == q.sec && (g.t == Threat.Sappers || g.t == Threat.Ram)) sapped = true;
                float rate = q.s.repair * q.Men * mul * (wall[q.sec] <= 0f && sapped ? .3f : 1f);
                wall[q.sec] = Math.Min(ArmyDefs.WallMax[q.sec], wall[q.sec] + rate * Dt);
            }
        }

        void Morale()
        {
            for (int s = -1; s < S; s++)
            {
                float men = 0; foreach (var q in sq) if (q.sec == s && q.Active) men += q.Men;
                float foe = s < 0 ? InsideMen() : TopAt(s);
                bool iron = s >= 0 && CmdAt(s, CmdKind.Iron) >= 0;
                foreach (var q in sq)
                {
                    if (q.sec != s || !q.Active) continue;
                    float loss = q.lostTick / q.rec.size * 100f * 1.3f + (foe > men * 1.5f ? 2.5f * Dt : 0f);
                    if (iron) loss *= .5f;
                    q.morale -= loss;
                    if (foe < .01f && loss < 1e-4f) q.morale = Math.Min(q.maxMorale, q.morale + 1.5f * Dt);
                    if (q.morale < 15f) { q.routT = 20f; res.log.Add($"{t:0}s {q.rec.name} 패주 ({(s < 0 ? "안뜰" : ArmyDefs.SectionName[s])})"); }
                }
            }
        }

        void CmdRisk()
        {
            for (int c = 0; c < cmdSec.Length; c++)
            {
                int s = cmdSec[c]; if (s < 0) continue; float tp = TopAt(s); if (tp < .5f) continue;
                if (rng.F() < .006f * Dt * Math.Min(1f, tp / 15f))
                { var cm = army.cmds[c]; Wound(cm); res.log.Add($"{t:0}s {cm.name} 부상 ({ArmyDefs.SectionName[s]} 성벽 위 난전)"); cmdSec[c] = -1; }
            }
        }

        // Write the battle back into the persistent army: survivors, xp, commander experience.
        public void Apply(BattleResult r)
        {
            foreach (var q in sq)
            {
                q.rec.men = Math.Max(0, (int)Math.Ceiling(q.Men - .01f));
                q.rec.xp += q.kills * 1f + (q.rec.men > 0 && r.win ? 10f : 0f);
                if (q.rec.men == 0) q.rec.xp = 0;
            }
            for (int c = 0; c < army.cmds.Count; c++)
            {
                var cm = army.cmds[c]; if (cm.state == CmdState.Dead) continue;
                bool served = cmdSec[c] >= 0 || overrunHit[c];
                if (served || cm.state == CmdState.Wounded) cm.battles++;
                if (served && r.win && cm.state == CmdState.Ready) cm.level = Math.Min(5, cm.level + 1);
            }
            if (r.win) army.gold += 120 + r.attKilled / 4;
            army.battle++; army.HealStep();
        }
    }
}
