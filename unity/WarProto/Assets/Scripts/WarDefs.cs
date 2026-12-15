using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;

// Grey-box war prototype: shared data types and world geometry (Burst-safe, no managed state).
public enum Cls : byte { Spear, Sword, Archer, Cavalry, Ladder, Commander, Crew }  // Crew: siege engine crews
// gate 2b: troop types. 0..6 are the classes above; the others fight with one of those behaviours (W.Base) and their own stats.
// Oil, Engineer and Ballista are wall crews: archer-like on the wall walk but with no bow; BattleCrews.cs gives them their work.
public enum Tp : byte { Spear, Sword, Archer, Cavalry, Ladder, Commander, Crew, Militia, Hunter, Crossbow, Pike, Longbow, HeavyCav, Oil, Engineer, Ballista, Heavy,
    Orc, Goblin, Troll, Skeleton, Harpy, TrollChief, Dragon }   // gate 3: the enemy from beyond the hills (BattleFantasy.cs)
public enum Ord : byte { Idle, Move, Attack, Assault, Rout }

public struct Stat { public float hp, dmg, cd, reach, speed, armor, radius, spacing; }

public struct Unit
{
    public float3 pos; public float2 vel;
    public float yaw, hp, cd, phase, swing, deadT, climb, ammo, stun;   // stun: knocked down by a charge (seconds left)
    public int squad, slot;
    public byte team, cls, state, onWall; // state: 0 alive, 1 climbing ladder, 2 dead
    public byte typ;                      // gate 2b: troop type (Tp); cls is its behaviour (W.Base)
}

public struct Squad
{
    public float2 anchor, fwd, dest, destFwd, centroid, braceDir;
    public float cy, morale, speed, spacing, engageR, ammo, braceT, march, run;   // run (gate 5): pace multiplier (0 = 1): a squad keeping up with the lord, or charging   // march: seconds since the squad set off (gate 2: the ranks step off one after another)
    public int files, alive, size, target, ladder, wave;
    public byte typ;   // gate 2b: troop type (Tp)
    public byte team, cls, order, wall, fire, sel, aura, combat, engine, gap, horn, brace, ride, guard;   // guard: inside the lord's planted banner (takes less) // ride: horse riding through (wheeling off, going home), not stopping to fight; brace: spear block halted with spears grounded against horse; engine: 0 none, 1 catapult, 2 ram; gap: storm openings first; horn: relief horse (routs off the map)
}

public struct Arrow { public float3 pos, vel; public float life, mul; public byte team, state, typ; public short sq; }   // sq (gate 5): the shooter's squad + 1 (0 unknown)   // typ: the shooter's troop type (crossbow bolts pierce) // state 0 free, 1 flying, 2 stuck

public static class W
{
    public const float WallZ = 180f, WallHX = 160f, WallTop = 7.5f, WallHT = 1.5f, GateX = 20f, GateHW = 4f;
    public const float Map = 245f, Cell = 4f, TowerR = 5f, Range = 115f, ArrowDmg = 20f;
    public const float KeepX = 0f, KeepZ = 225f, KeepH = 12f;
    public const int GridN = 125;
    public const float Quiver = 30f, PushTime = 5f;   // attacker arrows per quiver; seconds of spear work to topple a ladder
    public const float SupplyX = 0f, SupplyZ = -50f;  // attacker arrow wagons
    public const int Attackers = 0, Defenders = 1;
    // destructible curtain wall: 80 columns of 4 m (x = -158 + 4c), 5 rows of 1.5 m each; tower and gate columns are solid (255)
    // Gate 1 (lord banner) doubled the wall to 320 m so the three threats sit 120 m apart.
    public const int Cols = 80; public const float ColW = 4f, ColHp = 1200f, GateHp = 3000f;
    public static int Col(float x) => clamp((int)round((x + 158f) * .25f), 0, Cols - 1);
    public static float ColX(int c) => -158f + 4f * c;
    public static float TowerX(int k) => -160f + 80f * k;
    public static bool SolidCol(int c)
    {
        float x = ColX(c);
        if (x > 13f && x < 27f) return true;
        for (int k = 0; k < 5; k++) if (abs(x - TowerX(k)) < 5.5f) return true;
        return false;
    }

