using Unity.Mathematics;
using static Unity.Mathematics.math;

// Horn call: relief horse (defenders) waiting off the map. Blown at most twice a battle, it rides in from a map edge
// toward a chosen point and charges whatever it meets: flank and rear impacts bowl men over and break squads, a braced
// spear front wrecks it. It charges, wheels away and charges again for a while, then rides back out the way it came;
// the riders who make it home are the ones the next call brings.
public partial class BattleSim
{
    public const int HornSquads = 4, HornPer = 4, HornSize = 45, HornMaxCalls = 2;   // one pool of 4 x 45 = 180 riders
    public const int HornPool = HornSquads * HornSize;
    public bool hornEnabled = true;    // tests compare battles with and without the relief
    public bool hornOnly;              // test: no autopilot, yet the horn is blown at the autopilot's moment
    public bool botHorn = true;        // the autopilot blows it (the recorded demo blows it itself)
    public bool hornBlunt;             // test only: the riders go straight for the spear blocks (the wrong charge)
    public int hornCalls;
    public int HornLeft => hornEnabled ? (lordMode ? 1 : HornMaxCalls) - hornCalls : 0;
    int HSize => lordMode ? LordHornSize : HornSize;
    public readonly float[] hornT = { -1, -1 };
    public readonly float2[] hornFrom = new float2[2], hornAim = new float2[2];
    public readonly int[] hornSent = new int[2], hornBack = new int[2];
    public int[] hornSq;
    int[] firstU; bool[] isHorn; byte[] hornPh; float[] hornClock; int[] hornIn;
    public bool IsHorn(int s) => isHorn[s];
    public int hornLeftField;   // riders who rode home (and wait in reserve again)

    public bool HornOnField { get { if (hornSq == null) return false; foreach (int s in hornSq) if (sq[s].alive > 0) return true; return false; } }
    public int HornReserve
    {
        get
        {
            int n = 0; if (hornSq == null) return 0;
            foreach (int s in hornSq) for (int m = 0; m < HSize; m++) { var a = u[firstU[s] + m]; if (a.state == 2 && a.hp > 0f) n++; }
            return n;
        }
    }
    public bool CanHorn => HornLeft > 0 && outcome == 0 && !HornOnField && HornReserve >= 20;
    // of the 180, how many are gone for good (dead); riders still out at the end count as alive
    public int HornLost { get { int n = 0; if (hornSq == null) return 0; foreach (int s in hornSq) for (int m = 0; m < HSize; m++) { var a = u[firstU[s] + m]; if (a.state == 2 && a.hp <= 0f) n++; } return n; } }

    public const float HornDist = 90f;   // riders appear this far out from the point they are sent at (off the edge of a battle view)
    // where riders sent at aim from direction dir come in: on the map, outside the walls, clear of the cliffs
    public static float2 HornEntry(float2 aim, float2 dir)
    {
        float2 p = aim + normalizesafe(dir, float2(-1, 0)) * HornDist;
        p = float2(clamp(p.x, -236f, 236f), clamp(p.y, -236f, W.WallZ - 12f));
        if (abs(p.x) > 163f && p.y > 166f) p.y = 166f;
        return p;
    }

