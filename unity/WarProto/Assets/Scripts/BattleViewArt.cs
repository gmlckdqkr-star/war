using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;
using F4 = Unity.Mathematics.float4x4;
using Q = Unity.Mathematics.quaternion;

// Gate 1c art: low-poly vertex-coloured models from unity/blender/make_models.py, drawn instanced (one draw per
// model) with War/Model, which swings legs, weapon arms, horse legs, banners and capes in the vertex shader.
// Without `art` (the old Battle scene) the grey-box capsules and boxes stay.
public partial class BattleView
{
    public Mesh[] art;            // every mesh of Assets/Models/WarModels.fbx (set by War/Setup Lord Banner Scene)
    public Shader modelShader;

    bool HasArt => art != null && art.Length > 0 && modelShader != null;
    Dictionary<string, Mesh> artBy;
    Mesh Art(string n) { if (artBy == null) { artBy = new Dictionary<string, Mesh>(); foreach (var m in art) if (m != null) artBy[m.name] = m; } return artBy.TryGetValue(n, out var r) ? r : null; }

    // kinds: 0..6 by unit class, 7 the lord, 8 ram shed, 9 catapult frame
    // gate 2b: 11..20 the new troop types (Tp 7..16), 21 the ballista engine on the wall
    static readonly string[] KindMesh = { "Spear", "Sword", "Archer", "Knight", "Ladder", "Commander", "Crew", "Lord", "Ram", "Catapult", "Champion",
        "Militia", "Hunter", "Crossbow", "Pike", "Longbow", "HeavyHorse", "OilCrew", "Engineer", "BallistaCrew", "Heavy", "Ballista",
        "Orc", "Goblin", "Troll", "Skeleton", "Harpy", "TrollChief", "Dragon", "Orc" };   // gate 3: 22..28 Tp 17..23, 29 enemy archers in a fantasy wave
    static readonly Vector4[] KindArm =
    {   // x idle angle, y strike angle, z thrust, w walking sway (radians, metres)
        new Vector4(-.12f, -.12f, .9f, .08f), new Vector4(-1f, .8f, 0, .25f), new Vector4(0, -.5f, 0, .2f), new Vector4(-.06f, .16f, .45f, 0),
        new Vector4(0, 0, 0, 0), new Vector4(-1f, .8f, 0, .25f), new Vector4(-1.2f, .6f, 0, .2f), new Vector4(-.06f, .16f, .45f, 0), Vector4.zero, Vector4.zero,
        new Vector4(-1.3f, 1.0f, 0, .2f),
        new Vector4(-.12f, -.12f, .8f, .08f), new Vector4(-1.1f, 1.0f, 0, .2f), new Vector4(0, -.25f, 0, .15f), new Vector4(-.08f, -.08f, .7f, .05f),
        new Vector4(0, -.5f, 0, .2f), new Vector4(-.06f, .16f, .45f, 0), new Vector4(-1.0f, .5f, 0, .2f), new Vector4(-1.2f, .9f, 0, .2f),
        new Vector4(-1.0f, .5f, 0, .2f), new Vector4(-1f, .9f, 0, .25f), Vector4.zero,
        new Vector4(-1.1f, 1.0f, 0, .3f), new Vector4(-.4f, .3f, 0, .2f), new Vector4(-1.2f, .9f, 0, .12f), new Vector4(-1f, .8f, 0, .3f),
        new Vector4(-.6f, .5f, 0, .1f), new Vector4(-1.2f, .9f, 0, .12f), Vector4.zero, new Vector4(0, -.5f, 0, .2f),
    };
    const int Kinds = 30;
    int[] ballSq, ballSlot;
    int[] kindBase = new int[Kinds + 1], kindCount = new int[Kinds];
    NativeArray<int> unitSlot; int[] engSlot;
    NativeArray<float4x4> artM; NativeArray<float4> artC, artD; NativeArray<float> lastHp, hitT;
    GraphicsBuffer artMB, artCB, artDB; MaterialPropertyBlock[] artP; Material modelMat;
    int artN;

    string KindName(int k) => k == 10 && sim != null && sim.Fantasy ? "Orc" : KindMesh[k];   // gate 3: their champion is an orc warlord (drawn a head taller)
    int KindOf(int i)
    {
        if (i == sim.lordU) return 7; int t = sim.u[i].typ;
        if (t >= (int)Tp.Orc) return 22 + t - (int)Tp.Orc;
        if (sim.Fantasy && sim.u[i].team == 0) { if (t == (int)Tp.Archer) return 29; if (t == (int)Tp.Crew || t == (int)Tp.Ladder) return 23; }   // gate 3: orc bowmen, goblin crews
        if (sim.IsChamp(i)) return 10; return t < 7 ? t : 11 + t - 7;
    }

