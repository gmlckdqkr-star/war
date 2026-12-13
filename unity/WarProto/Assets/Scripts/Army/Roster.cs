using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// Persistent army between battles: squads (class, men, xp), commanders (wounds, death, level), gold, and a plain-text save.
namespace GG.Army
{
    public enum CmdKind : byte { Iron, Marksman, Builder }
    public enum CmdState : byte { Ready, Wounded, Dead }

    public class SquadRecord
    {
        public int id; public DefClass cls; public int men, size = 30; public float xp; public string name;
        public int Rank => ArmyDefs.Rank(xp);
    }

    public class Commander
    {
        public int id; public CmdKind kind; public string name; public CmdState state; public int woundLeft, level, battles, wounds;
        public bool Available => state == CmdState.Ready;
        public float Bonus => 1f + .05f * level;
    }

    public static class Commanders
    {
        public static readonly string[] KindName = { "강철 성주", "사수장", "축성장" };
        public static readonly string[] Passive =
        {
            "배치 구간 수비병 방어 +0.15, 사기 하락 절반",
            "배치 구간 원거리 피해 x1.3",
            "배치 구간 공병 수리 x1.8, 기름조 항아리 +2",
        };
        public static readonly string[] Active =
        {
            "버텨라: 15초간 구간 근접 x1.6, 사기 +25",
            "일제사격: 12초간 구간과 양옆 원거리 x2",
            "긴급 보수: 구간 성벽·성문 +500 즉시",
        };
        public const int WoundBattles = 1;   // a wounded commander sits out the next battle
    }

    public class Army
    {
        public List<SquadRecord> squads = new List<SquadRecord>();
        public List<Commander> cmds = new List<Commander>();
        public int gold = 200, battle;   // battle = index of the next battle in the campaign
        public const int RecruitCost = 4, DrillSlots = 2;

        public static Army Starter()
        {
            var a = new Army(); int id = 0;
            void S(DefClass c, string n) => a.squads.Add(new SquadRecord { id = id++, cls = c, men = 30, name = n });
            S(DefClass.Spear, "1창대"); S(DefClass.Spear, "2창대"); S(DefClass.Spear, "3창대");
            S(DefClass.Archer, "1궁대"); S(DefClass.Archer, "2궁대"); S(DefClass.Crossbow, "노대");
            S(DefClass.Oil, "기름조"); S(DefClass.Engineer, "공병대");
            a.cmds.Add(new Commander { id = 0, kind = CmdKind.Iron, name = "윤 성주" });
            a.cmds.Add(new Commander { id = 1, kind = CmdKind.Marksman, name = "하 사수장" });
            a.cmds.Add(new Commander { id = 2, kind = CmdKind.Builder, name = "도 축성장" });
            return a;
        }

        // After a battle: commanders heal one step; returns nothing, wounds tick down.
        public void HealStep()
        {
            foreach (var c in cmds)
                if (c.state == CmdState.Wounded && --c.woundLeft <= 0) c.state = CmdState.Ready;
        }

        // Refill casualties with recruits as far as gold allows. Recruits dilute the squad's xp.
        public int Refill(IList<SquadRecord> order)
        {
            int bought = 0;
            foreach (var s in order)
            {
                int need = s.size - s.men; if (need <= 0) continue;
                int n = Math.Min(need, gold / RecruitCost); if (n <= 0) break;
                s.xp *= s.men / (float)(s.men + n); s.men += n; gold -= n * RecruitCost; bought += n;
            }
            return bought;
        }

        public bool Drill(SquadRecord s)
        {
            if (s.xp >= ArmyDefs.DrillCap || s.men <= 0) return false;
            s.xp = Math.Min(ArmyDefs.DrillCap, s.xp + ArmyDefs.DrillXp); return true;
        }

        // Plain "key=value" lines; stable and diff-friendly, no JSON dependency (works in Unity and dotnet).
        public string Save()
        {
            var b = new StringBuilder(); var ci = CultureInfo.InvariantCulture;
            b.Append("ggarmy=1\n").Append("gold=").Append(gold).Append('\n').Append("battle=").Append(battle).Append('\n');
            foreach (var s in squads) b.Append(string.Format(ci, "squad={0}|{1}|{2}|{3}|{4:0.##}|{5}\n", s.id, (int)s.cls, s.men, s.size, s.xp, s.name));
            foreach (var c in cmds) b.Append(string.Format(ci, "cmd={0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}\n", c.id, (int)c.kind, (int)c.state, c.woundLeft, c.level, c.battles, c.wounds, c.name));
            return b.ToString();
        }

        public static Army Load(string text)
        {
            var a = new Army(); var ci = CultureInfo.InvariantCulture;
            foreach (var raw in text.Split('\n'))
            {
                int e = raw.IndexOf('='); if (e < 0) continue;
                string k = raw.Substring(0, e), v = raw.Substring(e + 1); var p = v.Split('|');
                if (k == "gold") a.gold = int.Parse(v, ci);
                else if (k == "battle") a.battle = int.Parse(v, ci);
                else if (k == "squad") a.squads.Add(new SquadRecord { id = int.Parse(p[0], ci), cls = (DefClass)int.Parse(p[1], ci), men = int.Parse(p[2], ci), size = int.Parse(p[3], ci), xp = float.Parse(p[4], ci), name = p[5] });
                else if (k == "cmd") a.cmds.Add(new Commander { id = int.Parse(p[0], ci), kind = (CmdKind)int.Parse(p[1], ci), state = (CmdState)int.Parse(p[2], ci), woundLeft = int.Parse(p[3], ci), level = int.Parse(p[4], ci), battles = int.Parse(p[5], ci), wounds = int.Parse(p[6], ci), name = p[7] });
            }
            return a;
        }
    }
}
