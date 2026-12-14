using System.Collections.Generic;
using Unity.Mathematics;
using static Unity.Mathematics.math;
using Random = Unity.Mathematics.Random;

// Gate 2b: the wall's own work. Bowmen on the wall pick their marks by kind (crossbows the men in plate, longbows the
// enemy archers); boiling-oil crews pour on whatever stands at the wall foot or climbs (ladders, the ram); engineers mend
// the wall and the gate near their post; ballista crews shoot bolts at the siege tower, the ram and the catapults first.
// All main thread, every frame (cheap: a handful of squads).
public partial class BattleSim
{
    public const float OilCd = 6.5f, OilReach = 10f, OilDmg = 60f, OilClimb = 140f, OilRam = 220f;
    public const float OilBurn = 12f, OilPoolDps = 10f;   // gate 3+: the poured oil burns on the ground for 12 s (what lies in it burns, the dead for good)
    // where a pour lands: the wall foot within reach of the crew; over the gate the murder holes reach the passage too
    public const float PotReach = 45f, PotR = 5f;   // gate 3: how far out the oil crew throws a fire pot, and how wide it burns
    public static bool InFire((float2 at, float t, bool pot) f, float3 p) => f.pot ? distancesq(f.at, p.xz) < PotR * PotR : InPool(f.at.x, p);
    public static bool InPool(float cx, float3 p) => abs(p.x - cx) <= OilReach && p.z > W.WallZ - 8f && (p.z < W.WallZ - 1.2f || (abs(p.x - W.GateX) < W.GateHW + 1f && p.z < W.WallZ + 5f));
    public const float BoltCd = 7f, BoltRange = 190f, BoltCrew = 420f, BoltMan = 170f, BoltChamp = 320f;
    public const float RepairRate = .9f, RepairReach = 14f;   // wall HP a second per engineer at work
    public struct Bolt { public float3 from, to; public float t0; }
    public readonly List<Bolt> bolts = new List<Bolt>();                       // the view draws these
    public readonly List<(float2 at, float t, bool pot)> pours = new List<(float2, float, bool)>();   // pot: a fire pot thrown onto a heap of the fallen dead (gate 3)
    public readonly List<int2> rebuilt = new List<int2>();                      // (column,row) blocks put back: the view drains this
    public int oilPours, oilKills, boltsShot, boltKills, ladBurnt, oilOnDead; public float wallMended, poolDmg;
    float[] crewT; float crewThink; Random crng;

    bool CrewOk(Squad q) => q.team == 1 && q.alive >= 3 && q.order != (byte)Ord.Rout;

    void CrewStep(float dt)
    {
        if (crewT == null) { crewT = new float[S]; crng = new Random(seed * 13u + 7u); for (int s = 0; s < S; s++) crewT[s] = 2f + s % 4; }
        bool think = (crewThink -= dt) <= 0; if (think) crewThink = .5f;
        if (think && lordMode && Fantasy) BurnPools(.5f);
        for (int s = 0; s < S; s++)
        {
            var q = sq[s]; if (!W.Crew(q.typ) || !CrewOk(q)) continue;
            float man = saturate(q.alive / (float)max(1, q.size));
            if (q.typ == (byte)Tp.Engineer) { Mend(s, q, dt); continue; }
            crewT[s] -= dt * (.4f + .6f * man);
            if (crewT[s] > 0 || q.cy < 5f) continue;   // only from the wall walk
            if (q.typ == (byte)Tp.Oil) { if (Pour(s, q)) crewT[s] = OilCd; else crewT[s] = .5f; }
            else if (q.typ == (byte)Tp.Ballista) { if (Shoot(s, q)) crewT[s] = BoltCd; else crewT[s] = 1f; }
        }
        if (bolts.Count > 60) bolts.RemoveRange(0, bolts.Count - 60);
        if (pours.Count > 40) pours.RemoveRange(0, pours.Count - 40);
    }

    void Kill(int i, float d)
    {
        var a = u[i]; if (a.state == 2 || d <= 0) return;
        a.hp -= d;
        if (a.hp <= 0) { if (a.state == 1) a.pos.y = W.Height(a.pos.x, a.pos.z); a.state = 2; a.deadT = 0; loss[a.squad] = loss[a.squad] + 1; kills[a.team] = kills[a.team] + 1; }
        u[i] = a;
    }

