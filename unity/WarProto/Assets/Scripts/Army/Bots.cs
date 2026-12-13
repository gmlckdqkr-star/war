using System;
using System.Collections.Generic;

// Reference players for headless checks. Smart reads the scouting report; the others do not.
namespace GG.Army
{
    public enum Policy { Idle, Random, Naive, Mismatch, Smart }
    public enum CmdMode { Smart, Reckless, Careful, None }

    public class ActiveCtl : IController
    {
        public void Tick(WallBattle b)
        {
            for (int c = 0; c < b.cmdSec.Length; c++)
            {
                int s = b.cmdSec[c]; if (s < 0 || b.usedActive[c]) continue;
                var k = b.army.cmds[c].kind;
                if (k == CmdKind.Iron && b.TopAt(s) >= 8f) b.UseActive(c);
                else if (k == CmdKind.Marksman && b.EnemiesInRange(s) >= 120f) b.UseActive(c);
                else if (k == CmdKind.Builder && b.WallFrac(s) < .35f) b.UseActive(c);
            }
        }
    }

    public static class Bots
    {
        const int S = ArmyDefs.Sections;

        public struct Threats { public float[] light, heavy, climb, sap; public int ram; }

        public static Threats Read(Scenario sc)
        {
            var r = new Threats { light = new float[S], heavy = new float[S], climb = new float[S], sap = new float[S], ram = -1 };
            foreach (var g in sc.groups)
            {
                int s = g.section; float m = g.men;
                switch (g.t)
                {
                    case Threat.Ladder: r.light[s] += m; r.climb[s] += m; break;
                    case Threat.Shield: r.heavy[s] += .8f * m; r.climb[s] += 1.2f * m; break;
                    case Threat.Armored: r.heavy[s] += 1.5f * m; r.climb[s] += 2f * m; break;
                    case Threat.Archers: r.light[s] += 1.2f * m; r.heavy[s] += .3f * m; break;
                    case Threat.Sappers: r.sap[s] += m; r.heavy[s] += .4f * m; break;
                    case Threat.Ram: r.ram = s; break;
                }
            }
            return r;
        }

        static int ArgMax(float[] v, Func<int, bool> ok = null) { int b = -1; for (int k = 0; k < v.Length; k++) if ((ok == null || ok(k)) && (b < 0 || v[k] > v[b])) b = k; return b < 0 ? 0 : b; }
        static int ArgMin(float[] v, Func<int, bool> ok = null) { int b = -1; for (int k = 0; k < v.Length; k++) if ((ok == null || ok(k)) && (b < 0 || v[k] < v[b])) b = k; return b < 0 ? 0 : b; }

