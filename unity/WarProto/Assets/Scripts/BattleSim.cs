using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;
using Random = Unity.Mathematics.Random;

// Pure simulation (no UnityEngine objects) so it runs in play mode and in batchmode tests alike.
public partial class BattleSim : IDisposable
{
    public NativeArray<Unit> u, u2;
    public NativeArray<Squad> sq;
    public NativeArray<Arrow> ar;
    public NativeArray<float2> lad;
    NativeArray<int> cs, ci, cc, hitT, arHit, loss, flank, cursor; public NativeArray<int> kills; NativeArray<float> ladBusy;
    NativeArray<float> hitD, arDmg;
    NativeArray<byte> hitF;
    NativeArray<float4> fire;
    NativeArray<int> mem, memStart;    // unit indices grouped by squad (archers aim at a real soldier)
    public int N, S;
    uint seed = 12345;
    float[] waveT, ladPush, ladRaise, ladDownT;
    int[] ladSquad, ladRaiser, ladHits;
    bool[] resup;
    public int falls, pushes;          // climbers killed by toppled ladders, ladders toppled
    public const int A = 4096;
    public float time;
    uint frame;
    public bool autoDefend;            // defender autopilot (tests / demo only; the player commands defenders)
    public int outcome;                // 0 running, 1 defenders win, 2 attackers win
    public int inKeep, defAtKeep; public float keepT;   // the keep falls after 10 s held by 25+ attackers outnumbering its defenders 2:1
    public readonly int[] alive = new int[2], fighting = new int[2], start = new int[2];
    public readonly int[] cmdr = { -1, -1 };
    public int stormStart;             // attacking foot that can take the castle (infantry, ladder and engine crews)
    static bool Storm(byte c) => c == (byte)Cls.Spear || c == (byte)Cls.Sword || c == (byte)Cls.Ladder || c == (byte)Cls.Crew;
    bool[] cmdrDead = new bool[2];
    float thinkT;
    public static readonly float[] LadderX = { -140, -104, -56, -24, 8, 64, 104, 140 };
    static readonly float[] BaseLadderX = { -140, -104, -56, -24, 8, 64, 104, 140 };

    struct Def { public byte team, cls, sp, typ; public int size, files, wave, ladder; public float2 pos, fwd; public bool wall, horn, tower; public float t0; }   // sp: lord-mode role (Lord.cs)
    public bool Fantasy => camp != null && camp.mode == 2;   // gate 3: the realm (fantasy waves)
    public CampaignState camp;   // null: a single battle; otherwise the campaign's castle and garrison
    int[] garIdx;
    public int GarrisonIndex(int s) => garIdx == null ? -1 : garIdx[s];

    public void Build(float scale = 1f, uint seed = 12345, CampaignState camp = null)
    {
        this.seed = max(1u, seed); this.camp = camp;
        if (camp != null && camp.mode >= 1) ApplyPerks(camp.perks);
        var d = new List<Def>();
        void Add(byte t, Cls c, int n, int size, int files, float x0, float x1, float z, float fz, bool wall = false, int wave = 0, bool horn = false)
        {
            for (int k = 0; k < n; k++)
            {
                float x = n == 1 ? (x0 + x1) * .5f : lerp(x0, x1, k / (float)(n - 1));
                d.Add(new Def { team = t, cls = W.Base((byte)c), typ = (byte)c, size = size, files = files, pos = float2(x, z), fwd = float2(0, fz), wall = wall, wave = wave, ladder = -1, horn = horn });
            }
        }
        int R(int n) => max(1, (int)round(n * scale));
        void Mark(int n, byte sp, float t0) { for (int k = d.Count - n; k < d.Count; k++) { var x = d[k]; x.sp = sp; x.t0 = t0; d[k] = x; } }
        Array.Copy(lordMode ? LordLadderX : BaseLadderX, LadderX, LadderX.Length);
        if (lordMode) LordArmy(Add, Mark);
        else {
        // Attackers (team 0) face north.
        Add(0, Cls.Archer, R(10), 40, 20, -150, 150, 45, 1);
        Add(0, Cls.Ladder, 8, 20, 10, -105, 105, 30, 1);
        Add(0, Cls.Sword, R(7), 50, 10, -120, 120, 15, 1, false, 0);
        Add(0, Cls.Spear, R(5), 50, 10, -90, 90, 0, 1, false, 0);
        Add(0, Cls.Sword, R(7), 50, 10, -120, 120, -20, 1, false, 1);
        Add(0, Cls.Spear, R(5), 50, 10, -90, 90, -35, 1, false, 1);
        Add(0, Cls.Cavalry, R(3), 40, 10, -200, -170, 0, 1);
        Add(0, Cls.Cavalry, R(3), 40, 10, 170, 200, 0, 1);
        foreach (var x in new[] { -124f, -36f, 124f }) Add(0, Cls.Crew, 1, 12, 4, x, x, 36.5f, 1);   // catapult crews, just behind the archer line
        Add(0, Cls.Crew, 1, 20, 4, W.GateX, W.GateX, 22, 1);                                   // battering ram crew (first wave)
        Add(0, Cls.Sword, 1, 40, 10, 0, 0, -65, 1);
        Add(0, Cls.Commander, 1, 1, 1, 0, 0, -58, 1);
        // Defenders (team 1) face south.
        foreach (var x in new[] { -120f, -40f, 33f, 120f }) Add(1, Cls.Archer, 1, 40, 20, x, x, W.WallZ - .9f, -1, true);
        Add(1, Cls.Spear, 4, 40, 10, -50, 50, 192, -1);
        Add(1, Cls.Sword, 3, 40, 10, -35, 35, 199, -1);
        Add(1, Cls.Archer, 2, 40, 10, -65, 65, 201, -1);
        Add(1, Cls.Cavalry, 2, 30, 10, -55, 55, 208, -1);
        Add(1, Cls.Sword, 1, 30, 10, 0, 0, 206, -1);
        Add(1, Cls.Commander, 1, 1, 1, 6, 6, 203, -1);
        // relief horse, off the map until the horn is blown (two calls)
        Add(1, Cls.Cavalry, HornSquads, HornSize, 9, 30, 60, 236, -1, false, 0, true);
        }
        // campaign towers: each holds 20 archers of its own (always full: the tower's garrison)
        if (camp != null)
            for (int k = 0; k < Campaign.TowersOf(camp).Length; k++)
                if (camp.tower[k]) { float tx = Campaign.TowersOf(camp)[k]; Add(1, Cls.Archer, 1, camp.mode >= 1 ? 25 : 20, 10, tx, tx, W.WallZ - .9f, -1, true); var t = d[d.Count - 1]; t.tower = true; d[d.Count - 1] = t; }
        // gate 4a: in a preparation, each watchtower by a work holds 12 bowmen of its own (not of the garrison)
        if (camp != null && camp.mode == 2 && realmPrep && camp.watch != null)
            for (int p = 0; p < Realm.Plots && p < camp.watch.Length; p++)
                if (camp.watch[p] && camp.prod[p] > 0) { var at = Realm.PlotPos[p] + float2(9f, 9f); Add(1, Cls.Archer, 1, Realm.WatchMen, 6, at.x, at.x, at.y, -1); var t = d[d.Count - 1]; t.tower = true; d[d.Count - 1] = t; }
        // the garrison that carries over between battles: castle squads bar the commander, the relief horse, tower archers
        garIdx = new int[d.Count]; int gn = 0;
        for (int s = 0; s < d.Count; s++) { var x = d[s]; garIdx[s] = x.team == 1 && !x.horn && !x.tower && x.cls != (byte)Cls.Commander ? gn++ : -1; }
        if (camp != null && (camp.squads == null || camp.squads.Length != gn))
        {
            camp.squads = new CampaignSquad[gn];
            for (int s = 0; s < d.Count; s++) if (garIdx[s] >= 0) camp.squads[garIdx[s]] = new CampaignSquad { cls = d[s].cls, typ = d[s].typ, size = d[s].size, men = d[s].size };
        }

        S = d.Count; N = 0; foreach (var x in d) N += x.size;
        u = new NativeArray<Unit>(N, Allocator.Persistent); u2 = new NativeArray<Unit>(N, Allocator.Persistent);
        sq = new NativeArray<Squad>(S, Allocator.Persistent);
        ar = new NativeArray<Arrow>(A, Allocator.Persistent);
        lad = new NativeArray<float2>(LadderX.Length, Allocator.Persistent);
        for (int k = 0; k < lad.Length; k++) lad[k] = float2(LadderX[k], 0);
        cs = new NativeArray<int>(W.GridN * W.GridN + 1, Allocator.Persistent); cc = new NativeArray<int>(W.GridN * W.GridN, Allocator.Persistent);
        ci = new NativeArray<int>(N, Allocator.Persistent);
        hitT = new NativeArray<int>(N, Allocator.Persistent); hitD = new NativeArray<float>(N, Allocator.Persistent);
        hitF = new NativeArray<byte>(N, Allocator.Persistent); fire = new NativeArray<float4>(N, Allocator.Persistent);
        arHit = new NativeArray<int>(A, Allocator.Persistent); arDmg = new NativeArray<float>(A, Allocator.Persistent);
        loss = new NativeArray<int>(S, Allocator.Persistent); flank = new NativeArray<int>(S, Allocator.Persistent);
        cursor = new NativeArray<int>(1, Allocator.Persistent); kills = new NativeArray<int>(8, Allocator.Persistent); ladBusy = new NativeArray<float>(LadderX.Length, Allocator.Persistent);
        mem = new NativeArray<int>(N, Allocator.Persistent); memStart = new NativeArray<int>(S + 1, Allocator.Persistent);
        int L = LadderX.Length;
        waveT = new float[S]; resup = new bool[S]; firstU = new int[S]; isHorn = new bool[S]; hornIn = new int[S]; hornPh = new byte[S]; hornClock = new float[S]; var hl = new List<int>(); ladPush = new float[L]; ladRaise = new float[L]; ladDownT = new float[L];
        ladSquad = new int[L]; ladRaiser = new int[L]; ladHits = new int[L];
        for (int k = 0; k < L; k++) { ladSquad[k] = -1; ladRaiser[k] = -1; }

        var rng = new Random(this.seed);
        int ui = 0, ladderK = 0, infK = 0;
        for (int s = 0; s < S; s++)
        {
            var x = d[s]; var st = W.S(x.typ);
            var q = new Squad
            {
                anchor = x.pos, fwd = x.fwd, dest = x.pos, destFwd = x.fwd, centroid = x.pos, team = x.team, cls = x.cls, typ = x.typ,
                files = x.files, size = x.size, alive = x.size, morale = 75, speed = st.speed * .9f, spacing = x.wall ? 1.3f : st.spacing,
                target = -1, wall = (byte)(x.wall ? 1 : 0), wave = x.wave, engageR = 4, ladder = -1
            };
            if (x.cls == (byte)Cls.Crew) q.engine = (byte)(x.sp == SpTower ? 0 : x.size >= 16 ? 2 : 1);
            firstU[s] = ui; isHorn[s] = x.horn; if (x.horn) { hl.Add(s); q.horn = 1; }
            if (x.cls == (byte)Cls.Ladder) { q.ladder = ladderK++ % LadderX.Length; ladSquad[q.ladder] = s; }
            else if (x.team == 0 && (x.cls == (byte)Cls.Sword || x.cls == (byte)Cls.Spear)) q.ladder = infK++ % LadderX.Length;
            if (lordMode) LordSquad(s, x.sp, ref q);
            waveT[s] = lordMode ? x.t0 : 12f + x.wave * 35f + rng.NextFloat(0f, 10f);
            float ammo = x.cls == (byte)Cls.Archer ? (x.team == 0 ? W.Quiver : 1e6f) : 0f; // the castle has stockpiles
            q.ammo = ammo;
            sq[s] = q;
            float2 right = float2(x.fwd.y, -x.fwd.x);
            int gk = garIdx[s], men = camp != null && gk >= 0 ? camp.squads[gk].men : x.size;
            float hpMul = camp != null && gk >= 0 ? Campaign.Army.HpMult(x.typ, Campaign.ClassLvl(camp, x.typ), camp.squads[gk].vet) : 1f;
            for (int k = 0; k < x.size; k++, ui++)
            {
                int rank = k / x.files, file = k % x.files;
                float2 p = x.pos + right * ((file - (x.files - 1) * .5f) * q.spacing) - x.fwd * rank * q.spacing * 1.1f + (x.wall ? 0 : rng.NextFloat2(-.3f, .3f));
                if (x.wall) p.y = clamp(p.y, W.WallZ - 1f, W.WallZ + 1f);
                u[ui] = new Unit
                {
                    pos = float3(p.x, x.wall ? W.WallTop : W.Height(p.x, p.y), p.y), yaw = atan2(x.fwd.x, x.fwd.y), hp = st.hp * hpMul,
                    cd = rng.NextFloat(0, 3), phase = rng.NextFloat(0, 6), squad = s, slot = k, team = x.team, cls = x.cls, typ = x.typ, onWall = (byte)(x.wall ? 1 : 0), ammo = ammo
                };
                if (x.horn) { var h = u[ui]; h.hp = st.hp * HornHp; u[ui] = h; }   // relief knights: heavier horse
                if (x.sp == SpLord) { var l = u[ui]; l.cls = l.typ = (byte)Cls.Cavalry; l.hp = LordHp * pHp; u[ui] = l; lordU = ui; }   // the lord rides
                if (x.horn || k >= men || x.sp == SpTunnel) { var r = u[ui]; r.state = 2; r.deadT = -1f; u[ui] = r; continue; }   // in reserve (horn) or a gap in the ranks (campaign losses): absent from the field
                if (x.cls == (byte)Cls.Commander) cmdr[x.team] = ui;
                if (x.team == 0 && Storm(x.cls)) stormStart++;
                start[x.team]++;
            }
        }
        hornSq = hl.ToArray();
        if (lordMode) LordInit();
        u2.CopyFrom(u);
        BuildSiege();
        SquadUpdate(0);
    }

