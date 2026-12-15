using System;
using System.Collections.Generic;
using Unity.Mathematics;
using static Unity.Mathematics.math;
using Random = Unity.Mathematics.Random;

// Gate 1 — "the lord's banner" (unity/specs/GATE1_LORD_BANNER_SPEC.md).
// The player is the lord on a horse. Three threats press the castle at once, 120 m apart; the garrison at each holds
// for a minute or so on its own, the lord's banner (15 m) turns the fight. Where to ride is the game.
// Same sim as the siege prototype: the lord is the defenders' commander unit, driven by the stick instead of orders.
public partial class BattleSim
{
    public bool lordMode;
    public const float LordTime = 300f, LordMax = 9f, LordChargeSpeed = 14f, ChargeCd = 8f, ChargeDur = .9f, AuraR = 15f, LordHp = 1600f;
    public const int LordHornSize = 30;   // 4 x 30 = 120 relief horse, one call
    const byte SpGate = 1, SpTunnel = 2, SpTower = 3, SpGuard = 4, SpLord = 5, SpEast = 6;

    public int lordU = -1, guardSq = -1, lordSq = -1;
    public float2 lordIn;            // bots: where to ride, world space, length <= 1
    public bool lordTank;            // the player: stick left/right turns the horse, up/down is the reins (gate 1b)
    public float lordTurn, lordThrottle, lordYawRate; public int lordBump;
    public bool lordChargeReq;       // charge button
    public float lordYaw, lordSpeed, chargeT, chargeCd;
    public int chargeId, lordImpacts, lordKills, lordKnocks;
    public bool LordDown => lordDead;
    bool lordDead; float lordHpPrev = LordHp;
    public float LordHpMax => LordHp * pHp;
    public const float LordArmor = .3f, LordRegen = 25f;
    int Near(float2 p, float r) { int n = 0; for (int i = 0; i < N; i++) { var b = u[i]; if (b.team == 0 && b.state == 0 && distancesq(b.pos.xz, p) < r * r) n++; } return n; }
    public int maxInKeep; public float GateHpFrac => gateOpen ? 0 : gateHp / gateMax;
    public float2 LordPos => u[lordU].pos.xz;
    public float2 LordFwd => float2(sin(lordYaw), cos(lordYaw));
    public float LordHpFrac => lordU < 0 ? 0 : max(0, u[lordU].hp) / LordHpMax;
    public readonly List<(int i, float3 dir, float t)> knocks = new List<(int, float3, float)>();   // the view throws these men
    int[] chargeHit; bool[] atGate, follow; float2[] home; Random lrng;
    public const float LordFear = 5f;
    public bool guardHold;
    // gate 1c: three waves; break each (its fighting strength under RepelFrac of what it brought) and it flees.
    // All three broken = victory. Dawn (LordTime) is the cap: a castle still standing then is held, a lesser win.
    public const int Waves = 3; public const float RepelFrac = .6f;   // a wave breaks when its foot is down to 60 % (archers and crews do not count; they run with it)
    static bool Fighting(byte cls) => cls != (byte)Cls.Archer && cls != (byte)Cls.Crew;
    public byte[] lwave; public readonly int[] waveSize = new int[Waves], waveLeft = new int[Waves];
    public readonly float[] waveDoneT = { -1, -1, -1 }; public readonly bool[] waveStarted = new bool[Waves];
    public int enemyTotal, enemyLeft, fled; public bool repelledAll;
    public int WaveNow { get { for (int w = 0; w < Waves; w++) if (waveDoneT[w] < 0) return w; return Waves; } }
    // gate 1c: the lord cuts down men near him as he rides (1-2 a second), harder the faster he goes
    public int lordSlashes; float slashCd;
    public readonly List<(float3 p, float3 dir, float t)> slashes = new List<(float3, float3, float)>();

    // threats: 0 gate (ram), 1 east wall (siege tower + ladders), 2 west wall (tunnel, from 3:00)
    public static readonly string[] ThreatName = { "GATE", "EAST", "WEST" };
    public static readonly float2[] ThreatAt = { float2(W.GateX, W.WallZ + 8f), float2(120f, W.WallZ + 9f), float2(-100f, W.WallZ + 12f) };
    public readonly float[] sev = new float[3];       // 0..1, how close each is to breaking
    public readonly float[] breakT = { -1, -1, -1 };  // when each first broke through
    public int eastOver, gateInside, westInside;      // attackers through at each (HUD)
    public float towerZ = 30f; public bool towerUp; int towerCrew = -1; public const int TowerLad = 4; public const float TowerX = 124f;
    public float tunnelProg; public bool tunnelOpen, tunnelDone; int[] tunnelSq; int tunnelNext; float tunnelClear, tunnelNextT;
    public const float TunnelStart = 180f, TunnelDig = 30f;
    public static readonly float2 TunnelMouth = float2(-100f, W.WallZ + 12f);
    public float hot2T;   // seconds after 2:00 with two or more threats past half way (the spec wants overlap)
    static readonly float[] LordLadderX = { 100, 112, 136, 148, TowerX, 106, 118, 142 };

    delegate void AddFn(byte t, Cls c, int n, int size, int files, float x0, float x1, float z, float fz, bool wall = false, int wave = 0, bool horn = false);

