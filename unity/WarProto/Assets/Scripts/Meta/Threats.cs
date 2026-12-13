using System;
using System.Collections.Generic;

namespace GG.Meta
{
    /// <summary>A change to the castle. Percent fields are applied to the current value.</summary>
    public struct Delta
    {
        public int Gold, Food, Population, Troops, Morale, Unrest, Wall;
        public int TroopsPct, PopulationPct, FoodPct;   // negative = lose that % of current
        public int WoundPct;                            // % of troops moved to wounded
        public ThreatKind AddCondition; public int ConditionBattles;
        public ThreatKind ClearCondition;
        public float GateHpMul, HornCavalryMul, ArcherAmmoMul;  // 0 = unchanged

        public bool CostsGold { get { return Gold < 0; } }
    }

    /// <summary>One option the player can pick for a threat. Outcome B only happens with probability 1 - SuccessChance.</summary>
    public class Choice
    {
        public string Title, Detail;
        public Delta Effect;
        public double SuccessChance = 1.0;   // 1 = certain
        public Delta FailEffect;             // applied instead of Effect on failure
        public string FailText;
        public bool Affordable(CastleState s) { return s.Gold + Effect.Gold >= 0 && s.Food + Effect.Food >= 0; }
    }

    /// <summary>A threat waiting for the player's answer. Persisted, so a restart shows exactly the same threat.</summary>
    public struct PendingThreat
    {
        public ThreatKind Kind;
        public int Severity;
        public ulong OutcomeSeed;   // fixed when the threat is rolled, so picking A, restarting and picking A again gives the same result
        public bool Active { get { return Kind != ThreatKind.None; } }
    }

    public static class ThreatCatalog
    {
        public static readonly ThreatKind[] All = { ThreatKind.Plague, ThreatKind.Fire, ThreatKind.Earthquake, ThreatKind.Famine, ThreatKind.Revolt };

        public static string Name(ThreatKind k)
        {
            switch (k)
            {
                case ThreatKind.Plague: return "역병";
                case ThreatKind.Fire: return "대화재";
                case ThreatKind.Earthquake: return "지진";
                case ThreatKind.Famine: return "기근";
                case ThreatKind.Revolt: return "민란";
                default: return "";
            }
        }

        public static string Intro(ThreatKind k, int sev)
        {
            string level = sev >= 3 ? "심각한 " : sev == 2 ? "" : "작은 ";
            switch (k)
            {
                case ThreatKind.Plague: return level + "역병이 막사에 돌기 시작했습니다. 부상병이 많을수록 빨리 퍼집니다.";
                case ThreatKind.Fire: return "밤사이 성 안 창고 거리에 " + level + "불이 났습니다.";
                case ThreatKind.Earthquake: return level + "지진이 성벽을 흔들었습니다. 금이 간 구간이 보입니다.";
                case ThreatKind.Famine: return level + "흉년입니다. 곡식 창고가 빠르게 비어갑니다.";
                case ThreatKind.Revolt: return "굶주림과 공포에 지친 주민들이 " + level + "소요를 일으켰습니다.";
                default: return "";
            }
        }