    public bool CallHorn(float2 from, float2 aim)
    {
        if (!CanHorn) return false;
        int g = hornCalls++;
        aim = float2(clamp(aim.x, -200f, 200f), lordMode ? clamp(aim.y, -200f, 236f) : min(aim.y, W.WallZ - 6f));
        float2 f = normalizesafe(aim - from, float2(0, 1)), right = float2(f.y, -f.x);
        var st = W.S((byte)Cls.Cavalry);
        int sent = 0;
        for (int k = 0; k < HornPer; k++)
        {
            int s = hornSq[k];
            var q = sq[s];
            float2 c = from + right * ((k - (HornPer - 1) * .5f) * 25f) + f * 6f;
            int F = 9, n = 0;
            for (int m = 0; m < HSize; m++)
            {
                int i = firstU[s] + m; var a = u[i];
                if (!(a.state == 2 && a.hp > 0f)) continue;   // the dead stay dead
                int rank = n / F, file = n % F;
                float2 p = c + right * ((file - (F - 1) * .5f) * st.spacing) - f * rank * st.spacing * 1.1f;
                p = clamp(p, -243f, 243f);
                a.state = 0; a.deadT = 0; a.stun = 0; a.onWall = 0; a.climb = 0; a.swing = 0; a.cd = .5f + (m % 5) * .2f;
                a.pos = float3(p.x, W.Height(p.x, p.y), p.y); a.vel = f * 6f; a.yaw = atan2(f.x, f.y); a.slot = n;
                u[i] = a; n++;
            }
            hornIn[s] = n; sent += n;
            if (n == 0) continue;
            q.alive = n; q.centroid = q.anchor = q.dest = c; q.fwd = q.destFwd = f; q.order = (byte)Ord.Idle; q.morale = 95;
            q.files = F; q.target = -1; q.wall = 0; q.sel = 0; q.ride = 0; sq[s] = q;
            if (g == 0) start[1] += n;
            hornPh[s] = 0; hornClock[s] = 0;
            int t = HornTarget(aim, 70f);
            if (t < 0) t = HornTarget(c, 400f);
            if (t >= 0) OrderAttack(s, t); else OrderMove(s, aim, f, F, false);
        }
        hornT[g] = time; hornFrom[g] = from; hornAim[g] = aim; hornSent[g] = sent;
        return true;
    }

    // Who the riders go for: the nearest attackers outside the walls; archers and engine or ladder crews first, a spear
    // block last and a braced one never (its front wrecks a charge).
    int HornTarget(float2 from, float maxD)
    {
        int b = -1; float bs = 1e9f;
        for (int s = 0; s < S; s++)
        {
            var r = sq[s];
            if (r.team != 0 || r.alive == 0 || r.cy >= 5f || (!lordMode && r.centroid.y >= W.WallZ) || r.order == (byte)Ord.Rout) continue;
            float d = distance(r.centroid, from); if (d > maxD) continue;
            bool spear = r.cls == (byte)Cls.Spear;
            float sc = hornBlunt ? d + (spear ? -200f : 0f)
                : d + (spear ? (r.brace != 0 ? 200f : 60f) : 0f) - (r.cls == (byte)Cls.Archer || r.cls == (byte)Cls.Crew || r.cls == (byte)Cls.Ladder ? 35f : 0f);
            if (sc < bs) { bs = sc; b = s; }
        }
        return b;
    }

    public const float HornStay = 20f;   // seconds of charging before the relief rides home
    public const float HornHp = 1.8f;
    float hornHome = -99f;   // when the last rider got home    // relief knights: armoured men on armoured horses