    public void Dispose()
    {
        if (!u.IsCreated) return;
        u.Dispose(); u2.Dispose(); sq.Dispose(); ar.Dispose(); lad.Dispose(); cs.Dispose(); cc.Dispose(); ci.Dispose();
        hitT.Dispose(); hitD.Dispose(); hitF.Dispose(); fire.Dispose(); arHit.Dispose(); arDmg.Dispose(); loss.Dispose(); flank.Dispose(); cursor.Dispose(); kills.Dispose(); ladBusy.Dispose(); mem.Dispose(); memStart.Dispose(); DisposeSiege();
    }

    public void Step(float dt)
    {
        dt = min(dt, .05f);
        if (dt <= 0) return;
        time += dt; frame++;
        thinkT -= dt;
        if (thinkT <= 0) { thinkT = .5f; ThinkAttackers(); BraceThink(); if (lordMode) { LordThink(); if (camp != null && camp.mode >= 1) WallFire(); /* gate 2b: the campaign wall shooters pick their marks */ } else if (autoDefend) ThinkDefenders(); else if (hornOnly) BotHorn(); /* test: the horn is the only order given */ HornThink(); }
        GapAdmit();
        var g = new GridJob { u = u, cs = cs, cc = cc, ci = ci }.Schedule();
        uint fs = frame + seed * 104729u;
        var uj = new UnitJob { u = u, o = u2, sq = sq, cs = cs, ci = ci, lad = lad, lvl = lvl, pass = pass, gateOpen = gateOpen, adm = adm, hold = autoDefend, mem = mem, memStart = memStart, hitT = hitT, hitD = hitD, hitF = hitF, fire = fire, dt = dt, t = time, outer = OuterWall, palisade = Palisade, seed = fs * 2654435761u + 1 }.Schedule(N, 32, g);
        var aj = new ArrowJob { ar = ar, u = u, lvl = lvl, cs = cs, ci = ci, hit = arHit, dmg = arDmg, dt = dt, seed = fs * 40503u + 7 }.Schedule(A, 128, g);
        new ApplyJob { fastLad = towerUp ? TowerLad : -1, u = u2, ar = ar, hitT = hitT, hitD = hitD, hitF = hitF, arHit = arHit, arDmg = arDmg, fire = fire, loss = loss, flank = flank, cursor = cursor, kills = kills, lad = lad, ladBusy = ladBusy, time = time }
            .Schedule(JobHandle.CombineDependencies(uj, aj)).Complete();
        (u, u2) = (u2, u);
        if (lordMode) CountDealt();   // gate 5: who dealt the blows (the army's numbers)
        if (lordMode) LordStep(dt);
        if (lordMode && Fantasy) { FantasyStep(dt); FantasyCount(); }
        Siege(dt);
        SquadUpdate(dt);
        if (lordMode) GeneralStep(dt);
        CrewStep(dt);
    }

    // ---------------- squad level (main thread, ~100 squads) ----------------
    float[] sx, sz, sy, sa; int[] cnt;

