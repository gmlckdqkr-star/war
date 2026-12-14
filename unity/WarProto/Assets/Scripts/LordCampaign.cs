using System.Collections.Generic;
using Unity.Mathematics;
using static Unity.Mathematics.math;

// Gate 2: "a castle's chronicle". Five nights; each night one battle (5 minutes), each day the castle is built up
// from the tactical view. Money is always short. The walls go timber palisade -> stone -> stone with an outer wall;
// towers give archer posts, the gate can be strengthened, barracks bring recruits, the smithy better arms,
// the infirmary brings wounded back. Damage carries over and repairs cost money. The enemy grows every night.
// Pure C# like the sim; saved as JSON with the stage-8 CampaignState (mode = 1), see unity/CAMPAIGN_SAVE.md.
public static class LordCampaign
{
    public const int Nights = 5;
    public static readonly float[] TowerX = { 48f, 92f, -104f };   // by the gate, the east ladders, the west tunnel
    static readonly float[] Scale = { .8f, 1.05f, 1.35f, 1.7f, 2.0f };
    public static float NightScale(int night) => Scale[clamp(night, 1, Nights) - 1];
    public static float WallMul(CampaignState s) => s.wallStage == 0 ? .3f : 1f;
    public static float GateMul(CampaignState s) => s.wallStage == 0 ? .5f : 1f;

    public static CampaignState New()
    {
        var s = new CampaignState { mode = 1, gold = 450, wood = 0, stone = 0 };
        Campaign.Derive(s); return s;
    }

    // ---- build sites (tapped in the day's tactical view) ----
    public enum Site { Wall, TowerGate, TowerEast, TowerWest, Gate, Barracks, Smithy, Infirmary }
    public const int SiteCount = 8;
    public static readonly string[] SiteName = { "WALLS", "GATE TOWER", "EAST TOWER", "WEST TOWER", "GATEHOUSE", "BARRACKS", "SMITHY", "INFIRMARY" };
    public static readonly float2[] SitePos =
    {
        float2(-40f, W.WallZ - 4f), float2(TowerX[0], W.WallZ), float2(TowerX[1], W.WallZ), float2(TowerX[2], W.WallZ),
        float2(W.GateX, W.WallZ - 6f), float2(-46f, 214f), float2(44f, 216f), float2(-22f, 230f),
    };

    public static int Cost(CampaignState s, int k)
    {
        switch ((Site)k)
        {
            case Site.Wall: return s.wallStage == 0 ? 650 : s.wallStage == 1 ? 900 : -1;
            case Site.TowerGate: case Site.TowerEast: case Site.TowerWest: return s.tower[k - 1] ? -1 : 260;
            case Site.Gate: return s.gateLvl >= 2 ? -1 : 220 * (s.gateLvl + 1);
            case Site.Barracks: return s.barracks > 0 ? -1 : 350;
            case Site.Smithy: return s.smithy > 0 ? -1 : 380;
            case Site.Infirmary: return s.infirmary > 0 ? -1 : 300;
        }
        return -1;
    }
    public static string Next(CampaignState s, int k)
    {
        switch ((Site)k)
        {
            case Site.Wall: return s.wallStage == 0 ? "STONE WALL: wall HP x2.2, gate HP x1.7" : s.wallStage == 1 ? "OUTER WALL: a low curtain 14 m out; climbers crawl over it under your arrows" : "stone wall with outer wall (max)";
            case Site.TowerGate: case Site.TowerEast: case Site.TowerWest: return s.tower[k - 1] ? "built: 25 archers on it" : "TOWER: 25 more archers, the wall there cannot be breached";
            case Site.Gate: return s.gateLvl >= 2 ? "gate at max" : $"IRON-BOUND GATE Lv{s.gateLvl + 1}: gate HP +50 %";
            case Site.Barracks: return s.barracks > 0 ? "built: 25 recruits free each day, recruits cost 1 gold" : "BARRACKS: 25 free recruits each day, recruiting costs half";
            case Site.Smithy: return s.smithy > 0 ? "built: buy armour for each class" : "SMITHY: lets you buy armour (+25 % HP a level)";
            case Site.Infirmary: return s.infirmary > 0 ? "built: half the fallen come back" : "INFIRMARY: half of each night's fallen come back";
        }
        return "";
    }
    public static bool Build(CampaignState s, int k)
    {
        int c = Cost(s, k); if (c < 0 || s.gold < c) return false;
        s.gold -= c; Campaign.EnsureCols(s);
        switch ((Site)k)
        {
            case Site.Wall:
                for (int col = 0; col < W.Cols; col++) if (Campaign.Wallable(s, col)) s.colHp[col] *= s.wallStage == 0 ? 1f / .45f : 1f;   // the stone goes up where the timber stood, as damaged as it was
                if (s.gateHp >= 0 && s.wallStage == 0) s.gateHp /= .6f;
                s.wallStage++; break;
            case Site.TowerGate: case Site.TowerEast: case Site.TowerWest:
                s.tower[k - 1] = true; for (int col = 0; col < W.Cols; col++) if (Campaign.TowerCol(s, col)) s.colHp[col] = 0; break;
            case Site.Gate: { float now = Campaign.GateNow(s); s.gateLvl++; s.gateHp = now + W.GateHp * GateMul(s) * .5f; break; }
            case Site.Barracks: s.barracks = 1; break;
            case Site.Smithy: s.smithy = 1; break;
            case Site.Infirmary: s.infirmary = 1; break;
        }
        Campaign.Derive(s); return true;
    }