    void ArtBegin()
    {
        modelMat = new Material(modelShader);
        for (int k = 0; k < Kinds; k++) kindCount[k] = 0;
        for (int i = 0; i < sim.N; i++) kindCount[KindOf(i)]++;
        for (int e = 0; e < sim.eng.Length; e++) kindCount[sim.eng[e].kind == 1 ? 9 : 8]++;
        var bl = new List<int>(); for (int s = 0; s < sim.S; s++) if (sim.sq[s].typ == (byte)Tp.Ballista && sim.sq[s].team == 1) bl.Add(s);
        ballSq = bl.ToArray(); kindCount[21] = ballSq.Length;
        kindBase[0] = 0; for (int k = 0; k < Kinds; k++) kindBase[k + 1] = kindBase[k] + kindCount[k];
        artN = max(1, kindBase[Kinds]);
        var fill = new int[Kinds];
        unitSlot = new NativeArray<int>(sim.N, Allocator.Persistent);
        for (int i = 0; i < sim.N; i++) { int k = KindOf(i); unitSlot[i] = kindBase[k] + fill[k]++; }
        engSlot = new int[sim.eng.Length];
        for (int e = 0; e < sim.eng.Length; e++) { int k = sim.eng[e].kind == 1 ? 9 : 8; engSlot[e] = kindBase[k] + fill[k]++; }
        ballSlot = new int[ballSq.Length]; for (int b = 0; b < ballSq.Length; b++) ballSlot[b] = kindBase[21] + fill[21]++;
        artM = new NativeArray<float4x4>(artN, Allocator.Persistent); artC = new NativeArray<float4>(artN, Allocator.Persistent); artD = new NativeArray<float4>(artN, Allocator.Persistent);
        lastHp = new NativeArray<float>(sim.N, Allocator.Persistent); hitT = new NativeArray<float>(sim.N, Allocator.Persistent);
        for (int i = 0; i < sim.N; i++) { lastHp[i] = sim.u[i].hp; hitT[i] = -9f; }
        artMB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, artN, 64);
        artCB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, artN, 16); artDB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, artN, 16);
        artP = new MaterialPropertyBlock[Kinds];
        for (int k = 0; k < Kinds; k++)
        {
            var p = new MaterialPropertyBlock(); p.SetBuffer("_M", artMB); p.SetBuffer("_C", artCB); p.SetBuffer("_D", artDB);
            p.SetInt("_Base", kindBase[k]); p.SetVector("_Arm", KindArm[k]);
            p.SetVector("_ArmPivot", k == 3 || k == 7 || k == 16 ? new Vector4(.35f, 2.2f, .2f, 0) : new Vector4(.3f, 1.42f, 0, 0));
            artP[k] = p;
        }
    }

    void ArtDispose()
    {
        if (unitSlot.IsCreated) { unitSlot.Dispose(); artM.Dispose(); artC.Dispose(); artD.Dispose(); lastHp.Dispose(); hitT.Dispose(); }
        artMB?.Release(); artCB?.Release(); artDB?.Release();
    }

    void ArtUnits()
    {
        new UnitArtJob { u = sim.u, sq = sim.sq, slot = unitSlot, m = artM, c = artC, d = artD, lastHp = lastHp, hitT = hitT, time = Time.time, champBase = kindBase[10], champEnd = kindBase[11] }.Schedule(sim.N, 64).Complete();
        for (int b = 0; b < ballSq.Length; b++)
        {   // the ballista stands where its crew was posted on the wall, aimed out over the field
            var q = sim.sq[ballSq[b]]; int s = ballSlot[b];
            float x = q.cy > 5f ? q.centroid.x : q.anchor.x;
            artM[s] = F4.TRS(float3(x + 2.5f, W.WallTop, W.WallZ - .2f), Q.identity, 1.2f); artC[s] = float4(.2f, .42f, .95f, q.alive == 0 ? -.5f : 0); artD[s] = 0;
        }
    }

    void ArtEngine(int e, float3 p, bool dead)
    {
        int s = engSlot[e];
        artM[s] = F4.TRS(p, dead ? Q.RotateZ(.12f) : Q.identity, 1); artC[s] = float4(1, 1, 1, dead ? -.6f : 0); artD[s] = 0;
    }

    void ArtDraw()
    {
        artMB.SetData(artM); artCB.SetData(artC); artDB.SetData(artD);
        var bounds = new Bounds(Vector3.zero, Vector3.one * 1200f);
        for (int k = 0; k < Kinds; k++)
        {
            if (kindCount[k] == 0) continue; var mesh = Art(KindName(k)); if (mesh == null) continue;
            Graphics.RenderMeshPrimitives(new RenderParams(modelMat) { worldBounds = bounds, matProps = artP[k] }, mesh, 0, kindCount[k]);
        }
    }

    [BurstCompile]
    struct UnitArtJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<Unit> u; [ReadOnly] public NativeArray<Squad> sq; [ReadOnly] public NativeArray<int> slot;
        [NativeDisableParallelForRestriction] public NativeArray<float4x4> m;
        [NativeDisableParallelForRestriction] public NativeArray<float4> c, d;
        public NativeArray<float> lastHp, hitT;
        public float time; public int champBase, champEnd;
        public void Execute(int i)
        {
            var a = u[i]; var q = sq[a.squad]; int s = slot[i];
            if (a.hp < lastHp[i] - .5f) hitT[i] = time;
            lastHp[i] = a.hp;
            bool dead = a.state == 2;
            if (dead && (a.hp > 0 || a.deadT > 10f)) { m[s] = F4.zero; return; }   // off the field (reserve), or a body long gone
            float fall = dead ? min(1f, a.deadT * 2.2f) * 1.45f : a.stun > 0 ? 1.4f * saturate(a.stun * 2.5f) : 0;
            float sink = dead ? saturate((a.deadT - 8f) * .5f) * 1.3f : 0;   // the dead lie 10 s, sinking into the grass for the last two
            float sc = s >= champBase && s < champEnd ? 1.3f : a.cls == 5 ? 1.25f : a.typ == (byte)Tp.Heavy ? 1.08f : 1f;   // the champion stands a head taller
            float lift = a.typ == (byte)Tp.Harpy && !dead ? 3.2f + .6f * sin(time * 3f + i * .7f) : 0;   // gate 3: harpies fly over the press
            m[s] = mul(F4.TRS(a.pos + float3(0, lift - sink, 0), Q.RotateY(a.yaw), sc), F4.RotateX(-fall));
            float mv = dead ? 0 : saturate(length(a.vel) / 2f);
            if (a.state == 1) mv = 1;
            if (a.stun > 0) mv = 0;
            float atk = a.swing > 0 ? sin((1 - saturate(a.swing / .45f)) * PI) : 0;
            float3 team = a.team == 0 ? float3(.85f, .2f, .15f) : float3(.2f, .42f, .95f);
            if (q.sel != 0) team = lerp(team, float3(1, .95f, .4f), .5f);
            if (q.order == (byte)Ord.Rout && !dead) team = lerp(team, float3(1, 1, 1), .15f + .15f * sin(time * 10f));
            float flash = dead ? -.45f : saturate(1f - (time - hitT[i]) / .16f);
            c[s] = float4(team, flash);
            d[s] = float4(a.phase, mv, atk, a.team);
        }
    }

    // ---------------- the world, dressed ----------------
    Material ArtMat(Color c) { var m = new Material(flatShader); m.SetColor("_BaseColor", c); m.SetFloat("_Ground", 0); m.SetFloat("_VC", 1); return m; }

    // terrain colours: grass with soft patches, dirt roads where armies march, bare rock on the slopes
    void PaintTerrain(Mesh mesh, Material grass)
    {
        var v = mesh.vertices; var n = mesh.normals; var col = new Color[v.Length];
        var roads = new[]
        {
            new[] { new float2(20, -240), new float2(20, 40), new float2(20, 176) },          // the road to the gate
            new[] { new float2(20, 70), new float2(80, 120), new float2(124, 160), new float2(124, 176) },   // to the east wall
            new[] { new float2(20, 80), new float2(-60, 140), new float2(-100, 172) },        // west, along the wall
            new[] { new float2(20, 184), new float2(8, 200), new float2(0, 212) },            // gate to keep
            new[] { new float2(-140, 196), new float2(140, 196) },                            // the wall-walk lane inside
        };
        for (int i = 0; i < v.Length; i++)
        {
            float2 p = float2(v[i].x, v[i].z);
            float patch = noise.snoise(p * .018f) * .5f + noise.snoise(p * .07f) * .25f;
            float3 c = float3(.42f, .53f, .32f) * (1f + .1f * patch) + float3(.03f, -.02f, 0) * max(0, patch);
            float road = 1e9f;
            foreach (var r in roads) for (int k = 0; k < r.Length - 1; k++) road = min(road, SegDist(p, r[k], r[k + 1]));
            float dirt = saturate((4.2f - road) / 2.2f);
            c = lerp(c, float3(.52f, .42f, .29f) * (1f + .06f * patch), dirt);
            float rockiness = saturate((v[i].y - 5f) / 9f) + saturate((.8f - n[i].y) * 3f);
            c = lerp(c, float3(.5f, .49f, .46f), saturate(rockiness));
            col[i] = new Color(c.x, c.y, c.z, 1);
        }
        mesh.colors = col;
        grass.SetColor("_BaseColor", Color.white); grass.SetFloat("_Ground", 2); grass.SetFloat("_VC", 1);
    }

    static float SegDist(float2 p, float2 a, float2 b) { float2 ab = b - a; float t = saturate(dot(p - a, ab) / max(1e-4f, dot(ab, ab))); return distance(p, a + ab * t); }

    // trees, rocks and the enemy camp, merged into one mesh (one draw call)
    void Scenery(Transform root, Material mat)
    {
        var list = new List<CombineInstance>();
        void Put(string name, Vector3 p, float yaw, float s)
        {
            var mesh = Art(name); if (mesh == null) return;
            p.y = W.Height(p.x, p.z) - .1f;
            list.Add(new CombineInstance { mesh = mesh, transform = Matrix4x4.TRS(p, Quaternion.Euler(0, yaw, 0), Vector3.one * s) });
        }
        var rng = new System.Random(7);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        bool Open(float x, float z)
        {
            if (abs(x) < 172 && z > 168 && z < 248) return false;                  // the castle
            if (abs(x) < 175 && z > 30 && z < 172) return false;                   // the killing ground before the wall
            if (x > -80 && x < 120 && z > -10 && z < 60) return false;             // the enemy camp
            if (abs(x - 20) < 9 && z < 60) return false;                           // the road south
            return true;
        }
        int trees = 0;
        for (int tries = 0; tries < 4000 && trees < 230; tries++)
        {
            float x = R(-245, 245), z = R(-245, 245);
            if (!Open(x, z)) continue;
            bool north = z > 160; float s = R(.8f, 1.35f);
            Put(north || rng.NextDouble() < .45 ? "Pine" : "Oak", new Vector3(x, 0, z), R(0, 360), s); trees++;
            if (rng.NextDouble() < .35) { Put("Pine", new Vector3(x + R(-6, 6), 0, z + R(-6, 6)), R(0, 360), s * R(.7f, 1f)); trees++; }   // small groves
        }
        for (int k = 0; k < 70; k++)
        {
            float x = R(-240, 240), z = R(-240, 240);
            if (abs(x) < 172 && z > 168 && z < 248) continue;
            if (abs(x - 20) < 8 && z < 178) continue;
            Put("Rock", new Vector3(x, 0, z), R(0, 360), R(.6f, 2.2f));
        }
        for (int k = 0; k < 16; k++)   // the enemy camp south of the field
        {
            float x = -50 + (k % 8) * 18 + R(-4, 4), z = (k < 8 ? 12 : 34) + R(-4, 4);
            if (abs(x - 20) < 8) x += 12;
            Put(k % 3 == 0 ? "TentRound" : "Tent", new Vector3(x, 0, z), R(-20, 20) + (k % 2) * 180, R(.9f, 1.2f));
        }
        foreach (var p in new[] { new Vector3(-130, 0, 232), new Vector3(-150, 0, 214), new Vector3(140, 0, 234), new Vector3(150, 0, 214), new Vector3(-60, 0, 238), new Vector3(60, 0, 240) })
            Put("Oak", p, R(0, 360), R(.8f, 1.1f));   // a few trees in the bailey
        var all = new Mesh { name = "Scenery", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        all.CombineMeshes(list.ToArray(), true, true); all.RecalculateBounds();
        var g = new GameObject("Scenery"); g.transform.SetParent(root);
        g.AddComponent<MeshFilter>().sharedMesh = all; g.AddComponent<MeshRenderer>().sharedMaterial = mat;
        sceneryTris = all.triangles.Length / 3;
    }
    public int sceneryTris;

    // count of triangles drawn for the units and props this frame (for the report)
    public long ArtTris()
    {
        long t = 0;
        for (int k = 0; k < Kinds; k++) { var mesh = Art(KindName(k)); if (mesh != null) t += (long)kindCount[k] * (mesh.triangles.Length / 3); }
        return t;
    }
}