    // Charge, wheel away ~35 m, charge again, each time at a fresh target. After HornStay seconds, or once a squad has
    // lost 40 % of the riders it came with, it rides back out the way it came; routers go the same way. Home, they wait
    // in reserve for the next call.
    void HornThink()
    {
        if (hornCalls == 0) return;
        int g = hornCalls - 1;
        float2 exit = hornFrom[g];
        var st = W.S((byte)Cls.Cavalry);
        foreach (int s in hornSq)
        {
            var q = sq[s];
            if (q.alive == 0) continue;
            bool leaving = q.order == (byte)Ord.Rout || hornPh[s] == 2;
            if (leaving && (distance(q.centroid, exit) < 14f || abs(q.centroid.x) > 230f || q.centroid.y < -230f))
            {   // home: back into reserve
                for (int m = memStart[s]; m < memStart[s + 1]; m++)
                {
                    int i = mem[m]; var a = u[i]; if (a.state == 2) continue;
                    a.state = 2; a.deadT = -1f; a.hp = st.hp * HornHp; hornHome = time; a.stun = 0; u[i] = a; hornLeftField++; hornBack[g]++;
                }
                q.alive = 0; q.order = (byte)Ord.Idle; q.ride = 0; sq[s] = q; continue;
            }
            if (q.order == (byte)Ord.Rout) { if (distance(q.dest, exit) > 1f) { q.dest = exit; sq[s] = q; } continue; }
            if (q.sel != 0) continue;
            hornClock[s] += .5f;
            if (hornPh[s] != 2 && (time - hornT[g] > HornStay || q.alive * 4 < hornIn[s] * 3))
            {
                OrderMove(s, exit, normalizesafe(exit - q.centroid, float2(0, -1)), 9, false); q = sq[s]; q.ride = 1; sq[s] = q; hornPh[s] = 2; continue;
            }
            if (hornPh[s] == 2) { if (q.order != (byte)Ord.Move) { OrderMove(s, exit, normalizesafe(exit - q.centroid, float2(0, -1)), 9, false); q = sq[s]; q.ride = 1; sq[s] = q; } continue; }
            if (hornPh[s] == 0)
            {
                bool ok = q.order == (byte)Ord.Attack && q.target >= 0 && sq[q.target].alive > 0 && sq[q.target].order != (byte)Ord.Rout && sq[q.target].cy < 5f && sq[q.target].centroid.y < W.WallZ;
                if (ok && !hornBlunt && sq[q.target].brace != 0 && q.combat == 0) ok = false;   // the target set spears: pick another
                if (ok && !(q.combat != 0 && hornClock[s] > 3.5f)) continue;   // hit and run: never stand in the press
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
                OrderMove(s, rally, -away, 9, false); q = sq[s]; q.ride = 1; sq[s] = q; hornPh[s] = 1; hornClock[s] = 0;
            }
            else if (q.order == (byte)Ord.Idle || hornClock[s] > 7f)
            {
                int t = HornTarget(q.centroid, 140f);
                if (t >= 0) { OrderAttack(s, t); q = sq[s]; q.ride = 0; sq[s] = q; hornPh[s] = 0; hornClock[s] = 0; }
            }
        }
    }

    // ---------------- spear brace ----------------
    // A spear block that sees horse coming at it halts, faces it and grounds its spears. Horse in front of it: at once.
    // Horse on its flank or behind: it has to wheel first (longer the further round), and a block packed against the
    // wall foot cannot wheel at all. That is the window the horn is for.
    static bool Pressed(Squad q) => q.centroid.y > W.WallZ - 38f && abs(q.centroid.x) < 85f;
    static float2 Heading(Squad r, NativeSquads sqs)
    {
        if (r.order == (byte)Ord.Attack && r.target >= 0) return normalizesafe(sqs[r.target].centroid - r.centroid, r.fwd);
        if (r.order == (byte)Ord.Move || r.order == (byte)Ord.Rout) return normalizesafe(r.dest - r.centroid, r.fwd);
        return r.fwd;
    }
    public int braces;   // times a block set spears

    void BraceThink()
    {
        var sqs = new NativeSquads(sq);
        for (int s = 0; s < S; s++)
        {
            var q = sq[s];
            if (q.cls != (byte)Cls.Spear) continue;
            if (q.alive < 6 || q.order == (byte)Ord.Rout || q.wall != 0 || q.cy >= 5f) { if (q.brace != 0 || q.braceT != 0) { q.brace = 0; q.braceT = 0; sq[s] = q; } continue; }
            int thr = -1; float td = 70f;   /* a spear line sees horse coming from 70 m */
            for (int o = 0; o < S; o++)
            {
                var r = sq[o];
                if (r.team == q.team || r.cls != (byte)Cls.Cavalry || r.alive < 5 || r.order == (byte)Ord.Rout || r.cy >= 5f) continue;
                if ((r.centroid.y > W.WallZ) != (q.centroid.y > W.WallZ)) continue;   // the wall is between them
                float d = distance(r.centroid, q.centroid); if (d >= td) continue;
                if (r.order == (byte)Ord.Idle && d > 20f) continue;   // standing horse is no charge
                if (dot(normalizesafe(q.centroid - r.centroid), Heading(r, sqs)) < .3f && d > 12f) continue;   // not coming at us
                td = d; thr = o;
            }
            if (thr < 0)
            {
                if (q.brace != 0) { q.braceT -= .5f; if (q.braceT <= -2f) { q.brace = 0; q.braceT = 0; } }
                else q.braceT = 0;
                sq[s] = q; continue;
            }
            float2 to = normalizesafe(sq[thr].centroid - q.centroid, q.fwd);
            if (q.brace != 0) { q.braceDir = to; q.braceT = 0; sq[s] = q; continue; }
            float ang = degrees(acos(clamp(dot(q.fwd, to), -1f, 1f)));
            bool set = false;
            if (ang <= 70f) set = true;
            else if (!Pressed(q)) { q.braceT += .5f; set = q.braceT >= ang / 45f; }
            if (set) { q.brace = 1; q.braceDir = to; q.fwd = to; q.braceT = 0; braces++; }
            sq[s] = q;
        }
    }