    // ---- boiling oil: everyone at the wall foot within reach, climbers burnt off their ladders, the ram's crew under its roof ----
    bool Pour(int s, Squad q)
    {
        float cx = q.centroid.x; int hits = 0, climb = 0, dead = 0;
        bool fantasy = lordMode && Fantasy;
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.team != 0 || abs(a.pos.x - cx) > OilReach) continue;
            if (a.state == 2) { if (fantasy && RisesAgain(i) && InPool(cx, a.pos)) dead++; continue; }   // the fallen dead, before they get up
            if (a.state == 1) climb++;
            else if (a.onWall == 0 && InPool(cx, a.pos)) hits++;
        }
        int ram = -1;
        for (int e = 0; e < eng.Length; e++) if (eng[e].kind == 2 && eng[e].state == 0 && abs(sq[eng[e].squad].centroid.x - cx) < OilReach + 2f && sq[eng[e].squad].centroid.y > W.WallZ - 9f) ram = eng[e].squad;
        if (hits + climb * 3 + dead * 5 < 5 && ram < 0) return fantasy && Pot(cx);   // gate 3: one of the dead at the foot is worth a pour; else a fire pot onto a heap of them further out
        if (dead > 0) oilOnDead++;
        oilPours++; pours.Add((float2(cx, W.WallZ - 3.5f), time, false));
        int budget = 36, k0 = kills[0];
        for (int i = 0; i < N && budget > 0; i++)
        {
            var a = u[i]; if (a.team != 0 || a.state == 2 || abs(a.pos.x - cx) > OilReach) continue;
            float arm = W.S(a.typ).armor * .4f;
            if (a.state == 1) { Kill(i, OilClimb * (1 - arm)); budget--; }
            else if (a.onWall == 0 && InPool(cx, a.pos)) { Kill(i, (a.squad == ram ? OilRam : OilDmg) * (1 - arm) * (.75f + .5f * crng.NextFloat())); budget--; }
        }
        for (int k = 0; k < lad.Length; k++)
            if (lad[k].y > 0 && abs(lad[k].x - cx) < OilReach && !(lordMode && towerUp && k == TowerLad) && crng.NextFloat() < .35f) { Topple(k, false); ladBurnt++; }
        oilKills += kills[0] - k0;
        return true;
    }

    // ---- gate 3: a fire pot (a jar of the boiling oil with a burning rag) thrown onto the thickest heap of the fallen dead
    // in front of the crew's stretch of wall, so they do not get up again ----
    public int potsThrown;
    bool Pot(float cx)
    {
        int best = -1, bn = 0;
        for (int i = 0; i < N; i++)
        {
            if (!RisesAgain(i)) continue; var a = u[i];
            if (u[i].team != 0 || abs(a.pos.x - cx) > PotReach || a.pos.z > W.WallZ - 1f || a.pos.z < W.WallZ - PotReach || a.deadT > 6f) continue;
            int n = 0;
            for (int j = 0; j < N; j++) if (RisesAgain(j) && distancesq(u[j].pos.xz, a.pos.xz) < PotR * PotR) n++;
            if (n > bn) { bn = n; best = i; }
        }
        if (bn < 3) return false;
        potsThrown++; oilPours++; oilOnDead++;
        pours.Add((u[best].pos.xz, time, true));
        return true;
    }

    // ---- gate 3: the oil still burns where it fell; whoever stands in it is scorched (the dead lying in it: FantasyStep) ----
    void BurnPools(float dt)
    {
        int k0 = kills[0];
        foreach (var p in pours)
        {
            float age = time - p.t; if (age < 1f || age > OilBurn) continue;   // the splash itself already hurt them
            for (int i = 0; i < N; i++)
            {
                var a = u[i]; if (a.team != 0 || a.state != 0 || a.onWall != 0 || W.Flies(a.typ) || !InFire(p, a.pos)) continue;
                float d = OilPoolDps * dt * (1 - W.S(a.typ).armor * .4f); Kill(i, d); poolDmg += d;
            }
        }
        oilKills += kills[0] - k0;
    }

    // ---- ballista: one bolt, engines first ----
    bool Shoot(int s, Squad q)
    {
        float2 c = q.centroid; float r = BoltRange;
        if (lordMode && Fantasy && BoltTroll(c, r, true)) return true;   // gate 3: a troll at the wall comes before the engines
        int crewSq = -1; float bd = r;
        if (lordMode && towerCrew >= 0 && !towerUp && sq[towerCrew].alive > 0) { float d = distance(sq[towerCrew].centroid, c); if (d < bd) { bd = d; crewSq = towerCrew; } }
        if (crewSq < 0)
            for (int e = 0; e < eng.Length; e++)
            {
                if (eng[e].state != 0) continue; int es = eng[e].squad; if (sq[es].alive == 0) continue;
                float d = distance(sq[es].centroid, c) - (eng[e].kind == 2 ? 40f : 0f); if (d < bd) { bd = d; crewSq = es; }
            }
        float3 from = float3(c.x, W.WallTop + 1.4f, W.WallZ - .5f);
        if (crewSq >= 0)
        {   // a bolt into the crew: whoever stands where it lands
            int m0 = memStart[crewSq], mc = memStart[crewSq + 1] - m0; if (mc <= 0) return false;
            var t = u[mem[m0 + crng.NextInt(mc)]]; float3 hit = t.pos + float3(0, 1f, 0);
            int k0 = kills[0];
            for (int m = m0; m < m0 + mc; m++) { int i = mem[m]; if (distancesq(u[i].pos.xz, t.pos.xz) < 2.6f * 2.6f) Kill(i, BoltCrew); }
            boltKills += kills[0] - k0; boltsShot++; bolts.Add(new Bolt { from = from, to = hit, t0 = time });
            return true;
        }
        if (Fantasy && BoltTroll(c, r, false)) return true;   // gate 3: then any troll in reach
        for (int w = 0; w < 3 && lordMode; w++)
        {   // the champion, if he is in reach
            int ci = champU[w]; if (ci < 0 || u[ci].state != 0 || waveT[u[ci].squad] > time) continue;
            if (distance(u[ci].pos.xz, c) > r) continue;
            Kill(ci, BoltChamp); boltsShot++; bolts.Add(new Bolt { from = from, to = u[ci].pos + float3(0, 1.4f, 0), t0 = time });
            return true;
        }
        // the thickest crowd in reach: the bolt goes through a file of men
        int best = -1; float bs = 0;
        for (int o = 0; o < S; o++)
        {
            var e = sq[o]; if (e.team != 0 || e.alive < 8 || e.order == (byte)Ord.Rout || e.cy > 5f) continue;
            float d = distance(e.centroid, c); if (d > r || d < 6f) continue;
            float sc = e.alive * (e.centroid.y > W.WallZ - 50f ? 1.5f : 1f); if (sc > bs) { bs = sc; best = o; }
        }
        if (best < 0) return false;
        {
            int m0 = memStart[best], mc = memStart[best + 1] - m0; if (mc <= 0) return false;
            var t = u[mem[m0 + crng.NextInt(mc)]];
            float2 dir = normalizesafe(t.pos.xz - c); int n = 0, k0 = kills[0];
            for (int m = m0; m < m0 + mc && n < 4; m++)
            {
                int i = mem[m]; float2 rel = u[i].pos.xz - t.pos.xz; float along = dot(rel, dir), side = abs(dot(rel, float2(dir.y, -dir.x)));
                if (along > -.5f && along < 6f && side < .8f) { Kill(i, BoltMan * (1 - W.S(u[i].typ).armor * .5f)); n++; }
            }
            boltKills += kills[0] - k0; boltsShot++; bolts.Add(new Bolt { from = from, to = t.pos + float3(dir.x * 5f, 1f, dir.y * 5f), t0 = time });
        }
        return true;
    }

    // gate 3: a bolt is the one thing that really hurts a troll; it staggers him, and while he reels he does not beat the wall
    public const float BoltTrollDmg = 600f, TrollStagger = 5.5f;
    public int trollStuns; public float boltTrollDmg;
    float[] trollStun;
    public bool TrollReels(int i) => trollStun != null && i < trollStun.Length && time < trollStun[i];
    bool BoltTroll(float2 c, float r, bool atWallOnly)
    {
        int bt = -1; float bdd = r;
        for (int i = 0; i < N; i++)
        {
            var a = u[i]; if (a.team != 0 || a.state != 0 || !W.Big(a.typ) || (atWallOnly && a.pos.z < W.WallZ - 90f)) continue;
            float dd = distance(a.pos.xz, c) + (TrollReels(i) ? 30f : 0f);   // one still reeling can wait for the next bolt
            if (dd < bdd) { bdd = dd; bt = i; }
        }
        if (bt < 0) return false;
        if (trollStun == null) trollStun = new float[N];
        float hp0 = u[bt].hp; int k0 = kills[0];
        Kill(bt, BoltTrollDmg); boltTrollDmg += hp0 - max(0, u[bt].hp);
        trollStun[bt] = time + (u[bt].typ == (byte)Tp.TrollChief ? TrollStagger * .5f : TrollStagger); trollStuns++;
        boltKills += kills[0] - k0; boltsShot++;
        float3 from = float3(c.x, W.WallTop + 1.4f, W.WallZ - .5f);
        bolts.Add(new Bolt { from = from, to = u[bt].pos + float3(0, 2.2f, 0), t0 = time });
        return true;
    }

    // ---- engineers: the most battered stretch near their post comes back up, a row at a time; the gate is shored up ----
    void Mend(int s, Squad q, float dt)
    {
        if (q.combat != 0 && q.target >= 0) return;
        float rate = RepairRate * q.alive * dt, cx = q.centroid.x;
        int best = -1; float bf = 1f;
        for (int c = 0; c < W.Cols; c++)
        {
            if (W.SolidCol(c) || lvl[c] == 255 || colMax[c] <= 0 || abs(W.ColX(c) - cx) > RepairReach) continue;
            float f = colHp[c] / colMax[c]; if (f < bf - .02f) { bf = f; best = c; }
        }
        if (best >= 0)
        {
            float x = W.ColX(best);
            for (int i = 0; i < N; i++) { var a = u[i]; if (a.team == 0 && a.state != 2 && abs(a.pos.x - x) < 3f && abs(a.pos.z - W.WallZ) < 4f) return; }   // not while they stand in it
            colHp[best] = min(colMax[best], colHp[best] + rate); wallMended += rate;
            int rows = Campaign.Rows(colHp[best], colMax[best]), old = lvl[best];
            if (rows > old) { for (int r = old; r < rows; r++) rebuilt.Add(int2(best, r)); lvl[best] = (byte)rows; if (old <= 1) UpdatePasses(); }
            return;
        }
        if (!gateOpen && abs(W.GateX - cx) < RepairReach && gateHp < gateMax) { float add = min(gateMax - gateHp, rate * .6f); gateHp += add; wallMended += add; }
    }

    // ---- the wall's bowmen choose their own marks in the lord's battle (the player rides; the wall shoots) ----
    void WallFire()
    {
        for (int s = 0; s < S; s++)
        {
            var q = sq[s];
            if (q.team != 1 || q.wall == 0 || !W.Shoots(q.typ) || q.alive == 0 || q.order == (byte)Ord.Rout || q.sel != 0) continue;
            float rg = W.RangeOf(q.typ) * 1.3f; float2 c = q.centroid;
            if (q.order == (byte)Ord.Attack && q.target >= 0 && sq[q.target].alive > 0 && sq[q.target].order != (byte)Ord.Rout && distance(sq[q.target].centroid, c) < rg && (s + (int)(time * 2f)) % 6 != 0) continue;
            if (q.order == (byte)Ord.Move) continue;
            int t = -1; float bs = -1e9f; byte qt = q.typ;
            for (int o = 0; o < S; o++)
            {
                var e = sq[o]; if (e.team != 0 || e.alive == 0 || e.order == (byte)Ord.Rout || (lordMode && waveT[o] > time + 5f)) continue;
                float d = distance(e.centroid, c); if (d > rg) continue;
                float sc = -d + min(e.alive, 40) * .6f + (e.centroid.y > W.WallZ - 45f ? 25f : 0f);
                if (qt == (byte)Tp.Crossbow && (e.typ == (byte)Tp.Heavy || e.cls == (byte)Cls.Cavalry)) sc += 90f;        // bolts for the men in plate, and horse
                if (qt == (byte)Tp.Longbow && e.cls == (byte)Cls.Archer) sc += 70f;                                          // the long bows outrange theirs
                if ((qt == (byte)Tp.Archer || qt == (byte)Tp.Hunter) && e.typ == (byte)Tp.Heavy) sc -= 40f;                 // arrows glance off plate
                if (e.cls == (byte)Cls.Crew) sc -= 30f;
                if (qt == (byte)Tp.Crossbow && W.Big(e.typ)) sc += 80f;                                                       // gate 3: bolts for the trolls
                if (e.typ == (byte)Tp.Harpy) sc -= 60f;   /* gate 3: harpies fly high over the wall walk (its arrows do half): the ground first; once over the wall they are the yard's */                                            // gate 3: over the wall already: the yard's                                                                       // under a roof
                if (sc > bs) { bs = sc; t = o; }
            }
            if (t >= 0 && (q.order != (byte)Ord.Attack || q.target != t)) OrderAttack(s, t);
        }
    }
}
