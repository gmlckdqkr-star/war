using System.Collections.Generic;
using Unity.Mathematics;
using static Unity.Mathematics.math;

// Gate 2: what the general does besides riding. The horse's wind, two calls (the war cry and the planted banner),
// a named enemy champion in every wave, perks chosen between nights, squads walking a drawn path, and the outer wall.
public partial class BattleSim
{
    // ---- perks (picked between nights; the campaign hands the list over before the battle is built) ----
    public float pChargeCd = 1f, pAura = 1f, pSlash = 1f, pStam = 1f, pRallyCd = 1f, pFlagDur = 0f, pHp = 1f;
    public static readonly string[] PerkName = { "SPURS", "WIDE BANNER", "KEEN BLADE", "STRONG HORSE", "LOUD HORN", "STUBBORN FLAG", "HEAVY MAIL" };
    public static readonly string[] PerkInfo = { "charge every 5.6 s (was 8)", "banner aura 21 m (was 15)", "riding cuts +40 % harder, faster", "horse wind +50 %", "war cry every 26 s (was 40)", "planted banner lasts 45 s (was 30)", "lord HP +25 %" };
    public void ApplyPerks(List<int> perks)
    {
        pChargeCd = pAura = pSlash = pStam = pRallyCd = pHp = 1f; pFlagDur = 0;
        if (perks == null) return;
        foreach (int k in perks)
            switch (k)
            {
                case 0: pChargeCd *= .7f; break;
                case 1: pAura *= 1.4f; break;
                case 2: pSlash *= 1.4f; break;
                case 3: pStam *= 1.5f; break;
                case 4: pRallyCd *= .65f; break;
                case 5: pFlagDur += 15f; break;
                case 6: pHp *= 1.25f; break;
            }
        if (camp != null && camp.mode == 2) { pHp *= 1f + .15f * camp.heroLvl; pSlash *= 1f + .12f * camp.heroLvl; }   // gate 3: the lord's own growth
    }

    // ---- the horse's wind: a gallop spends it, a walk gets it back; a charge costs a quarter ----
    public const float StamBase = 100f, ChargeStam = 25f, WindedSpeed = 4.5f;
    public float stam = StamBase; public bool winded;
    public float StamMax => StamBase * pStam;
    public float StamFrac => stam / StamMax;

    // ---- the war cry: men near the lord take heart, the routed rally; the enemy close by flinches ----
    public const float RallyCdBase = 40f, RallyR = 28f;
    public float rallyCd; public int rallies; public float rallyT = -10f;
    public float RallyCdMax => RallyCdBase * pRallyCd;
    public bool LordRally()
    {
        if (lordU < 0 || lordDead || rallyCd > 0 || outcome != 0) return false;
        rallyCd = RallyCdMax; rallies++; rallyT = time;
        float2 p = LordPos;
        for (int s = 0; s < S; s++)
        {
            var q = sq[s]; if (q.alive == 0) continue;
            float d = distance(q.centroid, p);
            if (q.team == 1 && d < RallyR && q.horn == 0)
            {
                q.morale = min(100f, q.morale + 40f);
                if (q.order == (byte)Ord.Rout && q.alive >= 3) { q.order = (byte)Ord.Idle; q.morale = max(q.morale, 70f); q.anchor = q.dest = q.centroid; }
            }
            else if (q.team == 0 && d < 14f && q.engine == 0) q.morale -= 12f;
            sq[s] = q;
        }
        return true;
    }

    // ---- the planted banner: a post for 30 s. Allies inside take a quarter less, the enemy inside loses heart ----
    public const float FlagDurBase = 30f, FlagR = 18f, FlagCdBase = 60f;
    public float flagCd, flagT; public float2 flagPos; public int flags;
    public float FlagDur => FlagDurBase + pFlagDur;
    public bool FlagUp => flagT > 0;
    public bool LordPlant()
    {
        if (lordU < 0 || lordDead || flagCd > 0 || outcome != 0) return false;
        flagPos = LordPos + LordFwd * 2f; flagT = FlagDur; flagCd = FlagCdBase; flags++;
        return true;
    }

