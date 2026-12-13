using Unity.Mathematics;
using static Unity.Mathematics.math;

// Horn call: relief horse (defenders) waiting off the map. Blown once or twice a battle, it rides in from a map edge
// toward a chosen point and charges whatever it meets: flank and rear impacts bowl men over and break squads,
// a braced spear front stops it. After each charge it wheels away and charges again.
public partial class BattleSim
{
    public const int HornSquads = 8, HornPer = 4, HornSize = 45;   // two calls of 4 x 45 = 180 riders
    public bool hornEnabled = true;    // tests compare battles with and without the relief
    public bool hornOnly;              // test: no autopilot, yet the horn is blown at the autopilot's moment
    public bool botHorn = true;        // the autopilot blows it (the recorded demo blows it itself)
    public int hornCalls;
    public int HornLeft => hornEnabled ? HornSquads / HornPer - hornCalls : 0;
    public readonly float[] hornT = { -1, -1 };
    public readonly float2[] hornFrom = new float2[2], hornAim = new float2[2];
    public int[] hornSq;
    int[] firstU; bool[] isHorn; byte[] hornPh; float[] hornClock;
    public bool IsHorn(int s) => isHorn[s];

    public const float HornDist = 90f;   // riders appear this far out from the point they are sent at (off the edge of a battle view)
    // where riders sent at aim from direction dir come in: on the map, outside the walls, clear of the cliffs
    public static float2 HornEntry(float2 aim, float2 dir)
    {
        float2 p = aim + normalizesafe(dir, float2(-1, 0)) * HornDist;
        p = float2(clamp(p.x, -236f, 236f), clamp(p.y, -236f, W.WallZ - 12f));
        if (abs(p.x) > 83f && p.y > 166f) p.y = 166f;
        return p;
    }

    public bool CallHorn(float2 from, float2 aim)
    {
        if (HornLeft <= 0 || outcome != 0) return false;
        int g = hornCalls++;
        aim = float2(clamp(aim.x, -200f, 200f), min(aim.y, W.WallZ - 6f));
        float2 f = normalizesafe(aim - from, float2(0, 1)), right = float2(f.y, -f.x);
        var st = W.S((byte)Cls.Cavalry);
        for (int k = 0; k < HornPer; k++)
        {
            int s = hornSq[g * HornPer + k];
            var q = sq[s];
            float2 c = from + right * ((k - (HornPer - 1) * .5f) * 25f) + f * 6f;
            int F = 9;
            for (int m = 0; m < q.size; m++)
            {
                int i = firstU[s] + m, rank = m / F, file = m % F;
                float2 p = c + right * ((file - (F - 1) * .5f) * st.spacing) - f * rank * st.spacing * 1.1f;
                p = clamp(p, -243f, 243f);
                var a = u[i];
                a.state = 0; a.hp = st.hp; a.deadT = 0; a.stun = 0; a.onWall = 0; a.climb = 0; a.swing = 0; a.cd = .5f + (m % 5) * .2f;
                a.pos = float3(p.x, W.Height(p.x, p.y), p.y); a.vel = f * 6f; a.yaw = atan2(f.x, f.y); a.slot = m;
                u[i] = a;
            }
            q.alive = q.size; q.centroid = q.anchor = q.dest = c; q.fwd = q.destFwd = f; q.order = (byte)Ord.Idle; q.morale = 95;
            q.files = F; q.target = -1; q.wall = 0; sq[s] = q;
            start[1] += q.size;
            hornPh[s] = 0; hornClock[s] = 0;
            int t = HornTarget(aim, 70f);
            if (t < 0) t = HornTarget(c, 400f);
            if (t >= 0) OrderAttack(s, t); else OrderMove(s, aim, f, F, false);
        }
        hornT[g] = time; hornFrom[g] = from; hornAim[g] = aim;
        return true;
    }

    // Who the riders go for: the nearest attackers outside the walls, archers and engine or ladder crews first, a spear
    // block last (its front stops a charge).
    public bool hornBlunt;   // test only: the riders go straight for the spear blocks (the wrong charge)
    int HornTarget(float2 from, float maxD)
    {
        int b = -1; float bs = 1e9f;
        for (int s = 0; s < S; s++)
        {
            var r = sq[s];
            if (r.team != 0 || r.alive == 0 || r.cy >= 5f || r.centroid.y >= W.WallZ || r.order == (byte)Ord.Rout) continue;
            float d = distance(r.centroid, from); if (d > maxD) continue;
            float sc = hornBlunt ? d + (r.cls == (byte)Cls.Spear ? -200f : 0f) : d + (r.cls == (byte)Cls.Spear ? 60f : 0f) - (r.cls == (byte)Cls.Archer || r.cls == (byte)Cls.Crew || r.cls == (byte)Cls.Ladder ? 35f : 0f);
            if (sc < bs) { bs = sc; b = s; }
        }
        return b;
    }

