using System;
using System.Collections.Generic;

namespace GG.Meta
{
    /// <summary>What the battle sim reports when a battle ends.</summary>
    public struct BattleReport
    {
        public bool Won;
        public int DefendersKilled;
        public int DefendersWounded;
        public int WallDamagePct;   // integrity points lost in this battle
    }

    /// <summary>What the battle sim should start the next battle with.</summary>
    public struct BattleSetup
    {
        public int Chapter, BattleIndex;
        public int Troops;          // fit defenders available
        public int StartMorale;     // 0..100
        public int WallIntegrity;   // 0..100; the sim can pre-damage wall columns from this
        public float GateHpMul, HornCavalryMul, ArcherAmmoMul;
    }

    /// <summary>
    /// The campaign between battles: economy, lingering conditions, periodic threats.
    /// Everything that changes is in <see cref="SaveData"/>, so the game can be killed at any point and resumed.
    /// </summary>
    public class Campaign
    {
        public const int BattlesPerChapter = 3;
        public SaveData Data { get; private set; }
        public CastleState Castle { get { return Data.Castle; } }

        public Campaign(SaveData data) { Data = data ?? SaveData.NewGame(0); }

        public BattleSetup GetBattleSetup()
        {
            var s = Castle;
            return new BattleSetup
            {
                Chapter = s.Chapter, BattleIndex = s.BattlesWon,
                Troops = s.Troops, StartMorale = s.Morale, WallIntegrity = s.Wall,
                GateHpMul = s.Next.GateHpMul, HornCavalryMul = s.Next.HornCavalryMul, ArcherAmmoMul = s.Next.ArcherAmmoMul,
            };
        }

        /// <summary>Call once when a battle ends. Runs the intermission and may raise a threat (see <see cref="SaveData.Pending"/>).</summary>
        public List<string> EndBattle(BattleReport r)
        {
            if (Data.Pending.Active) throw new InvalidOperationException("resolve the pending threat first");
            var log = new List<string>();
            var s = Castle;
            s.Next = NextBattle.Neutral;   // one-shot modifiers are used up

            int killed = Math.Min(Math.Max(0, r.DefendersKilled), s.Troops);
            s.Troops -= killed;
            int wounded = Math.Min(Math.Max(0, r.DefendersWounded), s.Troops);
            s.Troops -= wounded; s.Wounded += wounded;
            s.Wall -= Math.Max(0, r.WallDamagePct);

            if (r.Won)
            {
                s.BattlesWon++;
                int reward = 50 + 20 * s.Chapter;
                s.Gold += reward; s.Morale += 8;
                log.Add("승리. 금화 +" + reward);
                if (s.BattlesWon % BattlesPerChapter == 0) { s.Chapter++; log.Add(s.Chapter + "장으로 넘어갑니다."); }
            }
            else
            {
                s.Morale -= 12; s.Unrest += 8;
                log.Add("패배. 같은 전투를 다시 준비합니다.");
            }
            s.Clamp();
            Intermission(log);
            Data.Stats.Battles++;

            if (r.Won)
            {
                var p = ThreatSystem.Roll(s, ref Data.Rng, Data.QuietStreak, Data.LastThreat);
                if (p.Active) { Data.Pending = p; Data.QuietStreak = 0; Data.LastThreat = p.Kind; Data.Stats.Threats++; }
                else if (s.BattlesWon >= ThreatSystem.GraceBattles) Data.QuietStreak++;
            }
            return log;
        }

        void Intermission(List<string> log)
        {
            var s = Castle;
            // lingering conditions
            for (int i = s.Conditions.Count - 1; i >= 0; i--)
            {
                var c = s.Conditions[i];
                if (c.Kind == ThreatKind.Plague)
                {
                    int dead = s.Troops * (3 * c.Severity) / 100 + s.Wounded * (5 * c.Severity) / 100;
                    s.Troops -= s.Troops * (3 * c.Severity) / 100;
                    s.Wounded -= s.Wounded * (5 * c.Severity) / 100;
                    log.Add("역병으로 " + dead + "명을 잃었습니다.");
                }
                c.BattlesLeft--;
                if (c.BattlesLeft <= 0) { s.Conditions.RemoveAt(i); log.Add(ThreatCatalog.Name(c.Kind) + "이(가) 잦아들었습니다."); }
                else s.Conditions[i] = c;
            }
            // wounded recover (slower during plague)
            int healPct = s.HasCondition(ThreatKind.Plague) ? 10 : 30 + 15 * s.Mit.Infirmary;
            int healed = s.Wounded * healPct / 100;
            s.Wounded -= healed; s.Troops += healed;
            // food
            int produce = 15 + 10 * s.Mit.Granary + s.Population / 16;
            int eat = (s.Population + s.Troops + s.Wounded) / 15;
            s.Food += produce - eat;
            if (s.Food <= 0)
            {
                s.Food = 0; s.Morale -= 10; s.Unrest += 15;
                int desert = s.Troops * 3 / 100; s.Troops -= desert;
                log.Add("식량이 바닥났습니다. 탈영 " + desert + "명.");
            }
            // mood
            if (s.Morale < 40) s.Unrest += 5;
            else if (s.Morale > 70) s.Unrest -= 4;
            else s.Unrest -= 1;
            s.Morale += s.Morale < 60 ? 3 : s.Morale > 60 ? -2 : 0;
            // masons patch the wall a little between battles (more with the masonry building)
            s.Wall += 6 + 4 * s.Mit.Masonry;
            // recruits from the town keep the garrison alive in long campaigns
            int recruits = Math.Min(s.Population / 30, Math.Max(0, 300 - s.Troops - s.Wounded));
            if (s.Unrest < 60) { s.Troops += recruits; s.Population -= recruits; }
            if (s.Food > 0) s.Population += s.Population * 3 / 100;
            s.Clamp();
        }

        /// <summary>Gold cost of raising a mitigation building to the next level (0 = already max).</summary>
        public int BuildCost(ThreatKind k)
        {
            int lv = Castle.Mit.For(k);
            return lv >= 3 ? 0 : 150 * (lv + 1) * (lv + 1);   // 150, 600, 1350
        }

        /// <summary>Raises the building that softens <paramref name="k"/>. The castle-growth screen calls this.</summary>
        public bool Build(ThreatKind k)
        {
            int cost = BuildCost(k);
            if (cost == 0 || Castle.Gold < cost) return false;
            Castle.Gold -= cost;
            switch (k)
            {
                case ThreatKind.Plague: Castle.Mit.Infirmary++; break;
                case ThreatKind.Fire: Castle.Mit.Cistern++; break;
                case ThreatKind.Earthquake: Castle.Mit.Masonry++; break;
                case ThreatKind.Famine: Castle.Mit.Granary++; break;
                case ThreatKind.Revolt: Castle.Mit.Watch++; break;
                default: Castle.Gold += cost; return false;
            }
            Castle.Clamp();
            return true;
        }

        /// <summary>Options for the pending threat, with affordability already worked out.</summary>
        public Choice[] PendingChoices()
        {
            return Data.Pending.Active ? ThreatCatalog.Choices(Data.Pending.Kind, Data.Pending.Severity, Castle) : new Choice[0];
        }

        public string ResolvePending(int choice)
        {
            if (!Data.Pending.Active) throw new InvalidOperationException("no pending threat");
            string text;
            ThreatSystem.Resolve(Castle, Data.Pending, choice, out text);
            Data.Pending = default(PendingThreat);
            return text;
        }
    }
}
