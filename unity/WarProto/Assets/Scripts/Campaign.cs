using System;
using System.Collections.Generic;
using Unity.Mathematics;
using static Unity.Mathematics.math;

// Stage 8: a three-battle campaign. Between battles the castle is put back in order with what the last battle earned:
// wall sections repaired and reinforced, towers raised, the gate repaired and strengthened, losses replaced and
// arms upgraded. Damage left unpaid carries into the next battle (only part of it is mended for free).
// Pure C# like the sim; the save file is this class as JSON (see unity/CAMPAIGN_SAVE.md).

[Serializable]
public class CampaignSquad
{
    public byte cls;     // Cls: 0 spear, 1 sword, 2 archer, 3 cavalry
    public byte typ;     // gate 2b: troop type (Tp); old saves have 0 here and are read as typ = cls
    public bool guard;   // gate 2b: the lord's own knights (fixed, not in the squad slots)
    public bool yard;    // gate 3: shooters posted in the courtyard (for what flies over the wall), not on the wall walk
    public int size;     // full strength
    public int men;      // standing now (losses carry over until recruits fill them)
    public int vet;      // battles survived, 0..3
    public int bld;      // gate 5: the building it comes out of, + 1 (0: the castle's own men)
}

// gate 5: a building the lord put down on the grid: barracks (spears), archery range (bows), stables (horse)
[Serializable]
public class RealmBld
{
    public int kind, lvl;   // Realm.Barracks.., level 1..
    public float x, z;
}

[Serializable]
public class CampaignState
{
    public int version = 1;
    public int guide;                            // gate 4b: 1 once the first-run guide has been through a wave
    public int battle = 1;                       // the next battle to fight, 1..Campaign.Battles (Battles + 1 = campaign won)
    public int gold = 300, wood = 150, stone = 200;
    public int[] secLvl = new int[Campaign.Sections];   // wall reinforcement per section (8 columns of 2 m), 0..2
    public float[] colHp;                        // HP per wall column now (null: all full); towers and the gatehouse are 0
    public int[] secRows = new int[Campaign.Sections];  // derived for readers: fewest standing rows (0..5) in each section
    public float[] secHp = new float[Campaign.Sections];// derived for readers: HP left in each section
    public bool[] tower = new bool[Campaign.TowerX.Length];
    public int gateLvl;                          // 0..2
    public float gateHp = -1f;                   // -1: full
    public int[] classLvl = new int[W.Types];    // armour upgrades per troop type (gate 2b; was per class, 8 long), 0..2
    public CampaignSquad[] squads;               // the castle's garrison, in the sim's defender order (no commander, no relief horse, no tower archers)
    public List<int> results = new List<int>();  // per battle fought: 1 held, 2 fell, 0 timeout
    public List<string> log = new List<string>();
    // gate 2: the lord's five nights (mode 1). The fields above still hold the walls, gate, towers and garrison.
    public int mode;                             // 0 stage-8 campaign, 1 the lord's five nights
    public int wallStage;                        // 0 timber palisade, 1 stone wall, 2 stone wall + outer wall
    public int barracks, smithy, infirmary;      // 0/1
    public List<int> perks = new List<int>();    // lord perks taken (BattleSim.PerkName)
    public int[] offer = new int[0];             // perks on offer this day (pick one)
    public bool[] posted; public float[] postX, postZ;   // where the player set each garrison squad in the day
    public int lastKills, lastIncome, lastFallen, lastBack, champsByLord;
    // gate 3: the realm (mode 2): ten waves a chapter; between them a timed preparation in real time (Realm.cs)
    public int food;
    public int[] prod = new int[Realm.Plots];       // gate 4a: per plot (Realm.PlotKind says what it gives): level 0..3 (0 = not built)
    public float[] prodHp = { 1f, 1f, 1f, 1f };     // 0..1 per plot: raiders burn them down; repaired with wood (Realm.Normalize sizes it)
    public bool[] watch = new bool[Realm.Plots];    // gate 4a: a timber watchtower by the work on that plot
    public float[] acc = new float[4];              // produce not yet counted (fractions)
    public float prepLeft = -1f;                    // seconds of preparation left (-1: a new one starts)
    public bool inWave;                             // the next scene is the wave
    public int heroLvl;                             // the lord: HP and sword
    public int stolen, burnt, raidsBeaten, raidsTotal;   // the whole chapter: produce lost to raiders, works burnt down, bands driven off
    public int lastProduced, lastStolen;
    public List<RealmBld> blds = new List<RealmBld>();   // gate 5: the production buildings, in the order they were put down
    public bool Over => battle > (mode == 2 ? Realm.Waves : mode == 1 ? LordCampaign.Nights : Campaign.Battles) || (results.Count > 0 && results[results.Count - 1] == 2);
}

