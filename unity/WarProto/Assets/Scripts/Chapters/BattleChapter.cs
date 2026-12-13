using System;
using System.Collections.Generic;
using Unity.Mathematics;
using static Unity.Mathematics.math;
using Random = Unity.Mathematics.Random;

// Chapter layer: the historical armies' own engines and tactics on top of the stock siege battle.
//  - Volley: shooters of a chapter fire together on one clock after a visible aim warning (arquebus, horse bows).
//    Defender squads that take cover (duck) during the warning take a fraction of the damage but stop shooting.
//  - Siege tower (1099): pushed by its crew; once docked, attackers at its foot cross onto the wall walk.
//    Burnt by fire arrows aimed at its crew and by men posted on the wall where it docks.
//  - Feigned retreat (1231): horse archers shoot and ride off; hidden lancers fall on any sortie and, chasing it
//    home, rush the open gate.
//  - Mine (1453): sappers dig from a tunnel mouth; when the ground shakes a marker shows inside the wall; a squad
//    standing on it counter-mines. A finished mine drops five wall columns at once. Bombard: huge, slow, out of bow range.
//  - Digging cart (1592): armoured, immune to arrows, digs out the wall foot column by column; men posted on the
//    wall above it drop stones and break it.
// All of it runs on the main thread after the jobs (like Siege()), so it needs no change to the Burst jobs.
// Hooks in BattleSim: Build (army, ChapterBuilt), Step (ChapterThink/ChapterDefend/ChapterStep/ChapterPost),
// ThinkAttackers (skips ChapterOwns squads), outcome (ChapterAlive keeps the battle going while engines work).
public partial class BattleSim
{
    public ChapterDef chapter;          // null: the stock battle
    public bool chapterBot;             // test/demo autopilot also uses the chapter's answer (needs autoDefend)
    public bool naiveChase;             // test only: the autopilot's horse rides after horse archers that turn away (the mistake 1231 punishes)
    public delegate void SquadAdder(byte t, Cls c, int n, int size, int files, float x0, float x1, float z, float fz, bool wall, int wave, bool horn);
    CTag[] ctag; int[] clink; bool[] owned; bool[] spare, garrison;   // spare: an empty place in a TowerBoard squad; garrison: a man still inside a tower
    Random crng;

    // ---- shared volley clock
    public float volleyT = 1e9f;          // seconds to the next volley
    public bool VolleyAiming => chapter != null && chapter.volley.period > 0 && volleyT <= chapter.volley.aim && volleyT > 0 && ShootersInRange() > 0;
    public float[] duckT;                 // per squad: > 0 while taking cover
    public int volleys, volleyKills, volleyHits, volleyDucked;
    public readonly List<float3> flashes = new List<float3>();   // muzzle flashes for the view (drained there; capped)

    // ---- siege towers
    public struct Tower { public float x, z, hp, fire; public byte state; public int crew, board, boarded; public float boardT, dockT; } // state 0 waiting, 1 rolling, 2 docked, 3 burnt
    public Tower[] towers = new Tower[0];
    public int towerDead;   // garrison burnt inside
    public const int TowerGarrison = 60;   // men inside each tower: they cross first, fresh; then the men at its foot climb through
    public const float TowerHp = 2600f, TowerSpeed = 1f, TowerDockZ = W.WallZ - W.WallHT - 2.2f;

    // ---- feigned retreat
    public bool ambushOn, gateRushed; public float ambushT = -1;
    byte[] haPhase; float[] haClock;      // horse archer cycle: 0 riding in, 1 shooting, 2 riding off, 3 waiting
    public int sortieSeen;

    // ---- mines and bombards
    public struct Tunnel { public float x, prog, counter, restart; public byte state; public int tries; } // state 0 digging, 1 caved in (counter-mined), 2 blown, 3 abandoned
    public Tunnel[] tunnels = new Tunnel[0];
    public const float MineTime = 120f, MineReveal = .3f, CounterTime = 10f;
    public bool TunnelShown(int k) => tunnels[k].state == 0 && tunnels[k].prog >= MineReveal;
    public float2 TunnelMark(int k) => float2(tunnels[k].x, W.WallZ + 4f);
    public int minesBlown, minesCountered;
    public struct Bombard { public float2 pos; public float reload; public int squad; public byte shots; }
    public Bombard[] bombards = new Bombard[0];
    public struct Shot { public float3 from, to; public float t0, T; }
    public readonly List<Shot> shots = new List<Shot>();
    public int bombardHits;

    // ---- digging carts
    public struct Cart { public float x, z, hp, start, dig; public byte state; public int cols; } // state 0 waiting, 1 rolling, 2 digging, 3 broken
    public Cart[] carts = new Cart[0];
    public const float CartHp = 1500f, CartSpeed = 1.1f, CartZ = W.WallZ - W.WallHT - 1.3f;
    public int cartsBroken, cartCols;

    public bool ChapterOwns(int s) => owned != null && owned[s];
    public CTag Tag(int s) => ctag == null ? CTag.None : ctag[s];

