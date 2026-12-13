using System;
using System.Collections.Generic;

// Enemy assaults. The scouting report the player sees before deploying is exactly this list (type, section, men, arrival).
namespace GG.Army
{
    public struct GroupSpec { public Threat t; public int section, men; public float spawnT; }

    public class Scenario
    {
        public string name; public List<GroupSpec> groups = new List<GroupSpec>(); public float keepHp = 1500f;
        public int Men(int section, Threat t) { int n = 0; foreach (var g in groups) if (g.section == section && g.t == t) n += g.men; return n; }
    }

    public struct Rng
    {
        uint s;
        public Rng(uint seed) { s = seed * 747796405u + 2891336453u; if (s == 0) s = 1; }
        public uint Next() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return s; }
        public float F() => (Next() & 0xFFFFFF) / 16777216f;
        public float R(float a, float b) => a + (b - a) * F();
        public int I(int n) => (int)(Next() % (uint)n);
    }

    public static class Scenarios
    {
        public static readonly string[] Names = { "몽골 선봉대", "십자군 본대", "오스만 대공세" };

        // battle 0..2; the seed shuffles which flank gets which troops, sizes (+-20%) and timings.
        public static float Difficulty = 1.2f;   // scales enemy numbers; 1.2 tuned so the scouting-aware bot wins ~90%

        public static Scenario Make(int battle, uint seed)
        {
            var r = new Rng(seed * 31u + (uint)battle * 7919u + 17u);
            var sc = new Scenario { name = Names[battle] };
            int[] fl = { 0, 1, 3, 4 };   // non-gate sections, shuffled
            for (int k = 3; k > 0; k--) { int j = r.I(k + 1); int t = fl[k]; fl[k] = fl[j]; fl[j] = t; }
            void G(Threat t, int sec, int men, float at) { int m = t == Threat.Ram ? 1 : Math.Max(5, (int)Math.Round(men * Difficulty * r.R(.8f, 1.2f))); sc.groups.Add(new GroupSpec { t = t, section = sec, men = m, spawnT = at + r.R(0f, 8f) }); }
            switch (battle)
            {
                case 0:   // light horde: masses of ladder men, horse archers screening, one shield column
                    G(Threat.Archers, fl[0], 80, 0); G(Threat.Archers, fl[1], 70, 0);
                    G(Threat.Ladder, fl[0], 110, 5); G(Threat.Ladder, fl[1], 100, 5); G(Threat.Ladder, fl[2], 60, 10); G(Threat.Shield, ArmyDefs.Gate, 70, 10);
                    G(Threat.Ladder, fl[0], 90, 70); G(Threat.Ladder, fl[3], 90, 70); G(Threat.Ladder, fl[1], 80, 80);
                    sc.keepHp = 1500; break;
                case 1:   // heavy: plate on one flank, shields on another, ram at the gate
                    G(Threat.Ram, ArmyDefs.Gate, 1, 0); G(Threat.Armored, fl[0], 70, 5); G(Threat.Shield, fl[1], 80, 5);
                    G(Threat.Archers, fl[2], 60, 0); G(Threat.Ladder, fl[2], 80, 10); G(Threat.Ladder, fl[3], 70, 10);
                    G(Threat.Armored, fl[0], 50, 75); G(Threat.Shield, ArmyDefs.Gate, 60, 75); G(Threat.Ladder, fl[1], 70, 80);
                    sc.keepHp = 1500; break;
                default:  // combined arms: sappers at the curtain, ram, archers, plate and ladders
                    G(Threat.Ram, ArmyDefs.Gate, 1, 0); G(Threat.Sappers, fl[0], 45, 0); G(Threat.Archers, fl[1], 70, 0); G(Threat.Archers, fl[2], 50, 0);
                    G(Threat.Armored, fl[1], 60, 10); G(Threat.Ladder, fl[2], 100, 10); G(Threat.Shield, fl[3], 70, 10);
                    G(Threat.Ladder, fl[0], 100, 80); G(Threat.Armored, fl[3], 50, 85); G(Threat.Shield, ArmyDefs.Gate, 60, 85); G(Threat.Ladder, fl[1], 80, 90);
                    sc.keepHp = 1500; break;
            }
            return sc;
        }
    }
}
