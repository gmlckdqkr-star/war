using System.Collections.Generic;
using Unity.Mathematics;
using static Unity.Mathematics.math;

// Gate 3: "the realm". The castle grows all the time and the enemy comes in waves on a timer.
// Between waves: a preparation of 2-3 minutes in real time, seen from above. The works outside the walls produce
// (farm: food, lumber camp: wood, quarry: stone, gold mine: gold), small raiding bands come for them, and the
// lord may ride out to stop them or let them be. When the timer runs out the wave comes, seen from the lord.
// Ten waves are a chapter; wave 5 brings the troll chief, wave 10 the dragon.
// Food raises men, wood builds in timber and mends the works, stone builds the walls, gold buys arms and the lord's growth.
// Money is always a little short. Pure C# like the sim; saved as JSON (mode = 2) with the other campaign fields.
public static class Realm
{
    public const int Waves = 10, MaxHero = 5;
    public static float PrepTime(int wave) => wave <= 1 ? 180f : 150f;
    public static float Scale(int wave) => .9f + .2f * (clamp(wave, 1, Waves) - 1);   // their foot grows wave by wave (x0.9 .. x2.7)

    // ---- the works ----
    public const int Farm = 0, Lumber = 1, Quarry = 2, Mine = 3;
    public static readonly string[] ProdName = { "FARM", "LUMBER CAMP", "QUARRY", "GOLD MINE" };
    public static readonly string[] ProdMesh = { "Farm", "Lumber", "Quarry", "Mine" };
    public static readonly string[] ResName = { "FOOD", "WOOD", "STONE", "GOLD" };
    // 140-170 m out from the wall: past a bow's reach from the wall walk, inside a longbow's
    public static readonly float2[] ProdPos = { float2(-62f, 32f), float2(112f, 26f), float2(-128f, 16f), float2(56f, 6f) };
    static readonly float[] Rate = { 1.0f, .85f, 1.0f, .9f };   // per second per level
    public static float RateOf(CampaignState s, int k) => s.prod[k] * Rate[k] * s.prodHp[k];
    public static int MaxProd(CampaignState s) => 1 + s.wallStage;   // the castle's rank opens more of each work

    public static int Res(CampaignState s, int r) => r == 0 ? s.food : r == 1 ? s.wood : r == 2 ? s.stone : s.gold;
    public static void AddRes(CampaignState s, int r, int v) { if (r == 0) s.food += v; else if (r == 1) s.wood += v; else if (r == 2) s.stone += v; else s.gold += v; }

    public struct Price { public int gold, food, wood, stone; public bool Free => gold == 0 && food == 0 && wood == 0 && stone == 0; }
    public static bool Can(CampaignState s, Price p) => s.gold >= p.gold && s.food >= p.food && s.wood >= p.wood && s.stone >= p.stone;
    public static bool Pay(CampaignState s, Price p) { if (!Can(s, p)) return false; s.gold -= p.gold; s.food -= p.food; s.wood -= p.wood; s.stone -= p.stone; return true; }
    public static string Str(Price p)
    {
        var l = new List<string>();
        if (p.gold > 0) l.Add($"{p.gold} gold"); if (p.food > 0) l.Add($"{p.food} food"); if (p.wood > 0) l.Add($"{p.wood} wood"); if (p.stone > 0) l.Add($"{p.stone} stone");
        return string.Join(" · ", l);
    }

    public static Price ProdCost(CampaignState s, int k)
    {
        int l = s.prod[k]; if (l >= MaxProd(s)) return new Price { gold = -1 };
        return l == 0 ? new Price { wood = k == Lumber ? 40 : 90, stone = k == Mine ? 60 : 0 } : new Price { wood = 110 * l, stone = 90 * l, gold = k == Mine ? 80 * l : 0 };
    }
    public static bool BuildProd(CampaignState s, int k) { var p = ProdCost(s, k); if (p.gold < 0 || !Pay(s, p)) return false; s.prod[k]++; s.prodHp[k] = 1f; return true; }
    public static Price MendCost(CampaignState s, int k) => s.prod[k] == 0 || s.prodHp[k] >= .999f ? new Price { gold = -1 } : new Price { wood = (int)ceil(50 * s.prod[k] * (1f - s.prodHp[k])) + 10 };
    public static bool Mend(CampaignState s, int k) { var p = MendCost(s, k); if (p.gold < 0 || !Pay(s, p)) return false; s.prodHp[k] = 1f; return true; }

