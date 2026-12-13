using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;
using Random = Unity.Mathematics.Random;

// Pure simulation (no UnityEngine objects) so it runs in play mode and in batchmode tests alike.
public class BattleSim : IDisposable
{
    public NativeArray<Unit> u, u2;
    public NativeArray<Squad> sq;
    public NativeArray<Arrow> ar;
    public NativeArray<float2> lad;
    NativeArray<int> cs, ci, cc, hitT, arHit, loss, flank, cursor; public NativeArray<int> kills; NativeArray<float> ladBusy;
    NativeArray<float> hitD, arDmg;
    NativeArray<byte> hitF;
    NativeArray<float4> fire;
    public int N, S;
    public const int A = 4096;
    public float time;
    uint frame;
    public bool autoDefend;            // defender autopilot (tests / demo only; the player commands defenders)
    public int outcome;                // 0 running, 1 defenders win, 2 attackers win
    public int inKeep;
    public readonly int[] alive = new int[2], fighting = new int[2], start = new int[2];
    public readonly int[] cmdr = { -1, -1 };
    bool[] cmdrDead = new bool[2];
    float thinkT;
    public static readonly float[] LadderX = { -70, -52, -28, -10, 6, 32, 52, 70 };

    struct Def { public byte team, cls; public int size, files, wave, ladder; public float2 pos, fwd; public bool wall; }

    public void Build(float scale = 1f)
    {
        var d = new List<Def>();
        void Add(byte t, Cls c, int n, int size, int files, float x0, float x1, float z, float fz, bool wall = false, int wave = 0)
        {
            for (int k = 0; k < n; k++)
            {
                float x = n == 1 ? (x0 + x1) * .5f : lerp(x0, x1, k / (float)(n - 1));
                d.Add(new Def { team = t, cls = (byte)c, size = size, files = files, pos = float2(x, z), fwd = float2(0, fz), wall = wall, wave = wave, ladder = -1 });
            }
        }
        int R(int n) => max(1, (int)round(n * scale));
        // Attackers (team 0) face north.
        Add(0, Cls.Archer, R(10), 40, 20, -150, 150, 45, 1);
        Add(0, Cls.Ladder, 8, 20, 10, -105, 105, 30, 1);
        Add(0, Cls.Sword, R(7), 50, 10, -120, 120, 15, 1, false, 0);
        Add(0, Cls.Spear, R(5), 50, 10, -90, 90, 0, 1, false, 0);
        Add(0, Cls.Sword, R(7), 50, 10, -120, 120, -20, 1, false, 1);
        Add(0, Cls.Spear, R(5), 50, 10, -90, 90, -35, 1, false, 1);
        Add(0, Cls.Cavalry, R(3), 40, 10, -200, -170, 0, 1);
        Add(0, Cls.Cavalry, R(3), 40, 10, 170, 200, 0, 1);
        Add(0, Cls.Sword, 1, 40, 10, 0, 0, -65, 1);
        Add(0, Cls.Commander, 1, 1, 1, 0, 0, -58, 1);
        // Defenders (team 1) face south.
        foreach (var x in new[] { -60f, -20f, 33f, 60f }) Add(1, Cls.Archer, 1, 40, 14, x, x, W.WallZ - .9f, -1, true);
        Add(1, Cls.Spear, 4, 40, 10, -50, 50, 192, -1);
        Add(1, Cls.Sword, 3, 40, 10, -35, 35, 199, -1);
        Add(1, Cls.Archer, 2, 40, 10, -65, 65, 201, -1);
        Add(1, Cls.Cavalry, 2, 30, 10, -55, 55, 208, -1);
        Add(1, Cls.Sword, 1, 30, 10, 0, 0, 206, -1);
        Add(1, Cls.Commander, 1, 1, 1, 6, 6, 203, -1);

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
        cursor = new NativeArray<int>(1, Allocator.Persistent); kills = new NativeArray<int>(4, Allocator.Persistent); ladBusy = new NativeArray<float>(LadderX.Length, Allocator.Persistent);

        var rng = new Random(12345);
        int ui = 0, ladderK = 0, infK = 0;
        for (int s = 0; s < S; s++)
        {
            var x = d[s]; var st = W.S(x.cls);
            var q = new Squad
            {
                anchor = x.pos, fwd = x.fwd, dest = x.pos, destFwd = x.fwd, centroid = x.pos, team = x.team, cls = x.cls,
                files = x.files, size = x.size, alive = x.size, morale = 75, speed = st.speed * .9f, spacing = x.wall ? 1.05f : st.spacing,
                target = -1, wall = (byte)(x.wall ? 1 : 0), wave = x.wave, engageR = 4, ladder = -1
            };
            if (x.cls == (byte)Cls.Ladder) q.ladder = ladderK++ % LadderX.Length;
            else if (x.team == 0 && (x.cls == (byte)Cls.Sword || x.cls == (byte)Cls.Spear)) q.ladder = infK++ % LadderX.Length;
            sq[s] = q;
            float2 right = float2(x.fwd.y, -x.fwd.x);
            for (int k = 0; k < x.size; k++, ui++)
            {
                int rank = k / x.files, file = k % x.files;
                float2 p = x.pos + right * ((file - (x.files - 1) * .5f) * q.spacing) - x.fwd * rank * q.spacing * 1.1f + (x.wall ? 0 : rng.NextFloat2(-.3f, .3f));
                if (x.wall) p.y = clamp(p.y, W.WallZ - 1f, W.WallZ + 1f);
                u[ui] = new Unit
                {
                    pos = float3(p.x, x.wall ? W.WallTop : W.Height(p.x, p.y), p.y), yaw = atan2(x.fwd.x, x.fwd.y), hp = st.hp,
                    cd = rng.NextFloat(0, 3), phase = rng.NextFloat(0, 6), squad = s, slot = k, team = x.team, cls = x.cls, onWall = (byte)(x.wall ? 1 : 0)
                };
                if (x.cls == (byte)Cls.Commander) cmdr[x.team] = ui;
                start[x.team]++;
            }
        }
        u2.CopyFrom(u);
        SquadUpdate(0);
    }