    void LordArmy(AddFn Add0, Action<int, byte, float> Mark)
    {
        if (Fantasy) { if (realmPrep) PrepArmy(Add0, Mark); else FantasyArmy(Add0, Mark); return; }   // gate 3: the realm
        // gate 2 campaign: the foot grows night by night (engines and ladder crews stay as they are)
        void Add(byte t, Cls c, int n, int size, int files, float x0, float x1, float z, float fz, bool wall = false, int wave = 0, bool horn = false)
            => Add0(t, c, n, t == 0 && (W.Base((byte)c) <= 2) ? max(10, (int)round(size * EnemyScale)) : size, files, x0, x1, z, fz, wall, wave, horn);
        // gate 2b campaign: from the third night some of their foot come in plate, from the fourth their horse waits for the gate
        int night = camp != null && camp.mode == 1 ? camp.battle : 0;
        Cls Hv(int from) => night >= from ? (Cls)Tp.Heavy : Cls.Sword;
        // GATE: the ram walks up from 105 m out and needs ~50 s on the gate; its foot waits to pour through
        Add(0, Cls.Crew, 1, 20, 4, W.GateX, W.GateX, 105, 1); Mark(1, 0, 4f);
        if (night == 0) Add(0, Cls.Sword, 3, 50, 10, -6, 46, 90, 1);   // gate 1/2 battle exactly as it was
        else { Add(0, Cls.Sword, 2, 50, 10, -6, 30, 90, 1); Add(0, Hv(5), 1, 50, 10, 46, 46, 90, 1); }
        Mark(3, SpGate, 4f);
        Add(0, Cls.Archer, 2, 40, 20, -10, 50, 112, 1);
        Add(0, Hv(3), 2, 50, 10, 0, 40, 30, 1); Mark(2, SpGate, 110f);
        Add(0, Cls.Spear, 2, 50, 10, 0, 40, 0, 1); Mark(2, SpGate, 215f);
        // EAST: four ladders at once, a siege tower creeping up behind them (up at ~2:45), waves to climb
        Add(0, Cls.Ladder, 4, 20, 10, 100, 148, 72, 1);
        Add(0, Cls.Crew, 1, 24, 6, TowerX, TowerX, 26, 1); Mark(1, SpTower, 30f);
        Add(0, Cls.Sword, 3, 50, 10, 100, 148, 60, 1); Mark(3, SpEast, 18f);
        Add(0, Cls.Archer, 2, 40, 20, 100, 150, 112, 1);
        Add(0, Hv(4), 2, 50, 10, 105, 145, 20, 1); Mark(2, SpEast, 125f);
        Add(0, Cls.Spear, 2, 50, 10, 105, 145, -10, 1); Mark(2, SpEast, 200f);
        // WEST: sappers tunnel under the west wall from 3:00 and come up in the courtyard, a squad every 14 s
        Add(0, Cls.Sword, 4, 30, 10, -110, -90, 40, 1); Mark(4, SpTunnel, 1e9f);
        if (night >= 4) { Add(0, Cls.Cavalry, night >= 5 ? 3 : 2, 24, 8, -20, 60, 20, 1); Mark(night >= 5 ? 3 : 2, SpGate, 75f); }
        if (night > 0) { LordGarrison(Add, Mark); return; }
        // DEFENDERS: thin garrisons at each threat, a keep guard, the lord and his 30 knights, the relief horse in reserve
        Add(1, Cls.Archer, 1, 40, 20, 30, 30, W.WallZ - .9f, -1, true);
        Add(1, Cls.Archer, 1, 40, 20, 124, 124, W.WallZ - .9f, -1, true);
        Add(1, Cls.Archer, 1, 30, 15, -100, -100, W.WallZ - .9f, -1, true);
        Add(1, Cls.Spear, 1, 40, 10, W.GateX, W.GateX, 194, -1);
        Add(1, Cls.Spear, 1, 40, 10, 120, 120, 194, -1);
        Add(1, Cls.Sword, 1, 30, 10, -100, -100, 200, -1);
        Add(1, Cls.Spear, 1, 25, 10, 0, 0, 212, -1);   // keep guard
        Add(1, Cls.Cavalry, 1, 30, 10, 6, 6, 198, -1); Mark(1, SpGuard, 0);
        Add(1, Cls.Commander, 1, 1, 1, 0, 0, 202, -1); Mark(1, SpLord, 0);
        Add(1, Cls.Cavalry, HornSquads, LordHornSize, 9, 30, 60, 236, -1, false, 0, true);
    }

    // gate 2b: the campaign's own garrison, squad by squad as the player formed it: wall troops to the wall posts, the rest
    // to their ground posts (the day's placement moves them later), then the lord, his knights and the relief horse.
    public static readonly float[] WallPostX = { 30f, 124f, -100f, -40f, 70f, -140f, 146f };
    // crews keep their own posts: the oil over the east ladders (then the gate), the ballistae where the siege tower and the ram come, engineers by the gate
    static readonly float[] OilPostX = { 114f, 12f, 140f }, BallPostX = { 88f, 52f, 150f }, EngPostX = { 26f, 120f, -96f };
    public static readonly float2[] GroundPost = { float2(W.GateX, 194f), float2(120f, 194f), float2(-100f, 200f), float2(0f, 212f), float2(60f, 200f), float2(-50f, 205f), float2(90f, 205f), float2(-130f, 200f), float2(140f, 200f), float2(30f, 215f), float2(-20f, 200f) };
    void LordGarrison(AddFn Add, Action<int, byte, float> Mark)
    {
        int wk = 0, gk = 0, ok = 0, bk = 0, ek = 0; var wused = new bool[WallPostX.Length];
        foreach (var g in camp.squads)
        {
            byte t = g.typ;
            if (g.bld > 0 && camp.blds != null && g.bld - 1 < camp.blds.Count)
            {   // gate 5: out of its building. Bows of a building inside the walls go up on the wall walk nearest it
                var bp = Realm.BldPos(camp.blds[g.bld - 1]); bool inside = !Realm.Outside(bp);
                int wp = -1; if (W.WallTroop(t) && inside && !g.yard) for (int k = 0; k < WallPostX.Length; k++) if (!wused[k] && (wp < 0 || abs(WallPostX[k] - bp.x) < abs(WallPostX[wp] - bp.x))) wp = k;
                if (wp >= 0) { wused[wp] = true; float x = WallPostX[wp]; Add(1, (Cls)t, 1, g.size, max(10, g.size / 2), x, x, W.WallZ - .9f, -1, true); }
                else if (g.yard) Add(1, (Cls)t, 1, g.size, 10, W.KeepX + 10f, W.KeepX + 10f, W.KeepZ - 20f, -1);
                else { float2 p = bp + float2(0, inside ? -9f : -11f); Add(1, (Cls)t, 1, g.size, W.Base(t) == 3 ? 8 : 10, p.x, p.x, p.y, -1); }
                continue;
            }
            float cx = t == (byte)Tp.Oil && ok < OilPostX.Length ? OilPostX[ok++] : t == (byte)Tp.Ballista && bk < BallPostX.Length ? BallPostX[bk++] : t == (byte)Tp.Engineer && ek < EngPostX.Length ? EngPostX[ek++] : float.NaN;
            if (!float.IsNaN(cx)) { Add(1, (Cls)t, 1, g.size, max(10, g.size / 2), cx, cx, W.WallZ - .9f, -1, true); continue; }
            if (g.guard) { Add(1, Cls.Cavalry, 1, g.size, 10, 6, 6, 198, -1); Mark(1, SpGuard, 0); }
            else if (W.WallTroop(t) && !g.yard && wk < WallPostX.Length) { while (wk < WallPostX.Length - 1 && wused[wk]) wk++; wused[wk] = true; float x = WallPostX[wk++]; Add(1, (Cls)t, 1, g.size, max(10, g.size / 2), x, x, W.WallZ - .9f, -1, true); }
            else if (g.yard) { Add(1, (Cls)t, 1, g.size, 10, W.KeepX + 10f, W.KeepX + 10f, W.KeepZ - 20f, -1); }   // gate 3: bowmen in the yard, by the keep door
            else { var p = GroundPost[gk++ % GroundPost.Length]; Add(1, (Cls)t, 1, g.size, W.Base(t) == 3 ? 8 : 10, p.x, p.x, p.y, -1); }
        }
        Add(1, Cls.Commander, 1, 1, 1, 0, 0, 202, -1); Mark(1, SpLord, 0);
        Add(1, Cls.Cavalry, HornSquads, LordHornSize, 9, 30, 60, 236, -1, false, 0, true);
    }

