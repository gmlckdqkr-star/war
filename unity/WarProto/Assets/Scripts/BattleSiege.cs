using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;
using Random = Unity.Mathematics.Random;

// Siege layer: destructible curtain wall (per-column HP), catapults, battering ram and gate, ladder rebuilding,
// and the defender autopilot's answers to them (plug breaches, man the gatehouse, counter-battery, sorties).
public partial class BattleSim
{
    public NativeArray<byte> lvl;      // standing rows per wall column (255 = tower or gate column, never falls)
    public NativeArray<float> pass;    // [0] = count, then (x, half width) of each ground opening: rubble gaps, broken gate
    public float[] colHp, colMax;
    public float gateHp = W.GateHp, gateMax = W.GateHp; public bool gateOpen; public float gateOpenT = -1, firstBreachT = -1;
    public int spareLadders = 4, laddersBuilt, breaches, stonesFired, stonesOnWall, stoneKills, gateKills, enginesBurnt;
    public readonly List<int2> fallen = new List<int2>();   // (column,row) blocks knocked off; the view drains this
    public readonly List<float3> impacts = new List<float3>(); // stone landings, for dust (the view drains this; capped when nobody does)
    public struct Engine { public float2 pos, aim; public int squad; public byte kind, state, shots; public float reload, burn, swing; } // kind 1 catapult, 2 ram; state 1 destroyed
    public struct Stone { public float3 from, to; public float t0, T; }
    public Engine[] eng = new Engine[0];
    public readonly List<Stone> stones = new List<Stone>();
    bool[] ladBuilding; float[] ladBuild; public int[] ladCarry;
    Random srng;
    public const float StoneT = 4.2f;

    void BuildSiege()
    {
        lvl = new NativeArray<byte>(W.Cols, Allocator.Persistent); adm = new NativeArray<float>(W.Cols + 2, Allocator.Persistent); where = new byte[N];
        pass = new NativeArray<float>(2 * W.Cols + 4, Allocator.Persistent);
        colHp = new float[W.Cols]; colMax = new float[W.Cols];
        for (int c = 0; c < W.Cols; c++)
        {   // campaign: reinforced sections hold more, unmended damage carries over (fewer rows standing), towers never fall
            bool solid = !Campaign.Wallable(camp, c);
            colMax[c] = solid ? W.ColHp : Campaign.ColMax(camp, c);
            colHp[c] = solid ? 0 : camp == null ? colMax[c] : Campaign.ColNow(camp, c);
            lvl[c] = (byte)(solid ? 255 : Campaign.Rows(colHp[c], colMax[c]));
        }
        gateMax = Campaign.GateMax(camp); gateHp = camp == null ? W.GateHp : max(1f, Campaign.GateNow(camp));
        int L = lad.Length;
        ladBuilding = new bool[L]; ladBuild = new float[L]; ladCarry = new int[L];
        for (int k = 0; k < L; k++) ladCarry[k] = -1;
        srng = new Random(seed * 7u + 3u);
        var list = new List<Engine>();
        for (int s = 0; s < S; s++)
        {
            var q = sq[s]; if (q.engine == 0) continue;
            var g = new Engine { squad = s, kind = q.engine, reload = 4f + list.Count * 3f };
            if (q.engine == 1) { g.pos = q.anchor + float2(0, 3.5f); g.aim = float2(q.anchor.x, W.WallZ); }
            else { g.pos = q.anchor + float2(0, 3.5f); g.aim = float2(W.GateX, W.WallZ); }
            list.Add(g);
        }
        eng = list.ToArray();
        UpdatePasses();
    }

    void DisposeSiege() { if (lvl.IsCreated) { lvl.Dispose(); pass.Dispose(); adm.Dispose(); } }

    public float WallH(float x) { byte l = lvl[W.Col(x)]; return l == 255 ? W.WallTop : l * 1.5f; }
    public int EngineOf(int s) { for (int e = 0; e < eng.Length; e++) if (eng[e].squad == s) return e; return -1; }
    int CrewAt(int e) { var g = eng[e]; int n = 0; for (int m = memStart[g.squad]; m < memStart[g.squad + 1]; m++) if (distance(u[mem[m]].pos.xz, g.pos) < 9f) n++; return n; }
    public bool EngineWorks(int e) { var g = eng[e]; var q = sq[g.squad]; return g.state == 0 && q.alive >= 2 && q.order != (byte)Ord.Rout; }