    public void Dispose()
    {
        if (!u.IsCreated) return;
        u.Dispose(); u2.Dispose(); sq.Dispose(); ar.Dispose(); lad.Dispose(); cs.Dispose(); cc.Dispose(); ci.Dispose();
        hitT.Dispose(); hitD.Dispose(); hitF.Dispose(); fire.Dispose(); arHit.Dispose(); arDmg.Dispose(); loss.Dispose(); flank.Dispose(); cursor.Dispose(); kills.Dispose(); ladBusy.Dispose();
    }

    public void Step(float dt)
    {
        dt = min(dt, .05f);
        if (dt <= 0) return;
        time += dt; frame++;
        thinkT -= dt;
        if (thinkT <= 0) { thinkT = .5f; ThinkAttackers(); if (autoDefend) ThinkDefenders(); }
        var g = new GridJob { u = u, cs = cs, cc = cc, ci = ci }.Schedule();
        var uj = new UnitJob { u = u, o = u2, sq = sq, cs = cs, ci = ci, lad = lad, hitT = hitT, hitD = hitD, hitF = hitF, fire = fire, dt = dt, seed = frame * 2654435761u + 1 }.Schedule(N, 32, g);
        var aj = new ArrowJob { ar = ar, u = u, cs = cs, ci = ci, hit = arHit, dmg = arDmg, dt = dt, seed = frame * 40503u + 7 }.Schedule(A, 128, g);
        new ApplyJob { u = u2, ar = ar, hitT = hitT, hitD = hitD, hitF = hitF, arHit = arHit, arDmg = arDmg, fire = fire, loss = loss, flank = flank, cursor = cursor, kills = kills, lad = lad, ladBusy = ladBusy, time = time }
            .Schedule(JobHandle.CombineDependencies(uj, aj)).Complete();
        (u, u2) = (u2, u);
        SquadUpdate(dt);
    }