    // ---- gate 2b troop types ----
    public const int Types = 24;
    static readonly byte[] BaseT = { 0, 2, 2, 0, 2, 3, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1 };   // Militia..Heavy -> spear, archer, archer, spear, archer, cavalry, (oil, engineer, ballista: archer-like), sword
    public static byte Base(byte t) => t < 7 ? t : BaseT[t - 7];
    public static bool Fantasy(byte t) => t >= (byte)Tp.Orc;
    public static bool Flies(byte t) => t == (byte)Tp.Harpy || t == (byte)Tp.Dragon;
    public static bool Big(byte t) => t == (byte)Tp.Troll || t == (byte)Tp.TrollChief;
    public static bool Crew(byte t) => t == (byte)Tp.Oil || t == (byte)Tp.Engineer || t == (byte)Tp.Ballista;
    public static bool Shoots(byte t) => t == (byte)Tp.Archer || t == (byte)Tp.Hunter || t == (byte)Tp.Crossbow || t == (byte)Tp.Longbow;
    public static bool WallTroop(byte t) => Shoots(t) || Crew(t);   // stands on the wall walk in the campaign
    public static float RangeOf(byte t) => t == (byte)Tp.Hunter ? 42f : t == (byte)Tp.Crossbow ? 100f : t == (byte)Tp.Longbow ? 150f : Crew(t) ? 0f : Range;
    public static float ShotMul(byte t) => t == (byte)Tp.Hunter ? 2.3f : t == (byte)Tp.Crossbow ? 1.9f : t == (byte)Tp.Longbow ? 1.15f : 1f;
    public static float ShotCd(byte t) => t == (byte)Tp.Hunter ? 2.4f : t == (byte)Tp.Crossbow ? 5.6f : t == (byte)Tp.Longbow ? 3.0f : 3.4f;
    public static float Pierce(byte t) => t == (byte)Tp.Crossbow ? .8f : t == (byte)Tp.Hunter ? .4f : t == (byte)Tp.Longbow ? .3f : 0f;   // share of the target's armour a missile ignores
    public static bool Shield(byte t) => t == (byte)Tp.Sword || t == (byte)Tp.Commander || t == (byte)Tp.Heavy;

    public static Stat S(byte c)
    {
        switch (c)
        {
            case 7: return new Stat { hp = 92, dmg = 11, cd = 1.35f, reach = 2.2f, speed = 3.2f, armor = .18f, radius = .38f, spacing = 1.3f };    // militia: a spear and a padded coat
            case 8: return new Stat { hp = 75, dmg = 8, cd = 1.3f, reach = 1.3f, speed = 3.8f, armor = .1f, radius = .36f, spacing = 1.5f };      // hunter (javelins)
            case 9: return new Stat { hp = 85, dmg = 8, cd = 1.4f, reach = 1.2f, speed = 3.3f, armor = .3f, radius = .37f, spacing = 1.5f };      // crossbow
            case 10: return new Stat { hp = 105, dmg = 14, cd = 1.4f, reach = 3.4f, speed = 3.0f, armor = .32f, radius = .38f, spacing = 1.2f };  // pike
            case 11: return new Stat { hp = 75, dmg = 7, cd = 1.4f, reach = 1.2f, speed = 3.6f, armor = .12f, radius = .36f, spacing = 1.6f };    // longbow
            case 12: return new Stat { hp = 260, dmg = 24, cd = 1.2f, reach = 1.9f, speed = 7.6f, armor = .5f, radius = .85f, spacing = 2.6f };   // heavy horse
            case 13: return new Stat { hp = 80, dmg = 7, cd = 1.4f, reach = 1.2f, speed = 3.0f, armor = .15f, radius = .4f, spacing = 1.5f };     // boiling oil crew
            case 14: return new Stat { hp = 90, dmg = 9, cd = 1.4f, reach = 1.3f, speed = 3.0f, armor = .2f, radius = .4f, spacing = 1.5f };      // engineers (mallets)
            case 15: return new Stat { hp = 80, dmg = 7, cd = 1.4f, reach = 1.2f, speed = 3.0f, armor = .15f, radius = .4f, spacing = 1.6f };     // ballista crew
            case 16: return new Stat { hp = 150, dmg = 18, cd = 1.2f, reach = 1.5f, speed = 2.9f, armor = .58f, radius = .42f, spacing = 1.35f }; // enemy heavy foot in plate
            case 17: return new Stat { hp = 125, dmg = 15, cd = 1.2f, reach = 1.5f, speed = 3.9f, armor = .2f, radius = .45f, spacing = 1.4f };    // orc: fast, many, hard to break
            case 18: return new Stat { hp = 55, dmg = 7, cd = 1.2f, reach = 1.2f, speed = 4.0f, armor = .08f, radius = .32f, spacing = 1.2f };     // goblin sapper
            case 19: return new Stat { hp = 2500, dmg = 70, cd = 1.8f, reach = 2.8f, speed = 3.2f, armor = .35f, radius = 1.3f, spacing = 3.2f };  // troll: breaks walls
            case 20: return new Stat { hp = 70, dmg = 12, cd = 1.2f, reach = 1.5f, speed = 3.3f, armor = .12f, radius = .36f, spacing = 1.3f };    // the risen dead
            case 21: return new Stat { hp = 80, dmg = 10, cd = 1.1f, reach = 1.4f, speed = 6.5f, armor = .1f, radius = .5f, spacing = 2.0f };      // harpy (flies)
            case 22: return new Stat { hp = 5000, dmg = 90, cd = 1.6f, reach = 3.2f, speed = 3.4f, armor = .45f, radius = 1.6f, spacing = 3f };    // troll chief (wave 5)
            case 23: return new Stat { hp = 6000, dmg = 0, cd = 9f, reach = 0f, speed = 9f, armor = .3f, radius = 3f, spacing = 3f };              // the dragon (wave 10; the sim moves it)
            case 0: return new Stat { hp = 100, dmg = 13, cd = 1.3f, reach = 2.3f, speed = 3.2f, armor = .25f, radius = .38f, spacing = 1.3f };
            case 1: return new Stat { hp = 110, dmg = 17, cd = 1.1f, reach = 1.4f, speed = 3.4f, armor = .35f, radius = .38f, spacing = 1.3f };
            case 2: return new Stat { hp = 70, dmg = 6, cd = 1.4f, reach = 1.2f, speed = 3.6f, armor = .1f, radius = .36f, spacing = 1.6f };
            case 3: return new Stat { hp = 160, dmg = 19, cd = 1.2f, reach = 1.8f, speed = 8.5f, armor = .3f, radius = .8f, spacing = 2.5f };
            case 4: return new Stat { hp = 80, dmg = 9, cd = 1.4f, reach = 1.3f, speed = 2.8f, armor = .15f, radius = .4f, spacing = 1.5f };
            case 6: return new Stat { hp = 80, dmg = 8, cd = 1.4f, reach = 1.3f, speed = 2.6f, armor = .15f, radius = .4f, spacing = 1.6f };
            default: return new Stat { hp = 600, dmg = 30, cd = 1.0f, reach = 1.8f, speed = 4.0f, armor = .5f, radius = .45f, spacing = 1.5f };
        }
    }