// Squad and class rules in one place: the Army module (other branch) can replace this by implementing the interface.
public interface ICampaignArmy
{
    float HpMult(byte cls, int classLvl, int vet);   // a garrison soldier's hit points relative to the base stat
    int RecruitCost(byte cls);                       // gold per man
    int UpgradeCost(byte cls, int toLvl);            // gold
    int MaxClassLvl { get; }
    int MaxVet { get; }
}

public class GreyboxArmy : ICampaignArmy
{
    public float HpMult(byte cls, int classLvl, int vet) => 1f + .25f * classLvl + .05f * vet;
    public int RecruitCost(byte cls) => cls == 3 ? 4 : 2;
    public int UpgradeCost(byte cls, int toLvl) => 160 * toLvl;
    public int MaxClassLvl => 2;
    public int MaxVet => 3;
}

public static class Campaign
{
    public const int Battles = 3, Sections = 10, ColsPerSec = 8;
    public static readonly float[] TowerX = { -60f, -20f, 60f };
    public const float TowerHW = 3.2f;
    public static ICampaignArmy Army = new GreyboxArmy();

    public static int Sec(int col) => min(Sections - 1, col / ColsPerSec);
    public static float AttackScale(int battle) => 1f + .2f * (battle - 1);
    public static float ColMax(CampaignState s, int c) => W.ColHp * (s != null && s.mode >= 1 ? LordCampaign.WallMul(s) : 1f) * (1f + .5f * (s == null ? 0 : s.secLvl[Sec(c)]));
    public static float GateMax(CampaignState s) => W.GateHp * (s != null && s.mode >= 1 ? LordCampaign.GateMul(s) : 1f) * (1f + .5f * (s == null ? 0 : s.gateLvl));
    public static float[] TowersOf(CampaignState s) => s != null && s.mode >= 1 ? LordCampaign.TowerX : TowerX;
    public static bool TowerCol(CampaignState s, int c)
    {
        if (s == null) return false;
        var tx = TowersOf(s);
        for (int k = 0; k < tx.Length; k++) if (s.tower[k] && abs(W.ColX(c) - tx[k]) < TowerHW) return true;
        return false;
    }
    public static bool Wallable(CampaignState s, int c) => !W.SolidCol(c) && !TowerCol(s, c);
    public static float ColNow(CampaignState s, int c) => !Wallable(s, c) ? 0 : s.colHp == null ? ColMax(s, c) : min(s.colHp[c], ColMax(s, c));
    public static int Rows(float hp, float max) => hp <= 0 ? 0 : (int)ceil(hp / max * 5f - 1e-4f);
    public static float GateNow(CampaignState s) => s.gateHp < 0 ? GateMax(s) : min(s.gateHp, GateMax(s));

    public static void EnsureCols(CampaignState s)
    {
        if (s.colHp != null && s.colHp.Length == W.Cols) return;
        s.colHp = new float[W.Cols];
        for (int c = 0; c < W.Cols; c++) s.colHp[c] = Wallable(s, c) ? ColMax(s, c) : 0;
    }

    public static void Derive(CampaignState s)
    {
        EnsureCols(s);
        for (int k = 0; k < Sections; k++) { s.secRows[k] = 5; s.secHp[k] = 0; }
        for (int c = 0; c < W.Cols; c++)
        {
            if (!Wallable(s, c)) continue;
            int k = Sec(c); s.secHp[k] += s.colHp[c];
            s.secRows[k] = min(s.secRows[k], Rows(s.colHp[c], ColMax(s, c)));
        }
    }