    // ---- the enemy champion: one named man leads each wave, heavy and hard to kill, and the men near him fight harder.
    //      Cut him down and his wave's heart breaks (it gives way much sooner). Leave him and he carves into the walls. ----
    public static readonly string[] ChampName = { "ORVAN THE BLACK WOLF", "SIR GAUT IRONJAW", "HRODRIC THE RED" };
    public const float ChampHpBase = 1500f, ChampR = 20f;
    public readonly int[] champU = { -1, -1, -1 };
    public readonly float[] champDownT = { -1, -1, -1 };
    public readonly bool[] champByLord = new bool[3];
    public int champKills;
    public bool IsChamp(int i) => i >= 0 && (i == champU[0] || i == champU[1] || i == champU[2]);
    public int ChampWave(int i) { for (int w = 0; w < 3; w++) if (champU[w] == i) return w; return -1; }
    public float RepelOf(int w) => champDownT[w] >= 0 ? .72f : RepelFrac;
    public bool Palisade => lordMode && camp != null && camp.mode >= 1 && camp.wallStage == 0;
    public int duelChamp = -1;   // a champion within 8 m of the lord (the view slows time for the first clash)
    public float EnemyScale => camp != null && camp.mode == 1 ? LordCampaign.NightScale(camp.battle) : camp != null && camp.mode == 2 ? Realm.Scale(camp.battle) : 1f;

    // ---- squads walking a drawn path (tactical view) ----
    List<float2>[] paths; float2[] pathFace;

    void GeneralInit()
    {
        stam = StamMax; lordHpPrev = LordHpMax;
        paths = new List<float2>[S]; pathFace = new float2[S];
        // a champion for each wave: the biggest sword squad of it that marches in the open
        for (int w = 0; w < 3; w++)
        {
            int best = -1;
            for (int s = 0; s < S; s++)
            {
                var q = sq[s]; if (q.team != 0 || lwave[s] != w || q.cls != (byte)Cls.Sword || System.Array.IndexOf(tunnelSq, s) >= 0) continue;
                if (best < 0 || q.size > sq[best].size) best = s;
            }
            int chief = -1; for (int s = 0; s < S; s++) if (sq[s].team == 0 && lwave[s] == w && sq[s].typ == (byte)Tp.TrollChief) chief = s;   // gate 3: wave 5 brings the troll chief himself
            if (chief >= 0) { champU[w] = firstU[chief]; continue; }
            if (best < 0) continue;
            int i = firstU[best]; var a = u[i]; a.hp = ChampHpBase * EnemyScale; u[i] = a; champU[w] = i;
        }
        // where the player posted the garrison in the day (campaign)
        if (camp != null && camp.mode >= 1 && camp.postX != null)
            for (int s = 0; s < S; s++)
            {
                int g = GarrisonIndex(s); if (g < 0 || camp.posted == null || g >= camp.posted.Length || !camp.posted[g]) continue;
                if (sq[s].wall != 0) continue;
                PlaceSquad(s, float2(camp.postX[g], camp.postZ[g]), float2(0, -1), sq[s].files);
            }
    }

    // every step, after the squads have been updated
    void GeneralStep(float dt)
    {
        if (lordU < 0) return;
        rallyCd = max(0, rallyCd - dt); flagCd = max(0, flagCd - dt);
        // the horse's wind
        if (!lordDead)
        {
            if (chargeT <= 0)
            {
                if (lordSpeed > 6f) stam -= 7f * dt;
                else if (lordSpeed < 3.5f) stam += 15f * dt;
                else stam += 4f * dt;
            }
            stam = clamp(stam, 0, StamMax);
            if (stam <= 0) winded = true; else if (stam > StamMax * .35f) winded = false;
        }
        // the banner post
        if (flagT > 0) flagT -= dt;
        for (int s = 0; s < S; s++)
        {
            var q = sq[s]; if (q.alive == 0) continue;
            bool inFlag = flagT > 0 && distancesq(q.centroid, flagPos) < FlagR * FlagR;
            byte g = (byte)(inFlag && q.team == 1 ? 1 : 0);
            bool ch = false;
            if (inFlag && q.team == 0 && q.engine == 0) { q.morale -= 3f * dt; ch = true; }
            if (inFlag && q.team == 1) { q.morale = min(100f, q.morale + 2f * dt); ch = true; }
            if (g != q.guard) { q.guard = g; ch = true; }
            if (ch) sq[s] = q;
        }
        // champions
        duelChamp = -1;
        float2 lp = LordPos;
        for (int w = 0; w < 3; w++)
        {
            int i = champU[w]; if (i < 0 || champDownT[w] >= 0) continue;
            var c = u[i];
            if (c.state == 2)
            {   // down: his wave's heart goes out of it
                champDownT[w] = time; champKills++;
                champByLord[w] = !lordDead && distance(c.pos.xz, lp) < 7f;
                for (int s = 0; s < S; s++) { var q = sq[s]; if (q.team == 0 && lwave[s] == w && q.alive > 0) { q.morale -= 45f; sq[s] = q; } }
                continue;
            }
            if (c.stun > .3f) { c.stun = .3f; u[i] = c; }   // he does not stay down
            if (waveT[c.squad] > time) continue;            // not on the field yet
            for (int s = 0; s < S; s++)
            {   // the men around him fight harder
                var q = sq[s]; if (q.team != 0 || q.alive == 0 || q.aura != 0) continue;
                if (distancesq(q.centroid, c.pos.xz) < ChampR * ChampR) { q.aura = 1; sq[s] = q; }
            }
            if (lordDead) continue;
            float d = distance(c.pos.xz, lp);
            if (d < 8f) duelChamp = i;
            if (d < 3.2f && c.state == 0)
            {   // his blows fall on the lord
                var a = u[lordU]; a.hp -= 28f * dt; lordHpPrev = a.hp; u[lordU] = a;
                if (a.hp <= 0) { a.state = 2; a.deadT = 0; lordDead = true; u[lordU] = a; }
            }
        }
        // squads walking a drawn path
        for (int s = 0; s < S; s++)
        {
            var path = paths[s]; if (path == null || path.Count == 0) continue;
            var q = sq[s];
            if (q.order != (byte)Ord.Move || q.alive == 0) { path.Clear(); continue; }
            if (distance(q.anchor, q.dest) < 4f)
            {
                q.dest = path[0]; path.RemoveAt(0);
                q.destFwd = path.Count == 0 ? pathFace[s] : normalizesafe((path.Count > 0 ? path[0] : q.dest) - q.anchor, q.fwd);
                sq[s] = q;
            }
        }
    }