    // Counter system: spear > cavalry > archer, sword > spear in melee, archers out-range everyone.
    public static float Mult(byte a, byte d)
    {
        if (a >= 7 || d >= 7)
        {   // gate 2b: the types fight as their base classes, plus their own edges
            float m = Mult(Base(a), Base(d));
            if (a == (byte)Tp.Pike && Base(d) == 3) m *= 1.6f;                 // pikes: horse dies on the points
            if (a == (byte)Tp.Militia && Base(d) == 3) m *= .7f;                // militia: brave but not drilled for it
            if (a == (byte)Tp.HeavyCav && d != (byte)Tp.Pike && Base(d) != 3) m *= 1.25f;
            if (d == (byte)Tp.HeavyCav && Base(a) == 0) m *= .8f;               // barded horse: spears glance
            if (a == (byte)Tp.Heavy && Base(d) == 0) m *= 1.2f;                  // plate walks through a thin spear line
            // gate 3: the fantasy enemy
            if (d == (byte)Tp.Orc && Base(a) == 0) m *= a == (byte)Tp.Pike ? 1.6f : a == (byte)Tp.Spear ? 1.35f : 1.1f;   // a braced spear wall stops the rush (pikes best)
            if (a == (byte)Tp.Orc && a != d && Base(d) == 2) m *= 1.3f;
            if (Big(d)) m *= a == (byte)Tp.Pike || a == (byte)Tp.Crossbow ? 1.0f : a == (byte)Tp.Sword || a == (byte)Tp.Heavy || a == (byte)Tp.HeavyCav ? .8f : Base(a) == 2 ? .3f : .5f;   // a troll shrugs off arrows and most blows: bolts and pikes go in
            if (d == (byte)Tp.Harpy && !Flies(a)) m *= Base(a) == 2 ? 1.3f : Base(a) == 0 ? .8f : .45f;   // hard to reach in the air: bows, or a spear's length
            if (d == (byte)Tp.Skeleton && (a == (byte)Tp.Sword || a == (byte)Tp.HeavyCav || a == (byte)Tp.Cavalry)) m *= 1.35f;   // bones break under weight
            return m;
        }
        if (a == 0 && d == 3) return 3f;
        if (a == 3 && d == 2) return 2.5f;
        if (a == 3 && d == 4) return 1.6f;
        if (a == 3 && d == 0) return .6f;
        if (a == 1 && d == 0) return 1.6f;
        if (a == 0 && d == 1) return .8f;
        return 1f;
    }