    void SquadUpdate(float dt)
    {
        if (cnt == null) { sx = new float[S]; sz = new float[S]; sy = new float[S]; sa = new float[S]; cnt = new int[S]; }
        Array.Clear(sx, 0, S); Array.Clear(sz, 0, S); Array.Clear(sy, 0, S); Array.Clear(sa, 0, S); Array.Clear(cnt, 0, S);
        alive[0] = alive[1] = 0; inKeep = 0; defAtKeep = 0;
        for (int i = 0; i < N; i++)
        {
            var a = u[i];
            if (a.state == 2) continue;
            int s = a.squad;
            if (a.slot != cnt[s]) { a.slot = cnt[s]; u[i] = a; }
            cnt[s]++; sx[s] += a.pos.x; sz[s] += a.pos.z; sy[s] += a.pos.y; sa[s] += a.ammo;
            alive[a.team]++;
            if (a.onWall == 0 && a.pos.z > 195f && distance(a.pos.xz, float2(W.KeepX, W.KeepZ)) < 22f) { if (a.team == 0) inKeep++; else defAtKeep++; }
        }
        // squad member index (alive units only)
        int acc = 0;
        for (int s = 0; s < S; s++) { memStart[s] = acc; acc += cnt[s]; }
        memStart[S] = acc;
        for (int i = 0; i < N; i++) { var a = u[i]; if (a.state != 2) mem[memStart[a.squad] + a.slot] = i; }
        if (dt > 0) LadderPush(dt);
        for (int t = 0; t < 2; t++)
            if (!cmdrDead[t] && cmdr[t] >= 0 && u[cmdr[t]].state == 2)
            {
                cmdrDead[t] = true;
                for (int s = 0; s < S; s++) if (sq[s].team == t) { var q = sq[s]; q.morale -= 25; sq[s] = q; }
            }
        fighting[0] = fighting[1] = 0;
        for (int s = 0; s < S; s++)
        {
            var q = sq[s];
            q.alive = cnt[s];
            if (q.alive > 0) { q.centroid = float2(sx[s], sz[s]) / q.alive; q.cy = sy[s] / q.alive; q.ammo = sa[s] / q.alive; }
            // nearest enemy squad / routing friends
            float ne = 1e9f; int routNear = 0;
            for (int o = 0; o < S; o++)
            {
                var r = sq[o];
                if (r.alive == 0 || o == s) continue;
                float dd = distance(q.centroid, r.centroid);
                if (r.team != q.team) ne = min(ne, dd);
                else if (r.order == (byte)Ord.Rout && dd < 40f && r.horn == 0 && r.alive >= 8) routNear++;   // allied horse riding off, or a handful of stragglers, is no cause for panic
            }
            q.combat = (byte)(ne < 30f ? 1 : 0);
            if (q.combat != 0 && q.alive > 0) fighting[q.team] += q.alive;
            int c = cmdr[q.team];
            bool lordAura = lordMode && q.team == 1;   // gate 1: the lord's banner, 15 m, much stronger
            q.aura = (byte)(c >= 0 && u[c].state != 2 && distance(u[c].pos.xz, q.centroid) < (lordAura ? AuraR * pAura : 35f) ? (lordAura ? 2 : 1) : 0);
            if (q.aura == 2 && q.order == (byte)Ord.Rout && q.alive >= 3 && q.horn == 0) { q.order = (byte)Ord.Idle; q.morale = max(q.morale, 65f); q.anchor = q.dest = q.centroid; }   // they rally to the banner
            // morale
            bool posted = q.team == 1 && (q.wall != 0 || Plugging(s));   // holding a wall or a breach: steadier
            float fear = q.typ == (byte)Tp.Orc ? .5f : W.Big(q.typ) ? .3f : 1f;   // gate 3: orcs take twice the losses before they waver, trolls hardly notice
            q.morale -= (loss[s] * (q.team == 0 ? 155f : posted ? 75f : 110f) / q.size + flank[s] * .6f) * fear;
            loss[s] = 0; flank[s] = 0;
            if (ne > 40f) q.morale += 3f * dt;
            if (q.aura != 0) q.morale += (q.aura == 2 ? 14f : 3f) * dt;
            if (lordMode && q.team == 0 && q.engine == 0 && !lordDead && lordU >= 0 && distancesq(u[lordU].pos.xz, q.centroid) < 400f) q.morale -= LordFear * dt;   // the lord in among them
            if (q.combat != 0 && routNear > 0) q.morale -= .75f * dt;
            q.morale = clamp(q.morale, 0, 100);
            if (q.typ == (byte)Tp.Skeleton || q.typ == (byte)Tp.Dragon || q.typ == (byte)Tp.TrollChief) q.morale = 100f;   // the dead do not run
            if (q.alive > 0 && q.order != (byte)Ord.Rout && q.morale < 18f) { q.order = (byte)Ord.Rout; q.wall = 0; q.fire = 0; }
            // defenders who ran back behind the wall are safe there: they rally even with the enemy just outside
            float calm = q.team == 1 && q.centroid.y > W.WallZ + 8f ? 15f : 40f;
            if (q.order == (byte)Ord.Rout && q.morale > 50f && ne > calm && q.alive > q.size * .15f && !(lordMode && q.team == 0 && lwave != null && waveDoneT[lwave[s]] >= 0))   // a broken wave does not come back
            { q.order = (byte)Ord.Idle; q.anchor = q.dest = q.centroid; }
            if (q.order == (byte)Ord.Rout && ne > calm) q.morale += 4f * dt;
            if (q.brace != 0 && q.order != (byte)Ord.Rout) TurnTo(ref q, q.braceDir, dt * 3f);   // braced: stands, faces the horse
            else Orders(ref q, dt);
            sq[s] = q;
        }
        if (outcome == 0)
        {
            int defOk = 0, attOk = 0, stormOk = 0;
            for (int s = 0; s < S; s++) { var q = sq[s]; if (q.order != (byte)Ord.Rout) { if (q.team == 1) defOk += q.alive; else { attOk += q.alive; if (Storm(q.cls)) stormOk += q.alive; } } }
            // every ladder broken and nobody left over the wall: the assault cannot continue
            int ladOk = 0; for (int k = 0; k < lad.Length; k++) if (lad[k].y >= 0) ladOk++;
            int over = 0; for (int i = 0; i < N; i++) { var a = u[i]; if (a.team == 0 && a.state != 2 && (a.onWall != 0 || a.state == 1 || a.pos.z > W.WallZ + 1f)) over++; }
            // assault exhausted: no ladder left or coming, no opening, no working siege engine, nobody over the wall
            bool spent = ladOk == 0 && spareLadders == 0 && !AnyBuilding && pass[0] == 0 && !SiegeAlive();
            bool keepLost = lordMode ? inKeep >= 20 && defAtKeep * 3 < inKeep * 2 : inKeep >= 25 && defAtKeep * 2 < inKeep;   // gate 1: a smaller keep guard
            keepT = keepLost ? keepT + dt : max(0, keepT - 2f * dt);
            if (lordMode)
            {
                if (LordDown || keepT >= 10f) LordLost();
                else if (time >= LordTime)
                {   // gate 2 campaign: dawn only saves a castle that is still ours; 70+ of them over the wall and it is theirs
                    if (camp != null && camp.mode >= 1 && over >= OverrunAt) { overrun = true; LordLost(); }
                    else outcome = 1;
                }
            }
            else if (keepT >= 10f || defOk == 0) outcome = 2;
            // the storming foot is broken (horse and archers cannot take a castle), or the assault has nothing left
            else if (attOk < start[0] * .12f || stormOk < stormStart * .12f || (spent && over == 0)) outcome = 1;
        }
    }

    // Spearmen holding a ladder top with no attacker on the wall beside it push the ladder off the wall.
    // Climbers weigh it down (slower); everyone still on it falls.
    int[] lpSp, lpFoe, lpClimb;
    void LadderPush(float dt)
    {
        int L = lad.Length;
        if (lpSp == null) { lpSp = new int[L]; lpFoe = new int[L]; lpClimb = new int[L]; }
        Array.Clear(lpSp, 0, L); Array.Clear(lpFoe, 0, L); Array.Clear(lpClimb, 0, L);
        for (int i = 0; i < N; i++)
        {
            var a = u[i];
            if (a.state == 2 || (a.state == 0 && a.onWall == 0)) continue;
            for (int k = 0; k < L; k++)
            {
                float dx = abs(a.pos.x - lad[k].x);
                if (lad[k].y <= 0 || dx > 4f) continue;
                if (a.state == 1) { if (dx < 1f) lpClimb[k]++; }
                else if (a.team == 1 && a.cls == (byte)Cls.Spear && dx < 3f) lpSp[k]++;
                else if (a.team == 0) lpFoe[k]++;
            }
        }
        for (int k = 0; k < L; k++)
        {
            if (lad[k].y <= 0) { ladPush[k] = 0; continue; }
            if (lordMode && towerUp && k == TowerLad) { ladPush[k] = 0; continue; }   // a siege tower cannot be pushed off
            if (lpSp[k] >= 3 && lpFoe[k] == 0) ladPush[k] += dt * min(lpSp[k], 6) / 4f / (1f + lpClimb[k] * .35f);
            else ladPush[k] = max(0, ladPush[k] - dt);
            if (ladPush[k] >= W.PushTime) Topple(k, false);
        }
    }

    void Topple(int k, bool wrecked)
    {
        var l = lad[k]; ladHits[k] = wrecked ? 3 : ladHits[k] + 1; l.y = ladHits[k] >= 3 ? -1 : 0; lad[k] = l; ladPush[k] = 0; ladRaise[k] = 0; ladDownT[k] = time + 8f; // third fall breaks it
        if (!wrecked) pushes++;
        for (int i = 0; i < N; i++)
        {
            var a = u[i];
            if (a.state != 1 || abs(a.pos.x - l.x) > 1f) continue;
            float h = max(0, a.climb);
            a.state = 0; a.climb = 0; a.vel = 0;
            float x = a.pos.x + ((i * 37) % 7 - 3) * .35f, z = W.WallZ - W.WallHT - 1.6f;
            a.pos = float3(x, W.Height(x, z), z);
            a.hp -= 30f + h * 14f;
            if (a.hp <= 0) { a.state = 2; a.deadT = 0; loss[a.squad]++; falls++; }
            u[i] = a;
        }
    }

    public float LadderPushProgress(int k) => ladPush[k] / W.PushTime;

    void Orders(ref Squad q, float dt)
    {
        q.fire = 0;
        switch ((Ord)q.order)
        {
            case Ord.Idle: q.engageR = q.cls == 2 ? 2.5f : q.wall != 0 ? 5f : 8f; TurnTo(ref q, q.destFwd, dt); break;
            case Ord.Move:
                q.engageR = 2.5f; q.march += dt;
                if (StepAnchor(ref q, q.dest, dt)) { TurnTo(ref q, q.destFwd, dt); if (dot(q.fwd, q.destFwd) > .995f) q.order = (byte)Ord.Idle; }
                break;
            case Ord.Attack:
            {
                if (q.target < 0 || sq[q.target].alive == 0) { q.order = (byte)Ord.Idle; q.target = -1; q.destFwd = q.fwd; break; }
                var t = sq[q.target];
                float2 to = t.centroid - q.centroid; float d = length(to);
                if (d > .1f) TurnTo(ref q, to / d, dt);
                if (q.cls == 2)
                {
                    q.engageR = 2.5f;   // archers posted on the wall stay there (even while still climbing the stairs)
                    float rg = W.RangeOf(q.typ);
                    if (q.wall == 0 && rg > 0 && d > rg * .9f) StepAnchor(ref q, t.centroid, dt);
                    q.fire = (byte)(rg > 0 && d <= rg * (q.wall != 0 ? 1.3f : 1f) ? 1 : 0);
                }
                else if (autoDefend && q.team == 1 && q.sel == 0 && q.cls != 3 && t.centroid.y < W.WallZ - 2f && t.cy < 5f && q.centroid.y > W.WallZ)
                {   // autopilot foot never chase out of the castle (the player still can)
                    q.order = (byte)Ord.Idle; q.target = -1; q.anchor = q.dest = q.centroid; q.destFwd = float2(0, -1);
                }
                else
                {
                    q.engageR = q.cls == 3 ? 22f : 16f;
                    q.wall = (byte)(t.cy > 5f ? 1 : 0);
                    q.anchor = t.centroid;
                }
                break;
            }
            case Ord.Assault: q.engageR = 10f; q.anchor = q.dest; break;
            case Ord.Rout: q.engageR = 0; break;
        }
    }