    // A breach is a slope of loose masonry the width of the fallen columns: only so many men fit inside the wall's
    // thickness at once. Men at its mouth queue: each frame the free places are shared out among those waiting
    // (UnitJob refuses the step into the rubble to the others, so they stand and wait their turn).
    public NativeArray<float> adm;
    int[] gOcc = new int[W.Cols + 2], gWait = new int[W.Cols + 2];
    public int GapCap(int p) => max(3, (int)(pass[2 + 2 * p] * 2f / .9f) * 3);
    void GapAdmit()
    {
        int np = (int)pass[0]; if (np == 0) return;
        System.Array.Clear(gOcc, 0, np); System.Array.Clear(gWait, 0, np);
        for (int i = 0; i < N; i++)
        {
            var a = u[i];
            if (a.state != 0 || a.onWall != 0) continue;
            float dz = abs(a.pos.z - W.WallZ); if (dz > W.WallHT + 2f) continue;
            for (int p = 0; p < np; p++)
            {
                if (abs(a.pos.x - pass[1 + 2 * p]) > pass[2 + 2 * p] + .3f) continue;
                if (dz < W.WallHT) gOcc[p]++;
                else if (!(autoDefend && a.team == 1 && sq[a.squad].sel == 0 && a.cls != (byte)Cls.Cavalry)) gWait[p]++;
                break;
            }
        }
        for (int p = 0; p < np; p++) { int free = GapCap(p) - gOcc[p]; adm[p] = free <= 0 ? 0 : min(1f, free / max(1f, gWait[p])); }
    }
    public int GapOcc(int p) => gOcc[p];