    readonly List<int> tunnelList = new List<int>();
    int eastK;
    void LordSquad(int s, byte sp, ref Squad q)
    {
        if (atGate == null) { atGate = new bool[sq.Length]; follow = new bool[sq.Length]; }
        atGate[s] = sp == SpGate;
        if (sp == SpGuard) guardSq = s;
        if (sp == SpLord) lordSq = s;
        if (sp == SpTower) towerCrew = s;
        if (sp == SpTunnel) { tunnelList.Add(s); q.ladder = -1; }
        if (sp == SpEast) q.ladder = eastK++ % 4;   // the four ladders (the tower's bridge is taken once it is up)
        if (sp == SpGate) q.ladder = 0;
        if (Fantasy) FantasySquad(s, sp, ref q);
    }

    void LordInit()
    {
        chargeHit = new int[N]; for (int i = 0; i < N; i++) chargeHit[i] = -1;
        tunnelSq = tunnelList.ToArray();
        home = new float2[S]; for (int s = 0; s < S; s++) home[s] = sq[s].anchor;
        lrng = new Random(seed * 31u + 5u);
        lordYaw = PI;   // facing the gate side to start
        // nobody stands where the tunnel crew waits: they come up in the courtyard later
        for (int s = 0; s < S; s++) if (Array.IndexOf(tunnelSq, s) >= 0) { var q = sq[s]; q.alive = 0; sq[s] = q; }
        // the ram's crew work under its roof and the tower's inside it: arrows barely reach them
        for (int i = 0; i < N; i++) { var a = u[i]; if (a.team == 0 && a.cls == (byte)Cls.Crew) { a.hp *= 4f; u[i] = a; } }
        lwave = new byte[S];
        for (int s = 0; s < S; s++)
        {
            if (sq[s].team != 0) continue;
            bool tun = Array.IndexOf(tunnelSq, s) >= 0;
            int w = tun || waveT[s] >= 160f ? 2 : waveT[s] >= 60f ? 1 : 0;
            lwave[s] = (byte)w; if (Fighting(sq[s].cls)) { waveSize[w] += sq[s].size; enemyTotal += sq[s].size; }
        }
        GeneralInit(); TroopInit();
        if (Fantasy) FantasyInit();
    }

    bool Pending(int s) => waveT[s] > time && !(tunnelDone && Array.IndexOf(tunnelSq, s) >= 0);