    // read access to squads for static helpers
    readonly struct NativeSquads
    {
        readonly Unity.Collections.NativeArray<Squad> a;
        public NativeSquads(Unity.Collections.NativeArray<Squad> a) { this.a = a; }
        public Squad this[int i] => a[i];
    }

    // ---------------- when the autopilot blows the horn ----------------
    // attacking foot massed outside at the foot of the wall: count and centre
    public int WallCrowd(out float2 c)
    {
        int n = 0; c = 0;
        for (int i = 0; i < N; i++)
        {
            var a = u[i];
            if (a.team != 0 || a.state != 0 || a.onWall != 0 || a.cls == (byte)Cls.Archer || a.cls == (byte)Cls.Cavalry) continue;
            if (a.pos.z > W.WallZ - 35f && a.pos.z < W.WallZ - 1f && abs(a.pos.x) < 160f) { n++; c += a.pos.xz; }
        }
        if (n > 0) c /= n;
        return n;
    }

    // Judge a charge at aim from direction dir: men it would catch on the flank or from behind, against spear men who
    // would meet it braced (facing it already, or loose enough to wheel round in time).
    public float HornScore(float2 aim, float2 dir, out int exposed, out int risk)
    {
        float2 entry = HornEntry(aim, dir), a = normalizesafe(aim - entry, float2(0, 1));
        exposed = 0; risk = 0;
        for (int s = 0; s < S; s++)
        {
            var r = sq[s];
            if (r.team != 0 || r.alive == 0 || r.order == (byte)Ord.Rout || r.cy >= 5f || r.centroid.y >= W.WallZ || r.cls == (byte)Cls.Cavalry) continue;
            float d = distance(r.centroid, aim);
            float facing = dot(r.fwd, -a);   // > .34: facing the riders (within 70 degrees)
            if (r.cls == (byte)Cls.Spear)
            {
                float2 e = r.centroid - entry; float tt = clamp(dot(e, a), 0f, distance(aim, entry)); float off = length(e - a * tt);
                bool inWay = d < 40f || off < 18f;
                if (inWay && (facing > .34f || !Pressed(r) || r.brace != 0)) { risk += r.alive; continue; }
            }
            if (d < 28f && facing <= .34f) exposed += r.alive;
        }
        return exposed - 2f * risk;
    }

    void BotHorn()
    {
        if (!botHorn || !CanHorn || time < 35f) return;
        if (hornCalls > 0 && (HornReserve < 150 || time - hornHome < 20f)) return;   // a second call only with a rested, sizeable troop
        float best = -1e9f; float2 bAim = 0, bDir = 0; int bEx = 0;
        float2[] dirs = { float2(-1, 0), float2(1, 0), float2(0, -1) };
        for (int s = 0; s < S; s++)
        {
            var r = sq[s];   // candidate aims: the attacking foot outside the walls
            if (r.team != 0 || r.alive < 15 || r.order == (byte)Ord.Rout || r.cy >= 5f || r.centroid.y >= W.WallZ - 2f || r.cls == (byte)Cls.Cavalry || r.cls == (byte)Cls.Spear) continue;
            foreach (var dir in dirs)
            {
                float sc = HornScore(r.centroid, dir, out int ex, out _);
                if (sc > best) { best = sc; bAim = r.centroid; bDir = dir; bEx = ex; }
            }
        }
        int need = hornCalls == 0 ? 170 : 200;
        if (bEx < need || best < need * .8f) return;
        CallHorn(HornEntry(bAim, bDir), bAim);
    }
}
