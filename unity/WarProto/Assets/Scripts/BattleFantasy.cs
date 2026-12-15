using System;
using System.Collections.Generic;
using Unity.Mathematics;
using static Unity.Mathematics.math;

// Gate 3: the enemy from beyond the hills. The lord's castle and men stay low-fantasy and real; what comes is not:
//  ORCS      fast, many, slow to break           -> a braced spear wall (x1.35), boiling oil
//  GOBLINS   tunnel under the west wall; bombers run at the wall foot and blow a hole -> the lord rides them down outside
//  TROLLS    2,500 HP, smash the gate or a wall column with their fists -> ballista bolts (first mark; a bolt staggers him 2.5 s), crossbows, the lord's duel
//  SKELETONS never rout; every one that falls gets up again once after 8 s unless it lies in burning oil (8 s) -> oil, horse, kill them fast
//  HARPIES   fly over the wall into the courtyard and go for the keep -> bowmen posted in the yard (the wall walk faces out)
//  BOSSES    wave 5 the troll chief (their champion: the duel), wave 10 the dragon (breathes fire on the wall every 9 s;
//            a timber palisade burns three times faster, stone towers shelter the men by them; only bolts and bows reach it)
// The preparation between waves is this sim too (realmPrep): only the garrison, the lord and raiding bands that walk to
// the works outside the walls and plunder them until they are driven off.
public partial class BattleSim
{
    const byte SpRaid = 7, SpTroll = 8, SpHarpy = 9, SpDragon = 10, SpBomb = 11;
    public bool realmPrep;                          // set before Build: this is the preparation, not a wave
    int[] raidTarget;                               // per squad: the work this band comes for (-1 none)
    public readonly bool[] plundered = new bool[Realm.Plots + Realm.MaxBldAll];   // gate 5: the plots, then the army's buildings
    public readonly float[] plunderT = new float[Realm.Plots + Realm.MaxBldAll];
    public int raidBands, raidBroken;
    // trolls, goblins, the dead
    public float trollGateDmg, trollWallDmg, bombDmg; public int bombs, risen, burnt;
    readonly HashSet<int> skelDone = new HashSet<int>();
    bool RisesAgain(int i) { var a = u[i]; return a.typ == (byte)Tp.Skeleton && a.state == 2 && a.deadT >= 0 && a.deadT < 8f && !skelDone.Contains(i); }
    // where the dead lay when they rose or burnt: 0 out in the field, 1 the wall foot (oil reaches), 2 on the wall walk, 3 inside
    public readonly int[] skelLay = new int[4];
    public float harpyClearT = -1f;   // when the last harpy of the wave fell (-1: none came, or some still fly)
    // the dragon
    public int dragonU = -1; public float dragonHp, dragonMax, dragonArriveT = 60f, breathT, landUntil; public int breaths, dragonBurnt;
    public bool dragonDown; public float2 breathAt; public float breathAtT = -99f; float dragonAng;
    public float DragonHpFrac => dragonMax > 0 ? dragonHp / dragonMax : 0;
    public bool DragonFlying => dragonU >= 0 && !dragonDown && time >= dragonArriveT;
    // per-type damage dealt to them (the counter table): [enemy type - Orc] = HP taken
    public readonly float[] fantasyHpLost = new float[7]; public readonly int[] fantasyDead = new int[7];

    static bool FantasyFoe(byte t) => t >= (byte)Tp.Orc && t <= (byte)Tp.Dragon;