    // How attackers got inside: over the wall (ladders, stairs), through a rubble gap, through the broken gate, or
    // anywhere else (which would be a bug: the test reports it).
    byte[] where;   // 0 outside on the ground, 1 on the wall or a ladder, 2 inside on the ground
    public int entWall, entGap, entGate, entBad;
    void TrackEntries()
    {
        int np = (int)pass[0];
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.team != 0 || a.state == 2) continue;
            byte w = a.state == 1 || a.onWall != 0 ? (byte)1 : a.pos.z > W.WallZ + W.WallHT ? (byte)2 : a.pos.z < W.WallZ - W.WallHT ? (byte)0 : where[i];
            if (w == 2 && where[i] != 2)
            {
                if (where[i] == 1) entWall++;
                else if (gateOpen && abs(a.pos.x - W.GateX) < W.GateHW + .5f) entGate++;
                else
                {
                    bool gap = false;
                    for (int p = 0; p < np; p++) if (abs(a.pos.x - pass[1 + 2 * p]) <= pass[2 + 2 * p] + 1.5f) gap = true;
                    if (gap) entGap++; else entBad++;
                }
            }
            where[i] = w;
        }
    }

    // a squad deliberately posted over the gate (wall order with its post on the gatehouse) drops stones on the ram
    static bool Posted(Squad q) => q.wall != 0 && abs(q.dest.x - W.GateX) < W.GateHW + 3f;

    void Siege(float dt)
    {
        TrackEntries();
        for (int e = 0; e < eng.Length; e++)
        {
            var g = eng[e]; var q = sq[g.squad];
            g.swing = max(0, g.swing - dt);
            if (g.state == 1) { eng[e] = g; continue; }
            int crew = CrewAt(e);
            bool manned = crew >= 2 && q.order != (byte)Ord.Rout;
            if (!manned)
            {   // defenders standing at an abandoned engine set it on fire
                int foes = 0;
                for (int i = 0; i < N; i++) { var a = u[i]; if (a.team == 1 && a.state == 0 && a.onWall == 0 && distancesq(a.pos.xz, g.pos) < 25f) { foes++; break; } }
                if (foes > 0) { g.burn += dt; if (g.burn > 3f) { g.state = 1; enginesBurnt++; } }
            }
            if (g.kind == 1)
            {
                if (manned && time > 20f) g.reload -= dt * min(crew, 6) / 6f;
                if (manned && g.reload <= 0 && FireStone(ref g)) g.reload = 14f;
            }
            else if (manned && !gateOpen)
            {
                g.pos = q.centroid + float2(0, 3.5f); g.pos.y = min(g.pos.y, W.WallZ - W.WallHT - 1f);
                if (distance(g.pos, float2(W.GateX, W.WallZ - W.WallHT - 1.5f)) < 3f)
                {
                    g.reload -= dt * min(crew, 12) / 12f;
                    if (g.reload <= 0) { g.reload = 2.5f; g.swing = .6f; gateHp -= 150f; if (gateHp <= 0) OpenGate(); }
                }
            }
            eng[e] = g;
        }
        for (int k = stones.Count - 1; k >= 0; k--) if (time >= stones[k].t0 + stones[k].T) { Impact(stones[k].to); stones.RemoveAt(k); }
        if (!gateOpen) GateDrop(dt);
    }

    // Aim at the weakest standing column of the engine's sector: concentrated hits open a breach.
    bool FireStone(ref Engine g)
    {
        int c0 = W.Col(g.aim.x), best = -1; float bh = 1e9f;
        for (int c = max(0, c0 - 2); c <= min(W.Cols - 1, c0 + 2); c++) if (!W.SolidCol(c) && colHp[c] > 0 && colHp[c] < bh) { bh = colHp[c]; best = c; }
        if (best < 0) return false;
        float tri() => srng.NextFloat() + srng.NextFloat() - 1f;
        // ranging in: the first shots fall wide (short, long, to the side); each one corrects the next
        float wide = max(0, 3 - g.shots) * 2.2f; g.shots = (byte)min(250, g.shots + 1);
        float2 t = float2(W.ColX(best) + tri() * (1.6f + wide), W.WallZ + tri() * (2.0f + wide * 1.5f));
        float3 from = float3(g.pos.x, W.Height(g.pos.x, g.pos.y) + 5f, g.pos.y);
        bool onWall = abs(t.y - W.WallZ) < W.WallHT + .2f && abs(t.x) < 159.5f;
        float3 to = float3(t.x, onWall ? WallH(t.x) : W.Height(t.x, t.y), t.y);
        stones.Add(new Stone { from = from, to = to, t0 = time, T = StoneT });
        g.swing = 1f; stonesFired++;
        return true;
    }

    void Impact(float3 p)
    {
        if (impacts.Count < 64) impacts.Add(p);
        if (abs(p.z - W.WallZ) < W.WallHT + .2f && abs(p.x) < 159.5f)
        {
            int c = W.Col(p.x);
            if (!W.SolidCol(c) && colHp[c] > 0) { stonesOnWall++; HitCol(c, 260f); if (c > 0) HitCol(c - 1, 70f); if (c < W.Cols - 1) HitCol(c + 1, 70f); }
        }
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.state == 2) continue;
            float d = distance(a.pos.xz, p.xz); if (d > 3.5f || abs(a.pos.y - p.y) > 3f) continue;
            a.hp -= 25f + 75f * (1f - d / 3.5f);
            if (a.hp <= 0) { if (a.state == 1) a.pos.y = W.Height(a.pos.x, a.pos.z); a.state = 2; a.deadT = 0; loss[a.squad]++; stoneKills++; }
            u[i] = a;
        }
    }

    void HitCol(int c, float dmg)
    {
        if (W.SolidCol(c) || lvl[c] == 255 || colHp[c] <= 0) return;
        colHp[c] = max(0, colHp[c] - dmg);
        int rows = Campaign.Rows(colHp[c], colMax[c]);
        int old = lvl[c];
        if (rows >= old) return;
        for (int r = old - 1; r >= rows; r--) fallen.Add(int2(c, r));
        lvl[c] = (byte)rows;
        if (old == 5)
        {   // the wall walk is cut: whoever stood there falls
            for (int i = 0; i < N; i++)
            {
                var a = u[i]; if (a.state != 0 || a.onWall == 0 || W.Col(a.pos.x) != c) continue;
                float z = a.team == 1 ? W.WallZ + 3f : W.WallZ - 3f;
                a.onWall = 0; a.pos = float3(a.pos.x, W.Height(a.pos.x, z), z); a.vel = 0;
                a.hp -= 20f + 20f * srng.NextFloat();
                if (a.hp <= 0) { a.state = 2; a.deadT = 0; loss[a.squad]++; stoneKills++; }
                u[i] = a;
            }
        }
        if (rows < 5)
            for (int k = 0; k < lad.Length; k++)
                if (lad[k].y > 0 && abs(lad[k].x - W.ColX(c)) < 1.6f) Topple(k, true);  // the ladder loses its wall
        UpdatePasses();
    }

    void UpdatePasses()
    {
        int n = 0, c = 0;
        while (c < W.Cols)
        {
            if (lvl[c] != 255 && lvl[c] <= 1)
            {
                int c1 = c; while (c1 + 1 < W.Cols && lvl[c1 + 1] != 255 && lvl[c1 + 1] <= 1) c1++;
                pass[1 + 2 * n] = (W.ColX(c) + W.ColX(c1)) * .5f; pass[2 + 2 * n] = (c1 - c + 1); n++;
                c = c1 + 1;
            }
            else c++;
        }
        if (gateOpen) { pass[1 + 2 * n] = W.GateX; pass[2 + 2 * n] = W.GateHW - .6f; n++; }
        int gaps = n - (gateOpen ? 1 : 0);
        if (gaps > breaches) { breaches = gaps; if (firstBreachT < 0) firstBreachT = time; }
        pass[0] = n;
    }

    void OpenGate() { gateOpen = true; gateHp = 0; gateOpenT = time; UpdatePasses(); }

    // Defenders on the gatehouse drop stones on whoever stands at the gate.
    void GateDrop(float dt)
    {
        int top = 0, below = 0;
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.state != 0) continue;
            if (a.team == 1 && a.onWall != 0 && abs(a.pos.x - W.GateX) < W.GateHW && Posted(sq[a.squad])) top++;   // only men told to man the gatehouse
            else if (a.team == 0 && a.onWall == 0 && abs(a.pos.x - W.GateX) < 6f && a.pos.z > W.WallZ - 9f && a.pos.z < W.WallZ) below++;
        }
        if (top == 0 || below == 0) return;
        int pick = srng.NextInt(below), n = 0;
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.state != 0 || a.team != 0 || a.onWall != 0 || abs(a.pos.x - W.GateX) >= 6f || a.pos.z <= W.WallZ - 9f || a.pos.z >= W.WallZ) continue;
            if (n++ != pick) continue;
            a.hp -= min(top, 12) * 4f * dt;
            if (a.hp <= 0) { a.state = 2; a.deadT = 0; loss[a.squad]++; gateKills++; }
            u[i] = a; break;
        }
    }

    // ---------------- ladder rebuilding (attackers) ----------------
    float2 Workshop(int k) => float2(clamp(LadderX[k] * .5f, -90f, 90f), 22f);

    bool Rebuild(int s, int k)
    {
        if (!ladBuilding[k]) { if (spareLadders <= 0) return false; spareLadders--; ladBuilding[k] = true; ladBuild[k] = 0; }
        var q = sq[s]; float2 w = Workshop(k);
        int near = 0; for (int n = memStart[s]; n < memStart[s + 1]; n++) if (distance(u[mem[n]].pos.xz, w) < 9f) near++;
        if (near >= max(3, q.alive / 3)) { ladBuild[k] += .5f; if (ladBuild[k] >= 20f) FinishLadder(k, s); }
        else if (q.order != (byte)Ord.Move || distance(q.dest, w) > 1f) { if (!(q.order == (byte)Ord.Idle && distance(q.centroid, w) < 6f)) OrderMove(s, w, float2(0, 1), 10, false); }
        return true;
    }

    void FinishLadder(int k, int s)
    {
        ladBuilding[k] = false; ladHits[k] = 0; laddersBuilt++;
        var l = lad[k]; l.y = 0; l.x = IntactX(l.x, k); lad[k] = l;
        ladDownT[k] = time; ladCarry[k] = s;
    }

    // nearest standing wall column for a ladder (no towers, no breaches, not on top of another ladder)
    float IntactX(float x, int self)
    {
        float best = x, bd = 1e9f;
        for (int c = 0; c < W.Cols; c++)
        {
            if (lvl[c] != 5) continue; float cx = W.ColX(c);
            bool clash = false; for (int k = 0; k < lad.Length; k++) if (k != self && lad[k].y >= 0 && abs(lad[k].x - cx) < 4f) clash = true;
            if (clash) continue;
            float d = abs(cx - x); if (d < bd) { bd = d; best = cx; }
        }
        return best;
    }

    public bool AnyBuilding { get { for (int k = 0; k < lad.Length; k++) if (ladBuilding[k]) return true; return false; } }
    public float BuildProgress(int k) => ladBuilding[k] ? ladBuild[k] / 20f : 0f;

    bool SiegeAlive()
    {
        for (int e = 0; e < eng.Length; e++) if (EngineWorks(e) && (eng[e].kind == 1 || !gateOpen)) return true;
        return false;
    }

    // ---------------- defender autopilot: answers to the siege ----------------
    readonly int[] gapDef = { -1, -1, -1, -1, -1, -1, -1, -1 };
    readonly float[] gapX = new float[8];
    int gateDef = -1;
    int[] archOn;

    public bool Plugging(int s) => Array.IndexOf(gapDef, s) >= 0;
    bool Busy(int s) => Array.IndexOf(ladDef, s) >= 0 || Array.IndexOf(gapDef, s) >= 0;

    // swords plug breaches (sword beats spear, and the stormers are mostly swords); spears keep the ladder tops (they push ladders off)
    int FreeHolder(float2 at, byte prefer, bool steal = true)
    {
        int d = -1; float bd = 1e9f;
        for (int s = 0; s < S; s++)
        {
            var r = sq[s];
            if (!Holder(r) || Busy(s) || r.sel != 0) continue;
            float dd = distance(r.centroid, at) - (r.cls == prefer ? 25f : 0f);
            if (dd < bd) { bd = dd; d = s; }
        }
        if (steal && (d < 0 || sq[d].cls != prefer))
        {   // a breach outranks a ladder: pull a squad of the right kind off the quietest ladder that has one
            int pk = -1; float pt = 1e9f;
            for (int n = 0; n < lad.Length; n++) if (ladDef[n] >= 0 && sq[ladDef[n]].cls == prefer && threat[n] < pt) { pt = threat[n]; pk = n; }
            if (pk >= 0) { int r = ladDef[pk]; ladDef[pk] = -1; return r; }
        }
        if (d >= 0 || !steal) return d;
        // everyone is busy: take the holder of the quietest ladder
        int qk = -1; float qt = 1e9f;
        for (int n = 0; n < lad.Length; n++) if (ladDef[n] >= 0 && threat[n] < qt) { qt = threat[n]; qk = n; }
        if (qk < 0) return -1;
        d = ladDef[qk]; ladDef[qk] = -1; return d;
    }

    // Plug every opening from the inside, a few ranks deep; man the gatehouse while the ram works the gate.
    void DefendOpenings()
    {
        int np = (int)pass[0];
        for (int g = 0; g < gapDef.Length; g++) if (gapDef[g] >= 0 && !Holder(sq[gapDef[g]])) gapDef[g] = -1;
        for (int p = 0; p < np; p++)
        {
            float x = pass[1 + 2 * p], hw = pass[2 + 2 * p];
            // pressure at this opening: attackers outside in front of it, or already climbing through
            int press = 0;
            for (int s = 0; s < S; s++) { var r = sq[s]; if (r.team == 0 && r.alive > 0 && r.order != (byte)Ord.Rout && r.cy < 5f && abs(r.centroid.x - x) < 30f && abs(r.centroid.y - W.WallZ) < 35f) press += r.alive; }
            int want = press > 60 ? 3 : 2, have = 0;
            // a thinned plug is topped up: a squad under a third strength stops counting
            for (int g = 0; g < gapDef.Length; g++) if (gapDef[g] >= 0 && abs(gapX[g] - x) < 4f && sq[gapDef[g]].alive * 3 < sq[gapDef[g]].size) want++;
            for (int g = 0; g < gapDef.Length; g++) if (gapDef[g] >= 0 && abs(gapX[g] - x) < 4f) { gapX[g] = x; have++; }
            while (have < want)
            {
                int free = Array.IndexOf(gapDef, -1); if (free < 0) break;
                int d = FreeHolder(float2(x, W.WallZ + 5f), (byte)Cls.Sword, have < 2); if (d < 0) break;
                gapDef[free] = d; gapX[free] = x; have++;
            }
            int rank = 0;
            for (int g = 0; g < gapDef.Length; g++)
            {
                if (gapDef[g] < 0 || abs(gapX[g] - x) >= 4f) continue;
                int s = gapDef[g]; var q = sq[s];
                // attackers already through: go at them; otherwise a line hugging the inner face, wider than the gap
                float2 plug = float2(x, W.WallZ + 3.3f + rank * 5f); rank++;
                int foe = NearestSquad(0, plug, r => r.centroid.y > W.WallZ + 1f && r.cy < 5f && r.order != (byte)Ord.Rout, 14f);
                if (foe >= 0) { if (q.order != (byte)Ord.Attack || q.target != foe) OrderAttack(s, foe); }
                else if (q.order == (byte)Ord.Attack || distance(q.dest, plug) > 1.5f)
                    OrderMove(s, plug, float2(0, -1), clamp((int)round((hw * 2f + 9f) / 1.3f), 8, 14), false);
            }
        }
        // gatehouse: the nearest wall archers shift over the gate and drop stones on the ram while still shooting
        int ram = -1; for (int e = 0; e < eng.Length; e++) if (eng[e].kind == 2 && EngineWorks(e)) ram = e;
        bool need = !gateOpen && ram >= 0 && distance(sq[eng[ram].squad].centroid, float2(W.GateX, W.WallZ)) < 45f;
        if (gateDef >= 0 && (!need || sq[gateDef].alive < 6 || sq[gateDef].order == (byte)Ord.Rout || sq[gateDef].sel != 0)) gateDef = -1;
        if (need && gateDef < 0) gateDef = NearestSquad(1, float2(W.GateX, W.WallZ), r => r.cls == (byte)Cls.Archer && W.Shoots(r.typ) && r.cy > 5f && r.alive >= 6 && r.order != (byte)Ord.Rout && r.sel == 0, 60f);
        if (gateDef >= 0)
        {
            var q = sq[gateDef]; float2 post = float2(W.GateX, W.WallZ - .9f);
            if (distance(q.anchor, post) > 3f && (q.order != (byte)Ord.Move || distance(q.dest, post) > 1.5f)) OrderMove(gateDef, float2(W.GateX, W.WallZ), float2(0, -1), 12, true);
        }
        // counter-battery: one wall archer squad per working catapult
        if (archOn == null) archOn = new int[S];
        for (int s = 0; s < S; s++) archOn[s] = -1;
        for (int e = 0; e < eng.Length; e++)
        {
            if (eng[e].kind != 1 || !EngineWorks(e)) continue;
            float2 c = sq[eng[e].squad].centroid; int b = -1; float bd = W.Range * 1.3f;
            for (int s = 0; s < S; s++)
            {
                var r = sq[s];
                if (r.team != 1 || r.cls != (byte)Cls.Archer || !W.Shoots(r.typ) || r.alive == 0 || r.cy < 5f || r.sel != 0 || r.order == (byte)Ord.Rout || archOn[s] >= 0) continue;
                float d = distance(r.centroid, c); if (d < bd) { bd = d; b = s; }
            }
            if (b >= 0) archOn[b] = eng[e].squad;
        }
    }

    // Cavalry sortie target: a catapult crew with no enemy horse or foot close by, else an abandoned catapult to burn.
    int SortieEngine(Squad cav, out float2 burnAt)
    {
        burnAt = 0;
        for (int e = 0; e < eng.Length; e++)
        {
            var g = eng[e]; if (g.kind != 1 || g.state != 0) continue;
            if (distance(g.pos, float2(W.GateX, W.WallZ)) > 150f) continue;
            bool safe = NearestSquad(0, g.pos, r => r.cls == (byte)Cls.Cavalry && r.order != (byte)Ord.Rout, 120f) < 0
                     && NearestSquad(0, g.pos, r => (r.cls == (byte)Cls.Spear || r.cls == (byte)Cls.Sword) && r.order != (byte)Ord.Rout, 50f) < 0
                     && NearestSquad(0, g.pos, r => r.cls == (byte)Cls.Archer && r.order != (byte)Ord.Rout && r.ammo >= 1f, 70f) < 0;
            if (cav.alive < 20) continue;
            if (!safe) continue;
            if (EngineWorks(e)) return g.squad;
            burnAt = g.pos; return -2;
        }
        return -1;
    }
}
