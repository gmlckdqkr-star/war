using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;

// Grey-box war prototype: shared data types and world geometry (Burst-safe, no managed state).
public enum Cls : byte { Spear, Sword, Archer, Cavalry, Ladder, Commander }
public enum Ord : byte { Idle, Move, Attack, Assault, Rout }

public struct Stat { public float hp, dmg, cd, reach, speed, armor, radius, spacing; }

public struct Unit
{
    public float3 pos; public float2 vel;
    public float yaw, hp, cd, phase, swing, deadT, climb, ammo;
    public int squad, slot;
    public byte team, cls, state, onWall; // state: 0 alive, 1 climbing ladder, 2 dead
}

public struct Squad
{
    public float2 anchor, fwd, dest, destFwd, centroid;
    public float cy, morale, speed, spacing, engageR, ammo;
    public int files, alive, size, target, ladder, wave;
    public byte team, cls, order, wall, fire, sel, aura, combat;
}

public struct Arrow { public float3 pos, vel; public float life, mul; public byte team, state; } // state 0 free, 1 flying, 2 stuck

public static class W
{
    public const float WallZ = 180f, WallHX = 80f, WallTop = 7.5f, WallHT = 1.5f, GateX = 20f, GateHW = 4f;
    public const float Map = 245f, Cell = 4f, TowerR = 5f, Range = 115f, ArrowDmg = 20f;
    public const float KeepX = 0f, KeepZ = 225f, KeepH = 12f;
    public const int GridN = 125;
    public const float Quiver = 30f, PushTime = 5f;   // attacker arrows per quiver; seconds of spear work to topple a ladder
    public const float SupplyX = 0f, SupplyZ = -50f;  // attacker arrow wagons
    public const int Attackers = 0, Defenders = 1;

    public static Stat S(byte c)
    {
        switch (c)
        {
            case 0: return new Stat { hp = 100, dmg = 13, cd = 1.3f, reach = 2.3f, speed = 3.2f, armor = .25f, radius = .38f, spacing = 1.3f };
            case 1: return new Stat { hp = 110, dmg = 17, cd = 1.1f, reach = 1.4f, speed = 3.4f, armor = .35f, radius = .38f, spacing = 1.3f };
            case 2: return new Stat { hp = 70, dmg = 6, cd = 1.4f, reach = 1.2f, speed = 3.6f, armor = .1f, radius = .36f, spacing = 1.6f };
            case 3: return new Stat { hp = 160, dmg = 19, cd = 1.2f, reach = 1.8f, speed = 8.5f, armor = .3f, radius = .8f, spacing = 2.5f };
            case 4: return new Stat { hp = 80, dmg = 9, cd = 1.4f, reach = 1.3f, speed = 2.8f, armor = .15f, radius = .4f, spacing = 1.5f };
            default: return new Stat { hp = 600, dmg = 30, cd = 1.0f, reach = 1.8f, speed = 4.0f, armor = .5f, radius = .45f, spacing = 1.5f };
        }
    }

    // Counter system: spear > cavalry > archer, sword > spear in melee, archers out-range everyone.
    public static float Mult(byte a, byte d)
    {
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
        return h + 26f * smoothstep(82f, 94f, abs(x)) * smoothstep(160f, 176f, z);
    }

    public static int CellX(float v) => clamp((int)((v + 250f) / Cell), 0, GridN - 1);

    public static bool Blocked(float2 p, byte team, byte onWall)
    {
        if (abs(p.x) > Map || abs(p.y) > Map) return true;
        if (onWall != 0) return abs(p.y - WallZ) > 1.15f || abs(p.x) > 79.5f;
        if (abs(p.x) > 83f && p.y > 171f) return true; // cliffs either side of the castle
        if (abs(p.y - WallZ) < WallHT + .35f && abs(p.x) < 86f && !(team == Defenders && abs(p.x - GateX) < GateHW - .6f)) return true;
        for (int k = 0; k < 5; k++)
        {
            float2 t = float2(-80f + 40f * k, WallZ);
            if (lengthsq(p - t) < (TowerR + .4f) * (TowerR + .4f)) return true;
        }
        return abs(p.x - KeepX) < KeepH + .3f && abs(p.y - KeepZ) < KeepH + .3f;
    }

    // No melee through the curtain wall: ground units on opposite sides cannot engage (the gate gap excepted).
    public static bool SameSide(float2 a, float2 b)
    {
        if (abs(a.x) > 86f || abs(b.x) > 86f) return true;
        if ((a.y > WallZ) == (b.y > WallZ)) return true;
        return abs(a.x - GateX) < GateHW && abs(b.x - GateX) < GateHW;
    }

    // Stair points on the inner wall face, clear of towers.
    public static float Stair(float x)
    {
        float b = -60f, bd = abs(x + 60f);
        Pick(ref b, ref bd, x, -20f); Pick(ref b, ref bd, x, 8f); Pick(ref b, ref bd, x, 32f); Pick(ref b, ref bd, x, 60f);
        return b;
    }
    static void Pick(ref float b, ref float bd, float x, float c) { float d = abs(x - c); if (d < bd) { bd = d; b = c; } }

    // Returns the next waypoint toward goal, handling wall levels (ground outside / inside / wall walk).
    public static float2 Route(ref Unit a, float2 p, float2 goal, bool gWall, int myLadder, NativeArray<float2> lad, bool canClimb, out bool tele)
    {
        tele = false;
        int lvl = a.onWall != 0 ? 2 : (p.y > WallZ ? 1 : 0);
        int gl = gWall ? 2 : (goal.y > WallZ && abs(goal.x) < 84f ? 1 : 0);
        if (lvl == gl) return goal;
        if (lvl == 2)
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
            float sx = Stair(p.x); float2 w = float2(sx, WallZ + .8f);
            if (distancesq(p, w) < 1.2f) { a.onWall = 0; a.pos = float3(sx, Height(sx, WallZ + 2.8f), WallZ + 2.8f); tele = true; }
            return w;
        }
        if (lvl == 1)
        {
            if (gl == 2 || a.team == Attackers)
            {
                float sx = Stair(gl == 2 ? goal.x : p.x); float2 w = float2(sx, WallZ + 2.8f);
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