    // ---- after a battle: what carries over, what is mended for free, what was earned ----
    public static void AfterBattle(CampaignState s, BattleSim sim)
    {
        int res = sim.outcome; s.results.Add(res);
        // garrison: who is still standing (routers come back)
        int k = 0;
        for (int q = 0; q < sim.S && s.squads != null; q++)
        {
            int gk = sim.GarrisonIndex(q); if (gk < 0) continue;
            var g = s.squads[gk]; g.men = min(g.size, sim.sq[q].alive);
            if (g.men > 0) g.vet = min(Army.MaxVet, g.vet + 1);
            k++;
        }
        // walls: carried over, 40 % of the damage mended for free
        EnsureCols(s);
        for (int c = 0; c < W.Cols; c++)
        {
            if (!Wallable(s, c)) { s.colHp[c] = 0; continue; }
            float mx = ColMax(s, c), hp = sim.colHp[c];
            s.colHp[c] = min(mx, hp + (mx - hp) * .4f);
        }
        float gm = GateMax(s);
        s.gateHp = sim.gateOpen ? gm * .35f : min(gm, sim.gateHp + (gm - sim.gateHp) * .5f);
        // spoils
        int killed = sim.kills[0] + sim.kills[2];   // attackers fallen to arrows and in melee
        s.gold += 200 + killed / 4 + (res == 1 ? 150 : 0);
        s.wood += 150; s.stone += 200;
        s.log.Add($"battle {s.battle}: {(res == 1 ? "held" : res == 2 ? "fell" : "timeout")} at {sim.time:0}s, attackers killed {killed}, garrison left {GarrisonMen(s)}/{GarrisonSize(s)}");
        s.battle++;
        Derive(s);
    }

    public static int GarrisonMen(CampaignState s) { int n = 0; foreach (var g in s.squads) n += g.men; return n; }
    public static int GarrisonSize(CampaignState s) { int n = 0; foreach (var g in s.squads) n += g.size; return n; }

    // ---- upkeep actions (each returns false when it cannot be paid or is pointless) ----
    static bool Pay(CampaignState s, int gold, int wood, int stone)
    {
        if (s.gold < gold || s.wood < wood || s.stone < stone) return false;
        s.gold -= gold; s.wood -= wood; s.stone -= stone; return true;
    }

    public static float SecMissing(CampaignState s, int k)
    {
        EnsureCols(s); float m = 0;
        for (int c = k * ColsPerSec; c < (k + 1) * ColsPerSec && c < W.Cols; c++) if (Wallable(s, c)) m += ColMax(s, c) - s.colHp[c];
        return m;
    }
    public static int RepairCost(CampaignState s, int k) => (int)ceil(SecMissing(s, k) / 25f);   // stone
    public static bool Repair(CampaignState s, int k)
    {
        int c0 = RepairCost(s, k); if (c0 <= 0 || !Pay(s, 0, 0, c0)) return false;
        for (int c = k * ColsPerSec; c < (k + 1) * ColsPerSec && c < W.Cols; c++) if (Wallable(s, c)) s.colHp[c] = ColMax(s, c);
        Derive(s); return true;
    }

    public static (int stone, int wood) ReinforceCost(CampaignState s, int k) => (90 * (s.secLvl[k] + 1), 30 * (s.secLvl[k] + 1));
    public static bool Reinforce(CampaignState s, int k)
    {
        if (s.secLvl[k] >= 2) return false;
        var (st, wd) = ReinforceCost(s, k); if (!Pay(s, 0, wd, st)) return false;
        EnsureCols(s); s.secLvl[k]++;
        for (int c = k * ColsPerSec; c < (k + 1) * ColsPerSec && c < W.Cols; c++) if (Wallable(s, c)) s.colHp[c] += W.ColHp * .5f;
        Derive(s); return true;
    }