    // ---------------- build ----------------
    List<CTag> tagList; List<int> linkList; List<float> hpList;
    void ChapterArmy(SquadAdder add)
    {
        tagList = new List<CTag>(); linkList = new List<int>(); hpList = new List<float>();
        foreach (var e in chapter.army)
        {
            add(0, e.cls, e.n, e.size, e.files, e.x0, e.x1, e.z, 1f, false, e.wave, false);
            for (int k = 0; k < e.n; k++) { tagList.Add(e.tag); linkList.Add(e.link); hpList.Add(e.hp > 0 ? e.hp : 1f); }
        }
        spareLadders = chapter.spareLadders;
    }

    // called by Build after the units exist, before BuildSiege (so tagged crews are not taken for catapults/rams)
    void ChapterBuilt()
    {
        ctag = new CTag[S]; clink = new int[S]; owned = new bool[S]; spare = new bool[N]; garrison = new bool[N]; duckT = new float[S]; haPhase = new byte[S]; haClock = new float[S];
        crng = new Random(seed * 9973u + 11u);
        if (chapter == null) return;
        for (int s = 0; s < tagList.Count && s < S; s++)
        {
            ctag[s] = tagList[s]; clink[s] = linkList[s]; owned[s] = ctag[s] != CTag.None;
            var q = sq[s];
            if (hpList[s] != 1f) for (int i = firstU[s]; i < firstU[s] + q.size; i++) { var a = u[i]; a.hp *= hpList[s]; u[i] = a; }
            if (q.cls == (byte)Cls.Crew && ctag[s] != CTag.None) { q.engine = 0; sq[s] = q; }
            if (ctag[s] == CTag.TowerBoard)
                for (int i = firstU[s]; i < firstU[s] + q.size; i++)
                {   // inside the tower (the first TowerGarrison) or an empty place for a man climbing through later: off the field
                    var a = u[i]; a.state = 2; a.deadT = -1; a.pos = float3(a.pos.x, 0, -400f); u[i] = a;
                    if (i - firstU[s] >= TowerGarrison) { spare[i] = true; start[0]--; stormStart--; } else garrison[i] = true;
                }
        }
        u2.CopyFrom(u);
        if (chapter.volley.period > 0) volleyT = chapter.volley.start + chapter.volley.period;
        towers = new Tower[chapter.towerX.Length];
        for (int k = 0; k < towers.Length; k++) towers[k] = new Tower { x = chapter.towerX[k], z = 70f, hp = TowerHp, crew = Find(CTag.TowerCrew, k), board = Find(CTag.TowerBoard, k) };
        tunnels = new Tunnel[chapter.tunnelX.Length];
        for (int k = 0; k < tunnels.Length; k++) tunnels[k] = new Tunnel { x = chapter.tunnelX[k] };
        bombards = new Bombard[chapter.bombardX.Length];
        for (int k = 0; k < bombards.Length; k++) { int s = Find(CTag.Bombard, k); bombards[k] = new Bombard { squad = s, pos = sq[s].anchor + float2(0, 4f), reload = 35f + 12f * k }; }
        carts = new Cart[chapter.cartX.Length];
        for (int k = 0; k < carts.Length; k++) carts[k] = new Cart { x = chapter.cartX[k], z = 90f, hp = CartHp, start = chapter.cartStart[k] };
    }
    int Find(CTag t, int link) { for (int s = 0; s < S; s++) if (ctag[s] == t && clink[s] == link) return s; return -1; }

    // the assault is not spent while a chapter engine still works (outcome check)
    bool ChapterAlive()
    {
        if (chapter == null) return false;
        foreach (var t in towers) if (t.state < 3 && (sq[t.crew].alive > 0 || t.state == 2)) return true;
        foreach (var t in tunnels) if (t.state == 0) return true;
        foreach (var c in carts) if (c.state < 3) return true;
        foreach (var b in bombards) if (sq[b.squad].alive >= 4) return true;
        return false;
    }

    static float2 Off(float x) => float2(x, W.WallZ - 6f);
    static readonly float2 InnerGate = float2(W.GateX, W.WallZ + 4.5f);
    public float gateHeldT; public bool gateOpenedInside;
    // attackers holding the inner gate passage for a while unbar it (chapters only)
    void GateFromInside(float dt)
    {
        if (gateOpen) return;
        int att = 0, def = 0;
        for (int i = 0; i < N; i++) { var a = u[i]; if (a.state != 0 || a.onWall != 0 || distancesq(a.pos.xz, InnerGate) > 64f) continue; if (a.team == 0) att++; else def++; }
        gateHeldT = att >= 10 && att > def * 2 ? gateHeldT + dt : max(0, gateHeldT - dt);
        if (gateHeldT >= 6f) { gateOpenedInside = true; OpenGate(); }
    }
    bool Live(int s) => s >= 0 && sq[s].alive > 0 && sq[s].order != (byte)Ord.Rout;
    void Kill(int i, ref Unit a) { a.state = 2; a.deadT = 0; loss[a.squad]++; }