    // the wave: the same three threats as the lord's nights (gate, east ladders and tower, west tunnel), the enemy changed
    void FantasyArmy(AddFn Add0, Action<int, byte, float> Mark)
    {
        int w = camp.battle;
        void Add(byte t, Cls c, int n, int size, int files, float x0, float x1, float z, float fz, bool wall = false, int wave = 0, bool horn = false)
            => Add0(t, c, n, t == 0 && W.Base((byte)c) <= 2 && (byte)c != (byte)Tp.Troll && (byte)c != (byte)Tp.Harpy ? max(10, (int)round(size * EnemyScale)) : size, files, x0, x1, z, fz, wall, wave, horn);
        Cls Orc = (Cls)Tp.Orc, Gob = (Cls)Tp.Goblin, Skel = (Cls)Tp.Skeleton;
        Cls Foot(int from) => w >= from ? Skel : Orc;   // the dead join from wave 3
        // GATE: the ram and orcs to pour through, orc bowmen behind
        Add(0, Cls.Crew, 1, 20, 4, W.GateX, W.GateX, 105, 1); Mark(1, 0, 4f);
        Add(0, Orc, 3, 40, 10, -6, 46, 90, 1); Mark(3, SpGate, 4f);
        Add(0, Cls.Archer, 2, 34, 17, -10, 50, 112, 1);
        Add(0, Foot(3), 2, 40, 10, 0, 40, 30, 1); Mark(2, SpGate, 110f);
        Add(0, Orc, 2, 40, 10, 0, 40, 0, 1); Mark(2, SpGate, 215f);
        // EAST: ladders, the siege tower, orcs and the dead to climb
        Add(0, Cls.Ladder, 4, 20, 10, 100, 148, 72, 1);
        Add(0, Cls.Crew, 1, 24, 6, TowerX, TowerX, 26, 1); Mark(1, SpTower, 30f);
        Add(0, Orc, 3, 40, 10, 100, 148, 60, 1); Mark(3, SpEast, 18f);
        Add(0, Cls.Archer, 2, 34, 17, 100, 150, 112, 1);
        Add(0, Foot(4), 2, 40, 10, 105, 145, 20, 1); Mark(2, SpEast, 125f);
        Add(0, Foot(3), 2, 40, 10, 105, 145, -10, 1); Mark(2, SpEast, 200f);
        // WEST: goblin sappers tunnel from 3:00
        Add(0, Gob, 4, 30, 10, -110, -90, 40, 1); Mark(4, SpTunnel, 1e9f);
        // goblin bombers at the west curtain (from wave 2), trolls at the gate and the east wall (from wave 2), harpies (from wave 4)
        if (w >= 2) { Add(0, Gob, 1 + w / 4, 16, 8, -70, -30, 70, 1); Mark(1 + w / 4, SpBomb, 50f); }
        if (w >= 2) { int nt = w >= 8 ? 3 : w >= 5 ? 2 : 1; Add0(0, (Cls)Tp.Troll, nt, 1 + w / 4, 2, 10, 80, 80, 1); Mark(nt, SpTroll, 70f); }
        if (w >= 4) { int nh = w >= 9 ? 3 : w >= 7 ? 2 : 1; Add0(0, (Cls)Tp.Harpy, nh, 14 + 2 * w, 7, -60, 90, 40, 1); Mark(nh, SpHarpy, 95f); }
        if (w == 5) { Add0(0, (Cls)Tp.TrollChief, 1, 1, 1, W.GateX, W.GateX, 60, 1); Mark(1, SpTroll, 100f); }
        if (w >= 10) { Add0(0, (Cls)Tp.Dragon, 1, 1, 1, 0, 0, -80, 1); Mark(1, SpDragon, dragonArriveT); }
        LordGarrison(Add0, Mark);
    }

    // the preparation: the garrison and the lord, raiding bands for the works outside
    void PrepArmy(AddFn Add0, Action<int, byte, float> Mark)
    {
        var raids = Realm.Raids(camp);
        foreach (var r in raids)
        {
            var at = Realm.TargetPos(camp, r.target); float sx = at.x < 0 ? -200f : 200f;
            Add0(0, (Cls)r.typ, 1, r.size, 6, sx, sx, at.y - 40f, 1); Mark(1, SpRaid, r.t);
        }
        LordGarrison(Add0, Mark);
        raidBands = raids.Count;
        raidTarget = new int[raids.Count];
        for (int k = 0; k < raids.Count; k++) raidTarget[k] = raids[k].target;
    }

    int RaidOf(int s) { if (raidTarget == null || s >= raidTarget.Length || sq[s].team != 0) return -1; return raidTarget[s]; }