    // ---- repairs, recruits, armour ----
    public static int RepairCost(CampaignState s)
    {
        Campaign.EnsureCols(s); float m = 0;
        for (int c = 0; c < W.Cols; c++) if (Campaign.Wallable(s, c)) m += Campaign.ColMax(s, c) - s.colHp[c];
        return (int)ceil(m / 30f) + (int)ceil((Campaign.GateMax(s) - Campaign.GateNow(s)) / 20f);
    }
    public static bool Repair(CampaignState s)
    {
        int c = RepairCost(s); if (c <= 0) return false;
        if (s.gold < c)
        {   // part of it: the worst columns first
            float budget = s.gold * 30f; s.gold = 0;
            for (int pass = 0; pass < 2 && budget > 0; pass++)
                for (int col = 0; col < W.Cols && budget > 0; col++)
                {
                    if (!Campaign.Wallable(s, col)) continue;
                    float mx = Campaign.ColMax(s, col), miss = mx - s.colHp[col]; if (pass == 0 && miss < mx * .5f) continue;
                    float add = min(miss, budget); s.colHp[col] += add; budget -= add;
                }
            Campaign.Derive(s); return true;
        }
        s.gold -= c; for (int col = 0; col < W.Cols; col++) if (Campaign.Wallable(s, col)) s.colHp[col] = Campaign.ColMax(s, col);
        s.gateHp = -1; Campaign.Derive(s); return true;
    }
    public static int RecruitPrice(CampaignState s) => s.barracks > 0 ? 1 : 2;
    public static int Missing(CampaignState s) { int n = 0; if (s.squads != null) foreach (var g in s.squads) n += g.size - g.men; return n; }
    public static bool Recruit(CampaignState s)
    {
        if (s.squads == null) return false; bool any = false;
        foreach (var g in s.squads)
        {
            int miss = g.size - g.men; if (miss <= 0) continue;
            int price = RecruitPrice(s) * (g.cls == 3 ? 2 : 1);
            int can = min(miss, s.gold / price); if (can <= 0) continue;
            s.gold -= can * price; if (g.men + can > 0) g.vet = (int)floor(g.vet * g.men / (float)(g.men + can) + .5f);
            g.men += can; any = true;
        }
        return any;
    }
    public static int ArmourCost(CampaignState s, byte cls) => s.smithy == 0 || s.classLvl[cls] >= 2 ? -1 : 150 * (s.classLvl[cls] + 1);
    public static bool Armour(CampaignState s, byte cls) { int c = ArmourCost(s, cls); if (c < 0 || s.gold < c) return false; s.gold -= c; s.classLvl[cls]++; return true; }

    // ---- the perk pick at the start of each day ----
    public static void Offer(CampaignState s)
    {
        var pool = new List<int>(); for (int k = 0; k < BattleSim.PerkName.Length; k++) if (!s.perks.Contains(k)) pool.Add(k);
        var r = new Random((uint)(s.battle * 7919 + 13));
        var o = new List<int>(); while (o.Count < 3 && pool.Count > 0) { int i = r.NextInt(pool.Count); o.Add(pool[i]); pool.RemoveAt(i); }
        s.offer = o.ToArray();
    }
    public static void Take(CampaignState s, int perk) { if (!s.perks.Contains(perk)) s.perks.Add(perk); s.offer = new int[0]; }