    // ---------------- attacker AI for chapter squads (every 0.5 s) ----------------
    void ChapterThink()
    {
        if (chapter == null) return;
        for (int s = 0; s < S; s++)
        {
            if (!owned[s]) continue;
            var q = sq[s]; if (q.alive == 0 || q.order == (byte)Ord.Rout) continue;
            int k = clink[s];
            switch (ctag[s])
            {
                case CTag.Volley: ThinkShooter(s, q); break;
                case CTag.Screen:
                {   // spearmen planted in front of the shooters: anyone coming at the guns meets them
                    float2 p = float2(clamp(q.anchor.x, -75f, 75f), W.WallZ - chapter.volley.range * .8f + 9f);
                    int f = NearestSquad(1, q.centroid, r => r.cy < 5f && r.order != (byte)Ord.Rout, 35f);
                    if (f >= 0) { if (q.order != (byte)Ord.Attack || q.target != f) OrderAttack(s, f); }
                    else if (q.order == (byte)Ord.Attack || distance(q.dest, p) > 2f) OrderMove(s, p, float2(0, 1), 12, false);
                    break;
                }
                case CTag.Ambush:
                    if (!ambushOn)
                    {
                        if (time > 150f) { owned[s] = false; break; }   // no sortie came: they join the attack as ordinary horse
                        if (q.order != (byte)Ord.Idle) OrderMove(s, q.centroid, float2(0, 1), 9, false); break;
                    }
                    if (gateRushed)
                    {   // through the gate: ride down whatever stands inside, then make for the keep
                        int h = NearestSquad(1, q.centroid, r => r.cy < 5f && r.centroid.y > W.WallZ && r.order != (byte)Ord.Rout, 45f);
                        if (h >= 0) { if (q.order != (byte)Ord.Attack || q.target != h) OrderAttack(s, h); }
                        else if (q.order != (byte)Ord.Assault) OrderAssault(s, KeepGoal(W.GateX));
                        break;
                    }
                    if (gateOpen || time > ambushT + 60f) { owned[s] = false; break; }   // too late for the gate: the stock cavalry AI
                    { float2 g = float2(W.GateX + (s % 2 == 0 ? -3f : 3f), W.WallZ - 7f); if (q.order != (byte)Ord.Move || distance(q.dest, g) > 1f) OrderMove(s, g, float2(0, 1), 6, false); }
                    break;
                case CTag.TowerCrew:
                {
                    var t = towers[k];
                    if (t.state <= 1) { float2 p = float2(t.x, t.z - 4f); if (q.order != (byte)Ord.Move || distance(q.dest, p) > 1f) OrderMove(s, p, float2(0, 1), 10, false); }
                    else if (t.state == 2) { if (q.order != (byte)Ord.Assault) OrderMove(s, Off(t.x), float2(0, 1), 6, false); }
                    else ReleaseToStorm(s, t.x);
                    break;
                }
                case CTag.TowerEscort:
                {
                    var t = towers[k]; int side = s % 2 == 0 ? -1 : 1;
                    if (t.state <= 1) { float2 p = float2(t.x + side * 3f, t.z - (Live(t.crew) && sq[t.crew].alive >= 12 ? 11f : 5f)); if (distance(q.dest, p) > 2f) OrderMove(s, p, float2(0, 1), 8, false); }
                    else if (t.state == 2) { float2 p = Off(t.x); if (q.order != (byte)Ord.Move || distance(q.dest, p) > 1f) OrderMove(s, p, float2(0, 1), 6, false); }
                    else ReleaseToStorm(s, t.x);
                    break;
                }
                case CTag.TowerBoard:
                {   // over the wall: down the stairs and along the inner face to the gate, to open it from inside
                    int h = NearestSquad(1, q.centroid, r => r.order != (byte)Ord.Rout, 9f);
                    if (h >= 0) { if (q.order != (byte)Ord.Attack || q.target != h) OrderAttack(s, h); }
                    else if (q.order != (byte)Ord.Assault || distance(q.dest, InnerGate) > 1f) OrderAssault(s, InnerGate);
                    break;
                }
                case CTag.Sapper:
                {
                    var t = tunnels[k];
                    if (t.state == 0) { float2 p = float2(t.x, 100f); if (distance(q.dest, p) > 1f) OrderMove(s, p, float2(0, 1), 5, false); }
                    else if (t.state == 2) ReleaseToStorm(s, t.x);
                    break;
                }
                case CTag.MineGuard:
                {
                    var t = tunnels[k];
                    if (t.state == 2) { if (q.order != (byte)Ord.Assault) OrderAssault(s, KeepGoal(t.x)); }
                    else if (t.state == 3) ReleaseToStorm(s, t.x);
                    else { float2 p = float2(t.x + (s % 2 == 0 ? -8f : 8f), 88f); if (distance(q.dest, p) > 1f) OrderMove(s, p, float2(0, 1), 10, false); }
                    break;
                }
                case CTag.Bombard:
                { float2 p = bombards[k].pos - float2(0, 4f); if (q.order != (byte)Ord.Attack && distance(q.dest, p) > .5f) OrderMove(s, p, float2(0, 1), 4, false); break; }
            }
        }
        // the hidden horse waits for a sortie: any defender squad (the relief horn excepted) well outside the wall
        if (chapter.feignedRetreat && !ambushOn)
            for (int s = 0; s < S; s++)
            {
                var r = sq[s];
                if (r.team != 1 || r.alive < 5 || isHorn[s] || r.cy > 5f || r.centroid.y > W.WallZ - 25f) continue;
                ambushOn = true; ambushT = time; sortieSeen++; break;
            }
    }