    public static float Height(float x, float z)
    {
        float h = 3f * sin(x * .021f) * cos(z * .017f) + 2f * sin((x + z) * .031f) + 1.2f * sin(x * .07f - z * .05f);
        h *= saturate((160f - z) / 45f);
        return h + 26f * smoothstep(162f, 174f, abs(x)) * smoothstep(160f, 176f, z);
    }

    public static int CellX(float v) => clamp((int)((v + 250f) / Cell), 0, GridN - 1);

    // lvl: rows standing per column (255 = solid tower/gate column). A column with fewer than 5 rows breaks the wall walk;
    // with 1 or 0 rows it is a rubble gap anyone can walk through.
    public static bool Blocked(float2 p, byte team, byte onWall, NativeArray<byte> lvl, bool gateOpen)
    {
        if (abs(p.x) > Map || abs(p.y) > Map) return true;
        if (onWall != 0)
        {
            if (abs(p.y - WallZ) > 1.15f || abs(p.x) > 159.5f) return true;
            byte l = lvl[Col(p.x)]; return l != 255 && l < 5;
        }
        if (abs(p.x) > 163f && p.y > 171f) return true; // cliffs either side of the castle
        if (abs(p.y - WallZ) < WallHT + .35f && abs(p.x) < 166f)
        {
            if (abs(p.x - GateX) < GateHW - .6f) { if (team != Defenders && !gateOpen) return true; }
            else if (abs(p.x) > 160f) return true;
            else { byte l = lvl[Col(p.x)]; if (l == 255 || l > 1) return true; }
        }
        for (int k = 0; k < 5; k++)
        {
            float2 t = float2(TowerX(k), WallZ);
            if (lengthsq(p - t) < (TowerR + .4f) * (TowerR + .4f)) return true;
        }
        return abs(p.x - KeepX) < KeepH + .3f && abs(p.y - KeepZ) < KeepH + .3f;
    }

    // No melee through the curtain wall: ground units on opposite sides cannot engage (rubble gaps and the broken gate excepted).
    public static bool SameSide(float2 a, float2 b, NativeArray<float> pass)
    {
        if (abs(a.x) > 166f || abs(b.x) > 166f) return true;
        if ((a.y > WallZ) == (b.y > WallZ)) return true;
        int n = (int)pass[0];   // the gate counts only once broken (it is then one of the openings)
        for (int k = 0; k < n; k++) { float x = pass[1 + 2 * k], r = pass[2 + 2 * k] + 1.5f; if (abs(a.x - x) < r && abs(b.x - x) < r) return true; }
        return false;
    }

    // Stair points on the inner wall face, clear of towers.
    public static float Stair(float x)
    {
        float b = -120f, bd = abs(x + 120f);
        Pick(ref b, ref bd, x, -40f); Pick(ref b, ref bd, x, 8f); Pick(ref b, ref bd, x, 32f); Pick(ref b, ref bd, x, 120f);
        return b;
    }
    static void Pick(ref float b, ref float bd, float x, float c) { float d = abs(x - c); if (d < bd) { bd = d; b = c; } }

    // wall walk between x0 and x1 is unbroken
    public static bool WallClear(float x0, float x1, NativeArray<byte> lvl)
    {
        int a = Col(min(x0, x1)), b = Col(max(x0, x1));
        for (int c = a; c <= b; c++) { byte l = lvl[c]; if (l != 255 && l < 5) return false; }
        return true;
    }

    // nearest stair reachable along the wall walk from x
    static float StairFor(float x, NativeArray<byte> lvl)
    {
        float s = Stair(x); if (WallClear(x, s, lvl)) return s;
        float bd = 1e9f;
        for (int k = 0; k < 5; k++) { float c = k == 0 ? -60f : k == 1 ? -20f : k == 2 ? 8f : k == 3 ? 32f : 60f; if (WallClear(x, c, lvl) && abs(c - x) < bd) { bd = abs(c - x); s = c; } }
        return s;
    }