    public const int TowerStone = 220, TowerWood = 80, TowerGold = 60;
    public static bool BuildTower(CampaignState s, int i)
    {
        if (s.tower[i] || !Pay(s, TowerGold, TowerWood, TowerStone)) return false;
        EnsureCols(s); s.tower[i] = true;
        for (int c = 0; c < W.Cols; c++) if (TowerCol(s, c)) s.colHp[c] = 0;
        Derive(s); return true;
    }

    public static int GateRepairCost(CampaignState s) => (int)ceil((GateMax(s) - GateNow(s)) / 15f);   // wood
    public static bool RepairGate(CampaignState s) { int c = GateRepairCost(s); if (c <= 0 || !Pay(s, 0, c, 0)) return false; s.gateHp = -1; return true; }
    public static (int wood, int gold) GateLvlCost(CampaignState s) => (120 * (s.gateLvl + 1), 60 * (s.gateLvl + 1));
    public static bool ReinforceGate(CampaignState s)
    {
        if (s.gateLvl >= 2) return false;
        var (wd, gd) = GateLvlCost(s); if (!Pay(s, gd, wd, 0)) return false;
        float now = GateNow(s); s.gateLvl++; s.gateHp = now + W.GateHp * .5f; return true;
    }

    public static int RecruitCost(CampaignState s) { int n = 0; foreach (var g in s.squads) n += (g.size - g.men) * Army.RecruitCost(g.cls); return n; }
    public static bool RecruitAll(CampaignState s)
    {   // fills squads in order while the gold lasts (new men have no battles behind them: the squad's veterancy thins)
        bool any = false;
        foreach (var g in s.squads)
        {
            int miss = g.size - g.men; if (miss <= 0) continue;
            int can = min(miss, s.gold / Army.RecruitCost(g.cls)); if (can <= 0) continue;
            s.gold -= can * Army.RecruitCost(g.cls);
            if (g.men + can > 0) g.vet = (int)floor(g.vet * g.men / (float)(g.men + can) + .5f);
            g.men += can; any = true;
        }
        return any;
    }

    public static int ClassLvl(CampaignState s, byte t) => s.classLvl != null && t < s.classLvl.Length ? s.classLvl[t] : 0;
    public static int UpgradeCost(CampaignState s, byte cls) => Army.UpgradeCost(cls, s.classLvl[cls] + 1);
    public static bool Upgrade(CampaignState s, byte cls)
    {
        if (s.classLvl[cls] >= Army.MaxClassLvl || !Pay(s, UpgradeCost(s, cls), 0, 0)) return false;
        s.classLvl[cls]++; return true;
    }

    // ---- the autopilot's spending (headless test, and the demo's choices) ----
    public static List<string> BotSpend(CampaignState s)
    {
        var did = new List<string>();
        if (RecruitAll(s)) did.Add("recruit");
        // repair the worst-hit sections first
        var secs = new List<int>(); for (int k = 0; k < Sections; k++) secs.Add(k);
        secs.Sort((a, b) => SecMissing(s, b).CompareTo(SecMissing(s, a)));
        foreach (int k in secs) if (SecMissing(s, k) > 1f && Repair(s, k)) did.Add($"repair s{k}");
        if (GateRepairCost(s) > 0 && RepairGate(s)) did.Add("gate repair");
        int[] towerOrder = { 1, 2, 0 };
        foreach (int i in towerOrder) if (!s.tower[i] && BuildTower(s, i)) { did.Add($"tower {TowerX[i]:0}"); break; }   // one a turn
        if (ReinforceGate(s)) did.Add("gate +1");
        foreach (byte c in new byte[] { 0, 1, 2 }) if (Upgrade(s, c)) did.Add($"armour {(Cls)c} {s.classLvl[c]}");
        // reinforce the sections the ladders and stones go for (the middle of each flank)
        int[] reinf = { 1, 3, 6, 8, 2, 7 };
        foreach (int k in reinf) if (Reinforce(s, k)) did.Add($"reinforce s{k}");
        return did;
    }
}