    // a tagged squad whose job is over joins the ordinary assault on the nearest ladder
    void ReleaseToStorm(int s, float x)
    {
        owned[s] = false; var q = sq[s];
        int b = 0; float bd = 1e9f; for (int k = 0; k < lad.Length; k++) { float d = abs(lad[k].x - x); if (d < bd) { bd = d; b = k; } }
        q.ladder = b; sq[s] = q; waveT[s] = 0;
        if (q.cls == (byte)Cls.Crew) OrderAssault(s, KeepGoal(x));
    }

    void ThinkShooter(int s, Squad q)
    {
        var v = chapter.volley;
        float stand = W.WallZ - v.range * .8f;
        float2 post = float2(clamp(q.anchor.x, -75f, 75f), stand);
        if (time < v.start - 12f) return;
        // foot or horse closing in: fall back out of reach
        int foe = NearestSquad(1, q.centroid, r => r.cls != (byte)Cls.Archer && r.cy < 5f && r.order != (byte)Ord.Rout, v.kite ? 55f : 22f);
        if (!v.kite)
        {
            if (foe >= 0) { float2 back = q.centroid - float2(0, 30f); OrderMove(s, back, float2(0, 1), 20, false); return; }
            if (distance(q.dest, post) > 2f && !(q.order == (byte)Ord.Idle && distance(q.centroid, post) < 6f)) OrderMove(s, post, float2(0, 1), 20, false);
            return;
        }
        // horse archers: ride in, loose two volleys, ride far off (the feigned retreat), wait, come again
        haClock[s] += .5f;
        float2 home = float2(q.anchor.x < 0 ? -150f : 150f, -110f);
        switch (haPhase[s])
        {
            case 0: if (distance(q.dest, post) > 2f) OrderMove(s, post, float2(0, 1), 10, false); if (distance(q.centroid, post) < 10f) { haPhase[s] = 1; haClock[s] = 0; } break;
            case 1: if (haClock[s] > v.period * 2f + 1f || foe >= 0) { haPhase[s] = 2; haClock[s] = 0; OrderMove(s, home, float2(0, 1), 10, false); } break;
            case 2: if (distance(q.centroid, home) < 15f) { haPhase[s] = 3; haClock[s] = 0; } break;
            case 3: if (haClock[s] > 25f && foe < 0) { haPhase[s] = 0; haClock[s] = 0; } break;
        }
        if (ambushOn && foe >= 0 && sq[foe].centroid.y < W.WallZ - 20f && haPhase[s] != 1) OrderAttack(s, foe);   // the trap closes
    }

    int ShootersInRange()
    {
        int n = 0; var v = chapter.volley;
        for (int s = 0; s < S; s++) { var q = sq[s]; if (ctag[s] == CTag.Volley && q.alive > 0 && q.order != (byte)Ord.Rout && q.centroid.y > W.WallZ - v.range - 5f) n++; }
        return n;
    }

    // ---------------- per-step mechanics (after the jobs, like Siege) ----------------
    void ChapterStep(float dt)
    {
        if (chapter == null) return;
        for (int s = 0; s < S; s++) duckT[s] = max(0, duckT[s] - dt);
        if (chapter.volley.period > 0) VolleyStep(dt);
        for (int k = 0; k < towers.Length; k++) TowerStep(k, dt);
        for (int k = 0; k < tunnels.Length; k++) TunnelStep(k, dt);
        for (int k = 0; k < bombards.Length; k++) BombardStep(k, dt);
        for (int k = shots.Count - 1; k >= 0; k--) if (time >= shots[k].t0 + shots[k].T) { BombardImpact(shots[k].to); shots.RemoveAt(k); }
        for (int k = 0; k < carts.Length; k++) CartStep(k, dt);
        if (chapter.feignedRetreat && ambushOn && !gateRushed && !gateOpen) GateRush();
        if (towers.Length > 0) GateFromInside(dt);
        if (flashes.Count > 256) flashes.RemoveRange(0, flashes.Count - 256);
    }

