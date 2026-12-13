using System;
using System.Collections.Generic;
using GG.Army;

// ArmyAdapter.cs: turns a SiegeSetup (daily or campaign) into a GG.Army wall battle: the enemy waves by doctrine,
// the day's twists, and our army's handicaps. Also a reactive reference player that re-deploys squads mid-battle
// (what a player does by dragging), used to show that fog/feint days reward reacting, not only planning.
namespace GG.Chronicle
{
    public static class ArmyAdapter
    {
        public const float Base = 1.2f;   // same base as GG.Army.Scenarios.Difficulty

        // (threat, men, slot, t): slot 0..3 = shuffled non-gate sections, 4 = gate.
        struct W { public Threat t; public int men, slot; public float at; public W(Threat t, int men, int slot, float at) { this.t = t; this.men = men; this.slot = slot; this.at = at; } }

        static W[] Template(Doctrine d) => d switch
        {
            Doctrine.Horde => new[] { new W(Threat.Archers, 90, 0, 0), new W(Threat.Archers, 70, 1, 0), new W(Threat.Ladder, 120, 0, 5), new W(Threat.Ladder, 110, 1, 5), new W(Threat.Ladder, 60, 2, 10),
                                      new W(Threat.Shield, 60, 4, 10), new W(Threat.Ladder, 100, 0, 70), new W(Threat.Ladder, 90, 3, 70), new W(Threat.Ladder, 80, 1, 80) },
            Doctrine.Heavy => new[] { new W(Threat.Ram, 1, 4, 0), new W(Threat.Armored, 80, 0, 5), new W(Threat.Shield, 90, 1, 5), new W(Threat.Archers, 60, 2, 0), new W(Threat.Ladder, 80, 2, 10),
                                      new W(Threat.Ladder, 70, 3, 10), new W(Threat.Armored, 60, 0, 75), new W(Threat.Shield, 60, 4, 75), new W(Threat.Ladder, 70, 1, 80) },
            Doctrine.Engineer => new[] { new W(Threat.Ram, 1, 4, 0), new W(Threat.Sappers, 50, 0, 0), new W(Threat.Archers, 70, 1, 0), new W(Threat.Archers, 50, 2, 0), new W(Threat.Armored, 60, 1, 10),
                                      new W(Threat.Ladder, 100, 2, 10), new W(Threat.Shield, 70, 3, 10), new W(Threat.Ladder, 100, 0, 80), new W(Threat.Armored, 50, 3, 85), new W(Threat.Shield, 60, 4, 85), new W(Threat.Ladder, 80, 1, 90) },
            Doctrine.Gunpowder => new[] { new W(Threat.Archers, 110, 0, 0), new W(Threat.Archers, 90, 1, 0), new W(Threat.Shield, 80, 0, 8), new W(Threat.Ladder, 110, 1, 8), new W(Threat.Ladder, 80, 2, 12),
                                      new W(Threat.Shield, 60, 4, 10), new W(Threat.Ladder, 100, 3, 75), new W(Threat.Archers, 60, 2, 70), new W(Threat.Ladder, 90, 0, 85) },
            _ => new[] { new W(Threat.Ram, 1, 4, 0), new W(Threat.Ladder, 140, 0, 0), new W(Threat.Ladder, 130, 1, 0), new W(Threat.Archers, 40, 1, 0), new W(Threat.Ladder, 90, 3, 5),
                         new W(Threat.Shield, 50, 4, 5), new W(Threat.Ladder, 120, 2, 60), new W(Threat.Ladder, 100, 0, 70) },
        };

        // real = what attacks; visible = the scouting report the player (and the bots) see before deploying.
        public static Scenario Build(SiegeSetup st, out Scenario visible)
        {
            var r = new GG.Army.Rng(st.seed | 1u);
            int[] fl = { 0, 1, 3, 4 };
            for (int k = 3; k > 0; k--) { int j = r.I(k + 1); int t = fl[k]; fl[k] = fl[j]; fl[j] = t; }
            var sc = new Scenario { name = st.siege.Title, keepHp = 1500f };
            foreach (var w in Template(st.siege.doc))
            {
                int sec = w.slot == 4 ? ArmyDefs.Gate : fl[w.slot];
                int men = w.t == Threat.Ram ? 1 : Math.Max(5, (int)Math.Round(w.men * Base * st.strength * r.R(.9f, 1.1f)));
                sc.groups.Add(new GroupSpec { t = w.t, section = sec, men = men, spawnT = w.at + r.R(0f, 8f) });
            }
            var g = sc.groups;
            if (st.Has(Mod.Rain)) for (int k = 0; k < g.Count; k++) if (g[k].t == Threat.Archers) { var x = g[k]; x.men = Math.Max(5, (int)(x.men * .6f)); g[k] = x; }
            if (st.Has(Mod.DoubleSappers))
            {
                bool any = false;
                for (int k = 0; k < g.Count; k++) if (g[k].t == Threat.Sappers) { var x = g[k]; x.men *= 2; g[k] = x; any = true; }
                if (!any) g.Add(new GroupSpec { t = Threat.Sappers, section = fl[0], men = (int)(50 * Base * st.strength), spawnT = 2f });
            }
            if (st.Has(Mod.DoubleRam)) g.Add(new GroupSpec { t = Threat.Ram, section = ArmyDefs.Gate, men = 1, spawnT = 40f });
            if (st.Has(Mod.NightAssault)) for (int k = 0; k < g.Count; k++) { var x = g[k]; if (x.spawnT < 20f && x.t != Threat.Ram) x.men = (int)(x.men * 1.15f); x.spawnT *= .7f; g[k] = x; }
            if (st.Has(Mod.SecondWave)) { int n = g.Count; for (int k = 0; k < n; k++) if (g[k].spawnT < 20f && g[k].t != Threat.Ram) g.Add(new GroupSpec { t = g[k].t, section = g[k].section, men = Math.Max(5, (int)(g[k].men * .6f)), spawnT = g[k].spawnT + 150f }); }

            visible = new Scenario { name = sc.name, keepHp = sc.keepHp }; visible.groups.AddRange(g);
            if (st.Has(Mod.Fog)) visible.groups.RemoveAll(x => x.spawnT > 30f);
            if (st.Has(Mod.Feint))
            {   // the biggest flank group really swings to the mirror section and arrives 40 s late; a decoy shows where it was reported
                int big = -1; for (int k = 0; k < g.Count; k++) if (g[k].section != ArmyDefs.Gate && g[k].t != Threat.Archers && (big < 0 || g[k].men > g[big].men)) big = k;
                if (big >= 0)
                {
                    var x = g[big]; int from = x.section;
                    g.Add(new GroupSpec { t = Threat.Archers, section = from, men = (int)(40 * Base * st.strength), spawnT = x.spawnT });
                    x.section = ArmyDefs.Sections - 1 - from; x.spawnT += 40f; g[big] = x;
                    visible.groups.Add(new GroupSpec { t = Threat.Archers, section = from, men = (int)(40 * Base * st.strength), spawnT = g[big].spawnT - 40f });
                }
            }
            return sc;
        }