    bool StepAnchor(ref Squad q, float2 dest, float dt)
    {
        float2 to = dest - q.anchor; float d = length(to);
        if (d < .1f) { q.anchor = dest; return true; }
        float depth = (q.alive / max(1, q.files)) * q.spacing;
        float lag = distance(q.centroid, q.anchor - q.fwd * depth * .5f);
        float v = q.speed * (q.run > 0 ? q.run : 1f) * (lag > 12f ? .35f : 1f);
        q.anchor += to / d * min(v * dt, d);
        if (d > 8f) TurnTo(ref q, to / d, dt);
        return false;
    }

    static void TurnTo(ref Squad q, float2 f, float dt)
    {
        if (lengthsq(f) < 1e-4f) return;
        float a0 = atan2(q.fwd.x, q.fwd.y), a1 = atan2(f.x, f.y);
        float a = W.LerpAngle(a0, a1, saturate(dt * 1.5f));
        q.fwd = float2(sin(a), cos(a));
    }

    // ---------------- orders API (player input, AI, demo) ----------------
    public void OrderMove(int s, float2 dest, float2 fwd, int files, bool wall)
    {
        var q = sq[s];
        if (q.alive == 0 || q.order == (byte)Ord.Rout) return;
        if (q.order != (byte)Ord.Move) q.march = 0;
        q.order = (byte)Ord.Move; q.dest = dest; q.destFwd = normalizesafe(fwd, q.fwd); q.target = -1;
        q.files = clamp(files, 1, max(1, q.alive)); q.wall = (byte)(wall ? 1 : 0);
        if (wall) { q.dest.y = W.WallZ - .9f; q.files = max(q.files, (q.alive + 1) / 2); }
        if (q.cls == (byte)Cls.Commander) q.files = 1;
        if (distance(q.anchor, q.centroid) > 6f) q.anchor = q.centroid;
        sq[s] = q;
    }

    public void OrderAttack(int s, int t)
    {
        var q = sq[s];
        if (q.alive == 0 || q.order == (byte)Ord.Rout || t < 0 || sq[t].team == q.team) return;
        q.order = (byte)Ord.Attack; q.target = t;
        if (q.cls == 2 && distance(q.anchor, q.centroid) > 6f) q.anchor = q.centroid;
        sq[s] = q;
    }

    public void OrderAssault(int s, float2 dest)
    {
        var q = sq[s];
        if (q.alive == 0 || q.order == (byte)Ord.Rout) return;
        q.order = (byte)Ord.Assault; q.dest = dest; q.wall = 0; q.target = -1; q.files = 10;
        sq[s] = q;
    }

    public int NearestSquad(int team, float2 p, Func<Squad, bool> filter = null, float maxD = 1e9f)
    {
        int b = -1; float bd = maxD;
        for (int s = 0; s < S; s++)
        {
            var q = sq[s];
            if (q.team != team || q.alive == 0 || (filter != null && !filter(q))) continue;
            float d = distance(q.centroid, p);
            if (d < bd) { bd = d; b = s; }
        }
        return b;
    }