    // after SquadUpdate: squads in cover do not shoot
    void ChapterPost()
    {
        if (chapter == null) return;
        for (int s = 0; s < S; s++) if (ctag[s] == CTag.Volley && sq[s].alive > 0 && sq[s].order != (byte)Ord.Rout && sq[s].morale < 30f) { var q = sq[s]; q.morale = 30f; sq[s] = q; } // behind shields, under strict orders: they hold until cut down or charged home
        for (int s = 0; s < S; s++) if (duckT[s] > 0 && sq[s].fire != 0) { var q = sq[s]; q.fire = 0; sq[s] = q; }
    }

    readonly List<int> cand = new List<int>();
    void VolleyStep(float dt)
    {
        volleyT -= dt;
        if (volleyT > 0) return;
        var v = chapter.volley; volleyT = v.period;
        bool any = false;
        for (int s = 0; s < S; s++)
        {
            var q = sq[s];
            if (ctag[s] != CTag.Volley || q.alive == 0 || q.order == (byte)Ord.Rout) continue;
            if (v.kite && haPhase[s] != 1 && !(ambushOn && q.order == (byte)Ord.Attack)) continue;
            cand.Clear();
            for (int i = 0; i < N; i++)
            {
                var a = u[i]; if (a.team != 1 || a.state == 2) continue;
                if (distancesq(a.pos.xz, q.centroid) < v.range * v.range) cand.Add(i);
            }
            if (cand.Count == 0) continue;
            any = true;
            for (int m = memStart[s]; m < memStart[s + 1]; m++)
            {
                var sh = u[mem[m]]; if (sh.state != 0 || sh.stun > 0) continue;
                if (flashes.Count < 512) flashes.Add(sh.pos);
                if (crng.NextFloat() > v.acc) continue;
                int i = cand[crng.NextInt(cand.Count)]; var a = u[i]; if (a.state == 2) continue;
                bool ducked = duckT[a.squad] > 0;
                float mul = a.onWall != 0 ? (ducked ? v.duckCover : v.wallCover) : 1f;
                a.hp -= v.dmg * mul * (1f - W.S(a.cls).armor) * (.7f + .6f * crng.NextFloat());
                volleyHits++; if (ducked) volleyDucked++;
                if (a.hp <= 0) { Kill(i, ref a); volleyKills++; }
                u[i] = a;
            }
        }
        if (any) volleys++;
    }

    void TowerStep(int k, float dt)
    {
        var t = towers[k];
        if (t.state == 3) return;
        if (t.state == 0 && time > 14f + k * 18f) t.state = 1;
        float2 foot = float2(t.x, t.z - 3f);
        if (t.state == 1)
        {   // pushers: attacker foot right behind it (crew first, the escort takes over when the crew falls)
            int push = 0;
            for (int i = 0; i < N; i++) { var a = u[i]; if (a.team == 0 && a.state == 0 && a.cls != (byte)Cls.Cavalry && a.cls != (byte)Cls.Archer && distancesq(a.pos.xz, foot) < 81f && a.pos.z < t.z) push++; }
            t.z = min(TowerDockZ, t.z + TowerSpeed * min(1f, push / 15f) * dt);
            if (t.z >= TowerDockZ - .01f) { t.state = 2; t.dockT = time; }
        }
        // fire: archers shooting at its crew or escort (fire arrows), and men posted on the wall where it docks
        float burn = 0;
        if (W.WallZ - t.z < 70f)
            for (int s = 0; s < S; s++)
            {
                var r = sq[s]; if (r.team != 1 || r.cls != (byte)Cls.Archer || r.fire == 0 || r.target < 0) continue;
                var c = ctag[r.target]; if ((c == CTag.TowerCrew || c == CTag.TowerEscort) && clink[r.target] == k) burn += r.alive * .6f;
            }
        int top = 0;   // men posted where it docks: fire pots and poles
        if (W.WallZ - t.z < 9f)
            for (int i = 0; i < N; i++) { var a = u[i]; if (a.team == 1 && a.state == 0 && a.onWall != 0 && abs(a.pos.x - t.x) < 5f && PostedAt(sq[a.squad], t.x)) top++; }
        burn += min(top, 20) * 6f;
        t.fire = burn; t.hp -= burn * dt;
        if (t.hp <= 0)
        {
            t.state = 3; t.hp = 0;
            for (int i = firstU[t.board]; i < firstU[t.board] + sq[t.board].size; i++) if (garrison[i]) { garrison[i] = false; var a = u[i]; a.deadT = 99f; u[i] = a; towerDead++; }
            for (int i = 0; i < N; i++)
            {   // it burns and falls: everyone at its foot is hurt
                var a = u[i]; if (a.state != 0 || a.onWall != 0 || distancesq(a.pos.xz, float2(t.x, t.z)) > 36f) continue;
                a.hp -= 60f; if (a.hp <= 0) Kill(i, ref a); u[i] = a;
            }
        }
        else if (t.state == 2 && lvl[W.Col(t.x)] >= 4)
        {   // docked: the bridge is down; one man crosses at a time, slower while defenders crowd the far end
            t.boardT -= dt;
            if (t.boardT <= 0)
            {
                t.boardT = .3f * (1f + top / 5f);
                bool burst = false;
                for (int i = firstU[t.board]; i < firstU[t.board] + sq[t.board].size; i++)
                {   // the bridge drops and the men inside charge out together (one by one if a squad already holds the spot)
                    if (!garrison[i]) continue;
                    if (burst && top >= 10) break;
                    var r = u[i]; int n = t.boarded;
                    r.state = 0; r.deadT = 0; r.onWall = 1; r.pos = float3(t.x + ((n % 7) - 3) * .8f, W.WallTop, W.WallZ - .9f + (n / 7 % 3) * .6f); r.vel = 0; r.yaw = 0; r.cd = .3f + (n % 5) * .15f;
                    u[i] = r; garrison[i] = false; t.boarded++; where[i] = 1; burst = true;
                }
                if (burst) { towers[k] = t; return; }
                int best = -1; float bd = 1e9f;
                for (int i = 0; i < N; i++)
                {
                    var a = u[i];
                    if (a.team != 0 || a.state != 0 || a.onWall != 0 || a.stun > 0 || (a.cls != (byte)Cls.Sword && a.cls != (byte)Cls.Spear && a.cls != (byte)Cls.Crew)) continue;
                    if (abs(a.pos.x - t.x) > 5f || a.pos.z < W.WallZ - 16f || a.pos.z > W.WallZ - W.WallHT) continue;
                    float d = abs(a.pos.x - t.x) + (W.WallZ - a.pos.z); if (d < bd) { bd = d; best = i; }
                }
                int slot = -1; if (best >= 0) for (int i = firstU[t.board]; i < firstU[t.board] + sq[t.board].size; i++) if (spare[i]) { slot = i; break; }
                if (best >= 0 && slot >= 0)
                {
                    var e = u[best]; var r = u[slot];
                    float x = t.x + (crng.NextFloat() - .5f) * 3f;
                    r.state = 0; r.deadT = 0; r.hp = e.hp; r.onWall = 1; r.pos = float3(x, W.WallTop, W.WallZ - .6f); r.vel = 0; r.yaw = 0; r.cd = .6f; r.stun = 0; r.climb = 0; r.swing = 0;
                    e.state = 2; e.deadT = -1; e.pos = float3(e.pos.x, 0, -400f);
                    u[slot] = r; u[best] = e; t.boarded++; spare[slot] = false;
                    where[slot] = 1;
                }
            }
        }
        towers[k] = t;
    }

