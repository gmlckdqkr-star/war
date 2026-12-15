using Unity.Mathematics;
using static Unity.Mathematics.math;

// Gate 5: the army that rides with the lord. Phone play said the squads only trailed behind the horse in a line and the
// lord was three times faster than his men: "a dumb computer". Now:
//  - no order: a squad guards the ground around where it stands (its building, its post). It goes for any foe within
//    30 m of it and comes back once he is down or gone (shooters stand and shoot).
//  - FOLLOW is a formation, not a trail: wings left and right of the lord, the rest behind, all facing where he faces.
//    A squad in it sets on any foe within 20 m of its place or of itself, then forms up again.
//  - CHARGE: every squad with him goes for the enemy ahead of him, at the run (the horse first: it is fastest).
//  - while squads follow, the lord rides at their pace (the slowest + 10 %); SPRINT (a double tap on the stick) leaves them.
// Numbers for the bot run: squad-seconds stood idle with a foe within 20 m; the share of the following squads' blows
// struck without a charge order.
public partial class BattleSim
{
    public const float GuardR = 30f, GuardLeash = 50f, SlotEngageR = 20f, FollowJog = 1.35f, ChargeRun = 1.5f, MarchK = 1.1f;
    public byte[] intent;                 // per squad: 0 holds its ground, 1 in formation with the lord, 2 fights on its own, 3 charges, 4 goes back
    float[] chargeUntil;
    // gate 5b: how the horse answers the stick. 0 quick (turns and stops at once), 1 smooth, 2 the old horse (gate 5 and before)
    public int lordFeel;
    public bool lordSprint;
    // gate 5b: the first wave forgives: when he falls, his men carry him back to the keep and he rides again at half strength
    public bool lordRescue; public int lordRescues;
    // gate 5b: a building put up on his square: he rides clear of it
    public void LordNudge(float2 p)
    {
        if (lordU < 0 || W.Blocked(p, 1, 0, lvl, gateOpen)) return;
        var a = u[lordU]; a.pos = float3(p.x, W.Height(p.x, p.y), p.y); u[lordU] = a; lordSpeed = 0;
    }               // the player (or the bot) lets the horse go: the squads are left behind
    public float marchCap = LordMax;      // the lord's top speed while squads ride with him
    public float idleNearT, nearT;        // squad-seconds standing without fighting with a foe within 20 m / with one within 20 m
    public float follDmg, follDmgFree;    // damage dealt by squads following the lord: all, and without a charge order
    public float[] dealt;                 // per squad: damage dealt
    public float[] idleWho;               // per squad: seconds counted idle (the test prints the worst)

    // formation places in the lord's frame (x: to his right, y: ahead), filled horse first (the wings), then foot, then bows (the back)
    static readonly float2[] Slot =
    {
        float2(-16f, -2f), float2(16f, -2f), float2(0f, -15f), float2(-18f, -18f), float2(18f, -18f),
        float2(0f, -30f), float2(-20f, -33f), float2(20f, -33f), float2(-32f, -10f), float2(32f, -10f), float2(0f, -44f),
    };

    void TroopInit()
    {
        intent = new byte[S]; chargeUntil = new float[S]; dealt = new float[S]; idleWho = new float[S];
        for (int s = 0; s < S; s++) chargeUntil[s] = -1f;
    }

    static bool In(float2 p) => p.y > W.WallZ - 2f;   // inside the walls (a squad at the wall foot inside the gate counts as in)
    static bool Ground(Squad r) => r.cy < 5f && r.alive > 0 && r.order != (byte)Ord.Rout;
    static int RankOf(Squad q) => W.Base(q.typ) == 3 ? 0 : W.Shoots(q.typ) ? 2 : 1;
    void SetRun(int s, float v) { var q = sq[s]; if (q.run != v) { q.run = v; sq[s] = q; } }