    // the castle sites (LordCampaign.Site) cost gold and the stuff they are made of
    public static Price SiteCost(CampaignState s, int k)
    {
        int c = LordCampaign.Cost(s, k); if (c < 0) return new Price { gold = -1 };
        bool timber = k == (int)LordCampaign.Site.Barracks || k == (int)LordCampaign.Site.Smithy || k == (int)LordCampaign.Site.Infirmary;
        return timber ? new Price { gold = c * 2 / 5, wood = c * 3 / 5 } : new Price { gold = c / 2, stone = c / 2 };
    }
    public static bool BuildSite(CampaignState s, int k)
    {
        var p = SiteCost(s, k); if (p.gold < 0 || !Can(s, p)) return false;
        int g0 = s.gold; s.gold = 1 << 20; bool ok = LordCampaign.Build(s, k); s.gold = g0;   // LordCampaign.Build charges gold: pay here instead
        if (ok) Pay(s, p); return ok;
    }

    // men: food to raise them, gold to arm them
    public static Price FormCost(CampaignState s, byte t) => new Price { food = LordCampaign.Cap(s) * 3, gold = LordCampaign.Cap(s) * LordCampaign.RecruitPrice(s, t) };
    public static bool Form(CampaignState s, byte t)
    {
        var p = FormCost(s, t); if (!Can(s, p)) return false;
        int g0 = s.gold; s.gold = 1 << 20; bool ok = LordCampaign.Form(s, t); s.gold = g0;
        if (ok) Pay(s, p); return ok;
    }
    public static Price RetrainCost(CampaignState s, int g, byte t) => new Price { gold = LordCampaign.RetrainCost(s, g, t) };
    public static bool Retrain(CampaignState s, int g, byte t) => LordCampaign.Retrain(s, g, t);   // gold only
    public static bool Recruit(CampaignState s)
    {   // fill gaps in order while the food and gold last
        bool any = false;
        foreach (var g in s.squads)
        {
            if (g.guard) continue;
            while (g.men < g.size && s.food >= 3 && s.gold >= LordCampaign.RecruitPrice(s, g.typ))
            {
                s.food -= 3; s.gold -= LordCampaign.RecruitPrice(s, g.typ);
                g.vet = (int)floor(g.vet * g.men / (float)(g.men + 1) + .5f); g.men++; any = true;
            }
        }
        return any;
    }
    public static int HeroCost(CampaignState s) => s.heroLvl >= MaxHero ? -1 : 220 * (s.heroLvl + 1);
    public static bool Hero(CampaignState s) { int c = HeroCost(s); if (c < 0 || s.gold < c) return false; s.gold -= c; s.heroLvl++; return true; }

    public static CampaignState New()
    {
        var s = LordCampaign.New(); s.mode = 2;
        s.gold = 320; s.food = 220; s.wood = 200; s.stone = 120;
        s.prod = new[] { 1, 1, 0, 0 }; s.prodHp = new[] { 1f, 1f, 1f, 1f }; s.acc = new float[4];
        s.prepLeft = -1; s.inWave = false;
        Campaign.Derive(s); return s;
    }
    public static void Normalize(CampaignState s)
    {
        LordCampaign.Normalize(s);
        if (s.prod == null || s.prod.Length != 4) s.prod = new[] { 1, 1, 0, 0 };
        if (s.prodHp == null || s.prodHp.Length != 4) s.prodHp = new[] { 1f, 1f, 1f, 1f };
        if (s.acc == null || s.acc.Length != 4) s.acc = new float[4];
    }

    // the works produce while the preparation runs (the sim says which are being plundered)
    public static void Produce(CampaignState s, float dt, bool[] plundered)
    {
        for (int k = 0; k < 4; k++)
        {
            if (plundered != null && plundered[k]) continue;
            s.acc[k] += RateOf(s, k) * dt;
            int whole = (int)s.acc[k]; if (whole <= 0) continue;
            s.acc[k] -= whole; AddRes(s, k, whole); s.lastProduced += whole;
        }
    }