    static int NearestPass(float x, NativeArray<float> pass)
    {
        int n = (int)pass[0], b = -1; float bd = 1e9f;
        for (int k = 0; k < n; k++) { float d = abs(pass[1 + 2 * k] - x); if (d < bd) { bd = d; b = k; } }
        return b;
    }

    // Returns the next waypoint toward goal, handling wall levels (ground outside / inside / wall walk),
    // rubble gaps and the broken gate (attackers), and wall walks cut by breaches (round by the stairs).
    public static float2 Route(ref Unit a, float2 p, float2 goal, bool gWall, int myLadder, NativeArray<float2> lad, NativeArray<float> pass, NativeArray<byte> lvl, bool preferPass, bool canClimb, out bool tele)
    {
        tele = false;
        int lv = a.onWall != 0 ? 2 : (p.y > WallZ ? 1 : 0);
        int gl = gWall ? 2 : (goal.y > WallZ && abs(goal.x) < 84f ? 1 : 0);
        if (lv == 2 && gl == 2 && !WallClear(p.x, goal.x, lvl)) gl = 1;
        if (lv == gl) return goal;
        if (lv != 2 && gl != 2 && a.team == Attackers)
        {
            int pk = NearestPass(p.x, pass);
            int lk = NearestLadder(p.x, myLadder, lad);
            if (pk >= 0 && (preferPass || lk < 0 || abs(pass[1 + 2 * pk] - p.x) < abs(lad[lk].x - p.x) + 30f))
            {
                float bx = pass[1 + 2 * pk], tol = max(.5f, pass[2 + 2 * pk] - .5f), side = lv == 0 ? -1f : 1f;
                if (abs(p.x - bx) > tol) return float2(clamp(p.x, bx - tol, bx + tol), WallZ + side * 3.5f); // line up in front of the opening
                return float2(p.x, WallZ - side * 4f);
            }
        }
        if (lv == 2)
        {
            if (gl == 0 && a.team == Attackers)
            {
                int li = NearestLadder(p.x, -1, lad);
                if (li >= 0)
                {
                    float2 w0 = float2(lad[li].x, WallZ - .8f);
                    if (distancesq(p, w0) < 1.2f) { a.onWall = 0; a.pos = float3(w0.x, Height(w0.x, WallZ - 2.4f), WallZ - 2.4f); tele = true; }
                    return w0;
                }
            }
            float sx = StairFor(p.x, lvl); float2 w = float2(sx, WallZ + .8f);
            if (distancesq(p, w) < 1.2f) { a.onWall = 0; a.pos = float3(sx, Height(sx, WallZ + 2.8f), WallZ + 2.8f); tele = true; }
            return w;
        }
        if (lv == 1)
        {
            if (gl == 2 || a.team == Attackers)
            {
                float sx = StairFor(gl == 2 ? goal.x : p.x, lvl); float2 w = float2(sx, WallZ + 2.8f);
                if (distancesq(p, w) < 1.5f) { a.onWall = 1; a.pos = float3(sx, WallTop, WallZ + .8f); tele = true; }
                return w;
            }
            return abs(p.x - GateX) < 2.5f ? float2(GateX, WallZ - 5f) : float2(GateX, WallZ + 4f);
        }
        if (a.team == Defenders)
            return abs(p.x - GateX) < 2.5f && p.y > WallZ - 7f ? float2(GateX, WallZ + 4f) : float2(GateX, WallZ - 5f);
        int l = NearestLadder(p.x, myLadder, lad);
        if (l < 0) return float2(myLadder >= 0 ? lad[myLadder].x : clamp(goal.x, -70f, 70f), WallZ - 12f);
        float2 b = float2(lad[l].x, WallZ - WallHT - .55f);
        if (canClimb && distancesq(p, b) < 1.6f) { a.state = 1; a.climb = a.pos.y - 100f; a.pos = float3(b.x, a.pos.y, b.y); tele = true; } // climb start is arbitrated in ApplyJob
        return b;
    }
    static int NearestLadder(float x, int pref, NativeArray<float2> lad)
    {
        if (pref >= 0 && lad[pref].y > 0) return pref;
        int li = -1; float bd = 1e9f;
        for (int k = 0; k < lad.Length; k++)
            if (lad[k].y > 0 && abs(lad[k].x - x) < bd) { bd = abs(lad[k].x - x); li = k; }
        return li;
    }

    public static float LerpAngle(float a, float b, float t)
    {
        float d = b - a;
        d -= 2f * PI * floor((d + PI) / (2f * PI));
        return a + d * t;
    }
}