    // Attacker AI: waves, archer screen, ladder assault, cavalry flank sweeps.
    void ThinkAttackers()
    {
        for (int s = 0; s < S; s++)
        {
            var q = sq[s];
            if (q.team != 0 || q.alive == 0 || q.order == (byte)Ord.Rout) continue;
            bool Outside(Squad r) => r.centroid.y < W.WallZ - 4f && r.cy < 5f;
            switch ((Cls)q.cls)
            {
                case Cls.Archer:
                {
                    if (time < 2f) break;
                    // empty quivers: walk back to the arrow wagons, refill, return
                    if (!resup[s] && q.ammo < 1f) resup[s] = true;
                    if (resup[s])
                    {
                        if (q.ammo >= W.Quiver * .9f) resup[s] = false;
                        else
                        {
                            float2 w = float2(W.SupplyX + (s % 5 - 2) * 14f, W.SupplyZ + 8f);
                            bool going = q.order == (byte)Ord.Move && distance(q.dest, w) < 1f, there = q.order == (byte)Ord.Idle && distance(q.centroid, w) < 12f;
                            if (!going && !there) OrderMove(s, w, float2(0, 1), 20, false);
                            break;
                        }
                    }
                    int t = NearestSquad(1, q.centroid, r => Outside(r), 60f);
                    if (t < 0) t = NearestSquad(1, q.centroid, r => r.cy > 5f);
                    if (t < 0) t = NearestSquad(1, q.centroid);
                    if (t >= 0 && (q.order != (byte)Ord.Attack || q.target != t)) OrderAttack(s, t);
                    break;
                }
                case Cls.Ladder:
                {
                    int k = q.ladder; var l = lad[k];
                    bool outside = q.centroid.y < W.WallZ - 3f && q.cy < 5f;
                    if (l.y < 0 && outside && Rebuild(s, k)) break;                     // broken: fetch timber, build a new one at the camp
                    if (l.y != 0) { if (q.order != (byte)Ord.Assault) OrderAssault(s, KeepGoal(l.x)); break; } // up, or nothing left to rebuild
                    if (time > 10f) RaiseLadder(s, k, 3f);
                    break;
                }
                case Cls.Crew:
                {
                    int e = EngineOf(s); if (e < 0) break; var g = eng[e];
                    if (g.kind == 1)
                    {   // stay at the catapult; the engage radius handles anyone who comes close
                        float2 post = g.pos - float2(0, 3.5f);
                        if (q.order != (byte)Ord.Attack && distance(q.dest, post) > .5f) OrderMove(s, post, float2(0, 1), 4, false);
                        break;
                    }
                    if (time < waveT[s]) break;
                    if (gateOpen || g.state == 1) { if (q.order != (byte)Ord.Assault) OrderAssault(s, KeepGoal(W.GateX)); }
                    else { float2 f = float2(W.GateX, W.WallZ - 3.5f); if (q.order != (byte)Ord.Attack && distance(q.dest, f) > .5f) OrderMove(s, f, float2(0, 1), 4, false); }
                    break;
                }
                case Cls.Sword:
                case Cls.Spear:
                {
                    if (Fantasy && FantasyFoot(s, q)) break;   // gate 3: raiders, trolls, harpies, bombers
                    if (lordMode && atGate[s]) { LordGateFoot(s, q); break; }
                    if (q.ladder < 0 || time < waveT[s]) break;
                    // a toppled ladder whose crew is gone: the first infantry squad of that ladder carries it back up (slower)
                    int k = q.ladder; int crew = ladSquad[k];
                    bool crewGone = crew < 0 || sq[crew].alive == 0 || sq[crew].order == (byte)Ord.Rout || (lad[k].y < 0 && sq[crew].centroid.y > W.WallZ - 3f);
                    bool work = lad[k].y == 0 || (lad[k].y < 0 && (ladBuilding[k] || spareLadders > 0));
                    if (work && crewGone && q.centroid.y < W.WallZ - 3f)
                    {
                        int rz = ladRaiser[k];
                        if (rz < 0 || rz == s || sq[rz].alive == 0 || sq[rz].order == (byte)Ord.Rout)
                        {
                            ladRaiser[k] = s;
                            if (lad[k].y == 0) { RaiseLadder(s, k, 8f); break; }
                            if (Rebuild(s, k)) break;
                        }
                    }
                    else if (ladRaiser[k] == s) ladRaiser[k] = -1;
                    // storm the openings: half the infantry, and everyone whose ladder is down
                    { var qq = sq[s]; qq.gap = (byte)(pass[0] > 0 && (s % 2 == 0 || lad[k].y <= 0) ? 1 : 0); sq[s] = qq; q = qq; }
                    if (q.centroid.y > W.WallZ + 3f && q.cy < 5f)
                    {   // inside the walls: hunt the remaining defenders on the ground
                        int h = NearestSquad(1, q.centroid, r => r.cy < 5f && r.order != (byte)Ord.Rout, 60f);
                        if (h >= 0) { if (q.order != (byte)Ord.Attack || q.target != h) OrderAttack(s, h); break; }
                    }
                    bool spear = q.cls == (byte)Cls.Spear;
                    int t = NearestSquad(1, q.centroid, r => Outside(r) && (!spear || r.cls == (byte)Cls.Cavalry || true), 70f);
                    if (t >= 0) { if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t); }
                    else
                    {
                        float2 dest = KeepGoal(lad[q.ladder].x);
                        if (q.gap != 0) { int pk = NearestPassIdx(q.centroid.x); if (pk >= 0) dest = KeepGoal(pass[1 + 2 * pk]); }
                        if (q.order != (byte)Ord.Assault || distance(q.dest, dest) > 1f) OrderAssault(s, dest);
                    }
                    break;
                }
                case Cls.Cavalry:
                {
                    if (lordMode && atGate[s]) { LordGateFoot(s, q); break; }   // gate 2b: their horse waits for the gate
                    if (time < 6f) break;
                    int t = NearestSquad(1, q.centroid, r => Outside(r) && r.cls == (byte)Cls.Archer, 160f);
                    if (t < 0) t = NearestSquad(1, q.centroid, r => Outside(r), 120f);
                    if (t >= 0) { if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t); }
                    else
                    {
                        float2 f = float2(q.centroid.x < 0 ? -144f : 144f, 140f);
                        if (q.order == (byte)Ord.Attack || (q.order == (byte)Ord.Idle && distance(q.centroid, f) > 15f)) OrderMove(s, f, float2(0, 1), 10, false);
                    }
                    break;
                }
            }
        }
    }

    static float2 KeepGoal(float x) => float2(clamp(x * .12f, -8f, 8f), 205.5f);
    int NearestPassIdx(float x) { int n = (int)pass[0], b = -1; float bd = 1e9f; for (int k = 0; k < n; k++) { float d = abs(pass[1 + 2 * k] - x); if (d < bd) { bd = d; b = k; } } return b; }

    // Squad s carries ladder k to the wall foot and raises it after `need` seconds of standing there.
    void RaiseLadder(int s, int k, float need)
    {
        var q = sq[s]; var l = lad[k];
        if (l.y >= 0 && lvl[W.Col(l.x)] != 5) { l.x = IntactX(l.x, k); lad[k] = l; } // its wall section fell: pick standing wall
        float2 b = float2(l.x, W.WallZ - 4f);
        int near = 0;
        for (int n = memStart[s]; n < memStart[s + 1]; n++) if (distance(u[mem[n]].pos.xz, b) < 7f) near++;
        if (l.y < 0) return; // broken
        if (near >= max(3, q.alive / 3) && time >= ladDownT[k])
        {
            ladRaise[k] += .5f;
            if (ladRaise[k] >= need) { l.y = 1; lad[k] = l; ladRaise[k] = 0; ladCarry[k] = -1; OrderAssault(s, KeepGoal(l.x)); }
        }
        else if (q.order != (byte)Ord.Move || distance(q.dest, b) > 1f) { if (!(q.order == (byte)Ord.Idle && distance(q.centroid, b) < 6f)) OrderMove(s, b, float2(0, 1), 10, false); }
    }

    // Defender autopilot, used only by tests/benchmarks/demo (players command defenders themselves).
    // Reads the same information a player sees: where attackers mass, which ladders are up, who is on the wall.
    readonly int[] ladDef = { -1, -1, -1, -1, -1, -1, -1, -1 };
    readonly float[] threat = new float[8];
    public static int ArcherPriority = 1;   // 1: enemy archers first (counter-battery), 0: assault mass at the hottest ladder first
    bool archersUp;
    float2 breach; public int breachN;

    bool Holder(Squad r) => r.team == 1 && r.alive >= 6 && r.order != (byte)Ord.Rout && (r.cls == (byte)Cls.Spear || r.cls == (byte)Cls.Sword) && r.size != 30;

    void HoldTop(int d, int k)
    {
        OrderMove(d, float2(lad[k].x, W.WallZ), float2(0, -1), 6, true);
        var qq = sq[d]; qq.files = 6; sq[d] = qq;
    }

    void ThinkDefenders()
    {
        if (!archersUp)
        {
            archersUp = true; float[] xs = { -42f, 46f }; int n = 0;
            for (int s = 0; s < S && n < 2; s++) if (sq[s].team == 1 && sq[s].cls == (byte)Cls.Archer && sq[s].wall == 0) OrderMove(s, float2(xs[n++], W.WallZ), float2(0, -1), 20, true);
        }
        int L = lad.Length;
        // 1) threat per ladder zone, and attackers already inside the walls
        Array.Clear(threat, 0, L); breach = 0; breachN = 0;
        for (int i = 0; i < N; i++)
        {
            var a = u[i];
            if (a.team != 0 || a.state == 2) continue;
            if (a.state == 0 && a.onWall == 0 && a.pos.z > W.WallZ + 1f) { if (a.pos.z > W.WallZ + 6f || pass[0] == 0) { breach += a.pos.xz; breachN++; } continue; } // past the plug lines
            int k = 0; float dx = 1e9f;
            for (int n = 0; n < L; n++) { float d = abs(a.pos.x - lad[n].x); if (d < dx) { dx = d; k = n; } }
            if (a.state == 1) threat[k] += 3f;
            else if (a.onWall != 0) { if (dx < 15f) threat[k] += 4f; }
            else if (a.pos.z > W.WallZ - 35f && dx < 15f && lad[k].y >= 0) threat[k] += lad[k].y > 0 ? 1f : .5f;
        }
        if (breachN > 0) breach /= breachN;
        DefendOpenings();
        BotHorn();
        // 2) hold threatened ladder tops; spearmen preferred because they can topple ladders
        bool crisis = breachN >= 30;   // a real force inside the walls: quiet ladder tops are stripped to save the keep
        for (int k = 0; k < L; k++) { int d = ladDef[k]; if (d >= 0 && (!Holder(sq[d]) || crisis && threat[k] < 6f)) ladDef[k] = -1; }
        var ord = new int[L]; for (int k = 0; k < L; k++) ord[k] = k;
        Array.Sort(ord, (x, y) => threat[y].CompareTo(threat[x]));
        foreach (int k in ord)
        {
            if (threat[k] < (crisis ? 6f : 4f) || ladDef[k] >= 0) continue;
            float2 top = float2(lad[k].x, W.WallZ);
            int d = -1; float bd = 1e9f;
            for (int s = 0; s < S; s++)
            {
                var r = sq[s];
                if (!Holder(r) || Busy(s) || r.sel != 0) continue;
                float dd = distance(r.centroid, top) - (r.cls == (byte)Cls.Spear ? 25f : 0f);
                if (dd < bd) { bd = dd; d = s; }
            }
            if (d < 0)
            {   // everyone is busy: pull the holder of the quietest ladder
                int qk = -1; float qt = 1e9f;
                for (int n = 0; n < L; n++) if (ladDef[n] >= 0 && threat[n] < qt) { qt = threat[n]; qk = n; }
                if (qk < 0 || qt > threat[k] * .35f) continue;
                d = ladDef[qk]; ladDef[qk] = -1;
            }
            ladDef[k] = d; HoldTop(d, k);
        }
        for (int k = 0; k < L; k++)
        {   // holders that chased a foe return to their post
            int d = ladDef[k]; if (d < 0) continue;
            if (sq[d].order == (byte)Ord.Idle && distance(sq[d].anchor, float2(lad[k].x, W.WallZ)) > 3f) HoldTop(d, k);
        }
        // 3) the commander stands behind the hottest ladder (aura); the guard escorts him
        int hot = ord[0];
        if (cmdr[1] >= 0 && u[cmdr[1]].state != 2)
        {
            int cs_ = u[cmdr[1]].squad; var c = sq[cs_];
            float2 post = threat[hot] >= 6f ? float2(clamp(lad[hot].x, -66f, 66f), W.WallZ + 12f) : float2(6f, 203f);
            if (c.order != (byte)Ord.Rout && distance(c.dest, post) > 4f) OrderMove(cs_, post, float2(0, -1), 1, false);
        }
        // 4) everyone else
        for (int s = 0; s < S; s++)
        {
            var q = sq[s];
            if (q.team != 1 || q.alive == 0 || q.order == (byte)Ord.Rout || q.cls == (byte)Cls.Commander || q.sel != 0 || Busy(s) || isHorn[s]) continue; // selected = under manual control; relief horse rides its own charges
            int t = -1;
            if (q.cls == (byte)Cls.Archer)
            {
                if (s == gateDef && distance(q.anchor, float2(W.GateX, W.WallZ - .9f)) > 3f) continue;  // still walking to the gatehouse
                float rng = W.RangeOf(q.typ) * (q.wall != 0 ? 1.3f : 1f); float2 qc = q.centroid;
                int mass = NearestSquad(0, float2(lad[hot].x, W.WallZ - 10f), r => r.cls != (byte)Cls.Archer && r.cy < 5f && r.centroid.y > W.WallZ - 45f && distance(r.centroid, qc) < rng, 35f);
                int arch = NearestSquad(0, qc, r => r.cls == (byte)Cls.Archer && r.ammo >= 1f, rng);
                t = ArcherPriority == 0 ? (mass >= 0 ? mass : arch) : (arch >= 0 ? arch : mass);
                if (pass[0] > 0)
                {   // a breach draws the whole wall's fire onto the crowd queuing at its foot
                    int pi = NearestPassIdx(qc.x); float2 foot = float2(pass[1 + 2 * pi], W.WallZ - 6f);
                    int crowd = NearestSquad(0, foot, r => r.cls != (byte)Cls.Archer && r.cy < 5f && r.centroid.y < W.WallZ && distance(r.centroid, qc) < rng, 18f);
                    if (crowd >= 0) t = crowd;
                }
                if (archOn[s] >= 0) t = archOn[s];   // counter-battery on a catapult crew
                if (crisis) { int ins = NearestSquad(0, qc, r => r.centroid.y > W.WallZ + 1f && r.cy < 5f, rng); if (ins >= 0) t = ins; }
                if (t < 0) t = NearestSquad(0, qc, null, rng);
            }
            else if (q.cls == (byte)Cls.Cavalry)
            {
                if (breachN >= 3) { Hunt(s, q); continue; }
                int ce = SortieEngine(q, out float2 burnAt);
                if (ce >= 0) t = ce;
                else if (ce == -2) { if (q.order != (byte)Ord.Move || distance(q.dest, burnAt) > 2f) OrderMove(s, burnAt, float2(0, 1), 10, false); continue; }
                // sortie on archers walking back for arrows, with no enemy horse or foot close to them
                int a = NearestSquad(0, q.centroid, r => r.cls == (byte)Cls.Archer && r.order != (byte)Ord.Rout && (r.order == (byte)Ord.Move || r.ammo < 5f));
                if (t < 0 && a >= 0 && distance(sq[a].centroid, float2(W.GateX, W.WallZ)) < 110f)
                {
                    float2 ac = sq[a].centroid;
                    bool safe = NearestSquad(0, ac, r => r.cls == (byte)Cls.Cavalry && r.order != (byte)Ord.Rout, 90f) < 0
                             && NearestSquad(0, ac, r => (r.cls == (byte)Cls.Spear || r.cls == (byte)Cls.Sword) && r.order != (byte)Ord.Rout, 40f) < 0;
                    if (safe) t = a;
                }
                if (t < 0)
                {
                    float2 home = float2(q.centroid.x < 20 ? -40f : 50f, 208f);
                    if (q.order == (byte)Ord.Attack || (q.order == (byte)Ord.Idle && distance(q.centroid, home) > 15f && breachN < 3)) OrderMove(s, home, float2(0, -1), 10, false);
                    continue;
                }
            }
            else if (q.size == 30 && q.cls == (byte)Cls.Sword && cmdr[1] >= 0)
            {
                float2 c = u[cmdr[1]].pos.xz;
                t = NearestSquad(0, c, r => r.centroid.y > W.WallZ || r.cy > 5f, 25f);
                if (t < 0 && breachN >= 3 && distance(breach, c) < 45f) { Hunt(s, q); continue; }
                if (t < 0) { if (q.order != (byte)Ord.Move && distance(q.centroid, c) > 8f) OrderMove(s, c + float2(0, 4), float2(0, -1), 10, false); continue; }
            }
            else
            {   // reserve infantry: clear breaches, otherwise wait inside
                if (breachN >= 3) { Hunt(s, q); continue; }
                continue;
            }
            if (t >= 0 && (q.order != (byte)Ord.Attack || q.target != t)) OrderAttack(s, t);
        }
    }

    void Hunt(int s, Squad q)
    {
        // a big incursion: hold the keep (it falls only while its defenders are outnumbered 2:1) and strike what comes close
        float2 keep = float2(W.KeepX, W.KeepZ - 12f);
        bool fallBack = breachN >= 60 && q.cls != (byte)Cls.Cavalry;
        float2 from = fallBack ? keep : q.centroid;
        int t = NearestSquad(0, from, r => r.centroid.y > W.WallZ + 1f && r.cy < 5f && r.order != (byte)Ord.Rout, fallBack ? 20f : 60f);
        if (t >= 0) { if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t); return; }
        float2 to = fallBack ? keep : breach;
        if (q.order == (byte)Ord.Attack || (q.order != (byte)Ord.Idle || distance(q.anchor, to) > 6f) && distance(q.dest, to) > 6f)
            OrderMove(s, to, normalizesafe(to - q.centroid, float2(0, -1)), 10, false);
    }

    // ---------------- jobs ----------------
    [BurstCompile(CompileSynchronously = true)]
    struct GridJob : IJob
    {
        [ReadOnly] public NativeArray<Unit> u;
        public NativeArray<int> cs, cc, ci;
        public void Execute()
        {
            for (int c = 0; c < cc.Length; c++) cc[c] = 0;
            for (int i = 0; i < u.Length; i++) if (u[i].state != 2) cc[Cell(u[i].pos)]++;
            int sum = 0;
            for (int c = 0; c < cc.Length; c++) { cs[c] = sum; sum += cc[c]; cc[c] = cs[c]; }
            cs[cc.Length] = sum;
            for (int i = 0; i < u.Length; i++) if (u[i].state != 2) { int c = Cell(u[i].pos); ci[cc[c]++] = i; }
        }
    }

    static int Cell(float3 p) => W.CellX(p.z) * W.GridN + W.CellX(p.x);

    [BurstCompile(CompileSynchronously = true)]
    struct UnitJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<Unit> u;
        [ReadOnly] public NativeArray<Squad> sq;
        [ReadOnly] public NativeArray<int> cs, ci;
        [ReadOnly] public NativeArray<float2> lad;
        [ReadOnly] public NativeArray<byte> lvl;
        [ReadOnly] public NativeArray<float> pass;
        public bool gateOpen, hold;
        [ReadOnly] public NativeArray<float> adm;   // per opening: chance a man waiting at its mouth may step in this frame
        [ReadOnly] public NativeArray<int> mem, memStart;
        [WriteOnly] public NativeArray<Unit> o;
        [WriteOnly] public NativeArray<int> hitT;
        [WriteOnly] public NativeArray<float> hitD;
        [WriteOnly] public NativeArray<byte> hitF;
        [WriteOnly] public NativeArray<float4> fire;
        public float dt, t; public uint seed; public bool outer, palisade;

        public void Execute(int i)
        {
            var a = u[i];
            hitT[i] = -1; hitD[i] = 0; hitF[i] = 0; fire[i] = 0;
            if (a.state == 2) { a.deadT += dt; o[i] = a; return; }
            if (a.typ == (byte)Tp.Dragon) { o[i] = a; return; }   // gate 3: the dragon is flown by the main thread (BattleFantasy.cs)
            var q = sq[a.squad]; var st = W.S(a.typ);
            var rng = Random.CreateFromIndex(seed + (uint)i * 7919u);
            a.cd -= dt; a.swing = max(0, a.swing - dt);
            if (a.state == 1)
            {
                // ladder: one man per rung gap; at the top he must step over the parapet, which a defender can block (1:1 fight)
                float lim = W.WallTop; int foe = -1; float fd = 1.7f;
                float2 land = float2(a.pos.x, W.WallZ - .7f);
                int lx = W.CellX(a.pos.x), lz = W.CellX(a.pos.z);
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = lx + dx, z = lz + dz; if (x < 0 || z < 0 || x >= W.GridN || z >= W.GridN) continue;
                        int c = z * W.GridN + x;
                        for (int k = cs[c]; k < cs[c + 1]; k++)
                        {
                            int j = ci[k]; if (j == i) continue;
                            var b = u[j];
                            if (b.state == 1 && abs(b.pos.x - a.pos.x) < .6f && b.climb > a.climb) lim = min(lim, b.climb - 1.4f);
                            else if (b.state == 0 && b.team != a.team && b.onWall != 0) { float d = distance(b.pos.xz, land); if (d < fd) { fd = d; foe = j; } }
                        }
                    }
                if (a.climb < lim) { a.climb = min(a.climb + (palisade ? 1.9f : 1.2f) * dt, lim); a.phase += dt * 5f; }   // a timber palisade is quicker to get over
                a.pos.y = a.climb;
                if (a.climb >= W.WallTop - .05f)
                {
                    if (foe < 0) { a.state = 0; a.onWall = 1; a.pos = float3(a.pos.x, W.WallTop, W.WallZ - .7f); a.cd = max(a.cd, .6f); }
                    else
                    {
                        var e = u[foe]; float2 toE = e.pos.xz - a.pos.xz; a.yaw = atan2(toE.x, toE.y);
                        if (a.cd <= 0)
                        {   // swinging from the top rung: off balance
                            hitT[i] = foe; hitF[i] = 0;
                            hitD[i] = st.dmg * .5f * W.Mult(a.typ, e.typ) * (1 - W.S(e.typ).armor) * (.7f + .6f * rng.NextFloat());
                            a.cd = st.cd * (.85f + .3f * rng.NextFloat()); a.swing = .45f;
                        }
                    }
                }
                o[i] = a; return;
            }
            if (a.stun > 0)
            {   // knocked down by a charge: on the ground until he gets up
                a.stun = max(0, a.stun - dt); a.vel = lerp(a.vel, float2(0), saturate(dt * 5f)); a.swing = 0;
                o[i] = a; return;
            }
            float2 p = a.pos.xz;
            bool rout = q.order == (byte)Ord.Rout;
            bool rubble = InRubble(a, lvl);   // climbing through a breach: slow, bad footing
            int F = max(1, q.files), rank = a.slot / F, file = a.slot % F;
            float2 right = float2(q.fwd.y, -q.fwd.x);
            float2 goal = q.anchor + right * ((file - (F - 1) * .5f) * q.spacing) - q.fwd * (rank * q.spacing * 1.1f);
            bool gWall = q.wall != 0;
            if (gWall) goal = float2(clamp(goal.x, -159f, 159f), clamp(goal.y, W.WallZ - 1f, W.WallZ + 1f));
            if (rout) { gWall = false; goal = q.horn != 0 ? q.dest : a.team == 0 ? float2(p.x, -240f) : float2(clamp(p.x, -60f, 60f), 200f); }   // relief horse breaks off the way it came
            // gate 2, men not pegs: each keeps a loose place in the ranks, steps off a moment after the man in front,
            // shuffles while he waits, and a shaken squad frays at the back
            uint hh = (uint)i * 2654435761u ^ 0x9E3779B9u; float h1 = (hh & 0xffff) / 65535f, h2 = (hh >> 16) / 65535f;
            float go = 1f;
            if (!rout && !gWall && a.cls != (byte)Cls.Commander && q.engine == 0)
            {
                bool charging = q.cls == 3 && (q.order == (byte)Ord.Attack || q.order == (byte)Ord.Assault);
                float loose = charging ? .55f : .2f;
                goal += right * ((h1 - .5f) * q.spacing * loose * 2f) + q.fwd * ((h2 - .5f) * q.spacing * loose * 1.5f);
                float shaken = saturate((45f - q.morale) / 45f);
                goal += float2(sin(t * 1.3f + h1 * 20f), cos(t * 1.1f + h2 * 20f)) * shaken * .9f - q.fwd * (shaken * rank * .4f);
                if (q.order == (byte)Ord.Idle) goal += float2(sin(t * .45f + h1 * 9f), cos(t * .38f + h2 * 9f)) * .2f;
                if (q.order == (byte)Ord.Move) go = saturate((q.march - (rank * .16f + h1 * .35f)) / .6f);
            }

            // neighbour scan: separation (3x3) + nearest enemy (engage radius)
            float er = rout || q.ride != 0 ? 0 : q.engageR; if (a.cls == 2) er = min(er, 2.5f);
            int best = -1; float bd = er; float2 push = 0; bool ladderBusy = false;
            int cx = W.CellX(p.x), cz = W.CellX(p.y), rr = max(1, (int)ceil(er / W.Cell));
            for (int dz = -rr; dz <= rr; dz++)
            {
                int z = cz + dz; if (z < 0 || z >= W.GridN) continue;
                for (int dx = -rr; dx <= rr; dx++)
                {
                    int x = cx + dx; if (x < 0 || x >= W.GridN) continue;
                    int c = z * W.GridN + x; bool near = dx >= -1 && dx <= 1 && dz >= -1 && dz <= 1;
                    for (int k = cs[c]; k < cs[c + 1]; k++)
                    {
                        int j = ci[k]; if (j == i) continue;
                        var b = u[j];
                        float dy = abs(b.pos.y - a.pos.y);
                        float2 dv = p - b.pos.xz; float dsq = lengthsq(dv);
                        if (near && dy < 1.5f && b.state == 0)
                        {
                            float r = st.radius + W.S(b.typ).radius;
                            if (dsq < r * r && dsq > 1e-6f) { float dl = sqrt(dsq); push += dv / dl * (r - dl) * (b.team == a.team ? 1f : 1.5f); }
                        }
                        if (near && b.state == 1 && abs(b.pos.x - p.x) < 1.2f && b.pos.y < a.pos.y + 3f) ladderBusy = true;
                        if (b.team != a.team && dy < 2.3f && dsq < bd * bd && W.SameSide(p, b.pos.xz, pass)) { bd = sqrt(dsq); best = j; }
                    }
                }
            }

            float rn = q.run > 0 ? q.run : 1f;   // gate 5: keeping up with the lord, or charging
            bool fighting = false, tele = false; float2 wp; float spd = st.speed * rn;
            if (best >= 0)
            {
                var e = u[best]; float2 toE = e.pos.xz - p;
                if (bd <= st.reach + W.S(e.typ).radius)
                {
                    fighting = true; wp = p; a.yaw = atan2(toE.x, toE.y);
                    if (a.cd <= 0)
                    {
                        float m = W.Mult(a.typ, e.typ);
                        float fd = dot(float2(sin(e.yaw), cos(e.yaw)), -toE / max(bd, 1e-3f));
                        byte fl = (byte)(fd < -.2f ? 2 : fd < .35f ? 1 : 0);
                        bool erout = sq[e.squad].order == (byte)Ord.Rout;
                        float sp0 = length(a.vel);
                        bool charge = a.cls == 3 && sp0 > 4.5f;
                        byte knock = 0;
                        bool braced = sq[e.squad].brace != 0;
                        if (charge && e.cls == 0 && !erout && e.stun <= 0 && e.state == 0 && (braced ? fl <= 1 : fl == 0))
                        {   // ridden onto a spear front: the horse balks onto the points; grounded spears all but kill it
                            hitT[i] = i; hitF[i] = 0; hitD[i] = (braced ? 320f : 45f) * (.7f + .6f * rng.NextFloat());
                            a.vel *= braced ? .05f : .3f; a.cd = st.cd; a.swing = .45f;
                            o[i] = a; return;
                        }
                        if (a.cls == 0 && q.brace != 0 && e.cls == 3) m *= 1.8f;   // braced spears against horse
                        if (charge) { m *= 2.2f; if (e.cls != 3 && e.state == 0 && (fl != 0 || e.cls != 0 || erout)) knock = 0x80; } // flank/rear impact knocks him down
                        if (e.stun > 0) m *= 1.5f;
                        m *= fl == 2 ? 1.6f : fl == 1 ? 1.25f : 1f;
                        if (erout) m *= 1.8f;
                        if (e.state == 1) m *= 3f; // climbing a ladder: defenceless
                        if (a.team == 1 && a.onWall != 0) m *= palisade ? 1.1f : 1.3f;   // holding the wall (a palisade walk is a poor one)
                        if (e.team == 1 && e.onWall != 0) m *= palisade ? .88f : .7f;
                        if (q.aura != 0) m *= q.aura == 2 ? 1.6f : 1.15f;  // general nearby (the lord's banner: much more)
                        if (sq[e.squad].aura == 2) m *= .6f;             // men under the lord's banner stand firmer
                        if (sq[e.squad].guard != 0) m *= .75f;           // inside the planted banner
                        if (rubble) m *= .6f;                            // fighting from the rubble
                        if (InRubble(e, lvl)) m *= 1.5f;                 // striking down at men in the rubble
                        hitT[i] = best; hitF[i] = (byte)(fl | knock);
                        hitD[i] = st.dmg * m * (1 - W.S(e.typ).armor) * (.7f + .6f * rng.NextFloat());
                        a.cd = st.cd * (.85f + .3f * rng.NextFloat()); a.swing = .45f;
                        if (knock != 0 && sp0 > 5.5f) { fighting = false; wp = p + a.vel / sp0 * 4f; }   // rides on through the man he bowled over
                    }
                }
                else wp = q.brace != 0 && !rout ? p : e.pos.xz;   // a braced block lets the horse come to it
            }
            else if (q.brace != 0 && !rout) wp = p;
            else
            {
                if (W.Flies(a.typ)) { wp = goal; tele = false; }   // gate 3: straight over the wall
                else wp = W.Route(ref a, p, goal, gWall, q.ladder, lad, pass, lvl, q.gap != 0, !ladderBusy, out tele);
                if (rout) spd *= 1.15f;
                else if (q.order != (byte)Ord.Assault) spd = min(st.speed * rn, q.speed * rn * (distance(p, goal) > 2.5f ? 1.5f : 1f));
                spd *= (.9f + .2f * h2) * max(go, distance(p, goal) > 30f ? 1f : 0f);   // a ripple from the front rank back; stragglers far behind just come
                if (rubble) spd *= .28f;   // clambering over a slope of loose masonry
                if (outer && a.team == 0 && abs(p.y - (W.WallZ - OuterGap)) < 1.4f && abs(p.x - W.GateX) > 6f && abs(p.x) < 152f) spd *= .22f;   // over the outer wall
            }

            if (a.cls == 2 && a.team == 0 && a.ammo < W.Quiver && distance(p, float2(W.SupplyX, W.SupplyZ)) < 45f) a.ammo = min(W.Quiver, a.ammo + 3f * dt); // arrow wagons
            if (a.cls == 2 && q.fire != 0 && q.target >= 0 && !fighting && !rout && a.cd <= 0 && a.ammo >= 1f && W.Shoots(a.typ))
            {
                // aim at one soldier of the target squad; error grows with range
                int m0 = memStart[q.target], mc = memStart[q.target + 1] - m0;
                if (mc > 0)
                {
                    var e = u[mem[m0 + rng.NextInt(mc)]];
                    float d = distance(p, e.pos.xz);
                    if (d < W.RangeOf(a.typ) * (a.onWall != 0 ? 1.3f : 1f) && !(a.onWall != 0 && e.pos.z > W.WallZ + 1.5f))   // gate 3: the wall walk faces out; what is already in the yard is for the yard
                    {
                        float spread = .6f + d * .022f;
                        float2 tp = e.pos.xz + (rng.NextFloat2() - .5f) * 2f * spread;
                        fire[i] = float4(tp.x, e.pos.y, tp.y, (a.onWall != 0 ? (e.typ == (byte)Tp.Harpy ? .625f : 1.25f) : 1f) * W.ShotMul(a.typ));   // gate 3: harpies fly high over the wall walk: its arrows do half (the yard's bowmen are the answer)
                        a.ammo -= 1f;
                        a.cd = W.ShotCd(a.typ) + rng.NextFloat() * 1.4f; a.swing = .6f; a.yaw = atan2(tp.x - p.x, tp.y - p.y);
                    }
                }
            }

            if (!tele)
            {
                float2 to = wp - p; float dw = length(to);
                float2 des = fighting || dw < .05f ? float2(0) : to / dw * min(spd, dw * 2.5f);
                if (fighting && best >= 0) { float2 toE = normalizesafe(u[best].pos.xz - p); des = toE * (sin(t * 2.2f + h1 * 6.3f) * .55f); }   // the press: shove in, give back
                a.vel = lerp(a.vel, des, saturate(dt * 6f));
                float2 mv = (a.vel + push * 4f) * dt; float ml = length(mv);
                if (ml > 9.5f * dt) mv *= 9.5f * dt / ml;   // a crush can shove a man, never through a wall in one step
                float2 np = p + mv;
                bool holdBack = hold && a.team == 1 && q.sel == 0 && a.cls != 3;   // the autopilot holds the inner lip, never feeds the rubble
                float roll = rng.NextFloat();
                if (Bl(np, p, a, holdBack, roll) && !Bl(p, p, a, holdBack, roll))
                {
                    float2 n1 = float2(np.x, p.y), n2 = float2(p.x, np.y);
                    np = !Bl(n1, p, a, holdBack, roll) ? n1 : !Bl(n2, p, a, holdBack, roll) ? n2 : p;
                }
                a.pos = float3(np.x, a.onWall != 0 ? W.WallTop : W.Height(np.x, np.y), np.y);
                float sp = length(a.vel);
                a.phase += dt * sp * 2.4f;
                if (!fighting && a.swing <= 0)
                {
                    float ty = sp > .4f ? atan2(a.vel.x, a.vel.y) : atan2(q.fwd.x, q.fwd.y);
                    a.yaw = W.LerpAngle(a.yaw, ty, saturate(dt * 6f));
                }
            }
            o[i] = a;
        }

        // walls, towers, the shut gate; and a full breach: a man at its mouth waits his turn (the rubble holds only so many)
        bool Bl(float2 to, float2 from, Unit a, bool holdBack, float roll)
        {
            if (W.Flies(a.typ)) return abs(to.x) > W.Map || abs(to.y) > W.Map;   // gate 3: wings
            if (W.Blocked(to, a.team, a.onWall, lvl, gateOpen)) return true;
            if (a.onWall != 0 || abs(from.y - W.WallZ) < W.WallHT || abs(to.y - W.WallZ) >= W.WallHT) return false;
            int n = (int)pass[0];
            for (int k = 0; k < n; k++)
            {
                if (abs(to.x - pass[1 + 2 * k]) > pass[2 + 2 * k] + .3f) continue;
                return holdBack || roll >= adm[k];
            }
            return false;
        }
    }

    static bool InRubble(Unit a, NativeArray<byte> lvl)
    {
        if (a.onWall != 0 || a.state != 0 || abs(a.pos.z - W.WallZ) > 3f || abs(a.pos.x) > 159.5f) return false;
        byte l = lvl[W.Col(a.pos.x)]; return l != 255 && l <= 1;
    }

    [BurstCompile(CompileSynchronously = true)]
    struct ArrowJob : IJobParallelFor
    {
        public NativeArray<Arrow> ar;
        [ReadOnly] public NativeArray<Unit> u;
        [ReadOnly] public NativeArray<byte> lvl;
        [ReadOnly] public NativeArray<int> cs, ci;
        [WriteOnly] public NativeArray<int> hit;
        [WriteOnly] public NativeArray<float> dmg;
        public float dt; public uint seed;

        public void Execute(int k)
        {
            hit[k] = -1; dmg[k] = 0;
            var r = ar[k];
            if (r.state == 0) return;
            r.life += dt;
            if (r.state == 2) { if (r.life > 5f) r.state = 0; ar[k] = r; return; }
            float3 p0 = r.pos;
            r.vel.y -= 9.81f * dt; r.pos += r.vel * dt;
            if (r.team == 0 && abs(r.pos.z - W.WallZ) < W.WallHT && abs(r.pos.x) < W.WallHX && r.pos.y < WallTopAt(r.pos.x) + .1f) { r.state = 2; r.life = 0; }
            else
            {
                float g = W.Height(r.pos.x, r.pos.z);
                if (r.pos.y <= g) { r.pos.y = g; r.state = 2; r.life = 0; }
                else if (r.vel.y < 0)
                {
                    int j = HitTest(lerp(p0, r.pos, 1f / 3f), r.team);   // three samples per step: no tunnelling
                    if (j < 0) j = HitTest(lerp(p0, r.pos, 2f / 3f), r.team);
                    if (j < 0) j = HitTest(r.pos, r.team);
                    if (j >= 0)
                    {
                        var b = u[j]; var rng = Random.CreateFromIndex(seed + (uint)k * 31u);
                        float d = W.ArrowDmg * r.mul * (1 - W.S(b.typ).armor * (1 - W.Pierce(r.typ))) * (.75f + .5f * rng.NextFloat());
                        float2 from = -normalizesafe(r.vel.xz);
                        if (W.Shield(b.typ) && dot(float2(sin(b.yaw), cos(b.yaw)), from) > .3f && rng.NextFloat() < (r.typ == (byte)Tp.Crossbow ? .2f : .55f)) d = 0; // shield (a bolt goes through more often)
                        if (b.onWall != 0 && r.vel.z > 0 && rng.NextFloat() < .8f) d = 0;                                                  // merlon cover
                        if (b.typ == (byte)Tp.Skeleton) d *= .5f;                                                                          // gate 3: arrows pass between the ribs; the dead walk on to the wall foot and the oil
                        else if (b.typ == (byte)Tp.Harpy) d *= 2.5f;                                                                       // gate 3: a harpy is all wing: arrows bring her down
                        if (b.cls == 6) d *= b.pos.z > W.WallZ - 12f ? .3f : .45f;                                                          // ram shed roof / catapult pavises
                        hit[k] = j; dmg[k] = d; r.state = 2; r.life = 3.5f;
                    }
                }
            }
            if (abs(r.pos.x) > 260f || abs(r.pos.z) > 260f || r.life > 9f) r.state = 0;
            ar[k] = r;
        }

        float WallTopAt(float x) { byte l = lvl[W.Col(x)]; return l == 255 ? W.WallTop : l * 1.5f; }

        int HitTest(float3 p, byte team)
        {
            int cx = W.CellX(p.x), cz = W.CellX(p.z);
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= W.GridN || z >= W.GridN) continue;
                    int c = z * W.GridN + x;
                    for (int n = cs[c]; n < cs[c + 1]; n++)
                    {
                        int j = ci[n]; var b = u[j];
                        if (b.team == team || b.state == 2) continue;
                        bool cav = b.cls == 3;
                        float3 d = p - (b.pos + float3(0, cav ? 1.6f : .9f, 0));
                        float rad = cav ? .7f : .42f;
                        if (abs(d.y) < (cav ? 1.1f : 1f) && lengthsq(d.xz) < rad * rad) return j;
                    }
                }
            return -1;
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct ApplyJob : IJob
    {
        public NativeArray<Unit> u; public int fastLad;
        public NativeArray<Arrow> ar;
        [ReadOnly] public NativeArray<int> hitT, arHit;
        [ReadOnly] public NativeArray<float> hitD, arDmg;
        [ReadOnly] public NativeArray<byte> hitF;
        [ReadOnly] public NativeArray<float4> fire;
        public NativeArray<int> loss, flank, cursor, kills;
        [ReadOnly] public NativeArray<float2> lad;
        public NativeArray<float> ladBusy;
        public float time;

        public void Execute()
        {
            // one climber per ladder every 2.2 s
            for (int i = 0; i < u.Length; i++)
            {
                var a = u[i];
                if (a.state != 1 || a.climb > -50f) continue;
                int k = 0; for (int n = 1; n < lad.Length; n++) if (abs(lad[n].x - a.pos.x) < abs(lad[k].x - a.pos.x)) k = n;
                if (ladBusy[k] > time) { a.state = 0; a.climb = 0; }
                else { a.climb += 100f; ladBusy[k] = time + (k == fastLad ? .5f : 2.2f); }   // the siege tower's bridge takes men fast
                u[i] = a;
            }
            for (int i = 0; i < u.Length; i++) if (hitT[i] >= 0) Damage(hitT[i], hitD[i], hitF[i], 2);
            for (int k = 0; k < ar.Length; k++) if (arHit[k] >= 0) Damage(arHit[k], arDmg[k], (byte)(u[arHit[k]].team == 0 ? 1 : 0), 0); // arrows shake attackers in the open; defenders have walls
            int c = cursor[0];
            for (int i = 0; i < u.Length; i++)
            {
                var f = fire[i];
                if (f.w <= 0 || u[i].state == 2) continue;
                int tries = 0;
                while (ar[c].state != 0 && tries++ < ar.Length) c = (c + 1) % ar.Length;
                if (tries >= ar.Length) break;
                float3 o = u[i].pos + float3(0, 1.6f, 0);
                float3 t = float3(f.x, f.y + .9f, f.z);
                float T = clamp(distance(o.xz, t.xz) / 38f, .6f, 3.2f);
                float2 vxz = (t.xz - o.xz) / T;
                ar[c] = new Arrow { mul = f.w, pos = o, vel = float3(vxz.x, (t.y - o.y + .5f * 9.81f * T * T) / T, vxz.y), team = u[i].team, typ = u[i].typ, state = 1, sq = (short)(u[i].squad + 1) };
                c = (c + 1) % ar.Length;
            }
            cursor[0] = c;
        }

        void Damage(int j, float d, byte fl, int kind)
        {
            var b = u[j];
            if (b.state == 2 || d <= 0) return;
            b.hp -= d;
            if ((fl & 3) > 0) flank[b.squad]++;
            if ((fl & 0x80) != 0 && b.state == 0) { b.stun = max(b.stun, 1.6f + (j % 7) * .15f); flank[b.squad] += 3; kills[4 + b.team]++; }   // bowled over: shaken
            if (b.hp <= 0)
            {
                if (b.state == 1) b.pos.y = W.Height(b.pos.x, b.pos.z);
                b.state = 2; b.deadT = 0; loss[b.squad]++; kills[kind + b.team]++;
            }
            u[j] = b;
        }
    }
}