    void TunnelStep(int k, float dt)
    {
        var t = tunnels[k];
        if (t.state == 3 || t.state == 2) return;
        if (t.state == 1)
        {   // caved in: the sappers start a fresh gallery elsewhere (twice at most)
            if (time >= t.restart) { if (t.tries >= 2) t.state = 3; else { t.state = 0; t.prog = 0; t.counter = 0; t.x = clamp(t.x + (k % 2 == 0 ? 14f : -14f) * (t.tries % 2 == 0 ? 1 : -1), -70f, 70f); } }
            tunnels[k] = t; return;
        }
        int sap = Find(CTag.Sapper, k), dig = 0;
        if (sap >= 0) for (int m = memStart[sap]; m < memStart[sap + 1]; m++) if (distance(u[mem[m]].pos.xz, float2(t.x, 100f)) < 10f) dig++;
        if (time > 25f) t.prog += dt / MineTime * min(1f, dig / 8f);
        if (sap < 0 || sq[sap].alive == 0) { t.state = 3; tunnels[k] = t; return; }
        if (t.prog >= MineReveal)
        {   // counter-mine: defenders on foot standing on the shaking ground dig down into the gallery
            int men = 0; float2 m0 = TunnelMark(k);
            for (int i = 0; i < N; i++) { var a = u[i]; if (a.team == 1 && a.state == 0 && a.onWall == 0 && distancesq(a.pos.xz, m0) < 25f) men++; }
            t.counter = men >= 8 ? t.counter + dt : max(0, t.counter - dt * .5f);
            if (t.counter >= CounterTime)
            {
                t.state = 1; t.tries++; t.restart = time + 30f; minesCountered++;
                for (int m = memStart[sap]; m < memStart[sap + 1]; m++) { int i = mem[m]; var a = u[i]; if (crng.NextFloat() < .45f) { Kill(i, ref a); u[i] = a; } }
            }
        }
        if (t.state == 0 && t.prog >= 1f)
        {   // the props are fired: five columns drop at once, and the men on them
            t.state = 2; minesBlown++;
            int c0 = W.Col(t.x);
            for (int c = c0 - 2; c <= c0 + 2; c++) if (c >= 0 && c < W.Cols) HitCol(c, W.ColHp * 2f);
            for (int i = 0; i < N; i++)
            {
                var a = u[i]; if (a.state == 2 || a.team != 1 || abs(a.pos.x - t.x) > 7f || abs(a.pos.z - W.WallZ) > 9f) continue;
                a.hp -= 70f; if (a.hp <= 0) Kill(i, ref a); u[i] = a;
            }
            for (int s = 0; s < S; s++) { var q = sq[s]; if (q.team == 1 && q.alive > 0 && distance(q.centroid, float2(t.x, W.WallZ)) < 35f) { q.morale -= 25f; sq[s] = q; } }
        }
        tunnels[k] = t;
    }