        /// <summary>
        /// The three options for a threat. Rule: at least one option never costs gold or food,
        /// so the player is never stuck. Severity 1..3 scales every number.
        /// </summary>
        public static Choice[] Choices(ThreatKind k, int s, CastleState st)
        {
            switch (k)
            {
                case ThreatKind.Plague:
                    return new[]
                    {
                        new Choice { Title = "격리 구역 봉쇄", Detail = "환자를 성 북쪽 탑에 가둡니다. 병사 일부를 잃지만 확산을 끊습니다.",
                            Effect = new Delta { Gold = -15 * s, TroopsPct = -3 * s, Morale = -5, ClearCondition = ThreatKind.Plague } },
                        new Choice { Title = "떠돌이 의원 고용", Detail = "비싸지만 대부분을 살립니다. 의원이 사기꾼일 수도 있습니다.",
                            Effect = new Delta { Gold = -40 * s, ClearCondition = ThreatKind.Plague, Morale = 5 },
                            SuccessChance = 0.8 + 0.05 * st.Mit.Infirmary,
                            FailEffect = new Delta { Gold = -40 * s, AddCondition = ThreatKind.Plague, ConditionBattles = 1 + s, Morale = -10 },
                            FailText = "의원은 금화를 챙겨 밤에 사라졌습니다. 역병은 계속됩니다." },
                        new Choice { Title = "기도하며 버틴다", Detail = "비용은 없습니다. 역병이 몇 전투 동안 병사를 갉아먹습니다.",
                            Effect = new Delta { AddCondition = ThreatKind.Plague, ConditionBattles = 1 + s, Morale = -8 } },
                    };
                case ThreatKind.Fire:
                    return new[]
                    {
                        new Choice { Title = "주민 물동이 행렬", Detail = "주민이 불을 끕니다. 일부가 다치고 창고 일부가 탑니다.",
                            Effect = new Delta { PopulationPct = -2 * s, FoodPct = -8 * s } },
                        new Choice { Title = "병사 투입", Detail = "수비대가 불길을 잡습니다. 창고는 지키지만 화상자가 생깁니다.",
                            Effect = new Delta { WoundPct = 4 * s, Morale = 5 } },
                        new Choice { Title = "집을 헐어 방화대", Detail = "불길 앞 집들을 허물어 확산을 막습니다. 보상금이 들고 주민이 분노합니다.",
                            Effect = new Delta { Gold = -20 * s, Unrest = 6 * s, FoodPct = -3 * s } },
                    };
                case ThreatKind.Earthquake:
                    int repair = Math.Max(1, 3 - st.Mit.Masonry);
                    return new[]
                    {
                        new Choice { Title = "석공 총동원", Detail = "금화로 석공을 불러 바로 메웁니다.",
                            Effect = new Delta { Gold = -12 * s * repair, Wall = -3 * s } },
                        new Choice { Title = "주민 부역", Detail = "주민에게 돌을 나르게 합니다. 공짜지만 원성을 삽니다.",
                            Effect = new Delta { Unrest = 10 * s, Wall = -6 * s } },
                        new Choice { Title = "다음 전투까지 둔다", Detail = "비용은 없지만 갈라진 성벽으로 적을 맞습니다.",
                            Effect = new Delta { Wall = -14 * s, Morale = -5 } },
                    };
                case ThreatKind.Famine:
                    return new[]
                    {
                        new Choice { Title = "배급 절반", Detail = "식량을 아끼지만 사기가 떨어지고 주민이 술렁입니다.",
                            Effect = new Delta { FoodPct = -10 * s, Morale = -6 * s, Unrest = 8 * s } },
                        new Choice { Title = "상단에서 곡물 구입", Detail = "금화로 곡물을 사들입니다.",
                            Effect = new Delta { Gold = -30 * s, FoodPct = -5 * s } },
                        new Choice { Title = "군마를 잡는다", Detail = "식량은 해결되지만 다음 전투의 뿔나팔 기병이 줄어듭니다.",
                            Effect = new Delta { Food = 40 * s, HornCavalryMul = 1f - 0.2f * s } },
                    };
                case ThreatKind.Revolt:
                    return new[]
                    {
                        new Choice { Title = "무력 진압", Detail = "확실하지만 병사가 다치고 성 안 분위기가 무거워집니다.",
                            Effect = new Delta { WoundPct = 3 * s, Unrest = -30, Morale = -8 } },
                        new Choice { Title = "세금 감면", Detail = "금화로 불만을 달랩니다.",
                            Effect = new Delta { Gold = -25 * s, Unrest = -20 - 5 * s, Morale = 3 } },
                        new Choice { Title = "성주의 연설", Detail = "성공하면 민심을 얻고, 실패하면 누군가 성문을 열어둘지 모릅니다.",
                            Effect = new Delta { Unrest = -25, Morale = 10 },
                            SuccessChance = 0.45 + 0.1 * st.Mit.Watch + (st.Morale >= 60 ? 0.1 : 0) - 0.05 * s,
                            FailEffect = new Delta { Unrest = 10, PopulationPct = -3, GateHpMul = 0.6f },
                            FailText = "연설은 야유로 끝났습니다. 다음 전투에서 성문 빗장이 헐거워져 있을 것입니다." },
                    };
            }
            return new Choice[0];
        }
    }

    /// <summary>
    /// Decides when a threat happens and applies the answer. Pacing rules (all tested):
    /// no threat in the first <see cref="GraceBattles"/> battles; at most one per intermission;
    /// never the same kind twice in a row; never more than <see cref="MaxQuiet"/> quiet intermissions in a row.
    /// </summary>
    public static class ThreatSystem
    {
        public const int GraceBattles = 2;
        public const int MaxQuiet = 3;
        public const double BaseChance = 0.30, ChancePerQuiet = 0.20;

        public static double ChanceFor(int quietStreak)
        {
            return quietStreak >= MaxQuiet ? 1.0 : Math.Min(1.0, BaseChance + ChancePerQuiet * quietStreak);
        }

