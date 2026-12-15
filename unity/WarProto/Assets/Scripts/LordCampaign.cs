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
        // gate 2b: the palisade garrison (the gate-2 numbers, first troops only): two bow squads and the hunters on the wall, four of militia below, the lord's knights
        s.squads = new[]
        {
            Sq(Tp.Archer, 40), Sq(Tp.Archer, 40), Sq(Tp.Hunter, 30), Sq(Tp.Militia, 40), Sq(Tp.Militia, 40), Sq(Tp.Militia, 30), Sq(Tp.Militia, 25),
            new CampaignSquad { cls = (byte)Cls.Cavalry, typ = (byte)Cls.Cavalry, size = 30, men = 30, guard = true },
        };
        Campaign.Derive(s); return s;
    }
    static CampaignSquad Sq(Tp t, int n) => new CampaignSquad { cls = W.Base((byte)t), typ = (byte)t, size = n, men = n };

    // old saves (gate 2): no troop types yet, no guard flag, armour per class
    public static void Normalize(CampaignState s)
    {
        if (s.classLvl == null || s.classLvl.Length < W.Types) { var a = new int[W.Types]; if (s.classLvl != null) System.Array.Copy(s.classLvl, a, System.Math.Min(s.classLvl.Length, W.Types)); s.classLvl = a; }
        if (s.squads == null) return;
        bool guard = false; foreach (var g in s.squads) { if (g.typ == 0 && g.cls != 0) g.typ = g.cls; guard |= g.guard; }
        if (!guard) for (int k = s.squads.Length - 1; k >= 0; k--) if (s.squads[k].cls == (byte)Cls.Cavalry) { s.squads[k].guard = true; break; }
    }

    // ---- gate 2b: troops. The walls unlock the kinds; the barracks the number of squads; the smithy their strength ----
    public static readonly byte[] Roster =
    {
        (byte)Tp.Militia, (byte)Tp.Archer, (byte)Tp.Hunter,
        (byte)Tp.Spear, (byte)Tp.Sword, (byte)Tp.Crossbow, (byte)Tp.Cavalry,
        (byte)Tp.Pike, (byte)Tp.Longbow, (byte)Tp.HeavyCav, (byte)Tp.Oil, (byte)Tp.Engineer, (byte)Tp.Ballista,
    };
    public static readonly string[] TypeName = { "SPEARMEN", "SWORD & SHIELD", "ARCHERS", "KNIGHTS", "LADDER MEN", "COMMANDER", "CREW", "MILITIA", "HUNTERS", "CROSSBOWS", "PIKEMEN", "LONGBOWS", "HEAVY HORSE", "BOILING OIL", "ENGINEERS", "BALLISTA", "MEN IN PLATE",
        "ORCS", "GOBLINS", "TROLLS", "SKELETONS", "HARPIES", "TROLL CHIEF", "DRAGON" };
    public static readonly string[] TypeInfo =
    {
        "steady line; stops horse", "shields against arrows; beats spears", "volleys from the wall", "the charge; rides down archers", "", "", "",
        "cheap spears, light coats", "javelins at the wall foot, short range", "bolts go through plate and shields", "long pikes: horse dies on them",
        "outranges their archers", "barded horse, hits hardest", "pours on ladders, climbers and the ram", "mend the wall and gate near them", "bolts at the siege tower, ram, catapults", "", "", "", "", "", "", "", "",
    };
    public static int Tier(byte t) => t == (byte)Tp.Militia || t == (byte)Tp.Archer || t == (byte)Tp.Hunter ? 0 : t == (byte)Tp.Spear || t == (byte)Tp.Sword || t == (byte)Tp.Crossbow || t == (byte)Tp.Cavalry ? 1 : 2;
    public static bool Unlocked(CampaignState s, byte t) => Tier(t) <= s.wallStage;
    static readonly int[] PriceT = { 2, 3, 2, 6, 0, 0, 0, 1, 2, 3, 3, 3, 8, 3, 3, 5, 0, 0, 0, 0, 0, 0, 0, 0 };
    public static int Price(byte t) => PriceT[t];
    public static int RecruitPrice(CampaignState s, byte t) => (int)ceil(Price(t) * (s.barracks >= 2 ? .6f : s.barracks == 1 ? .75f : 1f));
    public static int Slots(CampaignState s) => 7 + 2 * s.barracks;        // squads besides the lord's knights: 7 -> 9 -> 11
    public static int Cap(CampaignState s) => 40 + 5 * s.smithy;           // men a squad: 40 -> 45 -> 50
    public static int Squads(CampaignState s) { int n = 0; if (s.squads != null) foreach (var g in s.squads) if (!g.guard) n++; return n; }
    public static int FormCost(CampaignState s, byte t) => Cap(s) * RecruitPrice(s, t);
    public static bool Form(CampaignState s, byte t)
    {
        if (!Unlocked(s, t) || Squads(s) >= Slots(s)) return false;
        int c = FormCost(s, t); if (s.gold < c) return false;
        s.gold -= c; var l = new List<CampaignSquad>(s.squads); int at = l.FindIndex(g => g.guard); if (at < 0) at = l.Count;
        l.Insert(at, new CampaignSquad { cls = W.Base(t), typ = t, size = Cap(s), men = Cap(s) });
        s.squads = l.ToArray(); InsertPost(s, at); return true;
    }
    public static int RetrainCost(CampaignState s, int g, byte t) => s.squads[g].men * Price(t);
    public static bool Retrain(CampaignState s, int g, byte t)
    {
        if (g < 0 || g >= s.squads.Length || s.squads[g].guard || !Unlocked(s, t) || s.squads[g].typ == t) return false;
        int c = RetrainCost(s, g, t); if (s.gold < c) return false;
        s.gold -= c; var q = s.squads[g]; bool wasWall = W.WallTroop(q.typ);
        q.typ = t; q.cls = W.Base(t); q.vet = max(0, q.vet - 1); /* old hands learn the new arms quickly */ if (wasWall != W.WallTroop(t) && s.posted != null && g < s.posted.Length) s.posted[g] = false;
        return true;
    }
    public static bool Disband(CampaignState s, int g)
    {
        if (g < 0 || g >= s.squads.Length || s.squads[g].guard) return false;
        var l = new List<CampaignSquad>(s.squads); l.RemoveAt(g); s.squads = l.ToArray();
        if (s.posted != null && g < s.posted.Length)
        {
            var p = new List<bool>(s.posted); var x = new List<float>(s.postX); var z = new List<float>(s.postZ);
            p.RemoveAt(g); x.RemoveAt(g); z.RemoveAt(g); s.posted = p.ToArray(); s.postX = x.ToArray(); s.postZ = z.ToArray();
        }
        return true;
    }
    public static void InsertPost(CampaignState s, int at)
    {
        if (s.posted == null) return;
        if (at > s.posted.Length) at = s.posted.Length;
        var p = new List<bool>(s.posted); var x = new List<float>(s.postX); var z = new List<float>(s.postZ);
        p.Insert(at, false); x.Insert(at, 0); z.Insert(at, 0); s.posted = p.ToArray(); s.postX = x.ToArray(); s.postZ = z.ToArray();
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
            case Site.Barracks: return s.barracks >= 2 || (s.barracks == 1 && s.wallStage == 0) ? -1 : s.barracks == 0 ? 350 : 600;   // the second level needs the stone wall
            case Site.Smithy: return s.smithy >= 2 || (s.smithy == 1 && s.wallStage == 0) ? -1 : s.smithy == 0 ? 380 : 650;
            case Site.Infirmary: return s.infirmary > 0 ? -1 : 300;
        }
        return -1;
    }
    public static string Next(CampaignState s, int k)
    {
        switch ((Site)k)
        {
            case Site.Wall: return s.wallStage == 0 ? "STONE WALL: wall HP x3.3, gate HP x2" : s.wallStage == 1 ? "OUTER WALL: a low curtain 14 m out; climbers crawl over it under your arrows" : "stone wall with outer wall (max)";
            case Site.TowerGate: case Site.TowerEast: case Site.TowerWest: return s.tower[k - 1] ? "built: 25 archers on it" : "TOWER: 25 more archers, the wall there cannot be breached";
            case Site.Gate: return s.gateLvl >= 2 ? "gate at max" : $"IRON-BOUND GATE Lv{s.gateLvl + 1}: gate HP +50 %";
            case Site.Barracks: return s.barracks >= 2 ? "BARRACKS Lv2: 11 squads, 40 free recruits a day, men 40 % cheaper" : s.barracks == 1 ? (s.wallStage == 0 ? "BARRACKS Lv1 (Lv2 needs the stone wall)" : "BARRACKS Lv2: 11 squads, 40 free recruits a day, men 40 % cheaper") : "BARRACKS: 9 squads, 25 free recruits a day, men 25 % cheaper";
            case Site.Smithy: return s.smithy >= 2 ? "SMITHY Lv2: 50 men a squad, armour Lv2" : s.smithy == 1 ? (s.wallStage == 0 ? "SMITHY Lv1 (Lv2 needs the stone wall)" : "SMITHY Lv2: 50 men a squad, armour Lv2") : "SMITHY: 45 men a squad, armour for each troop (+25 % HP)";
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
            case Site.Barracks: s.barracks++; break;
            case Site.Smithy: s.smithy++; foreach (var g in s.squads) if (!g.guard) g.size = max(g.size, Cap(s)); break;   // more arms: every squad takes more men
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
    public static int Missing(CampaignState s) { int n = 0; if (s.squads != null) foreach (var g in s.squads) n += g.size - g.men; return n; }
    public static bool Recruit(CampaignState s)
    {
        if (s.squads == null) return false; bool any = false;
        foreach (var g in s.squads)
        {
            int miss = g.size - g.men; if (miss <= 0) continue;
            int price = RecruitPrice(s, g.typ);
            int can = min(miss, s.gold / price); if (can <= 0) continue;
            s.gold -= can * price; if (g.men + can > 0) g.vet = (int)floor(g.vet * g.men / (float)(g.men + can) + .5f);
            g.men += can; any = true;
        }
        return any;
    }
    public static int ArmourCost(CampaignState s, byte t) => s.smithy == 0 || Campaign.ClassLvl(s, t) >= s.smithy ? -1 : 120 * (Campaign.ClassLvl(s, t) + 1);   // per troop type; the second level needs the smithy's second
    public static bool Armour(CampaignState s, byte t) { Normalize(s); int c = ArmourCost(s, t); if (c < 0 || s.gold < c) return false; s.gold -= c; s.classLvl[t]++; return true; }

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
        {   // 25 free recruits (40 with the second barracks), to the emptiest squads first
            int free = s.barracks >= 2 ? 40 : 25;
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
        int income = s.mode == 2 ? Realm.WaveReward(s, sim, killed, byLord) : 260 + 40 * s.battle + killed / 3 + (sim.repelledAll ? 150 : 0) + byLord * 60;
        s.gold += income; s.champsByLord += byLord;
        s.lastKills = killed; s.lastIncome = income; s.lastFallen = fallen; s.lastBack = back;
        s.log.Add($"night {s.battle}: {(res == 1 ? (sim.repelledAll ? "all waves broken" : "held to dawn") : res == 2 ? "FELL" : "timeout")} at {sim.time:0}s, killed {killed}, champions cut down by the lord {byLord}, fallen {fallen} (back {back}), +{income} gold");
        s.battle++;
        Campaign.Derive(s);
        if (!s.Over) Offer(s);
    }

    // ---- the campaign bots (headless test). 0 "builds nothing": recruits and repairs only. 1 "builds, first troops only":
    // the castle goes up but every squad stays militia, archers or hunters. 2 "builds, new troops": the same building, and
    // the squads are retrained and added as the walls unlock better kinds. ----
    public static List<string> BotDay(CampaignState s, int policy)
    {
        var did = new List<string>(); Normalize(s);
        if (s.offer != null && s.offer.Length > 0) { Take(s, s.offer[0]); did.Add("perk " + BattleSim.PerkName[s.perks[s.perks.Count - 1]]); }
        if (policy == 0)
        {
            if (Recruit(s)) did.Add("recruit");
            if (Repair(s)) did.Add("repair");
            return did;
        }
        void Reform()
        {   // what each squad should become once the walls allow it (in squad order: the wall posts gate, east, west, then the ground)
            byte[][] want =
            {
                new byte[] { (byte)Tp.Crossbow, (byte)Tp.Archer, (byte)Tp.Crossbow, (byte)Tp.Spear, (byte)Tp.Sword, (byte)Tp.Spear, (byte)Tp.Militia, (byte)Tp.Crossbow, (byte)Tp.Spear },
                new byte[] { (byte)Tp.Crossbow, (byte)Tp.Longbow, (byte)Tp.Crossbow, (byte)Tp.Pike, (byte)Tp.Sword, (byte)Tp.Pike, (byte)Tp.Spear, (byte)Tp.Ballista, (byte)Tp.Oil, (byte)Tp.Engineer, (byte)Tp.Crossbow },
            };
            if (s.wallStage >= 1)
            {
                var w = want[s.wallStage >= 2 ? 1 : 0]; int g = 0;
                for (int k = 0; k < w.Length; k++)
                {
                    while (g < s.squads.Length && s.squads[g].guard) g++;
                    if (g < s.squads.Length) { if (s.squads[g].typ != w[k] && Retrain(s, g, w[k])) did.Add($"retrain {(Tp)w[k]}"); g++; }
                    else if (Form(s, w[k])) { did.Add($"form {(Tp)w[k]}"); g++; }
                }
            }
            else while (Squads(s) < Slots(s) && Form(s, (byte)Tp.Militia)) did.Add("form Militia");
        }
        int[] order = { (int)Site.Wall, (int)Site.TowerEast, (int)Site.Barracks, (int)Site.TowerGate, (int)Site.Wall, (int)Site.Infirmary, (int)Site.Smithy, (int)Site.Barracks, (int)Site.TowerWest, (int)Site.Gate, (int)Site.Smithy };
        if (RepairCost(s) > 120 && Repair(s)) did.Add("repair");
        int built = 0;
        foreach (int k in order) { if (built >= 2) break; int c = Cost(s, k); if (c < 0) continue; if (c <= s.gold) { Build(s, k); did.Add("build " + SiteName[k]); built++; } }
        if (Recruit(s)) did.Add("recruit");
        if (policy == 2) Reform();
        else while (Squads(s) < Slots(s) && Form(s, Squads(s) % 2 == 0 ? (byte)Tp.Militia : (byte)Tp.Archer)) did.Add("form first troops");
        if (Recruit(s)) did.Add("recruit");
        if (Repair(s)) did.Add("repair");
        foreach (var g in s.squads) if (!g.guard && Armour(s, g.typ)) did.Add("armour " + (Tp)g.typ);
        return did;
    }
}