    void BombardStep(int k, float dt)
    {
        var b = bombards[k]; var q = sq[b.squad];
        int crew = 0; for (int m = memStart[b.squad]; m < memStart[b.squad + 1]; m++) if (distance(u[mem[m]].pos.xz, b.pos) < 9f) crew++;
        if (crew >= 4 && q.order != (byte)Ord.Rout) b.reload -= dt;
        if (b.reload <= 0)
        {   // the weakest standing column within its sector
            int c0 = W.Col(b.pos.x), best = -1; float bh = 1e9f;
            for (int c = max(0, c0 - 8); c <= min(W.Cols - 1, c0 + 8); c++) if (!W.SolidCol(c) && lvl[c] >= 2 && colHp[c] < bh) { bh = colHp[c]; best = c; }
            if (best >= 0)
            {
                float x = W.ColX(best) + (crng.NextFloat() - .5f) * 2f;
                shots.Add(new Shot { from = float3(b.pos.x, W.Height(b.pos.x, b.pos.y) + 2f, b.pos.y), to = float3(x, WallH(x), W.WallZ), t0 = time, T = 1.1f });
                if (flashes.Count < 512) flashes.Add(float3(b.pos.x, 2f, b.pos.y));
            }
            b.reload = 50f; b.shots++;
        }
        bombards[k] = b;
    }