        /// <summary>How likely each kind is, given the castle. Hard times bring matching threats.</summary>
        public static double Weight(ThreatKind k, CastleState s)
        {
            switch (k)
            {
                case ThreatKind.Plague: return 1.0 + s.Wounded / 40.0 + (s.Food < 60 ? 0.5 : 0);
                case ThreatKind.Fire: return 1.0;
                case ThreatKind.Earthquake: return 0.6;
                case ThreatKind.Famine: return 0.7 + (s.Food < 120 ? 1.0 : 0) + (s.Food < 50 ? 1.0 : 0);
                case ThreatKind.Revolt: return 0.2 + s.Unrest / 25.0;
                default: return 0;
            }
        }

        /// <summary>Severity grows with chapter and shrinks with the matching building.</summary>
        public static int Severity(ThreatKind k, CastleState s, ref Rng rng)
        {
            int sev = 1 + (s.Chapter >= 3 ? 1 : 0) + (rng.Chance(0.3) ? 1 : 0) - s.Mit.For(k) / 2;
            return sev < 1 ? 1 : sev > 3 ? 3 : sev;
        }

        public static PendingThreat Roll(CastleState s, ref Rng rng, int quietStreak, ThreatKind last)
        {
            if (s.BattlesWon < GraceBattles) return default(PendingThreat);
            if (!rng.Chance(ChanceFor(quietStreak))) return default(PendingThreat);
            double total = 0;
            foreach (var k in ThreatCatalog.All) if (k != last) total += Weight(k, s);
            double pick = rng.Next01() * total;
            ThreatKind chosen = ThreatKind.None;
            foreach (var k in ThreatCatalog.All)
            {
                if (k == last) continue;
                chosen = k;
                pick -= Weight(k, s);
                if (pick < 0) break;
            }
            return new PendingThreat { Kind = chosen, Severity = Severity(chosen, s, ref rng), OutcomeSeed = rng.NextU64() };
        }

        /// <summary>Applies the chosen answer. Returns the text to show and whether the gamble succeeded.</summary>
        public static bool Resolve(CastleState s, PendingThreat p, int choiceIndex, out string resultText)
        {
            var choices = ThreatCatalog.Choices(p.Kind, p.Severity, s);
            if (choiceIndex < 0 || choiceIndex >= choices.Length) throw new ArgumentOutOfRangeException("choiceIndex");
            var c = choices[choiceIndex];
            if (!c.Affordable(s)) throw new InvalidOperationException("choice not affordable");
            var r = new Rng(p.OutcomeSeed);
            bool ok = c.SuccessChance >= 1.0 || r.Chance(c.SuccessChance);
            Apply(s, ok ? c.Effect : c.FailEffect);
            resultText = ok ? c.Title + ": 처리했습니다." : c.FailText;
            return ok;
        }

        public static void Apply(CastleState s, Delta d)
        {
            s.Gold += d.Gold; s.Food += d.Food; s.Population += d.Population; s.Troops += d.Troops;
            s.Morale += d.Morale; s.Unrest += d.Unrest; s.Wall += d.Wall;
            if (d.TroopsPct != 0) s.Troops += s.Troops * d.TroopsPct / 100;
            if (d.PopulationPct != 0) s.Population += s.Population * d.PopulationPct / 100;
            if (d.FoodPct != 0) s.Food += s.Food * d.FoodPct / 100;
            if (d.WoundPct > 0) { int w = s.Troops * d.WoundPct / 100; s.Troops -= w; s.Wounded += w; }
            if (d.ClearCondition != ThreatKind.None) s.Conditions.RemoveAll(c => c.Kind == d.ClearCondition);
            if (d.AddCondition != ThreatKind.None)
            {
                s.Conditions.RemoveAll(c => c.Kind == d.AddCondition);
                s.Conditions.Add(new Condition { Kind = d.AddCondition, Severity = Math.Max(1, d.ConditionBattles - 1), BattlesLeft = d.ConditionBattles });
            }
            if (d.GateHpMul > 0) s.Next.GateHpMul = Math.Min(s.Next.GateHpMul, d.GateHpMul);
            if (d.HornCavalryMul > 0) s.Next.HornCavalryMul = Math.Min(s.Next.HornCavalryMul, Math.Max(0.2f, d.HornCavalryMul));
            if (d.ArcherAmmoMul > 0) s.Next.ArcherAmmoMul = Math.Min(s.Next.ArcherAmmoMul, d.ArcherAmmoMul);
            s.Clamp();
        }
    }
}