    // called from ThinkAttackers for their foot: true if handled here
    bool FantasyFoot(int s, Squad q)
    {
        if (realmPrep)
        {
            int k = RaidOf(s); if (k < 0) return false;
            if (time < waveT[s]) return true;
            float2 at = Realm.TargetPos(camp, k);
            int t = NearestSquad(1, q.centroid, r => r.cy < 5f && r.alive > 0 && r.order != (byte)Ord.Rout, 14f);   // they fight whoever comes at them
            if (t >= 0) { if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t); return true; }
            if (q.order != (byte)Ord.Move || distance(q.dest, at) > 1f) { if (distance(q.centroid, at) > 4f) OrderMove(s, at, normalizesafe(at - q.centroid, float2(0, 1)), q.files, false); }
            return true;
        }
        if (q.typ == (byte)Tp.Troll || q.typ == (byte)Tp.TrollChief)
        {
            if (time < waveT[s]) return true;
            int t = NearestSquad(1, q.centroid, r => r.cy < 5f && r.alive > 0, 9f);   // whoever gets in the way
            if (t >= 0) { if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t); return true; }
            float tx = q.typ == (byte)Tp.TrollChief || s % 2 == 0 ? W.GateX : 72f;     // the gate, or the curtain between it and the east tower
            int c = W.Col(tx); bool open = tx == W.GateX ? gateOpen : lvl[c] <= 1;
            float2 dest = open ? KeepGoal(tx) : float2(tx, W.WallZ - 2.6f);
            if (open) { if (q.order != (byte)Ord.Assault || distance(q.dest, dest) > 1f) OrderAssault(s, dest); }
            else if (q.order != (byte)Ord.Move || distance(q.dest, dest) > 1f) OrderMove(s, dest, float2(0, 1), q.files, false);
            return true;
        }
        if (q.typ == (byte)Tp.Harpy)
        {
            if (time < waveT[s]) return true;
            int t = NearestSquad(1, q.centroid, r => r.cy < 5f && r.alive > 0 && r.order != (byte)Ord.Rout && r.centroid.y > W.WallZ + 3f && !(Shoots(r) && distance(r.centroid, YardBowPost) < 14f), 45f);   // gate 4a: the yard's bowmen shoot from under the keep's eaves, out of a harpy's dive
            if (t >= 0 && q.centroid.y > W.WallZ - 10f) { if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t); }
            else { var dest = float2(W.KeepX + (s % 3 - 1) * 8f, W.KeepZ - 14f); if (q.order != (byte)Ord.Assault || distance(q.dest, dest) > 1f) OrderAssault(s, dest); }
            return true;
        }
        if (q.typ == (byte)Tp.Goblin && bomber != null && bomber[s])
        {
            if (time < waveT[s]) return true;
            var dest = float2(clamp(q.anchor.x, -70f, -30f), W.WallZ - 1.8f);
            if (q.order != (byte)Ord.Move || distance(q.dest, dest) > 1f) OrderMove(s, dest, float2(0, 1), q.files, false);
            return true;
        }
        return false;
    }

    static readonly float2 YardBowPost = float2(W.KeepX + 10f, W.KeepZ - 20f);   // where LordGarrison posts the yard's bowmen
    static bool Shoots(Squad r) => W.Shoots(r.typ);
    bool[] bomber;
    void FantasySquad(int s, byte sp, ref Squad q)
    {
        if (bomber == null) bomber = new bool[sq.Length];
        bomber[s] = sp == SpBomb;
        if (sp == SpRaid || sp == SpTroll || sp == SpHarpy || sp == SpBomb || sp == SpDragon) q.ladder = -1;
    }

    void FantasyInit()
    {
        for (int i = 0; i < N; i++) if (u[i].typ == (byte)Tp.Dragon) { dragonU = i; var a = u[i]; a.state = 2; a.deadT = -1f; dragonMax = dragonHp = W.S(a.typ).hp; u[i] = a; }
        dragonAng = 3.6f; breathT = dragonArriveT + 6f;
        for (int k = 0; k < plundered.Length; k++) { plundered[k] = false; plunderT[k] = 0; }
    }

    // every step, after the jobs (main thread)
    void FantasyStep(float dt)
    {
        if (realmPrep) { PrepStep(dt); return; }
        // trolls at the gate or the wall foot beat it down
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.team != 0 || a.state != 0) continue;
            byte t = a.typ;
            if (W.Big(t) && a.pos.z > W.WallZ - 5f && a.pos.z < W.WallZ && !TrollReels(i))
            {
                float dps = t == (byte)Tp.TrollChief ? 150f : 85f;
                if (abs(a.pos.x - W.GateX) < W.GateHW + 1.5f) { if (!gateOpen) { gateHp -= dps * dt; trollGateDmg += dps * dt; if (gateHp <= 0) OpenGate(); } }
                else { int c = W.Col(a.pos.x); if (lvl[c] > 1) { HitCol(c, dps * dt); trollWallDmg += dps * dt; if (lvl[c] <= 1) UpdatePasses(); } }
            }
            // goblin bombers who reach the wall foot blow themselves up against it
            if (t == (byte)Tp.Goblin && bomber != null && bomber[a.squad] && a.pos.z > W.WallZ - 3.2f && a.pos.z < W.WallZ)
            {
                int c = W.Col(a.pos.x); if (lvl[c] > 1) { HitCol(c, 260f); bombDmg += 260f; if (lvl[c] <= 1) UpdatePasses(); }
                bombs++; a.hp = 0; a.state = 2; a.deadT = 0; u[i] = a; loss[a.squad] = loss[a.squad] + 1;
                for (int j = 0; j < N; j++) { var b = u[j]; if (b.team == 1 && b.state != 2 && distancesq(b.pos.xz, a.pos.xz) < 16f) Kill(j, 45f); }
            }
        }
        // the dead get up again (once), unless they lie in burning oil before they rise (or the dragon's fire caught them)
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.typ != (byte)Tp.Skeleton || a.state != 2 || a.deadT < 0 || skelDone.Contains(i)) continue;
            if (a.deadT < 8f)
            {
                bool fire = false; foreach (var p in pours) if (time - p.t < OilBurn && InFire(p, a.pos)) { fire = true; break; }
                if (a.deadT < .6f && DragonFlying && time - breathAtT < 2f && distancesq(breathAt, a.pos.xz) < 100f) fire = true;
                if (fire) { skelDone.Add(i); burnt++; skelLay[LayZone(a)]++; }
                continue;
            }
            if (sq[a.squad].order != (byte)Ord.Rout && (lwave == null || waveDoneT[lwave[a.squad]] < 0))
            {
                skelDone.Add(i); risen++; skelLay[LayZone(a)]++;
                a.state = 0; a.hp = W.S(a.typ).hp * .6f; a.deadT = 0; u[i] = a; kills[0] = max(0, kills[0] - 1);
            }
        }
        // the harpies: when the last of them fell
        if (harpyClearT < 0)
        {
            bool came = false, flying = false;
            for (int s = 0; s < S; s++) { var q = sq[s]; if (q.team != 0 || q.typ != (byte)Tp.Harpy) continue; came = true; if (q.alive > 0 && q.order != (byte)Ord.Rout) flying = true; }
            if (came && !flying) harpyClearT = time;
        }
        DragonStep(dt);
    }

    static int LayZone(Unit a) => a.onWall != 0 ? 2 : a.pos.z > W.WallZ ? 3 : a.pos.z > W.WallZ - 8f ? 1 : 0;
    public bool HarpiesAlive() { for (int s = 0; s < S; s++) { var q = sq[s]; if (q.team == 0 && q.typ == (byte)Tp.Harpy && q.alive > 0 && q.order != (byte)Ord.Rout) return true; } return false; }

    void PrepStep(float dt)
    {
        for (int k = 0; k < plundered.Length; k++) plundered[k] = false;
        if (raidTarget == null) return;
        for (int s = 0; s < raidTarget.Length && s < S; s++)
        {
            var q = sq[s]; if (q.alive == 0 || q.order == (byte)Ord.Rout || time < waveT[s]) continue;
            int k = raidTarget[s]; if (!Realm.TargetUp(camp, k)) continue;
            if (distance(q.centroid, Realm.TargetPos(camp, k)) < 12f) { plundered[k] = true; plunderT[k] += dt; }
        }
    }

    // ---- the dragon: flown here, not by the jobs ----
    static readonly float2 DragonC = float2(30f, 170f);
    void DragonStep(float dt)
    {
        if (dragonU < 0 || dragonDown) return;
        var d = u[dragonU];
        if (time < dragonArriveT) return;
        if (d.state == 2 && d.deadT < 0) { d.state = 0; d.hp = dragonHp; }   // it comes over the hills
        // what reaches it: bowmen of the castle within 70 m (bolts and crossbows best), the ballistae, men under it when it lands
        bool landed = time < landUntil;
        float dps = 0;
        float2 dp = d.pos.xz;
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.team != 1 || a.state == 2) continue;
            if (a.cls == (byte)Cls.Archer && distancesq(a.pos.xz, dp) < 70f * 70f)
                dps += a.typ == (byte)Tp.Crossbow ? .34f : a.typ == (byte)Tp.Longbow ? .22f : a.typ == (byte)Tp.Archer ? .12f : a.typ == (byte)Tp.Hunter ? .07f : 0f;
        }
        for (int s = 0; s < S; s++) { var q = sq[s]; if (q.team == 1 && q.typ == (byte)Tp.Ballista && q.alive >= 4 && distance(q.centroid, dp) < BoltRange * 1.2f) dps += 42f; }
        if (d.state == 2 && d.deadT >= 0) { if (landed) dragonHp = 0; else { d.state = 0; d.deadT = -1f; } }   // the men around it finished it (in the air only the bows above count)
        float hp0 = dragonHp;
        dragonHp -= dps * dt * (landed ? 1.4f : 1f);
        if (landed && d.hp < hp0 && d.state == 0) dragonHp = min(dragonHp, d.hp);   // blows landed by the men around it when it is down
        fantasyHpLost[(int)Tp.Dragon - (int)Tp.Orc] += max(0, hp0 - dragonHp);
        if (dragonHp <= 0)
        {
            dragonDown = true; d.hp = 0; d.state = 2; d.deadT = 0; d.pos.y = W.Height(d.pos.x, d.pos.z); u[dragonU] = d; kills[0]++; fantasyDead[(int)Tp.Dragon - (int)Tp.Orc]++;
            return;
        }
        if (landed)
        {   // down in the yard: it tears at whoever is near
            d.pos.y = W.Height(d.pos.x, d.pos.z); d.hp = dragonHp;
            if ((int)(time * 2f) != (int)((time - dt) * 2f))
                for (int i = 0; i < N; i++) { var b = u[i]; if (b.team == 1 && b.state != 2 && distancesq(b.pos.xz, dp) < 49f) Kill(i, 55f); }
        }
        else
        {   // circling over the castle
            dragonAng += dt * .16f;
            float2 p = DragonC + float2(cos(dragonAng), sin(dragonAng) * .55f) * 95f;
            float2 v = normalizesafe(p - dp, float2(1, 0));
            d.pos = float3(p.x, 26f, p.y); d.yaw = atan2(v.x, v.y); d.hp = dragonHp;
        }
        u[dragonU] = d;
        if (time >= breathT && !landed)
        {
            breathT = time + 9f; breaths++;
            // fire on the stretch of wall with the most of our men on it (the gate tower first when it is the same)
            int bestC = -1, bestN = 0;
            for (int c = 0; c < W.Cols; c++)
            {
                float x = W.ColX(c); int n = 0;
                for (int i = 0; i < N; i++) { var b = u[i]; if (b.team == 1 && b.state != 2 && b.onWall != 0 && abs(b.pos.x - x) < 8f) n++; }
                if (n > bestN) { bestN = n; bestC = c; }
            }
            float2 at = bestC >= 0 ? float2(W.ColX(bestC), W.WallZ) : float2(W.GateX, W.WallZ + 8f);
            breathAt = at; breathAtT = time;
            bool timber = Palisade;
            for (int i = 0; i < N; i++)
            {
                var b = u[i]; if (b.team != 1 || b.state == 2 || distancesq(b.pos.xz, at) > 10f * 10f) continue;
                float m = timber ? 1.5f : 1f;
                if (camp != null) for (int k = 0; k < Campaign.TowersOf(camp).Length; k++) if (camp.tower[k] && abs(Campaign.TowersOf(camp)[k] - b.pos.x) < 14f) m *= .4f;   // the stone tower shelters them
                Kill(i, 80f * m);
            }
            for (int c = 0; c < W.Cols; c++) if (abs(W.ColX(c) - at.x) < 7f) { float dm = timber ? 1200f : 500f; if (lvl[c] > 1) { HitCol(c, dm); dragonBurnt++; if (lvl[c] <= 1) UpdatePasses(); } }
            if (breaths % 3 == 0) { landUntil = time + 10f; d.pos = float3(at.x, W.Height(at.x, at.y + 14f), at.y + 14f); u[dragonU] = d; }   // every third pass it comes down in the yard
        }
    }

    // after each step: what the fantasy foe has lost, per type (the counter table)
    void FantasyCount()
    {
        if (fantasyHp == null) { fantasyHp = new float[N]; for (int i = 0; i < N; i++) fantasyHp[i] = u[i].hp; return; }
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (!FantasyFoe(a.typ) || a.typ == (byte)Tp.Dragon || a.team != 0) { fantasyHp[i] = a.hp; continue; }
            float was = fantasyHp[i], now = a.state == 2 ? 0 : a.hp;
            if (now < was) { fantasyHpLost[a.typ - (int)Tp.Orc] += was - now; if (now <= 0) fantasyDead[a.typ - (int)Tp.Orc]++; }
            fantasyHp[i] = a.state == 2 ? 0 : a.hp;
        }
    }
    float[] fantasyHp;

    // ---- the preparation bot: the lord rides at the nearest raiding band at a work, the knights with him ----
    // RIDE OUT: the lord and his knights come out of the castle, 45 m short of the work being plundered (else at the gate)
    public void RideOut()
    {
        if (!realmPrep || lordU < 0 || LordDown) return;
        float2 at = float2(W.GateX, W.WallZ - 12f), lp = u[lordU].pos.xz;
        int pk = -1; for (int k = 0; k < Realm.Targets(camp); k++) if (plundered[k] && (pk < 0 || distance(Realm.TargetPos(camp, k), at) < distance(Realm.TargetPos(camp, pk), at))) pk = k;
        if (pk >= 0) at = Realm.TargetPos(camp, pk) + normalizesafe(at - Realm.TargetPos(camp, pk)) * 45f;   // they sally by the postern nearest the trouble
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.state == 2 || (i != lordU && (guardSq < 0 || a.squad != guardSq))) continue;
            float2 p = i == lordU ? at : at + clamp(a.pos.xz - lp, -9f, 9f) + float2(0, -3f);
            a.pos = float3(p.x, W.Height(p.x, p.y), p.y); u[i] = a;
        }
    }

    public void PrepBot(int policy)
    {
        if (lordU < 0 || LordDown) { lordIn = 0; return; }
        if (!Realm.Intercepts(policy)) { lordIn = 0; return; }
        float2 p = LordPos, goal = float2(W.GateX, W.WallZ + 12f);
        int best = -1; float bd = 1e9f;
        if (raidTarget != null)
            for (int s = 0; s < raidTarget.Length && s < S; s++)
            {
                var q = sq[s]; if (q.alive < 3 || q.order == (byte)Ord.Rout || time < waveT[s]) continue;
                float dd = distance(q.centroid, p); if (dd < bd) { bd = dd; best = s; }
            }
        if (LordHpFrac < .3f) best = -1;
        if (best >= 0)
        {
            goal = sq[best].centroid;
            if (distance(p, goal) < 5f) { passTo = p + normalizesafe(goal - p, LordFwd) * 18f; passUntil = time + 2.4f; }
            if (time < passUntil) goal = passTo;
        }
        bool goalIn = goal.y > W.WallZ, lin = p.y > W.WallZ;
        if (lin != goalIn)
        {
            float2 near = float2(W.GateX, W.WallZ + (lin ? 7f : -7f)), far = float2(W.GateX, W.WallZ + (lin ? -7f : 7f));
            goal = abs(p.x - W.GateX) < 2.5f && abs(p.y - W.WallZ) < 8f ? far : near;
        }
        float2 dv = goal - p; float dist = length(dv);
        lordIn = dist > 2f ? dv / dist * (dist > 6f || best >= 0 ? 1f : .5f) : 0;   // gate 5b: at a band he keeps the stick full: the quick horse would slow to a walk and no longer ride them down
        lordSprint = dist > 45f;
        if (chargeCd <= 0 && Ahead(p, LordFwd, 10f, .7f) >= 4) lordChargeReq = true;
    }
}