    public int hornLeftField;   // riders who rode off the map again (broke, or the relief was over)
    public const float HornStay = 80f;

    // Charge, wheel away ~35 m, charge again, each time at a fresh target. After HornStay seconds, or once a squad is down
    // to a third, it rides back out the way it came; routers go the same way. Off the map they are gone.
    void HornThink()
    {
        if (hornCalls == 0) return;
        for (int n = 0; n < hornCalls * HornPer; n++)
        {
            int s = hornSq[n], g = n / HornPer; var q = sq[s];
            if (q.alive == 0) continue;
            float2 exit = hornFrom[g];
            bool leaving = q.order == (byte)Ord.Rout || hornPh[s] == 2;
            if (leaving && (distance(q.centroid, exit) < 14f || abs(q.centroid.x) > 230f || q.centroid.y < -230f))
            {   // off the map
                for (int m = memStart[s]; m < memStart[s + 1]; m++) { int i = mem[m]; var a = u[i]; if (a.state == 2) continue; a.state = 2; a.hp = 1f; a.deadT = -1f; u[i] = a; hornLeftField++; }
                q.alive = 0; sq[s] = q; continue;
            }
            if (q.order == (byte)Ord.Rout) { if (distance(q.dest, exit) > 1f) { q.dest = exit; sq[s] = q; } continue; }
            if (q.sel != 0) continue;
            hornClock[s] += .5f;
            if (hornPh[s] != 2 && (time - hornT[g] > HornStay || q.alive * 3 < q.size))
            {
                OrderMove(s, exit, normalizesafe(exit - q.centroid, float2(0, -1)), 9, false); hornPh[s] = 2; continue;
            }
            if (hornPh[s] == 2) { if (q.order != (byte)Ord.Move) OrderMove(s, exit, normalizesafe(exit - q.centroid, float2(0, -1)), 9, false); continue; }
            if (hornPh[s] == 0)
            {
                bool ok = q.order == (byte)Ord.Attack && q.target >= 0 && sq[q.target].alive > 0 && sq[q.target].order != (byte)Ord.Rout && sq[q.target].cy < 5f && sq[q.target].centroid.y < W.WallZ;
                if (ok && !(q.combat != 0 && hornClock[s] > 5f)) continue;   // hit and run: never stand in the press
                if (!ok)
                {
                    int t = HornTarget(q.centroid, 140f);
                    if (t < 0) t = NearestSquad(0, q.centroid, r => r.cy < 5f && r.centroid.y < W.WallZ, 90f);   // ride down the routers
                    if (t >= 0) { OrderAttack(s, t); hornClock[s] = 0; }
                    continue;
                }
                float2 away = normalizesafe(q.centroid - sq[q.target].centroid, float2(0, -1));
                float2 rally = q.centroid + away * 35f;
                rally = float2(clamp(rally.x, -230f, 230f), clamp(rally.y, -230f, W.WallZ - 10f));
                if (abs(rally.x) > 78f && rally.y > 150f) rally.y = 150f;
                OrderMove(s, rally, -away, 9, false); hornPh[s] = 1; hornClock[s] = 0;
            }
            else if (q.order == (byte)Ord.Idle || hornClock[s] > 7f)
            {
                int t = HornTarget(q.centroid, 140f);
                if (t >= 0) { OrderAttack(s, t); hornPh[s] = 0; hornClock[s] = 0; }
            }
        }
    }

    // attacking foot massed outside at the foot of the wall: count and centre
    public int WallCrowd(out float2 c)
    {
        int n = 0; c = 0;
        for (int i = 0; i < N; i++)
        {
            var a = u[i];
            if (a.team != 0 || a.state != 0 || a.onWall != 0 || a.cls == (byte)Cls.Archer || a.cls == (byte)Cls.Cavalry) continue;
            if (a.pos.z > W.WallZ - 35f && a.pos.z < W.WallZ - 1f && abs(a.pos.x) < 80f) { n++; c += a.pos.xz; }
        }
        if (n > 0) c /= n;
        return n;
    }

    void BotHorn()
    {
        if (!botHorn || HornLeft <= 0) return;
        if (hornCalls > 0 && time - hornT[hornCalls - 1] < 45f) return;
        int n = WallCrowd(out float2 c);
        if (n == 0) return;
        int need = hornCalls == 0 ? 250 : 180;
        if (n < need || time < 40f) return;
        float2 aim = float2(c.x, W.WallZ - 12f);   // into the backs of men facing the wall
        CallHorn(HornEntry(aim, float2(0, -1)), aim);
    }
}