        public static Deployment Deploy(Policy p, Army a, Scenario sc, uint seed, CmdMode cm = CmdMode.Smart)
        {
            var d = Deployment.Empty(a); if (p == Policy.Idle) return d;
            var th = Read(sc); var rng = new Rng(seed * 2654435761u + 99u);
            var sq = a.squads;
            if (p == Policy.Random) { for (int k = 0; k < sq.Count; k++) d.squadSection[k] = rng.I(S); }
            else if (p == Policy.Naive) { for (int k = 0; k < sq.Count; k++) d.squadSection[k] = k % S; }
            else if (p == Policy.Mismatch)
            {   // counter-wrong: bows at plate, crossbows at light troops, oil and engineers where nothing happens, spears where few climb
                var spears = new float[S];
                for (int k = 0; k < sq.Count; k++)
                {
                    int s;
                    switch (sq[k].cls)
                    {
                        case DefClass.Oil: s = ArgMin(th.climb, x => x != th.ram); break;
                        case DefClass.Engineer: s = ArgMin(th.climb, x => x != th.ram && th.sap[x] <= 0f); break;
                        case DefClass.Crossbow: s = ArgMax(th.light); break;
                        case DefClass.Archer: s = ArgMax(th.heavy); break;
                        default: var sc2 = new float[S]; for (int x = 0; x < S; x++) sc2[x] = th.climb[x] + 40f * spears[x]; s = ArgMin(sc2); spears[s] += 1f; break;
                    }
                    d.squadSection[k] = s;
                }
            }
            else SmartPlace(a, th, d);
            // commanders
            if (cm == CmdMode.None) return d;
            for (int c = 0; c < a.cmds.Count; c++)
            {
                var kind = a.cmds[c].kind; int s;
                if (p == Policy.Random) s = rng.I(S);
                else if (p == Policy.Naive) s = new[] { 2, 1, 3 }[c % 3];
                else
                {
                    var danger = new float[S]; var ranged = new float[S]; var eng = -1;
                    for (int x = 0; x < S; x++) { float sp = 0; for (int k = 0; k < sq.Count; k++) if (d.squadSection[k] == x && sq[k].cls == DefClass.Spear) sp += sq[k].men; danger[x] = th.climb[x] / (10f + sp); }
                    for (int k = 0; k < sq.Count; k++) { int x = d.squadSection[k]; if (x < 0) continue; if (sq[k].cls == DefClass.Archer || sq[k].cls == DefClass.Crossbow) ranged[x] += sq[k].men; if (sq[k].cls == DefClass.Engineer) eng = x; }
                    int worst = ArgMax(danger);
                    if (cm == CmdMode.Reckless) s = worst;
                    else if (kind == CmdKind.Iron) s = cm == CmdMode.Careful ? ArgMax(danger, x => x != worst) : worst;
                    else if (kind == CmdKind.Marksman) s = ArgMax(ranged, x => cm != CmdMode.Careful || x != worst);
                    else s = eng >= 0 ? eng : th.ram >= 0 ? th.ram : ArgMax(th.climb);
                }
                d.cmdSection[c] = s;
            }
            return d;
        }

        // Smart placement: specialists to the threat they counter, then spears so that no attacked section is left bare,
        // then remaining spears where climbers per spear are highest.
        static void SmartPlace(Army a, Threats th, Deployment d)
        {
            var sq = a.squads; var light = (float[])th.light.Clone(); var men = new float[S]; var melee = new float[S];
            var spearIdx = new List<int>();
            for (int k = 0; k < sq.Count; k++)
            {
                if (sq[k].men <= 0) continue; int s;
                switch (sq[k].cls)
                {
                    case DefClass.Oil: s = th.ram >= 0 ? th.ram : ArgMax(th.climb); break;
                    case DefClass.Engineer: { float ms = 0; foreach (var v in th.sap) ms = Math.Max(ms, v); s = ms > 0 ? ArgMax(th.sap) : th.ram >= 0 ? th.ram : ArgMax(th.climb); break; }
                    case DefClass.Crossbow: s = ArgMax(th.heavy); break;
                    case DefClass.Archer: s = ArgMax(light); light[s] *= .4f; break;
                    default: spearIdx.Add(k); continue;
                }
                d.squadSection[k] = s; men[s] += sq[k].men;
            }
            var climb = th.climb; var spears = new float[S];
            foreach (int k in spearIdx)
            {
                var score = new float[S];
                for (int x = 0; x < S; x++) score[x] = climb[x] <= 0f ? -1f : (men[x] <= 0f && spears[x] <= 0f ? 1e6f + climb[x] : climb[x] / (1f + spears[x] + men[x] / 60f));
                int s = ArgMax(score); d.squadSection[k] = s; spears[s] += 1f; men[s] += sq[k].men;
            }
        }

        // Between battles: refill with recruits (gold permitting), then drill the two greenest squads.
        public static void Between(Army a, bool train)
        {
            var order = new List<SquadRecord>(a.squads); order.Sort((x, y) => (y.size - y.men).CompareTo(x.size - x.men));
            a.Refill(order);
            if (!train) return;
            var cand = new List<SquadRecord>(a.squads); cand.Sort((x, y) => x.xp.CompareTo(y.xp));
            int n = 0; foreach (var s in cand) { if (n >= Army.DrillSlots) break; if (a.Drill(s)) n++; }
        }
    }
}