    // ---------------- squad level (main thread, ~100 squads) ----------------
    float[] sx, sz, sy; int[] cnt;

    void SquadUpdate(float dt)
    {
        if (cnt == null) { sx = new float[S]; sz = new float[S]; sy = new float[S]; cnt = new int[S]; }
        Array.Clear(sx, 0, S); Array.Clear(sz, 0, S); Array.Clear(sy, 0, S); Array.Clear(cnt, 0, S);
        alive[0] = alive[1] = 0; inKeep = 0;
        for (int i = 0; i < N; i++)
        {
            var a = u[i];
            if (a.state == 2) continue;
            int s = a.squad;
            if (a.slot != cnt[s]) { a.slot = cnt[s]; u[i] = a; }
            cnt[s]++; sx[s] += a.pos.x; sz[s] += a.pos.z; sy[s] += a.pos.y;
            alive[a.team]++;
            if (a.team == 0 && a.onWall == 0 && a.pos.z > 195f && distance(a.pos.xz, float2(W.KeepX, W.KeepZ)) < 22f) inKeep++;
        }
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
            if (q.alive > 0) { q.centroid = float2(sx[s], sz[s]) / q.alive; q.cy = sy[s] / q.alive; }
            // nearest enemy squad / routing friends
            float ne = 1e9f; int routNear = 0;
            for (int o = 0; o < S; o++)
            {
                var r = sq[o];
                if (r.alive == 0 || o == s) continue;
                float dd = distance(q.centroid, r.centroid);
                if (r.team != q.team) ne = min(ne, dd);
                else if (r.order == (byte)Ord.Rout && dd < 40f) routNear++;
            }
            q.combat = (byte)(ne < 30f ? 1 : 0);
            if (q.combat != 0 && q.alive > 0) fighting[q.team] += q.alive;
            int c = cmdr[q.team];
            q.aura = (byte)(c >= 0 && u[c].state != 2 && distance(u[c].pos.xz, q.centroid) < 35f ? 1 : 0);
            // morale
            q.morale -= loss[s] * (q.team == 0 ? 155f : 110f) / q.size + flank[s] * .6f;
            loss[s] = 0; flank[s] = 0;
            if (ne > 40f) q.morale += 3f * dt;
            if (q.aura != 0) q.morale += 3f * dt;
            if (q.combat != 0) q.morale -= min(routNear, 2) * 1.5f * dt;
            q.morale = clamp(q.morale, 0, 100);
            if (q.alive > 0 && q.order != (byte)Ord.Rout && q.morale < 18f) { q.order = (byte)Ord.Rout; q.wall = 0; q.fire = 0; }
            else if (q.order == (byte)Ord.Rout && q.morale > 50f && ne > 40f && q.alive > q.size * .15f)
            { q.order = (byte)Ord.Idle; q.anchor = q.dest = q.centroid; }
            if (q.order == (byte)Ord.Rout && ne > 40f) q.morale += 4f * dt;
            Orders(ref q, dt);
            sq[s] = q;
        }
        if (outcome == 0)
        {
            int defOk = 0, attOk = 0;
            for (int s = 0; s < S; s++) { var q = sq[s]; if (q.order != (byte)Ord.Rout) { if (q.team == 1) defOk += q.alive; else attOk += q.alive; } }
            if (inKeep >= 25 || defOk == 0) outcome = 2;
            else if (attOk < start[0] * .12f) outcome = 1;
        }
    }

    void Orders(ref Squad q, float dt)
    {
        var st = W.S(q.cls);
        q.fire = 0;
        switch ((Ord)q.order)
        {
            case Ord.Idle: q.engageR = q.cls == 2 ? 2.5f : 4f; TurnTo(ref q, q.destFwd, dt); break;
            case Ord.Move:
                q.engageR = 2.5f;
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
                    q.engageR = 2.5f; q.wall = (byte)(q.wall != 0 && q.cy > 5 ? 1 : 0);
                    if (q.wall == 0 && d > W.Range * .9f) StepAnchor(ref q, t.centroid, dt);
                    q.fire = (byte)(d <= W.Range * (q.wall != 0 ? 1.3f : 1f) ? 1 : 0);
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
        float v = q.speed * (lag > 12f ? .35f : 1f);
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
                    int t = NearestSquad(1, q.centroid, r => Outside(r), 60f);
                    if (t < 0) t = NearestSquad(1, q.centroid, r => r.cy > 5f);
                    if (t < 0) t = NearestSquad(1, q.centroid);
                    if (t >= 0 && (q.order != (byte)Ord.Attack || q.target != t)) OrderAttack(s, t);
                    break;
                }
                case Cls.Ladder:
                {
                    var l = lad[q.ladder];
                    if (l.y > 0) { if (q.order != (byte)Ord.Assault) OrderAssault(s, float2(l.x * .3f, 204f)); break; }
                    float2 b = float2(l.x, W.WallZ - 4f);
                    int near = 0;
                    for (int i = 0; i < N; i++) { var a = u[i]; if (a.squad == s && a.state != 2 && distance(a.pos.xz, b) < 7f) near++; }
                    if (near >= max(3, q.alive / 3)) { l.y = 1; lad[q.ladder] = l; OrderAssault(s, float2(l.x * .3f, 204f)); }
                    else if (time > 10f && (q.order != (byte)Ord.Move || distance(q.dest, b) > 1f)) OrderMove(s, b, float2(0, 1), 10, false);
                    break;
                }
                case Cls.Sword:
                case Cls.Spear:
                {
                    if (q.ladder < 0 || time < 12f + q.wave * 35f) break;
                    bool spear = q.cls == (byte)Cls.Spear;
                    int t = NearestSquad(1, q.centroid, r => Outside(r) && (!spear || r.cls == (byte)Cls.Cavalry || true), 70f);
                    if (t >= 0) { if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t); }
                    else if (q.order != (byte)Ord.Assault) OrderAssault(s, float2(LadderX[q.ladder] * .3f, 204f));
                    break;
                }
                case Cls.Cavalry:
                {
                    if (time < 6f) break;
                    int t = NearestSquad(1, q.centroid, r => Outside(r) && r.cls == (byte)Cls.Archer, 160f);
                    if (t < 0) t = NearestSquad(1, q.centroid, r => Outside(r), 120f);
                    if (t >= 0) { if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t); }
                    else
                    {
                        float2 f = float2(q.centroid.x < 0 ? -72f : 72f, 140f);
                        if (q.order == (byte)Ord.Attack || (q.order == (byte)Ord.Idle && distance(q.centroid, f) > 15f)) OrderMove(s, f, float2(0, 1), 10, false);
                    }
                    break;
                }
            }
        }
    }

    // Simple defender autopilot, used only by tests/benchmarks (players command defenders themselves).
    readonly int[] ladDef = { -1, -1, -1, -1, -1, -1, -1, -1 };

    bool archersUp;
    void ThinkDefenders()
    {
        if (!archersUp)
        {
            archersUp = true; float[] xs = { -52f, 50f }; int n = 0;
            for (int s = 0; s < S && n < 2; s++) if (sq[s].team == 1 && sq[s].cls == (byte)Cls.Archer && sq[s].wall == 0) OrderMove(s, float2(xs[n++], W.WallZ), float2(0, -1), 20, true);
        }
        // hold every deployed ladder top with one melee squad
        for (int k = 0; k < lad.Length; k++)
        {
            if (lad[k].y <= 0) continue;
            int d = ladDef[k];
            if (d >= 0 && (sq[d].alive == 0 || sq[d].order == (byte)Ord.Rout)) d = -1;
            if (d < 0)
            {
                float2 top = float2(lad[k].x, W.WallZ);
                float bd = 1e9f;
                for (int s = 0; s < S; s++)
                {
                    var r = sq[s];
                    if (r.team != 1 || r.alive == 0 || r.order == (byte)Ord.Rout || (r.cls != (byte)Cls.Spear && r.cls != (byte)Cls.Sword) || r.size == 30 || System.Array.IndexOf(ladDef, s) >= 0) continue;
                    float dd = distance(r.centroid, top); if (dd < bd) { bd = dd; d = s; }
                }
                if (d < 0) continue;
                ladDef[k] = d;
                OrderMove(d, top, float2(0, -1), 6, true); { var qq = sq[d]; qq.files = 6; sq[d] = qq; }
            }
        }
        for (int s = 0; s < S; s++)
        {
            var q = sq[s];
            if (q.team != 1 || q.alive == 0 || q.order == (byte)Ord.Rout || q.cls == (byte)Cls.Commander || System.Array.IndexOf(ladDef, s) >= 0) continue;
            int t;
            if (q.cls == (byte)Cls.Archer)
            {
                float rng = W.Range * (q.wall != 0 ? 1.3f : 1f);
                t = NearestSquad(0, q.centroid, r => r.cls == (byte)Cls.Archer, rng);
                if (t < 0) t = NearestSquad(0, q.centroid, null, rng);
            }
            else if (q.cls == (byte)Cls.Cavalry)
            {
                t = NearestSquad(0, q.centroid, r => r.centroid.y > W.WallZ || r.cy > 5f, 120f);
                if (t < 0)
                {
                    int a = NearestSquad(0, q.centroid, r => r.cls == (byte)Cls.Archer && r.order != (byte)Ord.Rout);
                    if (a >= 0 && NearestSquad(0, sq[a].centroid, r => r.cls == (byte)Cls.Cavalry && r.order != (byte)Ord.Rout, 90f) < 0) t = a;
                }
                if (t < 0 && q.order == (byte)Ord.Attack && sq[q.target].cls == (byte)Cls.Archer) { OrderMove(s, float2(q.centroid.x < 20 ? -40f : 50f, 208f), float2(0, -1), 10, false); continue; }
            }
            else if (q.size == 30 && q.cls == (byte)Cls.Sword && cmdr[1] >= 0)
            {
                float2 c = u[cmdr[1]].pos.xz;
                t = NearestSquad(0, c, null, 25f);
                if (t < 0) { if (q.order != (byte)Ord.Move && distance(q.centroid, c) > 8f) OrderMove(s, c + float2(0, -4), float2(0, -1), 10, false); continue; }
            }
            else t = NearestSquad(0, q.centroid, r => r.cy > 5f || r.centroid.y > W.WallZ, q.cls == (byte)Cls.Cavalry ? 60f : 120f);
            if (t >= 0 && (q.order != (byte)Ord.Attack || q.target != t)) OrderAttack(s, t);
        }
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
        [WriteOnly] public NativeArray<Unit> o;
        [WriteOnly] public NativeArray<int> hitT;
        [WriteOnly] public NativeArray<float> hitD;
        [WriteOnly] public NativeArray<byte> hitF;
        [WriteOnly] public NativeArray<float4> fire;
        public float dt; public uint seed;

        public void Execute(int i)
        {
            var a = u[i];
            hitT[i] = -1; hitD[i] = 0; hitF[i] = 0; fire[i] = 0;
            if (a.state == 2) { a.deadT += dt; o[i] = a; return; }
            var q = sq[a.squad]; var st = W.S(a.cls);
            var rng = Random.CreateFromIndex(seed + (uint)i * 7919u);
            a.cd -= dt; a.swing = max(0, a.swing - dt);
            if (a.state == 1)
            {
                a.climb += 1.2f * dt; a.pos.y = a.climb; a.phase += dt * 5f;
                if (a.climb >= W.WallTop) { a.state = 0; a.onWall = 1; a.pos = float3(a.pos.x, W.WallTop, W.WallZ - .7f); }
                o[i] = a; return;
            }
            float2 p = a.pos.xz;
            bool rout = q.order == (byte)Ord.Rout;
            int F = max(1, q.files), rank = a.slot / F, file = a.slot % F;
            float2 right = float2(q.fwd.y, -q.fwd.x);
            float2 goal = q.anchor + right * ((file - (F - 1) * .5f) * q.spacing) - q.fwd * (rank * q.spacing * 1.1f);
            bool gWall = q.wall != 0;
            if (gWall) goal = float2(clamp(goal.x, -79f, 79f), clamp(goal.y, W.WallZ - 1f, W.WallZ + 1f));
            if (rout) { gWall = false; goal = a.team == 0 ? float2(p.x, -240f) : float2(clamp(p.x, -60f, 60f), 200f); }

            // neighbour scan: separation (3x3) + nearest enemy (engage radius)
            float er = rout ? 0 : q.engageR; if (a.cls == 2) er = min(er, 2.5f);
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
                            float r = st.radius + W.S(b.cls).radius;
                            if (dsq < r * r && dsq > 1e-6f) { float dl = sqrt(dsq); push += dv / dl * (r - dl) * (b.team == a.team ? 1f : 1.5f); }
                        }
                        if (near && b.state == 1 && abs(b.pos.x - p.x) < 1.2f && b.pos.y < a.pos.y + 3f) ladderBusy = true;
                        if (b.team != a.team && dy < 2.3f && dsq < bd * bd) { bd = sqrt(dsq); best = j; }
                    }
                }
            }

            bool fighting = false, tele = false; float2 wp; float spd = st.speed;
            if (best >= 0)
            {
                var e = u[best]; float2 toE = e.pos.xz - p;
                if (bd <= st.reach + W.S(e.cls).radius)
                {
                    fighting = true; wp = p; a.yaw = atan2(toE.x, toE.y);
                    if (a.cd <= 0)
                    {
                        float m = W.Mult(a.cls, e.cls);
                        if (a.cls == 3 && length(a.vel) > 4.5f) m *= 2.2f; // charge
                        float fd = dot(float2(sin(e.yaw), cos(e.yaw)), -toE / max(bd, 1e-3f));
                        byte fl = (byte)(fd < -.2f ? 2 : fd < .35f ? 1 : 0);
                        m *= fl == 2 ? 1.6f : fl == 1 ? 1.25f : 1f;
                        if (sq[e.squad].order == (byte)Ord.Rout) m *= 1.8f;
                        if (e.state == 1) m *= 3f; // climbing a ladder: defenceless
                        if (a.team == 1 && a.onWall != 0) m *= 1.3f;   // holding the wall
                        if (e.team == 1 && e.onWall != 0) m *= .7f;
                        hitT[i] = best; hitF[i] = fl;
                        hitD[i] = st.dmg * m * (1 - W.S(e.cls).armor) * (.7f + .6f * rng.NextFloat());
                        a.cd = st.cd * (.85f + .3f * rng.NextFloat()); a.swing = .45f;
                    }
                }
                else wp = e.pos.xz;
            }
            else
            {
                wp = W.Route(ref a, p, goal, gWall, q.ladder, lad, !ladderBusy, out tele);
                if (rout) spd *= 1.15f;
                else if (q.order != (byte)Ord.Assault) spd = min(st.speed, q.speed * (distance(p, goal) > 2.5f ? 1.5f : 1f));
            }

            if (a.cls == 2 && q.fire != 0 && q.target >= 0 && !fighting && !rout && a.cd <= 0)
            {
                var t = sq[q.target]; float d = distance(p, t.centroid);
                if (d < W.Range * (a.onWall != 0 ? 1.3f : 1f) && t.alive > 0)
                {
                    float spread = 1.5f + d * .045f;
                    float2 tp = t.centroid + (rng.NextFloat2() - .5f) * 2f * spread;
                    fire[i] = float4(tp.x, t.cy > 5f ? 1 : 0, tp.y, a.onWall != 0 ? 1.25f : 1f);
                    a.cd = 3.4f + rng.NextFloat() * 1.4f; a.swing = .6f; a.yaw = atan2(tp.x - p.x, tp.y - p.y);
                }
            }

            if (!tele)
            {
                float2 to = wp - p; float dw = length(to);
                float2 des = fighting || dw < .05f ? float2(0) : to / dw * min(spd, dw * 2.5f);
                a.vel = lerp(a.vel, des, saturate(dt * 6f));
                float2 np = p + (a.vel + push * 4f) * dt;
                if (W.Blocked(np, a.team, a.onWall) && !W.Blocked(p, a.team, a.onWall))
                {
                    float2 n1 = float2(np.x, p.y), n2 = float2(p.x, np.y);
                    np = !W.Blocked(n1, a.team, a.onWall) ? n1 : !W.Blocked(n2, a.team, a.onWall) ? n2 : p;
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
    }

    [BurstCompile(CompileSynchronously = true)]
    struct ArrowJob : IJobParallelFor
    {
        public NativeArray<Arrow> ar;
        [ReadOnly] public NativeArray<Unit> u;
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
            r.vel.y -= 9.81f * dt; r.pos += r.vel * dt;
            if (r.team == 0 && abs(r.pos.z - W.WallZ) < W.WallHT && abs(r.pos.x) < W.WallHX && r.pos.y < W.WallTop + .1f) { r.state = 2; r.life = 0; }
            else
            {
                float g = W.Height(r.pos.x, r.pos.z);
                if (r.pos.y <= g) { r.pos.y = g; r.state = 2; r.life = 0; }
                else if (r.vel.y < 0)
                {
                    int j = HitTest(r.pos, r.team);
                    if (j >= 0)
                    {
                        var b = u[j]; var rng = Random.CreateFromIndex(seed + (uint)k * 31u);
                        float d = W.ArrowDmg * r.mul * (1 - W.S(b.cls).armor) * (.75f + .5f * rng.NextFloat());
                        float2 from = -normalizesafe(r.vel.xz);
                        if ((b.cls == 1 || b.cls == 5) && dot(float2(sin(b.yaw), cos(b.yaw)), from) > .3f && rng.NextFloat() < .55f) d = 0; // shield
                        if (b.onWall != 0 && r.vel.z > 0 && rng.NextFloat() < .65f) d = 0;                                                  // merlon cover
                        hit[k] = j; dmg[k] = d; r.state = 2; r.life = 3.5f;
                    }
                }
            }
            if (abs(r.pos.x) > 260f || abs(r.pos.z) > 260f || r.life > 9f) r.state = 0;
            ar[k] = r;
        }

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
        public NativeArray<Unit> u;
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
                else { a.climb += 100f; ladBusy[k] = time + 2.2f; }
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
                float3 t = float3(f.x, (f.y > 0 ? W.WallTop : W.Height(f.x, f.z)) + .9f, f.z);
                float T = clamp(distance(o.xz, t.xz) / 38f, .6f, 3.2f);
                float2 vxz = (t.xz - o.xz) / T;
                ar[c] = new Arrow { mul = f.w, pos = o, vel = float3(vxz.x, (t.y - o.y + .5f * 9.81f * T * T) / T, vxz.y), team = u[i].team, state = 1 };
                c = (c + 1) % ar.Length;
            }
            cursor[0] = c;
        }

        void Damage(int j, float d, byte fl, int kind)
        {
            var b = u[j];
            if (b.state == 2 || d <= 0) return;
            b.hp -= d;
            if (fl > 0) flank[b.squad]++;
            if (b.hp <= 0)
            {
                if (b.state == 1) b.pos.y = W.Height(b.pos.x, b.pos.z);
                b.state = 2; b.deadT = 0; loss[b.squad]++; kills[kind + b.team]++;
            }
            u[j] = b;
        }
    }
}