    // ---------------- tactical orders (tactical view; any garrison squad off the walls) ----------------
    public bool TacOk(int s) => OrderSquadOk(s);
    static float2 OnMap(float2 p) => float2(clamp(p.x, -200f, 200f), clamp(p.y, -60f, 238f));
    public void TacMove(int s, float2 p, float2 face, int files)
    {
        if (!TacOk(s)) return;
        p = OnMap(p); follow[s] = false; home[s] = p; if (s == guardSq) guardHold = true;
        if (paths[s] != null) paths[s].Clear();
        OrderMove(s, p, normalizesafe(face, float2(0, -1)), files > 0 ? files : sq[s].files, false);
    }
    public void TacPath(int s, List<float2> pts, float2 face, int files)
    {
        if (!TacOk(s) || pts == null || pts.Count == 0) return;
        var end = OnMap(pts[pts.Count - 1]);
        TacMove(s, OnMap(pts[0]), normalizesafe(pts.Count > 1 ? pts[1] - pts[0] : face, face), files);
        home[s] = end;
        paths[s] ??= new List<float2>();
        for (int k = 1; k < pts.Count; k++) paths[s].Add(OnMap(pts[k]));
        pathFace[s] = normalizesafe(face, float2(0, -1));
    }
    public void TacHold(int s)
    {
        if (!TacOk(s)) return;
        var q = sq[s]; TacMove(s, q.centroid, q.fwd, q.files);
    }
    public void TacCharge(int s)
    {
        if (!TacOk(s)) return;
        follow[s] = false; if (paths[s] != null) paths[s].Clear();
        int t = NearestSquad(0, sq[s].centroid, r => r.cy < 5f && r.alive > 0, 80f);
        if (t >= 0) OrderAttack(s, t);
    }
    public void TacFollow(int s) { if (TacOk(s)) { if (paths[s] != null) paths[s].Clear(); LordOrder(s, 0); } }
    public bool HasPath(int s) => paths != null && paths[s] != null && paths[s].Count > 0;
    public List<float2> PathOf(int s) => paths?[s];
    public float2 HomeOf(int s) => home[s];

    // day: men are set down where they will stand (no walking: nothing is moving yet)
    public void PlaceSquad(int s, float2 p, float2 face, int files)
    {
        var q = sq[s]; if (q.team != 1 || q.wall != 0) return;
        face = normalizesafe(face, float2(0, -1)); q.files = clamp(files, 1, max(1, q.size));
        q.anchor = q.dest = q.centroid = p; q.fwd = q.destFwd = face; q.order = (byte)Ord.Idle; q.target = -1;
        sq[s] = q; home[s] = p; follow[s] = false;
        float2 right = float2(face.y, -face.x);
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.squad != s || a.state == 2) continue;
            int F = q.files, rank = a.slot / F, file = a.slot % F;
            float2 g = p + right * ((file - (F - 1) * .5f) * q.spacing) - face * (rank * q.spacing * 1.1f);
            a.pos = float3(g.x, W.Height(g.x, g.y), g.y); a.vel = 0; a.yaw = atan2(face.x, face.y); a.onWall = 0;
            u[i] = a;
        }
        u2.CopyFrom(u);
    }

    // ---- the outer wall (campaign wall stage 2): a low curtain 14 m out; men climbing over it go at a crawl ----
    public const float OuterGap = 14f;
    public const int OverrunAt = 70; public bool overrun;   // campaign: the night is lost if this many attackers are over the wall at dawn
    public bool OuterWall => lordMode && camp != null && camp.mode >= 1 && camp.wallStage >= 2;
}