    void BombardImpact(float3 p)
    {
        int c = W.Col(p.x); bombardHits++;
        if (impacts.Count < 64) impacts.Add(p);
        HitCol(c, 1500f); if (c > 0) HitCol(c - 1, 650f); if (c < W.Cols - 1) HitCol(c + 1, 650f);
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.state == 2) continue;
            float d = distance(a.pos.xz, p.xz); if (d > 5f) continue;
            a.hp -= 40f + 80f * (1f - d / 5f); if (a.hp <= 0) Kill(i, ref a); u[i] = a;
        }
    }

    void CartStep(int k, float dt)
    {
        var c = carts[k];
        if (c.state == 3) return;
        if (c.state == 0 && time >= c.start) c.state = 1;
        if (c.state == 1) { c.z = min(CartZ, c.z + CartSpeed * dt); if (c.z >= CartZ - .01f) c.state = 2; }
        if (c.state == 2)
        {   // dig out the wall foot; when this column is rubble, move to the next (alternating sides, three at most)
            int col = W.Col(c.x);
            if (W.SolidCol(col) || lvl[col] <= 1)
            {
                c.cols++; cartCols++;
                if (c.cols >= 3) { c.state = 3; }   // job done: the crew joins the breach
                else c.x += (c.cols % 2 == 1 ? 2f : -4f);
            }
            else { c.dig += dt; if (c.dig >= .5f) { c.dig = 0; HitCol(col, 30f); } }
        }
        // stones from men posted on the wall above it (a wall order aimed at this cart's place)
        if (c.state >= 1 && c.state < 3 && W.WallZ - c.z < 12f)
        {
            int top = 0;
            for (int i = 0; i < N; i++) { var a = u[i]; if (a.team == 1 && a.state == 0 && a.onWall != 0 && abs(a.pos.x - c.x) < 4.5f && PostedAt(sq[a.squad], c.x)) top++; }
            c.hp -= min(top, 16) * 5f * dt;
            if (c.hp <= 0) { c.state = 3; c.hp = 0; cartsBroken++; }
        }
        carts[k] = c;
    }
    public static bool PostedAt(Squad q, float x) => q.wall != 0 && q.cls != (byte)Cls.Archer && abs(q.dest.x - x) < 3.5f;

    // the lancers chase a sortie home and ride in with it before the gate can be shut
    void GateRush()
    {
        int out_ = 0, at = 0; float2 g = float2(W.GateX, W.WallZ - 4f);
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.state != 0 || a.onWall != 0) continue;
            float d = distance(a.pos.xz, g);
            if (a.team == 1 && !isHorn[a.squad] && a.pos.z < W.WallZ - 1f) out_++;   // the gate is held open for the sortie
            else if (a.team == 0 && a.cls == (byte)Cls.Cavalry && d < 14f) at++;
        }
        if (at >= 5 && (out_ >= 1 || time - ambushT < 40f)) { gateRushed = true; OpenGate(); }   // the gate was opened for the sortie and cannot be shut in time
    }

    // ---------------- defender autopilot: the chapter's answer (tests/demo only) ----------------
    public readonly Dictionary<int, int> held = new Dictionary<int, int>();   // job key -> defender squad reserved for it (sel = 2)
    void ChapterDefend()
    {
        if (chapter != null && naiveChase && autoDefend)
            for (int s = 0; s < S; s++)
            {
                var q = sq[s]; if (q.team != 1 || q.cls != (byte)Cls.Cavalry || isHorn[s] || q.alive < 10 || q.order == (byte)Ord.Rout) continue;
                int t = NearestSquad(0, q.centroid, r => r.cls == (byte)Cls.Cavalry && r.order == (byte)Ord.Move && r.centroid.y > 40f && r.centroid.y < W.WallZ - 20f, 170f);
                if (t >= 0 && ctag[t] == CTag.Volley && haPhase[t] == 2) { q.sel = 2; sq[s] = q; if (sq[s].order != (byte)Ord.Attack || sq[s].target != t) OrderAttack(s, t); }
                else if (q.sel == 2 && q.order != (byte)Ord.Attack) { q.sel = 0; sq[s] = q; }
            }
        if (chapter == null || !chapterBot) return;
        // cover: every wall squad ducks while the matchlocks aim
        if (chapter.volley.period > 0 && !chapter.volley.kite && VolleyAiming)
            for (int s = 0; s < S; s++) { var q = sq[s]; if (q.team == 1 && q.alive > 0 && q.cy > 5f) duckT[s] = max(duckT[s], (float)volleyT + .4f); }
        // 1099: archers shoot the tower crews; a squad holds each docking point before the tower arrives
        for (int k = 0; k < towers.Length; k++)
        {
            var t = towers[k];
            if (t.state == 3) { Release(100 + k); continue; }
            if (t.state >= 1 && W.WallZ - t.z < 45f) Hold(100 + k, float2(t.x, W.WallZ), true);
            if (t.state == 1 && W.WallZ - t.z < 120f)
            {
                int tgt = Live(t.crew) ? t.crew : -1;
                if (tgt < 0) for (int s = 0; s < S; s++) if (ctag[s] == CTag.TowerEscort && clink[s] == k && Live(s)) { tgt = s; break; }
                if (tgt >= 0)
                {
                    int n = 0;
                    for (int s = 0; s < S && n < 3; s++)
                    {
                        var r = sq[s]; if (r.team != 1 || r.cls != (byte)Cls.Archer || r.cy < 5f || r.alive < 5 || r.order == (byte)Ord.Rout) continue;
                        if (distance(r.centroid, sq[tgt].centroid) > W.Range * 1.25f) continue;
                        OrderAttack(s, tgt); n++;
                    }
                }
            }
        }
        // 1231: nobody rides out; the horse waits inside for whoever breaks in
        if (chapter.feignedRetreat)
            for (int s = 0; s < S; s++)
            {
                var q = sq[s]; if (q.team != 1 || q.cls != (byte)Cls.Cavalry || isHorn[s] || q.alive == 0 || q.order == (byte)Ord.Rout) continue;
                q.sel = 2; sq[s] = q;
                int t = NearestSquad(0, q.centroid, r => r.centroid.y > W.WallZ + 1f && r.cy < 5f && r.order != (byte)Ord.Rout, 70f);
                if (t >= 0) { if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t); }
                else { float2 home = float2(q.centroid.x < 20 ? -40f : 50f, 208f); if (q.order == (byte)Ord.Attack || distance(q.dest, home) > 3f) OrderMove(s, home, float2(0, -1), 10, false); }
            }
        // 1453: a squad on every shaking marker
        for (int k = 0; k < tunnels.Length; k++)
        {
            if (TunnelShown(k)) Hold(200 + k, TunnelMark(k), false); else Release(200 + k);
        }
        // 1592: a squad over every rolling or digging cart
        for (int k = 0; k < carts.Length; k++)
        {
            var c = carts[k];
            if (c.state >= 1 && c.state < 3 && W.WallZ - c.z < 70f) Hold(300 + k, float2(c.x, W.WallZ), true); else Release(300 + k);
        }
    }

    void Hold(int key, float2 at, bool wall)
    {
        if (held.TryGetValue(key, out int d) && (!Live(d) || sq[d].alive < 6)) { Unreserve(d); held.Remove(key); d = -1; }
        if (!held.ContainsKey(key))
        {
            d = FreeHolder(at, wall ? (byte)Cls.Spear : (byte)Cls.Sword, true);
            if (d < 0) return;
            held[key] = d; var q = sq[d]; q.sel = 2; sq[d] = q;
        }
        d = held[key];
        var h = sq[d];
        if (h.order == (byte)Ord.Attack && h.target >= 0 && distance(sq[h.target].centroid, at) < 12f) return;   // fighting at the post
        float2 dest = wall ? float2(at.x, W.WallZ - .9f) : at;
        if (distance(h.dest, dest) > 1.5f || (h.order != (byte)Ord.Move && distance(h.anchor, dest) > 3f)) OrderMove(d, at, wall ? float2(0, -1) : float2(0, -1), wall ? 6 : 8, wall);
    }
    void Release(int key) { if (held.TryGetValue(key, out int d)) { Unreserve(d); held.Remove(key); } }
    void Unreserve(int d) { var q = sq[d]; if (q.sel == 2) { q.sel = 0; sq[d] = q; } }
}