    // a band at a work: it stops producing, its stock is carried off and the work burns down slowly
    static readonly float[] stealAcc = new float[4];
    public const float StealRate = 1.6f, BurnRate = .009f;
    public static void Plunder(CampaignState s, float dt, bool[] pl)
    {
        for (int k = 0; k < 4; k++)
        {
            if (pl == null || !pl[k]) continue;
            s.prodHp[k] = max(0f, s.prodHp[k] - BurnRate * dt);
            stealAcc[k] += StealRate * (1 + s.battle * .15f) * dt;
            int whole = (int)stealAcc[k]; if (whole <= 0) continue;
            stealAcc[k] -= whole; int take = min(whole, Res(s, k)); AddRes(s, k, -take); s.stolen += take; s.lastStolen += take;
        }
    }
    // the preparation is over: men lost to the raiders stay lost, bands driven off are counted
    public static void AfterPrep(CampaignState s, BattleSim sim, CampaignSquad[] built = null)
    {
        var sq = built ?? s.squads;   // the garrison as the sim was built (squads formed since then were not on the field)
        for (int q = 0; q < sim.S && sq != null; q++)
        {
            int gk = sim.GarrisonIndex(q); if (gk < 0 || gk >= sq.Length) continue;
            var g = sq[gk]; g.men = min(g.men, sim.sq[q].alive);
        }
        int beaten = 0;
        for (int q = 0; q < sim.raidBands && q < sim.S; q++) if (sim.sq[q].alive == 0 || sim.sq[q].order == (byte)Ord.Rout) beaten++;
        s.raidsBeaten += beaten; s.raidsTotal += sim.raidBands;
        for (int k = 0; k < 4; k++) if (s.prod[k] > 0 && s.prodHp[k] <= 0) s.burnt++;
    }

    // ---- raiders: a band or more every preparation, each for one of the works ----
    public struct Raid { public float t; public int target, size; public byte typ; }
    public static List<Raid> Raids(CampaignState s)
    {
        int w = s.battle; var r = new Unity.Mathematics.Random((uint)(w * 7919 + 31));
        var l = new List<Raid>(); int n = 1 + w / 3;
        for (int k = 0; k < n; k++)
        {
            int target = r.NextInt(4); for (int g = 0; g < 4 && s.prod[target] == 0; g++) target = (target + 1) % 4;   // they come for what is there
            l.Add(new Raid { t = 20f + k * 38f + r.NextFloat(0, 10f), target = target, size = 12 + 3 * w + r.NextInt(6), typ = (byte)(k % 2 == 1 && w >= 3 ? Tp.Goblin : Tp.Orc) });
        }
        return l;
    }

    // what the next wave brings (the HUD)
    public static string Preview(int w)
    {
        var l = new List<string> { "orcs" };
        if (w >= 3) l.Add("the dead"); if (w >= 2) l.Add(w >= 6 ? "trolls x2" : "a troll"); if (w >= 2) l.Add("goblin bombers"); if (w >= 4) l.Add("harpies");
        if (w == 5) l.Add("THE TROLL CHIEF"); if (w >= 10) l.Add("THE DRAGON");
        return string.Join(", ", l);
    }

    // ---- after the wave ----
    public static void AfterWave(CampaignState s, BattleSim sim)
    {
        LordCampaign.AfterNight(s, sim);   // the garrison, the walls, the perk offer, results and the wave count
        s.inWave = false; s.prepLeft = -1f; s.lastProduced = 0; s.lastStolen = 0;
    }
    public static int WaveReward(CampaignState s, BattleSim sim, int killed, int byLord)
        => 110 + 20 * s.battle + killed / 6 + (sim.repelledAll ? 120 : 0) + byLord * 60;