        // Our army for the day (a copy; the persistent army is not touched by daily twists).
        public static GG.Army.Army ArmyFor(SiegeSetup st, GG.Army.Army baseArmy = null)
        {
            var a = GG.Army.Army.Load((baseArmy ?? GG.Army.Army.Starter()).Save());
            foreach (var s in a.squads)
            {
                if (st.Has(Mod.NoOil) && s.cls == DefClass.Oil) s.men = 0;
                if (st.Has(Mod.NoCrossbow) && s.cls == DefClass.Crossbow) s.men = 0;
            }
            if (st.Has(Mod.SpearShort)) foreach (var s in a.squads) if (s.cls == DefClass.Spear && s.men > 0) { s.men /= 2; break; }
            if (st.Has(Mod.Militia)) a.squads.Add(new SquadRecord { id = 100, cls = DefClass.Spear, men = 30, name = "의병" });
            return a;
        }

        public static DailyResult ToResult(int day, WallBattle b, BattleResult br, GG.Army.Army a)
        {
            var r = new DailyResult { day = Math.Max(0, day), held = br.win, timeSec = (int)br.time, lossPct = br.defStart > 0 ? (int)Math.Round(100f * br.defLost / br.defStart) : 0 };
            for (int s = 0; s < 5; s++) { float f = b.WallFrac(s); r.walls[s] = (byte)(f > .66f ? 0 : f > .01f ? 1 : 2); }
            int alive = 0; foreach (var c in a.cmds) if (c.state != CmdState.Dead) alive++;
            r.cmdsAlive = Math.Min(3, Math.Max(0, alive - br.cmdKilled));
            return r;
        }
    }

    // A player who watches the walls and drags squads: every 2 s at most one move; a squad moves at most every 12 s.
    // Spears go where climbers stand on the wall walk or mass at the foot and nobody defends; idle bows go to the busiest section.
    public class ReactiveCtl : IController
    {
        readonly ActiveCtl act = new ActiveCtl(); float next; readonly Dictionary<WallBattle.Sq, float> moved = new Dictionary<WallBattle.Sq, float>();
        public int moves;

        public void Tick(WallBattle b)
        {
            act.Tick(b);
            if (b.t < next) return;
            next = b.t + 2f;
            const int S = ArmyDefs.Sections;
            var need = new float[S]; var have = new float[S]; var busy = new float[S]; var pending = new bool[S];
            foreach (var g in b.gs)
            {
                if (g.st >= 3 || g.t == Threat.Archers) continue;
                pending[g.sec] = true;   // something that climbs, saps or rams is still coming here
                if (g.st == 2 && g.t != Threat.Ram) need[g.sec] += g.Men;
            }
            for (int s = 0; s < S; s++) { need[s] += b.TopAt(s) * 3f; busy[s] = b.EnemiesInRange(s) + need[s]; }
            foreach (var q in b.sq) if (q.Active && q.sec >= 0 && q.rec.cls == DefClass.Spear) have[q.sec] += q.Men;
            int worst = -1; float wv = 0;
            for (int s = 0; s < S; s++) { float v = need[s] - have[s] * 2.5f; if (need[s] > 15f && v > wv) { wv = v; worst = s; } }
            if (worst >= 0 && Move(b, worst, DefClass.Spear, pending)) return;
            int hot = 0; for (int s = 1; s < S; s++) if (busy[s] > busy[hot]) hot = s;
            if (busy[hot] > 60f) { if (Move(b, hot, DefClass.Archer, pending)) return; Move(b, hot, DefClass.Crossbow, pending); }
        }

        // Only take squads from the reserve or from sections where nothing that climbs, saps or rams is still coming.
        bool Move(WallBattle b, int to, DefClass cls, bool[] pending)
        {
            WallBattle.Sq best = null;
            foreach (var q in b.sq)
            {
                if (!q.Active || q.rec.cls != cls || q.sec == to) continue;
                if (moved.TryGetValue(q, out var at) && b.t - at < 12f) continue;
                if (q.sec >= 0 && pending[q.sec]) continue;
                if (best == null || q.Men > best.Men) best = q;
            }
            if (best == null) return false;
            best.sec = to; moved[best] = b.t; moves++; return true;
        }
    }
}
