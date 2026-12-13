using System;
using System.Collections.Generic;

namespace GG.Meta
{
    /// <summary>Kinds of periodic threat between battles.</summary>
    public enum ThreatKind { None = 0, Plague = 1, Fire = 2, Earthquake = 3, Famine = 4, Revolt = 5 }

    /// <summary>A lingering effect that lasts for a number of battles (e.g. an untreated plague).</summary>
    public struct Condition
    {
        public ThreatKind Kind;
        public int Severity;     // 1..3
        public int BattlesLeft;  // ticks down at each intermission
    }

    /// <summary>Mitigation levels a castle-growth system can raise (0..3). Each one softens one threat.</summary>
    public struct Mitigation
    {
        public int Infirmary;  // plague: lower severity, faster wound healing
        public int Cistern;    // fire: lower severity
        public int Masonry;    // earthquake: lower severity, cheaper repairs
        public int Granary;    // famine: lower severity, more food
        public int Watch;      // revolt: lower severity, better speech odds

        public int For(ThreatKind k)
        {
            switch (k)
            {
                case ThreatKind.Plague: return Infirmary;
                case ThreatKind.Fire: return Cistern;
                case ThreatKind.Earthquake: return Masonry;
                case ThreatKind.Famine: return Granary;
                case ThreatKind.Revolt: return Watch;
                default: return 0;
            }
        }
    }

    /// <summary>One-shot modifiers for the next battle only. 1 = unchanged.</summary>
    public struct NextBattle
    {
        public float GateHpMul;        // revolt sabotage
        public float HornCavalryMul;   // horses slaughtered for food
        public float ArcherAmmoMul;    // stores burnt
        public static NextBattle Neutral { get { return new NextBattle { GateHpMul = 1f, HornCavalryMul = 1f, ArcherAmmoMul = 1f }; } }
    }

    /// <summary>The castle between battles. All values are ints so the simulation is exactly reproducible.</summary>
    [Serializable]
    public class CastleState
    {
        public const int MaxStat = 100;

        public int Chapter = 1;          // 1-based
        public int BattlesWon;           // campaign progress
        public int Population = 400;     // civilians
        public int Troops = 200;         // fit to fight
        public int Wounded;              // recovering, not available
        public int Food = 200;
        public int Gold = 120;
        public int Morale = 60;          // 0..100
        public int Unrest = 10;          // 0..100
        public int Wall = 100;           // wall integrity %, 0..100
        public Mitigation Mit;
        public NextBattle Next = NextBattle.Neutral;
        public List<Condition> Conditions = new List<Condition>();

        public bool HasCondition(ThreatKind k) { return Conditions.Exists(c => c.Kind == k); }

        /// <summary>Keeps every value in its legal range. Called after every change.</summary>
        public void Clamp()
        {
            Population = Math.Max(0, Population);
            Troops = Math.Max(0, Troops);
            Wounded = Math.Max(0, Wounded);
            Food = Math.Max(0, Food);
            Gold = Math.Max(0, Gold);
            Morale = Clamp100(Morale);
            Unrest = Clamp100(Unrest);
            Wall = Clamp100(Wall);
            Mit.Infirmary = Clamp3(Mit.Infirmary); Mit.Cistern = Clamp3(Mit.Cistern); Mit.Masonry = Clamp3(Mit.Masonry);
            Mit.Granary = Clamp3(Mit.Granary); Mit.Watch = Clamp3(Mit.Watch);
        }

        static int Clamp100(int v) { return v < 0 ? 0 : v > MaxStat ? MaxStat : v; }
        static int Clamp3(int v) { return v < 0 ? 0 : v > 3 ? 3 : v; }

        public CastleState Clone()
        {
            var c = (CastleState)MemberwiseClone();
            c.Conditions = new List<Condition>(Conditions);
            return c;
        }
    }
}