    // ---- the bots (headless test) ----
    // 0 no input. 1 builds but the lord never moves. 2 plays well: builds, new troops against what is coming, the lord
    // rides out against raiders and to the worst threat. 3 the same, first troops only. 4 the same as 2, raiders let be.
    public static bool NewTroops(int policy) => policy == 2 || policy == 4;
    public static bool Intercepts(int policy) => policy == 2 || policy == 3;
    public static List<string> BotSpend(CampaignState s, int policy)
    {
        var did = new List<string>(); Normalize(s);
        if (s.offer != null && s.offer.Length > 0 && policy > 0) { LordCampaign.Take(s, s.offer[0]); did.Add("perk"); }
        if (policy == 0) return did;
        for (int k = 0; k < 4; k++) if (Mend(s, k)) did.Add("mend " + ProdName[k]);
        // the works first: every kind at once, then the next level when the walls allow
        for (int k = 0; k < 4; k++) if (s.prod[k] == 0 && BuildProd(s, k)) did.Add("build " + ProdName[k]);
        int[] site = { (int)LordCampaign.Site.Wall, (int)LordCampaign.Site.Barracks, (int)LordCampaign.Site.TowerEast, (int)LordCampaign.Site.TowerGate, (int)LordCampaign.Site.Smithy,
                       (int)LordCampaign.Site.Gate, (int)LordCampaign.Site.Infirmary, (int)LordCampaign.Site.Barracks, (int)LordCampaign.Site.Smithy, (int)LordCampaign.Site.TowerWest };
        int built = 0;
        var wallP = SiteCost(s, (int)LordCampaign.Site.Wall); int reserve = wallP.gold >= 0 ? wallP.stone : 0;   // the good bots save stone for the next wall
        bool Spare(Price p) => policy < 2 || p.stone == 0 || s.stone - p.stone >= reserve;
        foreach (int k in site) { if (built >= 2) break; var p = SiteCost(s, k); if (k != (int)LordCampaign.Site.Wall && !Spare(p)) continue; if (BuildSite(s, k)) { did.Add("build " + LordCampaign.SiteName[k]); built++; if (k == (int)LordCampaign.Site.Wall) { wallP = SiteCost(s, k); reserve = wallP.gold >= 0 ? wallP.stone : 0; } } }
        for (int k = 0; k < 4; k++) if (s.prod[k] < MaxProd(s) && s.prod[k] > 0 && (k != Farm || s.food < 400) && (k == Quarry || Spare(ProdCost(s, k))) && BuildProd(s, k)) did.Add($"{ProdName[k]} Lv{s.prod[k]}");
        if (policy >= 2 && s.heroLvl <= s.wallStage + 1 && Hero(s)) did.Add("hero Lv" + s.heroLvl);   // the lord early (one level per castle rank): if he falls the chapter ends
        if (Recruit(s)) did.Add("recruit");
        if (NewTroops(policy)) Reform(s, did);
        while (LordCampaign.Squads(s) < LordCampaign.Slots(s) && Form(s, LordCampaign.Squads(s) % 2 == 0 ? (byte)Tp.Militia : (byte)Tp.Archer)) did.Add("form first troops");
        // a bow squad in the yard once harpies come (wave 4); the good bots know it
        if (policy >= 2 && s.battle >= 4) { bool any = false; foreach (var g in s.squads) any |= g.yard; if (!any) foreach (var g in s.squads) if (!g.guard && W.Shoots(g.typ)) { g.yard = true; did.Add("yard " + (Tp)g.typ); break; } }
        if (policy >= 2 && Hero(s)) did.Add("hero Lv" + s.heroLvl);
        if (Recruit(s)) did.Add("recruit");
        foreach (var g in s.squads) if (!g.guard && LordCampaign.Armour(s, g.typ)) did.Add("armour " + (Tp)g.typ);
        return did;
    }
    static void Reform(CampaignState s, List<string> did)
    {   // in squad order: the wall posts gate, east, west, then the ground. Against trolls bolts, against orcs a spear wall,
        // against the dead swords and oil, against the dragon ballistae.
        byte[][] want =
        {
            new byte[0],
            new byte[] { (byte)Tp.Crossbow, (byte)Tp.Archer, (byte)Tp.Crossbow, (byte)Tp.Spear, (byte)Tp.Sword, (byte)Tp.Spear, (byte)Tp.Militia, (byte)Tp.Crossbow, (byte)Tp.Spear },
            new byte[] { (byte)Tp.Crossbow, (byte)Tp.Longbow, (byte)Tp.Crossbow, (byte)Tp.Pike, (byte)Tp.Sword, (byte)Tp.Pike, (byte)Tp.Spear, (byte)Tp.Ballista, (byte)Tp.Oil, (byte)Tp.Ballista, (byte)Tp.Crossbow },
        };
        var w = want[s.wallStage]; int gk = 0;
        for (int k = 0; k < w.Length; k++)
        {
            while (gk < s.squads.Length && s.squads[gk].guard) gk++;
            if (gk < s.squads.Length) { if (s.squads[gk].typ != w[k] && s.gold >= LordCampaign.RetrainCost(s, gk, w[k]) + 60 && Retrain(s, gk, w[k])) did.Add($"retrain {(Tp)w[k]}"); gk++; }
            else if (Form(s, w[k])) { did.Add($"form {(Tp)w[k]}"); gk++; }
        }
    }
}