    // the squads with the lord (every half second, from LordThink)
    readonly System.Collections.Generic.List<int> fl = new System.Collections.Generic.List<int>();
    void FollowThink(float2 lp)
    {
        fl.Clear();
        for (int s = 0; s < S; s++)
        {
            if (!follow[s] || s == guardSq) continue;
            var q = sq[s]; if (q.alive == 0 || q.order == (byte)Ord.Rout) { follow[s] = false; intent[s] = 0; SetRun(s, 1f); continue; }
            fl.Add(s);
        }
        fl.Sort((a, b) => RankOf(sq[a]) != RankOf(sq[b]) ? RankOf(sq[a]).CompareTo(RankOf(sq[b])) : a.CompareTo(b));
        float2 f = LordFwd, r = float2(f.y, -f.x);
        float cap = LordMax;
        for (int k = 0; k < fl.Count; k++)
        {
            int s = fl[k]; var q = sq[s];
            float2 o = Slot[min(k, Slot.Length - 1)] + (k >= Slot.Length ? float2(0, -12f * (k - Slot.Length + 1)) : 0);
            float2 slot = lp + r * o.x + f * o.y;
            if (distance(q.centroid, lp) < 60f) cap = min(cap, W.S(q.typ).speed * FollowJog * MarchK);
            if (intent[s] == 3)
            {   // charging: on until the foe they went for is down or running, or 15 s
                bool on = time < chargeUntil[s] && q.order == (byte)Ord.Attack && q.target >= 0 && sq[q.target].alive > 0 && sq[q.target].order != (byte)Ord.Rout;
                if (on) continue;
            }
            float reach = W.Shoots(q.typ) ? min(W.RangeOf(q.typ) * .5f, 40f) : SlotEngageR;
            bool qi = In(q.centroid);
            int t = NearestSquad(0, q.centroid, r => Ground(r) && In(r.centroid) == qi, reach);   // in its way: always
            if (t < 0 && distance(q.centroid, lp) < 50f) t = NearestSquad(0, slot, r => Ground(r) && In(r.centroid) == In(slot), reach);   // by its place in the line
            if (t >= 0)
            {
                intent[s] = 2; if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t);
                SetRun(s, 1.2f); continue;
            }
            intent[s] = 1;
            if (q.order != (byte)Ord.Move || distance(q.dest, slot) > 3f) OrderMove(s, slot, f, q.files, false);
            SetRun(s, distance(q.centroid, slot) > 6f ? FollowJog : 1f);
        }
        marchCap = cap;
    }

    // a squad on its own: it holds the ground around its post and sets on whoever comes within 30 m of it
    void GuardThink(int s, float2 hp0)
    {
        var q = sq[s];
        bool homeIn = In(hp0);
        float R = realmPrep ? 40f : GuardR;
        int t = NearestSquad(0, hp0, r => Ground(r) && (realmPrep || In(r.centroid) == homeIn), R);
        if (t < 0) t = NearestSquad(0, q.centroid, r => Ground(r) && (realmPrep || In(r.centroid) == In(q.centroid)), SlotEngageR);   // never walk past them
        if (t >= 0) { intent[s] = 2; if (q.order != (byte)Ord.Attack || q.target != t) OrderAttack(s, t); SetRun(s, 1f); return; }
        if (distance(q.centroid, hp0) > 6f)
        {
            intent[s] = 4;
            if (q.order != (byte)Ord.Move || distance(q.dest, hp0) > 1f) OrderMove(s, hp0, float2(0, -1), q.files, false);
        }
        else intent[s] = 0;
        SetRun(s, 1f);
    }

    // the lord charges: the squads with him go for the enemy ahead of him
    void ChargeArmy()
    {
        if (follow == null) return;
        float2 lp = LordPos;
        int t0 = NearestSquad(0, lp + LordFwd * 20f, Ground, 45f);
        for (int s = 0; s < S; s++)
        {
            if (!follow[s] || s == guardSq) continue;
            var q = sq[s]; if (q.alive == 0 || q.order == (byte)Ord.Rout || distance(q.centroid, lp) > 70f) continue;
            int t = t0 >= 0 ? t0 : NearestSquad(0, q.centroid, Ground, 35f);
            if (t < 0) continue;
            OrderAttack(s, t); intent[s] = 3; chargeUntil[s] = time + 15f; SetRun(s, ChargeRun);
        }
    }

    // the numbers (every half second): squads standing by while a foe is within 20 m
    void TroopCount()
    {
        for (int s = 0; s < S; s++)
        {
            var q = sq[s];
            if (q.team != 1 || q.alive == 0 || q.wall != 0 || q.horn != 0 || s == lordSq || q.order == (byte)Ord.Rout || Crew(q)) continue;
            bool qIn = In(q.centroid);   // a foe on the far side of the wall is out of reach (the wall walk has its own men)
            int e = NearestSquad(0, q.centroid, r => Ground(r) && In(r.centroid) == qIn, 20f);
            if (e < 0) continue;
            nearT += .5f;
            if (q.order != (byte)Ord.Attack && q.order != (byte)Ord.Assault) { idleNearT += .5f; if (idleWho != null) idleWho[s] += .5f; }
        }
    }
    static bool Crew(Squad q) => q.cls == (byte)Cls.Crew || q.cls == (byte)Cls.Commander;

    // after each step: who struck the blows
    void CountDealt()
    {
        if (dealt == null) return;
        for (int i = 0; i < N; i++)
        {
            int j = hitT[i]; if (j < 0 || j == i) continue;
            float d = hitD[i]; if (d <= 0) continue;
            Dealt(u[i].squad, d);
        }
        for (int k = 0; k < A; k++)
        {
            int j = arHit[k]; if (j < 0) continue;
            int s = ar[k].sq - 1; if (s >= 0 && s < S) Dealt(s, arDmg[k]);
        }
    }
    void Dealt(int s, float d)
    {
        if (sq[s].team != 1) return;
        dealt[s] += d;
        if (follow != null && follow[s] && s != guardSq) { follDmg += d; if (intent[s] != 3) follDmgFree += d; }
    }
}