    // ---- day placement ----
    public static void Post(CampaignState s, int g, float2 p)
    {
        int n = s.squads.Length;
        if (s.posted == null || s.posted.Length != n) { s.posted = new bool[n]; s.postX = new float[n]; s.postZ = new float[n]; }
        s.posted[g] = true; s.postX[g] = p.x; s.postZ[g] = p.y;
    }

    // ---- after a night ----
    public static void AfterNight(CampaignState s, BattleSim sim)
    {
        int res = sim.outcome; s.results.Add(res);
        int fallen = 0, back = 0;
        for (int q = 0; q < sim.S && s.squads != null; q++)
        {
            int gk = sim.GarrisonIndex(q); if (gk < 0) continue;
            var g = s.squads[gk]; int alive = min(g.size, sim.sq[q].alive);
            int lost = max(0, g.men - alive); fallen += lost;
            int b = s.infirmary > 0 ? lost / 2 : 0; back += b;
            g.men = min(g.size, alive + b);
            if (g.men > 0) g.vet = min(Campaign.Army.MaxVet, g.vet + 1);
        }
        if (s.barracks > 0)
        {   // 25 free recruits, to the emptiest squads first
            int free = 25;
            while (free > 0) { CampaignSquad w = null; foreach (var g in s.squads) if (g.men < g.size && (w == null || g.size - g.men > w.size - w.men)) w = g; if (w == null) break; w.men++; free--; }
        }
        Campaign.EnsureCols(s);
        for (int c = 0; c < W.Cols; c++)
        {
            if (!Campaign.Wallable(s, c)) { s.colHp[c] = 0; continue; }
            float mx = Campaign.ColMax(s, c), hp = sim.colHp[c];
            s.colHp[c] = min(mx, hp + (mx - hp) * .3f);
        }
        float gm = Campaign.GateMax(s);
        s.gateHp = sim.gateOpen ? gm * .3f : min(gm, sim.gateHp + (gm - sim.gateHp) * .4f);
        int killed = sim.kills[0] + sim.kills[2];
        int byLord = 0; for (int w = 0; w < 3; w++) if (sim.champByLord[w]) byLord++;
        int income = 260 + 40 * s.battle + killed / 3 + (sim.repelledAll ? 150 : 0) + byLord * 60;
        s.gold += income; s.champsByLord += byLord;
        s.lastKills = killed; s.lastIncome = income; s.lastFallen = fallen; s.lastBack = back;
        s.log.Add($"night {s.battle}: {(res == 1 ? (sim.repelledAll ? "all waves broken" : "held to dawn") : res == 2 ? "FELL" : "timeout")} at {sim.time:0}s, killed {killed}, champions cut down by the lord {byLord}, fallen {fallen} (back {back}), +{income} gold");
        s.battle++;
        Campaign.Derive(s);
        if (!s.Over) Offer(s);
    }

    // ---- the campaign bots (headless test): "builds nothing" only recruits and repairs; "builds" spends on the castle ----
    public static List<string> BotDay(CampaignState s, bool build)
    {
        var did = new List<string>();
        if (s.offer != null && s.offer.Length > 0) { Take(s, s.offer[0]); did.Add("perk " + BattleSim.PerkName[s.perks[s.perks.Count - 1]]); }
        if (build)
        {
            int[] order = { (int)Site.Wall, (int)Site.TowerEast, (int)Site.TowerGate, (int)Site.Barracks, (int)Site.Infirmary, (int)Site.TowerWest, (int)Site.Gate, (int)Site.Wall, (int)Site.Smithy };
            // repairs first when the walls are badly hurt, then the next building it can pay for (one or two a day)
            if (RepairCost(s) > 120 && Repair(s)) did.Add("repair");
            int built = 0;
            foreach (int k in order) { if (built >= 2) break; int c = Cost(s, k); if (c < 0) continue; if (c <= s.gold) { Build(s, k); did.Add("build " + SiteName[k]); built++; } }
            if (Recruit(s)) did.Add("recruit");
            if (Repair(s)) did.Add("repair");
            foreach (byte c in new byte[] { 0, 1, 2 }) if (Armour(s, c)) did.Add("armour " + (Cls)c);
        }
        else
        {
            if (Recruit(s)) did.Add("recruit");
            if (Repair(s)) did.Add("repair");
        }
        return did;
    }
}