    void LordWaves()
    {
        for (int w = 0; w < Waves; w++) { waveLeft[w] = 0; waveStarted[w] = false; }
        bool[] pend = new bool[Waves];
        for (int s = 0; s < S; s++)
        {
            var q = sq[s]; if (q.team != 0 || !Fighting(q.cls)) continue; int w = lwave[s];
            if (Pending(s)) { waveLeft[w] += q.size; pend[w] = true; continue; }
            waveStarted[w] = true;
            if (q.order != (byte)Ord.Rout) waveLeft[w] += q.alive;
        }
        enemyLeft = 0;
        for (int w = 0; w < Waves; w++)
        {
            if (waveDoneT[w] < 0 && waveStarted[w] && !pend[w] && waveLeft[w] <= waveSize[w] * RepelOf(w))
            {
                waveDoneT[w] = time;   // broken: whatever is left of it runs
                for (int s = 0; s < S; s++) { var q = sq[s]; if (q.team == 0 && lwave[s] == w && q.alive > 0) { q.order = (byte)Ord.Rout; q.morale = 0; q.wall = 0; q.fire = 0; sq[s] = q; } }
                waveLeft[w] = 0;
            }
            if (waveDoneT[w] < 0) enemyLeft += waveLeft[w];
        }
        // the fleeing leave the field
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.team != 0 || a.state == 2 || sq[a.squad].order != (byte)Ord.Rout) continue;
            if (a.pos.z < 55f || a.pos.x < -230f || a.pos.x > 230f) { a.state = 2; a.deadT = -1f; u[i] = a; fled++; }
        }
        if (outcome == 0 && waveDoneT[0] >= 0 && waveDoneT[1] >= 0 && waveDoneT[2] >= 0) { repelledAll = true; outcome = 1; }
    }

    // ---------------- the horse (every step, after the jobs) ----------------
    public void LordStep(float dt)
    {
        if (lordU < 0) return;
        if (knocks.Count > 400) knocks.RemoveRange(0, knocks.Count - 400);
        var a = u[lordU];
        chargeCd = max(0, chargeCd - dt);
        if (lordDead) { lordSpeed = 0; chargeT = 0; return; }
        // mail and a big horse: he takes a third of what the blows would do, and gets his breath back out of the press
        float hp = a.hp < lordHpPrev ? lordHpPrev - (lordHpPrev - a.hp) * LordArmor : a.hp;
        int close = Near(a.pos.xz, 8f);
        if (close == 0) hp = min(LordHpMax, hp + LordRegen * dt);
        lordHpPrev = hp; a.hp = hp;
        if (hp <= 0 && lordRescue)
        {   // gate 5b: carried back to the keep
            float2 k = float2(W.KeepX + 8f, W.KeepZ - 22f);
            hp = LordHpMax * .5f; lordHpPrev = hp; a.hp = hp; a.pos = float3(k.x, W.Height(k.x, k.y), k.y); lordSpeed = 0; chargeT = 0; lordRescues++;
        }
        if (hp <= 0) { a.state = 2; a.deadT = 0; lordDead = true; u[lordU] = a; return; }
        a.state = 0; a.deadT = 0; a.stun = 0;   // a blow that would have killed a man on foot does not unhorse him
        if (lordChargeReq) { lordChargeReq = false; if (chargeCd <= 0 && outcome == 0 && stam >= ChargeStam) { stam -= ChargeStam; chargeT = ChargeDur; chargeCd = ChargeCd * pChargeCd; chargeId++; lordSpeed = max(lordSpeed, 6f); GuardCharge(); ChargeArmy(); } }
        float inMag = min(1f, length(lordIn));
        float top = chargeT > 0 ? LordChargeSpeed : lordSprint ? LordMax : min(LordMax, marchCap);   // gate 5: with squads he rides at their pace
        float target = chargeT > 0 ? LordChargeSpeed : inMag * top;
        float yaw0 = lordYaw;
        if (lordTank)
        {   // reins: up urges him on, down pulls him up; the stick sideways turns him, fast on the spot, wide at a gallop
            inMag = max(0, lordThrottle);
            target = chargeT > 0 ? LordChargeSpeed : inMag * top;
            float rate = chargeT > 0 ? 1.0f : lerp(3.4f, 1.0f, saturate(lordSpeed / LordMax));
            lordYaw += clamp(lordTurn, -1f, 1f) * rate * dt;
            if (lordThrottle < -.2f) inMag = 0;
        }
        else if (inMag > .15f)
        {
            float want = atan2(lordIn.x, lordIn.y), dA = Delta(lordYaw, want);
            float rate = chargeT > 0 ? 1.2f : lordFeel == 0 ? 26f : lordFeel == 1 ? 12f : lerp(4.5f, 1.9f, saturate(lordSpeed / LordMax));   // gate 5b: he faces the stick at once (the old horse turned wide)
            lordYaw += clamp(dA, -rate * dt, rate * dt);
            if (lordFeel == 2 && abs(dA) > 1.9f && chargeT <= 0) target = min(target, 2.5f);                        // the old horse: hauling round, rein in
        }
        if (winded && chargeT <= 0) target = min(target, WindedSpeed);   // gate 2: a blown horse only trots
        float acc = target > lordSpeed ? (chargeT > 0 ? 18f : lordFeel == 0 ? 60f : lordFeel == 1 ? 25f : 6.5f)
                  : (lordTank && lordThrottle < -.2f ? 14f : lordFeel == 0 ? (inMag < .15f ? 90f : 60f) : lordFeel == 1 ? (inMag < .15f ? 35f : 25f) : inMag < .15f ? 7f : 10f);   // gate 5b: full pace in ~0.15 s, stopped in ~0.1 s (the old horse: 1.4 s and 1.3 s)
        lordSpeed = lordSpeed < target ? min(target, lordSpeed + acc * dt) : max(target, lordSpeed - acc * dt);
        float2 f = LordFwd, p = a.pos.xz, np = p + f * lordSpeed * dt;
        if (W.Blocked(np, 1, 0, lvl, gateOpen))
        {
            float2 sx = float2(np.x, p.y), sz = float2(p.x, np.y);
            np = !W.Blocked(sx, 1, 0, lvl, gateOpen) ? sx : !W.Blocked(sz, 1, 0, lvl, gateOpen) ? sz : p;
            lordSpeed *= .6f;
        }
        if (chargeT > 0) ChargeHits(np, f);
        else if (lordSpeed > 5.5f) Trample(np, f);   // at a gallop he rides men down
        if (chargeT <= 0) Slash(np, f, dt);
        if (chargeT <= 0 && lordSpeed <= 5.5f) { int crowd = Ahead(np, f, 2.2f, .3f); if (crowd > 0) { float ns = min(lordSpeed, max(1.2f, 5.5f - crowd * 1.2f)); if (ns < lordSpeed - .4f) lordBump++; lordSpeed = ns; } }   // a press of men stops a walking horse
        lordYawRate = Delta(yaw0, lordYaw) / max(dt, 1e-4f);
        chargeT = max(0, chargeT - dt);
        a.pos = float3(np.x, W.Height(np.x, np.y), np.y); a.yaw = lordYaw; a.vel = f * lordSpeed; a.onWall = 0; a.climb = 0;
        u[lordU] = a;
    }

    static float Delta(float a, float b) { float d = (b - a) % (2 * PI); if (d > PI) d -= 2 * PI; if (d < -PI) d += 2 * PI; return d; }

    public int Ahead(float2 p, float2 f, float r, float cosMin)
    {
        int n = 0;
        for (int i = 0; i < N; i++)
        {
            var b = u[i]; if (b.team != 0 || b.state != 0 || b.onWall != 0) continue;
            float2 d = b.pos.xz - p; float dd = lengthsq(d); if (dd > r * r || dd < 1e-4f) continue;
            if (dot(d, f) / sqrt(dd) >= cosMin) n++;
        }
        return n;
    }

    // The charge: everyone in front is bowled over and thrown, a few are killed outright, the squad shaken.
    void ChargeHits(float2 p, float2 f)
    {
        int hits = 0;
        for (int i = 0; i < N; i++)
        {
            var b = u[i]; if (b.team != 0 || b.state != 0 || b.onWall != 0 || chargeHit[i] == chargeId) continue;
            float2 d = b.pos.xz - p; float dd = length(d);
            if (dd > 3.3f || (dd > .5f && dot(d / dd, f) < -.1f)) continue;
            chargeHit[i] = chargeId; hits++;
            float2 side = dd > .1f ? d / dd : f;
            float2 dir = normalizesafe(f * .9f + side * .7f, f);
            float pw = .4f + 1.0f * saturate((lordSpeed - 6f) / (LordChargeSpeed - 6f));   // gate 1c: the faster he hits, the harder
            bool champ = IsChamp(i);
            bool kill = !champ && lrng.NextFloat() < (b.cls == (byte)Cls.Archer || b.cls == (byte)Cls.Crew ? .45f : .22f) * pw;
            if (kill) b.hp = -1f; else if (champ) { b.hp -= 150f * pw; b.stun = max(b.stun, .3f); } else { b.hp -= 22f * pw; b.stun = max(b.stun, (1.7f + lrng.NextFloat() * .8f) * min(1f, pw)); }
            float2 tp = b.pos.xz + dir * (champ ? .8f : (2.5f + lrng.NextFloat() * 3f) * pw);
            if (!W.Blocked(tp, 0, 0, lvl, gateOpen)) b.pos = float3(tp.x, W.Height(tp.x, tp.y), tp.y);
            if (b.hp <= 0) { b.state = 2; b.deadT = 0; loss[b.squad] += 1; kills[2] += 1; lordKills++; }
            flank[b.squad] += 3;
            u[i] = b; lordKnocks++;
            knocks.Add((i, float3(dir.x, 0, dir.y), time));
            lordSpeed = max(7f, lordSpeed - .4f);
        }
        if (hits > 0 && chargeHit[lordU] != chargeId) { chargeHit[lordU] = chargeId; lordImpacts++; }   // first contact of this charge: the view freezes a beat
    }

    // as he rides he cuts at the nearest man within reach of his sword, left or right
    void Slash(float2 p, float2 f, float dt)
    {
        slashCd -= dt;
        float sp = saturate(lordSpeed / LordMax);
        if (slashCd > 0 || lordSpeed < 1.5f) return;
        int best = -1; float bd = 3.3f * 3.3f;
        for (int i = 0; i < N; i++)
        {
            var b = u[i]; if (b.team != 0 || b.state != 0 || b.onWall != 0) continue;
            float2 d = b.pos.xz - p; float dd = lengthsq(d); if (dd > bd || dd < 1e-4f) continue;
            if (dot(d, f) < -.35f * sqrt(dd)) continue;   // not behind him
            best = i; bd = dd;
        }
        if (best < 0) return;
        slashCd = 1f / (lerp(1.3f, 2.2f, sp) * (1f + (pSlash - 1f) * .6f));
        var e = u[best]; float2 dir = normalizesafe(e.pos.xz - p, f);
        e.hp -= (70f + 50f * sp) * pSlash; e.stun = max(e.stun, .5f);
        float2 tp = e.pos.xz + dir * (.6f + 1.2f * sp);
        if (!W.Blocked(tp, 0, 0, lvl, gateOpen)) e.pos = float3(tp.x, W.Height(tp.x, tp.y), tp.y);
        if (e.hp <= 0) { e.state = 2; e.deadT = 0; loss[e.squad] += 1; kills[2] += 1; lordKills++; }
        u[best] = e; flank[e.squad] += 1; lordSlashes++;
        slashes.Add((e.pos, float3(dir.x, 0, dir.y), time)); if (slashes.Count > 16) slashes.RemoveAt(0);
    }

    void Trample(float2 p, float2 f)
    {
        for (int i = 0; i < N; i++)
        {
            var b = u[i]; if (b.team != 0 || b.state != 0 || b.onWall != 0 || b.stun > 0 || IsChamp(i)) continue;
            float2 d = b.pos.xz - p; float dd = length(d);
            if (dd > 1.9f || (dd > .3f && dot(d / dd, f) < .15f)) continue;
            float2 side = (d.x * f.y - d.y * f.x >= 0 ? 1f : -1f) * float2(f.y, -f.x);   // thrown off to whichever side he was on
            float2 dir = normalizesafe(f * .6f + side, f);
            b.hp -= 14f; b.stun = 1.1f + lrng.NextFloat() * .5f;
            float2 tp = b.pos.xz + dir * 1.8f;
            if (!W.Blocked(tp, 0, 0, lvl, gateOpen)) b.pos = float3(tp.x, W.Height(tp.x, tp.y), tp.y);
            if (b.hp <= 0) { b.state = 2; b.deadT = 0; loss[b.squad] += 1; kills[2] += 1; lordKills++; }
            u[i] = b; lordKnocks++; flank[b.squad] += 1;
            knocks.Add((i, float3(dir.x, 0, dir.y) * .5f, time));
            lordSpeed = max(3.5f, lordSpeed - .8f);
        }
    }

    void GuardCharge()
    {
        if (guardSq < 0 || sq[guardSq].alive == 0) return;
        int t = NearestSquad(0, LordPos + LordFwd * 14f, r => r.cy < 5f && r.alive > 0, 30f);
        if (t >= 0) OrderAttack(guardSq, t);
    }

    // ---------------- squad orders from the banner (3 buttons) ----------------
    public void LordOrder(int s, int cmd)
    {
        if (lordU < 0 || s < 0 || sq[s].team != 1 || sq[s].alive == 0 || sq[s].wall != 0) return;
        follow[s] = cmd == 0;
        if (s == guardSq) guardHold = cmd == 1;
        if (cmd == 1) { OrderMove(s, LordPos, LordFwd, sq[s].files, false); home[s] = LordPos; }
        if (cmd == 2) { int t = NearestSquad(0, LordPos + LordFwd * 10f, r => r.cy < 5f && r.alive > 0, 70f); if (t >= 0) OrderAttack(s, t); }
    }
    public bool Following(int s) => follow != null && follow[s];
    // hold at a point picked on the minimap (or where a card was dropped)
    public void LordOrderAt(int s, float2 p)
    {
        if (lordU < 0 || s < 0 || sq[s].team != 1 || sq[s].alive == 0 || sq[s].wall != 0) return;
        p = float2(clamp(p.x, realmPrep ? -170f : -150f, realmPrep ? 170f : 150f), clamp(p.y, realmPrep ? -20f : W.WallZ + 4f, 236f));   // inside the walls (gate 3: out to the works in the preparation)
        follow[s] = false; home[s] = p; if (s == guardSq) guardHold = true;
        OrderMove(s, p, normalizesafe(p - sq[s].centroid, float2(0, -1)), sq[s].files, false);
    }
    // every free squad within 70 m rides with the banner
    public int LordFollowAll()
    {
        int n = 0; guardHold = false;
        for (int s = 0; s < S; s++)
        {
            var q = sq[s];
            if (q.team != 1 || q.alive == 0 || q.wall != 0 || q.horn != 0 || s == lordSq || s == guardSq || q.order == (byte)Ord.Rout) continue;
            if (distance(q.centroid, LordPos) > 70f) continue;
            follow[s] = true; n++;
        }
        return n;
    }
    public bool OrderSquadOk(int s) => s >= 0 && sq[s].team == 1 && sq[s].alive > 0 && sq[s].wall == 0 && sq[s].horn == 0 && s != lordSq;

    // the relief horse, once: from the gate nearest to where the lord is looking, charging that way
    public bool LordHorn(float2 aim)
    {
        bool inside = aim.y > W.WallZ;
        return CallHorn(float2(W.GateX, W.WallZ + (inside ? 10f : -12f)), aim);
    }
    public bool LordHorn() => LordHorn(LordPos + LordFwd * 45f);

    // ---------------- every half second ----------------
    void LordThink()
    {
        if (lordU < 0) return;
        float2 lp = LordPos;
        // the knights ride with the banner and set on whatever comes near it
        if (guardSq >= 0 && !guardHold && sq[guardSq].alive > 0 && sq[guardSq].order != (byte)Ord.Rout)
        {
            var g = sq[guardSq];
            int t = NearestSquad(0, lp, r => r.cy < 5f && r.alive > 0, 16f);
            if (t < 0) t = NearestSquad(0, g.centroid, r => Ground(r) && In(r.centroid) == In(g.centroid), SlotEngageR);   // gate 5: nor ride past a foe beside them
            if (t >= 0 && distance(g.centroid, lp) < 30f) { if (g.order != (byte)Ord.Attack || g.target != t) OrderAttack(guardSq, t); }
            else if (g.order != (byte)Ord.Attack || distance(g.centroid, lp) > 30f)
            {
                float2 post = lp - LordFwd * 7f;
                if (distance(g.dest, post) > 4f || g.order != (byte)Ord.Move) OrderMove(guardSq, post, LordFwd, 6, false);
            }
        }
        FollowThink(lp);   // gate 5: a formation round the lord, not a line behind him
        // the garrison holds its post: it goes for whoever gets inside near it, then comes back
        for (int s = 0; s < S; s++)
        {
            var q = sq[s];
            if (q.team != 1 || q.alive == 0 || q.wall != 0 || q.horn != 0 || (s == guardSq && !guardHold) || s == lordSq || follow[s] || q.order == (byte)Ord.Rout) continue;
            float2 hp0 = home[s];
            if (YardBow(s))
            {   // gate 3: the yard's bowmen shoot the harpies as they come over the wall; once the last has fallen they go up to the wall walk
                if (!realmPrep && !HarpiesAlive()) { OrderMove(s, float2(YardUpX, W.WallZ), float2(0, -1), max(10, q.alive / 2), true); yardUp++; continue; }
                int h = NearestSquad(0, hp0, r => r.typ == (byte)Tp.Harpy && r.alive > 0 && r.order != (byte)Ord.Rout && r.centroid.y > W.WallZ - 25f, W.RangeOf(q.typ));
                if (h >= 0) { if (q.order != (byte)Ord.Attack || q.target != h) OrderAttack(s, h); continue; }
            }
            GuardThink(s, hp0);   // gate 5: it guards the ground round its post (inside or outside the walls) and comes back
        }
        TroopCount();
        // engine crews do not run: the ram's roof and the tower's walls are all the courage they need
        for (int s = 0; s < S; s++) { var q = sq[s]; if (q.team == 0 && q.cls == (byte)Cls.Crew && q.alive > 0 && waveDoneT[lwave[s]] < 0) { q.morale = 100f; if (q.order == (byte)Ord.Rout) { q.order = (byte)Ord.Idle; q.anchor = q.dest = q.centroid; } sq[s] = q; } }
        Tower(.5f); Tunnel(.5f); Severity(); LordWaves();
    }

    // gate 3: a bow squad the player posted in the yard (for the harpies)
    const float YardUpX = 46f;   // where it climbs to when the harpies are down: the wall walk east of the gate
    public int yardUp;
    bool YardBow(int s)
    {
        if (!Fantasy || !W.Shoots(sq[s].typ)) return false;
        int g = GarrisonIndex(s); return g >= 0 && camp.squads != null && g < camp.squads.Length && camp.squads[g].yard;
    }

    void LordLost()
    {
        outcome = 2;
        if (!LordDown) return;   // the keep fell
        for (int s = 0; s < S; s++) { var q = sq[s]; if (q.team == 1 && q.alive > 0) { q.morale = 0; q.order = (byte)Ord.Rout; sq[s] = q; } }   // the banner is down: the castle breaks
    }

    // The gate's foot: they mass before the gate and fight whoever comes out; through it once it falls.
    void LordGateFoot(int s, Squad q)
    {
        if (time < waveT[s]) return;
        if (q.centroid.y > W.WallZ + 3f && q.cy < 5f)
        {
            int h = NearestSquad(1, q.centroid, r => r.cy < 5f && r.order != (byte)Ord.Rout && r.horn == 0, 45f);
            if (h >= 0) { if (q.order != (byte)Ord.Attack || q.target != h) OrderAttack(s, h); return; }
            if (q.order != (byte)Ord.Assault) OrderAssault(s, KeepGoal(W.GateX));
            return;
        }
        int t = NearestSquad(1, q.centroid, r => r.centroid.y < W.WallZ - 2f && r.cy < 5f, 40f);
        if (t >= 0) { if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t); return; }
        if (gateOpen) { if (q.order != (byte)Ord.Assault) OrderAssault(s, KeepGoal(W.GateX)); return; }
        float2 post = float2(W.GateX + ((s % 3) - 1) * 16f, W.WallZ - 24f - (s % 2) * 8f);
        if (q.order != (byte)Ord.Move || distance(q.dest, post) > 1f) { if (!(q.order == (byte)Ord.Idle && distance(q.centroid, post) < 6f)) OrderMove(s, post, float2(0, 1), 10, false); }
    }

    // The siege tower creeps toward the east wall while its crew pushes; at the wall its bridge drops: a ladder that
    // cannot be pushed off and takes men four times as fast.
    void Tower(float dt)
    {
        if (towerCrew < 0 || towerUp) return;
        var c = sq[towerCrew];
        if (time < waveT[towerCrew] || c.alive == 0 || c.order == (byte)Ord.Rout) return;
        float2 base0 = float2(TowerX, towerZ - 4f);
        int near = 0;
        for (int m = memStart[towerCrew]; m < memStart[towerCrew + 1]; m++) if (distance(u[mem[m]].pos.xz, base0) < 8f) near++;
        towerZ += dt * 1.15f * min(1f, near / 12f);
        if (distance(c.dest, base0) > 1f) OrderMove(towerCrew, base0, float2(0, 1), 6, false);
        if (towerZ >= W.WallZ - 5f)
        {
            towerUp = true; towerZ = W.WallZ - 5f;
            var l = lad[TowerLad]; l.x = TowerX; l.y = 1; lad[TowerLad] = l;
            int n = 0;   // half the east foot still outside goes for the bridge
            for (int s = 0; s < S; s++) { var q = sq[s]; if (q.team == 0 && q.alive > 0 && q.ladder >= 0 && q.ladder < 4 && LadderX[q.ladder] > 90f && q.centroid.y < W.WallZ - 6f && (n++ & 1) == 0) { q.ladder = TowerLad; sq[s] = q; } }
            OrderAssault(towerCrew, KeepGoal(TowerX));
        }
    }
    public float TowerProgress => towerUp ? 1f : saturate((towerZ - 30f) / (W.WallZ - 35f));

    // The tunnel: dug from 3:00, it opens 30 s later in the west courtyard and a squad comes up every 14 s until the
    // lord stands on the mouth with no enemy near (it is collapsed).
    void Tunnel(float dt)
    {
        if (tunnelDone || time < TunnelStart) return;
        if (!tunnelOpen)
        {
            tunnelProg = saturate((time - TunnelStart) / TunnelDig);
            if (tunnelProg >= 1f) { tunnelOpen = true; tunnelNextT = time; }
            return;
        }
        if (tunnelNext < tunnelSq.Length && time >= tunnelNextT) { SpawnTunnel(tunnelSq[tunnelNext++]); tunnelNextT = time + 14f; }
        int foes = 0;
        for (int i = 0; i < N; i++) { var b = u[i]; if (b.team == 0 && b.state == 0 && distancesq(b.pos.xz, TunnelMouth) < 144f) foes++; }
        tunnelClear = !LordDown && distance(LordPos, TunnelMouth) < 9f && foes == 0 ? tunnelClear + dt : 0;
        if (tunnelClear >= 3f) tunnelDone = true;
    }
    public float TunnelCollapse => tunnelClear / 3f;

    void SpawnTunnel(int s)
    {
        var q = sq[s]; int n = 0;
        for (int i = firstU[s]; i < firstU[s] + q.size; i++)
        {
            var a = u[i]; if (!(a.state == 2 && a.hp > 0)) continue;
            float2 p = TunnelMouth + float2(((n % 6) - 2.5f) * 1.4f, (n / 6) * 1.4f);
            a.state = 0; a.deadT = 0; a.pos = float3(p.x, W.Height(p.x, p.y), p.y); a.vel = 0; a.onWall = 0; a.yaw = 0;
            u[i] = a; n++;
        }
        q.alive = n; q.centroid = q.anchor = q.dest = TunnelMouth; q.order = (byte)Ord.Idle; q.morale = 80; q.ladder = -1; sq[s] = q;
        waveT[s] = 0; start[0] += n;
        OrderAssault(s, KeepGoal(TunnelMouth.x));   // up out of the ground and straight for the keep
    }

    // How near each threat is to breaking: what the edge markers and the bots read.
    void Severity()
    {
        eastOver = 0; gateInside = 0; westInside = 0; int climbE = 0;
        for (int i = 0; i < N; i++)
        {
            var b = u[i]; if (b.team != 0 || b.state == 2) continue;
            if (b.state == 1) { if (b.pos.x > 80f) climbE++; continue; }
            bool inside = b.pos.z > W.WallZ + 1.5f || b.onWall != 0;
            if (!inside) continue;
            if (b.pos.x > 70f) eastOver++;
            else if (b.pos.x > -50f) gateInside++;
            else westInside++;
        }
        float ram = 0;
        for (int e = 0; e < eng.Length; e++) if (eng[e].kind == 2 && CrewAt(e) >= 4 && distance(eng[e].pos, float2(W.GateX, W.WallZ - 3.5f)) < 6f) ram = .15f;
        sev[0] = gateOpen ? min(1f, .75f + gateInside / 120f) : saturate((1f - gateHp / gateMax) * .8f + ram);
        sev[1] = saturate(eastOver / 45f * .8f + climbE / 20f * .15f + TowerProgress * (towerUp ? .3f : .2f));
        sev[2] = time < TunnelStart ? 0 : !tunnelOpen ? tunnelProg * .5f : tunnelDone ? saturate(westInside / 45f) : saturate(.5f + westInside / 45f * .5f);
        if (breakT[0] < 0 && gateOpen) breakT[0] = time;
        maxInKeep = max(maxInKeep, inKeep);
        if (breakT[1] < 0 && (eastOver >= 12 || towerUp)) breakT[1] = time;
        if (breakT[2] < 0 && tunnelOpen) breakT[2] = time;
        int hot = 0; for (int k = 0; k < 3; k++) if (sev[k] >= .5f) hot++;
        if (time > 120f && hot >= 2) hot2T += .5f;
    }

    // ---------------- bots (tests and the recorded demo drive the stick through these) ----------------
    // 0: no input. 1: rides to the gate and stays there, charging what comes. 2: reads the threats and rides to the worst.
    int botT; float botEval, passUntil; float2 passTo; bool resting;
    public void LordBot(int mode)
    {
        if (lordU < 0 || LordDown || outcome != 0) { lordIn = 0; return; }
        if (mode == 0) { lordIn = 0; return; }
        float2 p = LordPos;
        if (mode == 1) botT = 0;
        else if (time >= botEval)
        {
            botEval = time + 1f;
            int best = 0; for (int k = 1; k < 3; k++) if (sev[k] > sev[best]) best = k;
            if (sev[best] > sev[botT] + .12f || sev[botT] < .1f) botT = best;
            if (CanHorn) { int hot = 0, other = -1; for (int k = 0; k < 3; k++) if (sev[k] >= .5f) { hot++; if (k != botT) other = k; } if (hot >= 2 && other >= 0) LordHorn(BotPost(other)); }
        }
        float2 goal = inKeep >= 8 && mode == 2 ? float2(W.KeepX, W.KeepZ - 18f) : BotPost(botT);   // men at the keep door come first
        bool goalIn = goal.y > W.WallZ;
        if (LordHpFrac < .3f) resting = true; else if (LordHpFrac > .7f) resting = false;
        if (resting) goal = float2(W.KeepX + 14f, W.KeepZ - 16f);   // out of the press to get his breath back
        else if (time < passUntil) goal = passTo;                  // riding through and out the other side
        else
        {
            int e = NearestSquad(0, goal, r => r.cy < 5f && r.alive >= 3 && (r.centroid.y > W.WallZ) == goalIn, 26f);
            if (e >= 0)
            {
                goal = sq[e].centroid;
                if (distance(p, goal) < 5f) { passTo = p + normalizesafe(goal - p, LordFwd) * 18f; passUntil = time + 2.4f; goal = passTo; }
            }
        }
        if (mode == 2 && !resting && LordHpFrac > .45f)
        {   // gate 2: a champion near where he is going is worth riding at
            for (int w = 0; w < 3; w++)
            {
                int c = champU[w]; if (c < 0 || champDownT[w] >= 0 || u[c].state != 0 || waveT[u[c].squad] > time) continue;
                float2 cp = u[c].pos.xz; if (distance(cp, goal) < 30f && (cp.y > W.WallZ) == (goal.y > W.WallZ)) { goal = cp; break; }
            }
        }
        if (mode == 2)
        {   // the two calls: the war cry when men near him break or he is in a press; the banner where the fight is hottest
            if (rallyCd <= 0) { for (int s = 0; s < S; s++) { var q = sq[s]; if (q.team == 1 && q.alive >= 5 && q.horn == 0 && q.order == (byte)Ord.Rout && distance(q.centroid, p) < RallyR) { LordRally(); break; } } }
            if (rallyCd <= 0 && Near(p, 10f) >= 25) LordRally();
            if (flagCd <= 0 && distance(p, BotPost(botT)) < 14f && sev[botT] > .4f) LordPlant();
        }
        if (Fantasy && mode == 2 && !resting && LordHpFrac > .5f && bomber != null)
        {   // gate 3: goblin bombers running at the wall: ride out and cut them down before they reach it
            int b = NearestSquad(0, p, r => r.alive >= 3 && r.typ == (byte)Tp.Goblin && r.centroid.y < W.WallZ - 3f && r.centroid.y > W.WallZ - 70f && r.order != (byte)Ord.Rout, 140f);
            if (b >= 0 && bomber[b] && time >= waveT[b]) goal = sq[b].centroid;
        }
        goalIn = goal.y > W.WallZ;
        bool lin = p.y > W.WallZ;
        if (lin != goalIn)
        {   // the wall is between: through the gate
            float2 near = float2(W.GateX, W.WallZ + (lin ? 7f : -7f)), far = float2(W.GateX, W.WallZ + (lin ? -7f : 7f));
            goal = abs(p.x - W.GateX) < 2.5f && abs(p.y - W.WallZ) < 8f ? far : near;
        }
        float2 d = goal - p; float dist = length(d);
        lordIn = dist > 2f ? d / dist * (dist > 6f ? 1f : .5f) : 0;
        lordSprint = dist > 45f;   // gate 5: far to go: he leaves the squads with him to catch up
        if (chargeCd <= 0 && Ahead(p, LordFwd, 10f, .7f) >= 5) lordChargeReq = true;
    }

    float2 BotPost(int t)
    {
        if (t == 0) return float2(W.GateX, W.WallZ + 11f);   // inside the gate: the gateway is where the flood is stopped
        if (t == 1) return float2(120f, W.WallZ + 9f);
        return TunnelMouth;
    }
}
