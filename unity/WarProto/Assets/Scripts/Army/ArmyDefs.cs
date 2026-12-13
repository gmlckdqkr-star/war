using System;

// GG.Army: defender unit classes, enemy threat types and the counter tables.
// Pure C# (no UnityEngine) so it runs headless in dotnet and inside Unity unchanged.
namespace GG.Army
{
    public enum DefClass : byte { Spear, Archer, Crossbow, Oil, Engineer }
    public enum Threat : byte { Ladder, Shield, Armored, Ram, Archers, Sappers }

    public struct DefStat { public float hp, armor, ranged, melee, repair; public int charges; }
    public struct ThreatStat { public float hp, speed, melee, ranged, wallDps, gateDps, stopAt; public bool climbs; }

    public static class ArmyDefs
    {
        public const int Sections = 5, Gate = 2, DefClasses = 5, Threats = 6;
        public static readonly string[] SectionName = { "서쪽 탑", "서쪽 성벽", "성문", "동쪽 성벽", "동쪽 탑" };
        public static readonly string[] DefName = { "창병", "궁수", "석궁병", "끓는 기름조", "공병" };
        public static readonly string[] ThreatName = { "사다리 보병", "방패 보병", "중갑 보병", "공성추", "적 궁수", "파쇄병" };
        public static readonly float[] WallMax = { 2400f, 1400f, 1600f, 1400f, 2400f };   // towers are hard to sap; index 2 is the gate

        public static DefStat Def(DefClass c) => c switch
        {
            DefClass.Spear => new DefStat { hp = 100, armor = .4f, melee = 3.6f },
            DefClass.Archer => new DefStat { hp = 70, armor = .15f, ranged = 2.4f, melee = 1.2f },
            DefClass.Crossbow => new DefStat { hp = 85, armor = .3f, ranged = 1.4f, melee = 1.6f },
            DefClass.Oil => new DefStat { hp = 70, armor = .2f, melee = 1.2f, charges = 5 },
            _ => new DefStat { hp = 85, armor = .3f, melee = 2.0f, repair = 1.1f },
        };

        public static ThreatStat T(Threat t) => t switch
        {
            Threat.Ladder => new ThreatStat { hp = 45, speed = 3.0f, melee = 3.2f, climbs = true },
            Threat.Shield => new ThreatStat { hp = 65, speed = 2.4f, melee = 3.0f, climbs = true },
            Threat.Armored => new ThreatStat { hp = 110, speed = 2.0f, melee = 5.5f, climbs = true },
            Threat.Ram => new ThreatStat { hp = 2200, speed = 1.2f, gateDps = 22f },
            Threat.Archers => new ThreatStat { hp = 40, speed = 3.0f, melee = 1.5f, ranged = .6f, stopAt = 70f },
            _ => new ThreatStat { hp = 55, speed = 2.4f, melee = 2.5f, wallDps = 1.0f },
        };

        // Ranged counter table [defender, threat]: archers shred light troops, crossbows pierce shields and plate.
        static readonly float[,] RangedT =
        {   //   Ladder Shield Armored Ram  Archers Sappers
            {   0,     0,     0,     0,    0,     0   },   // Spear
            {   1.0f,  .3f,   .2f,   .02f, 1.0f,  .35f },  // Archer
            {   .9f,   .85f,  1.0f,  .08f, 1.2f,  .9f },   // Crossbow
            {   0,     0,     0,     0,    0,     0   },   // Oil
            {   0,     0,     0,     0,    0,     0   },   // Engineer
        };
        // Melee counter table [defender, threat] on the wall walk, at a breach and in the courtyard.
        static readonly float[,] MeleeT =
        {
            {   1.0f,  .9f,   .8f,   0,    1.0f,  1.0f },   // Spear (long reach at the ladder head)
            {   1.0f,  .8f,   .5f,   0,    1.0f,  1.0f },
            {   1.0f,  .9f,   .7f,   0,    1.0f,  1.0f },
            {   1.0f,  .8f,   .5f,   0,    1.0f,  1.0f },
            {   1.0f,  .8f,   .6f,   0,    1.0f,  1.0f },
        };
        public static float Ranged(DefClass d, Threat t) => RangedT[(int)d, (int)t];
        public static float Melee(DefClass d, Threat t) => MeleeT[(int)d, (int)t];

        // Boiling oil: per pour, up to OilMen men at the wall foot take OilDmg each; a ram takes OilRam. Murder holes over the gate x1.3.
        public const float OilDmg = 45f, OilRam = 450f, OilCd = 6f; public const int OilMen = 30;
        public static float OilMult(Threat t) => t == Threat.Armored ? .8f : t == Threat.Sappers ? 1.2f : 1f;

        // Veterancy ranks (xp thresholds) and their effect.
        public static readonly int[] RankXp = { 0, 40, 100, 200, 350 };
        public static readonly string[] RankName = { "신병", "숙련", "고참", "정예", "근위" };
        public static int Rank(float xp) { int r = 0; for (int k = 1; k < RankXp.Length; k++) if (xp >= RankXp[k]) r = k; return r; }
        public static float RankDmg(int r) => 1f + .08f * r;
        public static float RankMorale(int r) => 8f * r;
        public const float DrillXp = 35f, DrillCap = 100f;   // drill alone reaches 고참 at most; higher ranks only through battle
    }
}
