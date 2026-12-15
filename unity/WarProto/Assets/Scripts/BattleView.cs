using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using static Unity.Mathematics.math;
using ETouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using TPhase = UnityEngine.InputSystem.TouchPhase;
using F4 = Unity.Mathematics.float4x4;
using Q = Unity.Mathematics.quaternion;

// Scene driver: world build, instanced rendering, camera, touch/mouse orders, HUD, scripted demo/benchmark.
public partial class BattleView : MonoBehaviour
{
    public Shader instShader, flatShader;
    public float scale = 1f;
    public bool lordMode;   // gate 1 scene (LordBanner): the player rides the lord

    BattleSim sim; Camera cam;
    Mesh capMesh, boxMesh; Material instMat;
    GraphicsBuffer capMB, capCB, boxMB, boxCB;
    MaterialPropertyBlock capP, boxP;
    NativeArray<float4x4> capM, boxM; NativeArray<float4> capC, boxC;
    int offArrow, offLadder, offBanner, offPreview, boxCount;
    const int PreviewMax = 256;

    // camera rig
    float3 pivot = float3(10, 0, 140); float yaw = 180, pitch = 40, dist = 130;
    // selection & input state
    readonly List<int> sel = new List<int>();
    readonly List<(int s, Vector3 p, float key)> labelOrder = new List<(int, Vector3, float)>();
    readonly List<Rect> placed = new List<Rect>();
    bool Free(Rect r) { foreach (var x in placed) if (x.Overlaps(r)) return false; return true; }
    bool boxMode; int tState; Vector2 tStart; bool mL, mDrag, mR, rDrag; Vector2 mStart, rStart;
    readonly List<Plan> preview = new List<Plan>();
    bool boxActive; Vector2 boxA, boxB;
    // stats
    float fps = 60, simMs, frameAcc; int frameN; float statT;
    // modes
    string demo = ""; string outPath; string recDir; int recFrame; float ffTo; bool recPause;
    readonly List<Vector2> demoPtr = new List<Vector2>();
    Texture2D dot; GUIStyle st, stBig, stBtn, stTag, stBig2;
    readonly List<int> defSquads = new List<int>();
    bool hornPick;   // HORN pressed: choose the edge the relief horse rides in from

    struct Plan { public int s; public float2 c, fwd; public int files; public bool wall; }

    static string Arg(string n, string d)
    {
        var a = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == n) return a[i + 1];
        return d;
    }

    void OnEnable() { EnhancedTouchSupport.Enable(); }
    void OnDisable() { EnhancedTouchSupport.Disable(); }

    void Start()
    {
        Application.targetFrameRate = 60;
        QualitySettings.vSyncCount = 0;
        scale = float.Parse(Arg("-warScale", scale.ToString(System.Globalization.CultureInfo.InvariantCulture)), System.Globalization.CultureInfo.InvariantCulture);
        demo = Arg("-warDemo", ""); outPath = Arg("-warOut", "warfps.txt"); recDir = Arg("-warRecord", "");
        cam = Camera.main;
        BuildWorld();
        seed = uint.Parse(Arg("-warSeed", "12345"));   // -warSeed n: the headless test's battle n
        dot = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++) { float d = Vector2.Distance(new Vector2(x, y), new Vector2(15.5f, 15.5f)); dot.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(15.5f - d))); }
        dot.Apply();
        if (demo == "gate2" && lordMode) { StartCoroutine(Gate2Record()); return; }
        if (demo == "gate2b" && lordMode) { StartCoroutine(Gate2bRecord()); return; }
        if (demo == "gate3" && lordMode) { StartCoroutine(Gate3Record()); return; }
        if (demo == "gate5shot" && lordMode) { StartCoroutine(Gate5Shots()); return; }
        if (demo == "record") { StartCoroutine(lordMode ? LordRecord() : Record()); return; }
        if (demo == "lordfps" && lordMode) { StartCoroutine(LordFps()); return; }
        dpiOv = float.Parse(Arg("-warDpi", "0"), System.Globalization.CultureInfo.InvariantCulture);
        SelfPlayStart();   // gate 5b: -warSelfPlay dir: the game plays itself through simulated touches
        if (lordMode) { LordStart(); return; }
        if (demo == "" && Arg("-warCampaign", "1") == "1") { OpenCampaign(); return; }   // the game: a campaign, upkeep first
        Begin(null);
        if (demo == "fps") { sim.autoDefend = true; ffTo = float.Parse(Arg("-warFF", "70"), System.Globalization.CultureInfo.InvariantCulture); Application.targetFrameRate = -1; StartCoroutine(FpsBench()); }
    }

    uint seed;
    void Begin(CampaignState c)
    {
        sim = new BattleSim { lordMode = lordMode, realmPrep = c != null && c.mode == 2 && realmPrepView }; sim.Build(c == null ? scale : c.mode >= 1 ? 1f : Campaign.AttackScale(c.battle), c == null ? seed : seed * 10u + (uint)c.battle, c);
        for (int s = 0; s < sim.S; s++) if (sim.sq[s].team == 1 && !sim.IsHorn(s)) defSquads.Add(s);   // relief horse: tap its banner

        var tmp = GameObject.CreatePrimitive(PrimitiveType.Capsule); capMesh = tmp.GetComponent<MeshFilter>().sharedMesh; Destroy(tmp);
        tmp = GameObject.CreatePrimitive(PrimitiveType.Cube); boxMesh = tmp.GetComponent<MeshFilter>().sharedMesh; Destroy(tmp);
        instMat = new Material(instShader);
        offArrow = HasArt ? 0 : sim.N * 6; offLadder = offArrow + BattleSim.A; offBanner = offLadder + 40; offPreview = offBanner + sim.S * 2;
        boxCount = SiegeLayout(offPreview + PreviewMax);
        if (lordMode) { offFx = boxCount; boxCount += FxMax; }   // gate 1c world markers
        capM = new NativeArray<float4x4>(sim.N, Allocator.Persistent); capC = new NativeArray<float4>(sim.N, Allocator.Persistent);
        boxM = new NativeArray<float4x4>(boxCount, Allocator.Persistent); boxC = new NativeArray<float4>(boxCount, Allocator.Persistent);
        capMB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, sim.N, 64); capCB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, sim.N, 16);
        boxMB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, boxCount, 64); boxCB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, boxCount, 16);
        capP = new MaterialPropertyBlock(); capP.SetBuffer("_M", capMB); capP.SetBuffer("_C", capCB);
        boxP = new MaterialPropertyBlock(); boxP.SetBuffer("_M", boxMB); boxP.SetBuffer("_C", boxCB);
        if (HasArt) ArtBegin();
        if (c != null) CampaignView(c);
    }

    void OnDestroy()
    {
        sim?.Dispose();
        if (capM.IsCreated) { capM.Dispose(); capC.Dispose(); boxM.Dispose(); boxC.Dispose(); }
        capMB?.Release(); capCB?.Release(); boxMB?.Release(); boxCB?.Release();
        ArtDispose();
    }

    // ---------------- world ----------------
    void BuildWorld()
    {
        Material M(Color c, float ground = 0) { var m = new Material(flatShader); m.SetColor("_BaseColor", c); m.SetFloat("_Ground", ground); return m; }
        var grass = M(new Color(.42f, .52f, .33f), 1); var stone = M(new Color(.63f, .61f, .57f)); var stone2 = M(new Color(.56f, .54f, .5f));
        var wood = M(new Color(.45f, .32f, .2f)); var keepM = M(new Color(.58f, .56f, .52f));
        // terrain
        const int n = 126; var v = new Vector3[n * n]; var idx = new int[(n - 1) * (n - 1) * 6];
        for (int z = 0; z < n; z++) for (int x = 0; x < n; x++) { float px = -250 + x * 4, pz = -250 + z * 4; v[z * n + x] = new Vector3(px, W.Height(px, pz), pz); }
        int t = 0;
        for (int z = 0; z < n - 1; z++) for (int x = 0; x < n - 1; x++)
        {
            int a = z * n + x; idx[t++] = a; idx[t++] = a + n; idx[t++] = a + 1; idx[t++] = a + 1; idx[t++] = a + n; idx[t++] = a + n + 1;
        }
        var mesh = new Mesh { name = "Terrain", vertices = v, triangles = idx }; mesh.RecalculateNormals(); mesh.RecalculateBounds();
        bool art = HasArt; var artMat = art ? ArtMat(Color.white) : null;
        if (art) { PaintTerrain(mesh, grass); stone.SetFloat("_VC", 1); stone2.SetFloat("_VC", 1); }
        var tg = new GameObject("Terrain"); tg.AddComponent<MeshFilter>().sharedMesh = mesh; tg.AddComponent<MeshRenderer>().sharedMaterial = grass; tg.AddComponent<MeshCollider>().sharedMesh = mesh;
        var root = new GameObject("Castle").transform;
        GameObject Box(Vector3 p, Vector3 s, Material m, PrimitiveType pt = PrimitiveType.Cube)
        {
            var g = GameObject.CreatePrimitive(pt); g.transform.SetParent(root); g.transform.position = p; g.transform.localScale = s;
            g.GetComponent<MeshRenderer>().sharedMaterial = m; g.isStatic = true; return g;
        }
        GameObject Model(string name, Vector3 p)
        {
            var g = new GameObject(name); g.transform.SetParent(root); g.transform.position = p; g.isStatic = true;
            g.AddComponent<MeshFilter>().sharedMesh = Art(name); g.AddComponent<MeshRenderer>().sharedMaterial = artMat; return g;
        }
        void Dress(GameObject g, string name) { if (art) g.GetComponent<MeshFilter>().sharedMesh = Art(name); }
        // curtain wall from 2 x 1.5 x 3 m blocks (later stages can make these fall)
        int col = 0;
        for (col = 0; col < W.Cols; col++)
        {
            float xc = W.ColX(col);
            if (W.SolidCol(col)) continue;
            for (int r = 0; r < 5; r++) { var b = Box(new Vector3(xc, .75f + r * 1.5f, W.WallZ), new Vector3(W.ColW, 1.5f, 3f), (col + r) % 2 == 0 ? stone : stone2); b.name = "WallBlock"; b.isStatic = false; wallBlk[col, r] = b; Dress(b, "WallBlock"); }
            { var m = Box(new Vector3(xc, W.WallTop + .6f, W.WallZ - 1.1f), new Vector3(1.4f, 1.2f, .8f), stone2); m.name = "Merlon"; m.isStatic = false; merlon[col] = m; Dress(m, "Merlon"); }
        }
        for (int k = 0; k < 5 && art; k++) Model("Tower", new Vector3(W.TowerX(k), 0, W.WallZ));
        for (int k = 0; k < 5 && !art; k++)
        {
            float tx = W.TowerX(k);
            Box(new Vector3(tx, 6f, W.WallZ), new Vector3(10f, 6f, 10f), stone, PrimitiveType.Cylinder).name = "Tower";
            Box(new Vector3(tx, 12.3f, W.WallZ), new Vector3(11f, .3f, 11f), stone2, PrimitiveType.Cylinder);
        }
        if (art) Model("Gatehouse", new Vector3(W.GateX, 0, W.WallZ));
        else
        {
            Box(new Vector3(15f, 5.5f, W.WallZ), new Vector3(2f, 11f, 5f), stone2).name = "Gatehouse";
            Box(new Vector3(25f, 5.5f, W.WallZ), new Vector3(2f, 11f, 5f), stone2).name = "Gatehouse";
            Box(new Vector3(20f, 9.5f, W.WallZ), new Vector3(8f, 3f, 5f), stone).name = "Gatehouse";
        }
        gateObj = Box(new Vector3(20f, 6.4f, W.WallZ - 1.8f), new Vector3(8f, 3.2f, .3f), wood); gateObj.name = "Gate"; gateObj.isStatic = false; gatePos = gateObj.transform.position;
        if (art) { Model("Keep", new Vector3(W.KeepX, 0, W.KeepZ)); Scenery(root, artMat); }
        else
        {
            Box(new Vector3(W.KeepX, 9f, W.KeepZ), new Vector3(24f, 18f, 24f), keepM).name = "Keep";
            Box(new Vector3(W.KeepX, 21f, W.KeepZ), new Vector3(10f, 6f, 10f), stone2).name = "KeepTop";
        }
        foreach (var sx in new[] { -120f, -40f, 8f, 32f, 120f })
            for (int s = 0; s < 5; s++) Box(new Vector3(sx, .75f + s * 1.5f, W.WallZ + 2.2f + (4 - s) * .9f), new Vector3(2.4f, 1.5f, .9f), stone2).name = "Stair";
    }

    // ---------------- frame ----------------
    void Update()
    {
        if (sim == null) { if (demo == "") UpkeepInput(); UpdateCamera(); return; }   // upkeep screen: the castle behind it
        if (lordMode) LordFrame(); else if (demo == "") HandleInput();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (ffTo > sim.time) for (int k = 0; k < 40 && sim.time < ffTo; k++) sim.Step(.05f);
        else if (setOpen) { }   // gate 5b: the CONTROLS panel holds the game
        else if (!day || (realmPrepView && dayStage == 2)) sim.Step(lordMode ? LordDt(Time.deltaTime) : Time.deltaTime);   // gate 3: the preparation runs in real time
        if (realmPrepView && !setOpen) RealmPrepTick();
        if (spDir != "") SelfPlayFrame();
        float ms = (float)sw.Elapsed.TotalMilliseconds;
        simMs = lerp(simMs, ms, .1f);
        frameAcc += Time.unscaledDeltaTime; frameN++; statT += Time.unscaledDeltaTime;
        if (statT > .5f) { fps = frameN / frameAcc; frameAcc = 0; frameN = 0; statT = 0; }
        for (int s = 0; s < sim.S; s++) { var q = sim.sq[s]; byte v = (byte)(sel.Contains(s) ? 1 : 0); if (q.sel != v) { q.sel = v; sim.sq[s] = q; } }
        sel.RemoveAll(s => sim.sq[s].alive == 0);
        SiegeFrame();
        if (lordMode) LordCamera(); else UpdateCamera();
        Render();
    }

    void UpdateCamera()
    {
        pivot.y = lerp(pivot.y, W.Height(pivot.x, pivot.z), .1f);
        pitch = clamp(pitch, 12f, 85f); dist = clamp(dist, 12f, 420f);
        float yr = radians(yaw), pr = radians(pitch);
        float3 off = float3(-sin(yr) * cos(pr), sin(pr), -cos(yr) * cos(pr)) * dist;
        cam.transform.position = pivot + off;
        cam.transform.LookAt(pivot);
    }

    void Render()
    {
        if (HasArt) ArtUnits();
        else new RenderJob { u = sim.u, sq = sim.sq, capM = capM, capC = capC, boxM = boxM, boxC = boxC, time = Time.time }.Schedule(sim.N, 64).Complete();
        new ArrowRenderJob { ar = sim.ar, m = boxM, c = boxC, off = offArrow }.Schedule(BattleSim.A, 256).Complete();
        RenderSiege();   // ladders, wrecks, engines, stones, dust
        // banners (tap targets)
        for (int s = 0; s < sim.S; s++)
        {
            var q = sim.sq[s]; float3 p = float3(q.centroid.x, q.cy, q.centroid.y);
            bool show = q.alive > 0;
            float4 tc = q.team == 0 ? float4(.85f, .2f, .15f, 1) : float4(.2f, .4f, .95f, 1);
            if (q.sel != 0) tc = float4(1, .9f, .2f, 1);
            if (q.order == (byte)Ord.Rout) tc = float4(1, 1, 1, 1);
            boxM[offBanner + s * 2] = show ? F4.TRS(p + float3(0, 3f, 0), Q.identity, float3(.1f, 6f, .1f)) : F4.zero;
            boxM[offBanner + s * 2 + 1] = show ? F4.TRS(p + float3(.8f, 5.4f, 0), Q.RotateY(radians(yaw) + PI * .5f), float3(.06f, 1f, 1.6f)) : F4.zero;
            boxC[offBanner + s * 2] = float4(.3f, .25f, .2f, 1); boxC[offBanner + s * 2 + 1] = tc;
        }
        if (lordMode) LordRenderFx();
        // formation preview markers
        int pi = 0;
        foreach (var pl in preview)
        {
            var q = sim.sq[pl.s]; float2 right = float2(pl.fwd.y, -pl.fwd.x);
            int F = max(1, pl.files), marks = min(F, 24);
            for (int k = 0; k < marks && pi < PreviewMax - 1; k++)
            {
                float file = marks == 1 ? (F - 1) * .5f : k * (F - 1) / (float)(marks - 1);
                float2 p = pl.c + right * ((file - (F - 1) * .5f) * q.spacing);
                float y = pl.wall ? W.WallTop : W.Height(p.x, p.y);
                boxM[offPreview + pi] = F4.TRS(float3(p.x, y + .15f, p.y), Q.identity, float3(.5f, .3f, .5f)); boxC[offPreview + pi++] = float4(1, .95f, .3f, 1);
            }
            float2 f = pl.c + pl.fwd * 2.5f; float yy = (pl.wall ? W.WallTop : W.Height(f.x, f.y)) + .15f;
            boxM[offPreview + pi] = F4.TRS(float3(f.x, yy, f.y), Q.RotateY(atan2(pl.fwd.x, pl.fwd.y)), float3(.25f, .25f, 3f)); boxC[offPreview + pi++] = float4(1, .6f, .1f, 1);
        }
        for (; pi < PreviewMax; pi++) boxM[offPreview + pi] = F4.zero;

        capMB.SetData(capM); capCB.SetData(capC); boxMB.SetData(boxM); boxCB.SetData(boxC);
        var bounds = new Bounds(Vector3.zero, Vector3.one * 1200f);
        if (HasArt) ArtDraw();
        else Graphics.RenderMeshPrimitives(new RenderParams(instMat) { worldBounds = bounds, matProps = capP }, capMesh, 0, sim.N);
        Graphics.RenderMeshPrimitives(new RenderParams(instMat) { worldBounds = bounds, matProps = boxP }, boxMesh, 0, boxCount);
    }

    [BurstCompile]
    struct RenderJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<Unit> u; [ReadOnly] public NativeArray<Squad> sq;
        [NativeDisableParallelForRestriction] public NativeArray<float4x4> capM, boxM;
        [NativeDisableParallelForRestriction] public NativeArray<float4> capC, boxC;
        public float time;

        static float4x4 Part(float4x4 root, float3 pivot, float rx, float3 off, float3 size) =>
            mul(root, mul(F4.TRS(pivot, Q.RotateX(rx), 1), F4.TRS(off, Q.identity, size)));

        public void Execute(int i)
        {
            var a = u[i]; var q = sq[a.squad];
            bool dead = a.state == 2;
            if (dead && a.hp > 0) { capM[i] = F4.zero; for (int k = 0; k < 6; k++) boxM[i * 6 + k] = F4.zero; return; }   // relief horse still off the map
            float fall = dead ? min(1f, a.deadT * 2.2f) * 1.45f : a.stun > 0 ? 1.4f * saturate(a.stun * 2.5f) : 0;   // knocked down by a charge
            float sc = a.cls == 5 ? 1.25f : 1f;
            float4x4 root = mul(F4.TRS(a.pos, Q.RotateY(a.yaw), sc), F4.RotateX(-fall));
            float mv = dead ? 0 : saturate(length(a.vel) / 2f);
            if (a.state == 1) mv = 1;
            float sw = sin(a.phase), bob = abs(sw) * .07f * mv;
            float atk = a.swing > 0 ? sin((1 - saturate(a.swing / .45f)) * PI) : 0;
            float3 team = a.team == 0 ? float3(.78f, .22f, .18f) : float3(.22f, .38f, .85f);
            float3 tint; float mix;
            switch (a.cls) { case 0: tint = float3(1, .9f, .6f); mix = .25f; break; case 2: tint = float3(.5f, .9f, .5f); mix = .3f; break; case 3: tint = float3(.15f, .15f, .15f); mix = .35f; break; case 4: tint = float3(.7f, .55f, .35f); mix = .4f; break; case 5: tint = float3(1, .85f, .2f); mix = .6f; break; default: tint = team; mix = 0; break; }
            float3 body = lerp(team, tint, mix);
            if (q.sel != 0) body = lerp(body, float3(1, 1, .6f), .45f);
            if (q.order == (byte)Ord.Rout) body = lerp(body, float3(1, 1, 1), .25f + .25f * sin(time * 10f));
            if (dead) body = lerp(body * .45f, float3(.25f, .25f, .25f), .5f);
            float4 cb = float4(body, 1), cl = float4(body * .6f, 1), metal = float4(.72f, .72f, .75f, 1), woodC = float4(.5f, .35f, .2f, 1), horse = float4(.42f, .3f, .2f, 1);
            if (dead) { metal.xyz *= .5f; horse.xyz *= .5f; }
            int b = i * 6;
            for (int k = 0; k < 6; k++) { boxM[b + k] = F4.zero; boxC[b + k] = cb; }
            if (a.cls == 3)
            {
                capM[i] = mul(root, F4.TRS(float3(0, 2.15f + bob, -.1f), Q.identity, float3(.48f, .5f, .38f))); capC[i] = cb;
                boxM[b] = mul(root, F4.TRS(float3(0, 1.25f + bob * .6f, 0), Q.identity, float3(.6f, .65f, 1.9f))); boxC[b] = horse;
                boxM[b + 1] = Part(root, float3(0, 1.5f, .85f), -.7f, float3(0, 0, .45f), float3(.3f, .35f, .9f)); boxC[b + 1] = horse;
                boxM[b + 2] = Part(root, float3(0, 1f, .7f), sw * .7f * mv, float3(0, -.5f, 0), float3(.5f, 1f, .18f)); boxC[b + 2] = horse * float4(.7f, .7f, .7f, 1);
                boxM[b + 3] = Part(root, float3(0, 1f, -.7f), -sw * .7f * mv, float3(0, -.5f, 0), float3(.5f, 1f, .18f)); boxC[b + 3] = horse * float4(.7f, .7f, .7f, 1);
                boxM[b + 4] = Part(root, float3(.35f, 2.25f, .2f), .2f - atk * .35f, float3(0, 0, 1.1f), float3(.06f, .06f, 2.8f)); boxC[b + 4] = metal;
                return;
            }
            capM[i] = mul(root, F4.TRS(float3(0, 1.3f + bob, 0), Q.identity, float3(.5f, .55f, .4f))); capC[i] = cb;
            boxM[b] = Part(root, float3(-.13f, .85f, 0), sw * .6f * mv, float3(0, -.42f, 0), float3(.16f, .85f, .18f)); boxC[b] = cl;
            boxM[b + 1] = Part(root, float3(.13f, .85f, 0), -sw * .6f * mv, float3(0, -.42f, 0), float3(.16f, .85f, .18f)); boxC[b + 1] = cl;
            switch (a.cls)
            {
                case 0: boxM[b + 2] = Part(root, float3(.3f, 1.25f, .1f), -.12f, float3(0, 0, .6f + atk * .9f), float3(.06f, .06f, 2.8f)); boxC[b + 2] = woodC; break;
                case 2:
                    boxM[b + 2] = Part(root, float3(.1f, 1.35f, -.25f), .2f, float3(0, 0, 0), float3(.18f, .5f, .12f)); boxC[b + 2] = woodC;
                    boxM[b + 3] = Part(root, float3(-.3f, 1.3f, .3f), -atk * .4f, float3(0, 0, 0), float3(.05f, 1.1f, .1f)); boxC[b + 3] = woodC; break;
                case 4: boxM[b + 2] = Part(root, float3(0, 1.95f, 0), 0, float3(0, 0, 0), float3(.35f, .08f, 3.2f)); boxC[b + 2] = woodC; break;
                default:
                    boxM[b + 2] = Part(root, float3(.32f, 1.25f, .1f), lerp(-1f, .8f, atk) + sw * .25f * mv, float3(0, 0, .45f), float3(.07f, .07f, .95f)); boxC[b + 2] = metal;
                    boxM[b + 3] = Part(root, float3(-.34f, 1.15f, .22f), 0, float3(0, 0, 0), float3(.6f, .75f, .07f)); boxC[b + 3] = float4(team * .8f, 1);
                    if (a.cls == 5) { boxM[b + 4] = Part(root, float3(0, 2f, 0), 0, float3(0, 0, 0), float3(.18f, .35f, .18f)); boxC[b + 4] = float4(1, .85f, .2f, 1); }
                    break;
            }
        }
    }

    [BurstCompile]
    struct ArrowRenderJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<Arrow> ar;
        [NativeDisableParallelForRestriction] public NativeArray<float4x4> m;
        [NativeDisableParallelForRestriction] public NativeArray<float4> c;
        public int off;
        public void Execute(int k)
        {
            var r = ar[k];
            m[off + k] = r.state == 0 ? F4.zero : F4.TRS(r.pos, Q.LookRotationSafe(normalizesafe(r.vel, float3(0, 0, 1)), float3(0, 1, 0)), float3(.05f, .05f, 1f));
            c[off + k] = float4(.25f, .18f, .1f, 1);
        }
    }

    // ---------------- input ----------------
    float Ui => Mathf.Max(1f, Mathf.Min(Screen.width, Screen.height) / 540f);

    void HandleInput()
    {
        var ts = ETouch.activeTouches;
        if (ts.Count == 0) { if (tState == 5) tState = 0; HandleMouse(); return; }
        if (ts.Count >= 2)
        {
            if (tState == 3) preview.Clear();
            tState = 5; boxActive = false;
            var a = ts[0]; var b = ts[1];
            Vector2 pa = a.screenPosition, pb = b.screenPosition, la = pa - a.delta, lb = pb - b.delta;
            float d0 = (la - lb).magnitude, d1 = (pa - pb).magnitude;
            if (d0 > 1f && d1 > 1f) Pinch(d0 / d1);
            Twist(Mathf.DeltaAngle(Mathf.Atan2(la.y - lb.y, la.x - lb.x) * Mathf.Rad2Deg, Mathf.Atan2(pa.y - pb.y, pa.x - pb.x) * Mathf.Rad2Deg));
            Vector2 cd = (a.delta + b.delta) * .5f;
            if (Mathf.Sign(a.delta.y) == Mathf.Sign(b.delta.y) && Mathf.Abs(cd.y) > Mathf.Abs(cd.x) * 1.5f) Tilt(-cd.y * .15f);
            return;
        }
        if (tState == 5) return;
        var t = ts[0]; Vector2 p = t.screenPosition;
        switch (t.phase)
        {
            case TPhase.Began: tStart = p; tState = 1; break;
            case TPhase.Moved:
            case TPhase.Stationary:
                if (tState == 1 && (p - tStart).magnitude > 14f * Ui && !InBar(tStart)) { tState = boxMode ? 4 : sel.Count > 0 ? 3 : 2; boxA = tStart; }
                if (tState == 2) Pan(t.delta);
                else if (tState == 3) UpdatePreview(tStart, p);
                else if (tState == 4) { boxActive = true; boxB = p; }
                break;
            case TPhase.Ended:
                if (tState == 1) TapScreen(p, true);
                else if (tState == 3) CommitFormation(tStart, p);
                else if (tState == 4) BoxSelect(tStart, p, true);
                tState = 0; boxActive = false; break;
            case TPhase.Canceled: tState = 0; preview.Clear(); boxActive = false; break;
        }
    }

    void HandleMouse()
    {
        var m = Mouse.current; if (m == null) return;
        var kb = Keyboard.current;
        Vector2 p = m.position.ReadValue();
        bool shift = kb != null && kb.shiftKey.isPressed;
        if (m.leftButton.wasPressedThisFrame) { mStart = p; mL = true; mDrag = false; }
        if (mL && m.leftButton.isPressed && !mDrag && (p - mStart).magnitude > 8f && !InBar(mStart)) mDrag = true;
        if (mL && mDrag) { boxActive = true; boxA = mStart; boxB = p; }
        if (mL && m.leftButton.wasReleasedThisFrame)
        {
            if (!mDrag) { if (InBar(mStart)) BarTap(p); else ClickLeft(p, shift); }
            else BoxSelect(mStart, p, shift);
            mL = false; mDrag = false; boxActive = false;
        }
        if (m.rightButton.wasPressedThisFrame) { rStart = p; mR = true; rDrag = false; }
        if (mR && m.rightButton.isPressed && (p - rStart).magnitude > 8f) { rDrag = true; UpdatePreview(rStart, p); }
        if (mR && m.rightButton.wasReleasedThisFrame) { if (rDrag) CommitFormation(rStart, p); else OrderAt(p); mR = false; rDrag = false; preview.Clear(); }
        if (m.middleButton.isPressed) Pan(m.delta.ReadValue());
        float sc = m.scroll.ReadValue().y; if (sc != 0) Pinch(1f - Mathf.Sign(sc) * .1f);
        if (kb != null)
        {
            float dt = Time.unscaledDeltaTime;
            Vector2 k = new Vector2((kb.dKey.isPressed ? 1 : 0) - (kb.aKey.isPressed ? 1 : 0), (kb.wKey.isPressed ? 1 : 0) - (kb.sKey.isPressed ? 1 : 0));
            if (k != Vector2.zero) Pan(-k * 600f * dt);
            if (kb.qKey.isPressed) Twist(-90f * dt); if (kb.eKey.isPressed) Twist(90f * dt);
            if (kb.rKey.isPressed) Tilt(40f * dt); if (kb.fKey.isPressed) Tilt(-40f * dt);
        }
    }

    // camera gestures (shared by touch, mouse and demo)
    void Pan(Vector2 d)
    {
        float k = dist * 1.3f / Screen.height, yr = radians(yaw);
        float3 right = float3(cos(yr), 0, -sin(yr)), fwd = float3(sin(yr), 0, cos(yr));
        pivot -= (right * d.x + fwd * d.y) * k;
        pivot.x = clamp(pivot.x, -240f, 240f); pivot.z = clamp(pivot.z, -240f, 240f);
    }
    void Pinch(float f) { dist = clamp(dist * f, 12f, 420f); }
    void Twist(float deg) { yaw += deg; }
    void Tilt(float deg) { pitch = clamp(pitch + deg, 12f, 85f); }

    bool Ground(Vector2 sp, out float3 p)
    {
        p = 0;
        if (!Physics.Raycast(cam.ScreenPointToRay(sp), out var h, 3000f)) return false;
        p = h.point; return true;
    }
    static bool OnWall(float3 p) => p.y > 6f && abs(p.z - W.WallZ) < 2.6f && abs(p.x) < 160f;

    int PickSquad(Vector2 sp)
    {
        int best = -1; float bd = 30f * Ui;
        for (int s = 0; s < sim.S; s++)
        {
            var q = sim.sq[s]; if (q.alive == 0) continue;
            var bp = cam.WorldToScreenPoint(new Vector3(q.centroid.x, q.cy + 5.4f, q.centroid.y));
            if (bp.z > 0) { float d = Vector2.Distance(bp, sp); if (d < bd) { bd = d; best = s; } }
        }
        if (best >= 0) return best;
        bd = 16f * Ui;
        for (int i = 0; i < sim.N; i++)
        {
            var a = sim.u[i]; if (a.state == 2) continue;
            var bp = cam.WorldToScreenPoint((Vector3)(a.pos + float3(0, 1, 0)));
            if (bp.z > 0) { float d = Vector2.Distance(bp, sp); if (d < bd) { bd = d; best = a.squad; } }
        }
        return best;
    }

    public void TapScreen(Vector2 sp, bool touch)
    {
        if (sim == null) { UpkeepTap(sp); return; }
        if (CampaignTap(sp)) return;
        if (HornTap(sp)) return;
        if (InBar(sp)) { BarTap(sp); return; }
        int s = PickSquad(sp);
        if (s >= 0 && sim.sq[s].team == 1) { if (!(sel.Count == 1 && sel[0] == s)) { sel.Clear(); sel.Add(s); } return; }
        if (s >= 0 && sel.Count > 0) { foreach (var x in sel) sim.OrderAttack(x, s); return; }
        if (touch && sel.Count > 0) OrderAt(sp);
    }

    void ClickLeft(Vector2 sp, bool add)
    {
        if (HornTap(sp)) return;
        int s = PickSquad(sp);
        if (s >= 0 && sim.sq[s].team == 1) { if (!add) sel.Clear(); if (!sel.Contains(s)) sel.Add(s); }
        else if (s >= 0 && sel.Count > 0) foreach (var x in sel) sim.OrderAttack(x, s);
        else if (!add) sel.Clear();
    }

    void OrderAt(Vector2 sp)
    {
        if (sel.Count == 0) return;
        int s = PickSquad(sp);
        if (s >= 0 && sim.sq[s].team == 0) { foreach (var x in sel) sim.OrderAttack(x, s); return; }
        if (!Ground(sp, out var g)) return;
        bool wall = OnWall(g);
        float2 c = 0; foreach (var x in sel) c += sim.sq[x].centroid; c /= sel.Count;
        float2 dir = normalizesafe(g.xz - c, float2(0, 1));
        foreach (var x in sel)
        {
            var q = sim.sq[x];
            float2 d = g.xz + (q.centroid - c);
            if (wall) d.y = W.WallZ;
            sim.OrderMove(x, d, wall ? float2(0, -1) : dir, q.files, wall);
        }
    }

    List<Plan> PlanFormation(Vector2 sa, Vector2 sb)
    {
        var plans = new List<Plan>();
        if (sel.Count == 0 || !Ground(sa, out var a) || !Ground(sb, out var b)) return plans;
        bool wall = OnWall(a) && OnWall(b);
        float2 A = a.xz, B = b.xz;
        if (wall) { A.y = B.y = W.WallZ; }
        float L = distance(A, B); if (L < 3f) return plans;
        float2 dir = (B - A) / L, fwd = wall ? float2(0, -1) : float2(-dir.y, dir.x);
        var order = new List<int>(sel);
        order.Sort((x, y) => dot(sim.sq[x].centroid - A, dir).CompareTo(dot(sim.sq[y].centroid - A, dir)));
        float total = 0; foreach (var s in order) total += sim.sq[s].alive;
        float cur = 0;
        foreach (var s in order)
        {
            var q = sim.sq[s]; float w = L * q.alive / max(1f, total);
            plans.Add(new Plan { s = s, c = A + dir * (cur + w * .5f), fwd = fwd, files = clamp((int)round(w / q.spacing) + 1, 3, max(3, q.alive)), wall = wall });
            cur += w;
        }
        return plans;
    }

    void UpdatePreview(Vector2 a, Vector2 b) { preview.Clear(); preview.AddRange(PlanFormation(a, b)); }

    void CommitFormation(Vector2 a, Vector2 b)
    {
        var plans = PlanFormation(a, b);
        preview.Clear();
        if (plans.Count == 0) { OrderAt(b); return; }
        foreach (var p in plans) sim.OrderMove(p.s, p.c, p.fwd, p.files, p.wall);
    }

    void BoxSelect(Vector2 a, Vector2 b, bool add)
    {
        if (!add) sel.Clear();
        var r = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        foreach (var s in defSquads)
        {
            var q = sim.sq[s]; if (q.alive == 0) continue;
            var p = cam.WorldToScreenPoint(new Vector3(q.centroid.x, q.cy + 1f, q.centroid.y));
            if (p.z > 0 && r.Contains(p) && !sel.Contains(s)) sel.Add(s);
        }
        boxMode = false;
    }

    // ---------------- squad bar (screen rects, origin bottom-left) ----------------
    float BarH => Mathf.Min(Screen.height * .17f, 150f * Ui);
    bool InBar(Vector2 sp) => sp.y < BarH;
    Rect CtrlRect(int k) { float w = Screen.width * .15f, h = BarH / 3f; return new Rect(0, BarH - (k + 1) * h, w, h); }
    Rect SquadRect(int k)
    {
        int cols = (defSquads.Count + 1) / 2; float x0 = Screen.width * .15f, w = (Screen.width - x0) / cols, h = BarH / 2f;
        int r = k / cols, c = k % cols; return new Rect(x0 + c * w, BarH - (r + 1) * h, w, h);
    }

    void BarTap(Vector2 sp)
    {
        if (CtrlRect(0).Contains(sp)) { boxMode = !boxMode; return; }
        if (CtrlRect(1).Contains(sp)) { sel.Clear(); foreach (var s in defSquads) if (sim.sq[s].alive > 0) sel.Add(s); return; }
        if (CtrlRect(2).Contains(sp)) { sel.Clear(); return; }
        for (int k = 0; k < defSquads.Count; k++)
            if (SquadRect(k).Contains(sp)) { int s = defSquads[k]; if (sim.sq[s].alive == 0) return; if (sel.Contains(s)) sel.Remove(s); else sel.Add(s); return; }
    }

    static string Short(byte c) => c switch { 0 => "SP", 1 => "SW", 2 => "AR", 3 => "CV", 4 => "LD", 6 => "ENG", _ => "CMD" };
    static string ShortQ(Squad q) => q.engine == 1 ? "CAT" : q.engine == 2 ? "RAM" : Short(q.cls);

    // ---------------- horn: relief horse from the edge of the view ----------------
    Rect HornBtn() => new Rect(Screen.width - 112 * Ui, Screen.height - 52 * Ui, 106 * Ui, 46 * Ui);
    Rect HornArrow(int k)
    {
        float w = 96 * Ui, h = 72 * Ui;
        return k == 0 ? new Rect(6 * Ui, Screen.height * .5f - h * .5f, w, h) : k == 1 ? new Rect(Screen.width - w - 6 * Ui, Screen.height * .5f - h * .5f, w, h)
                      : new Rect(Screen.width * .5f - w * .5f, BarH + 8 * Ui, w, h);
    }
    bool HornTap(Vector2 sp)
    {
        if (HornBtn().Contains(sp)) { hornPick = sim.CanHorn && !hornPick; return true; }
        if (!hornPick) return false;
        for (int k = 0; k < 3; k++) if (HornArrow(k).Contains(sp)) { BlowHorn(k); hornPick = false; return true; }
        return false;
    }
    // left / right / bottom edge of the screen, as the camera faces: the riders come in from there toward the view centre
    void BlowHorn(int k)
    {
        float yr = radians(yaw); float2 r = float2(cos(yr), -sin(yr)), f = float2(sin(yr), cos(yr));
        float2 dir = k == 0 ? -r : k == 1 ? r : -f, aim = pivot.xz;
        sim.CallHorn(BattleSim.HornEntry(aim, dir), aim);
    }
    float2 HornCentroid(out int alive)
    {
        float2 c = 0; alive = 0; if (sim.hornCalls == 0) return c;
        foreach (int s in sim.hornSq) { var q = sim.sq[s]; if (q.alive > 0) { c += q.centroid * q.alive; alive += q.alive; } }
        return alive > 0 ? c / alive : c;
    }
    void HornGui(Texture2D white)
    {
        var hb = G(HornBtn());
        GUI.color = !sim.CanHorn ? new Color(.25f, .25f, .25f, .7f) : hornPick ? new Color(1f, .78f, .2f, .95f) : new Color(.55f, .36f, .1f, .9f);
        GUI.DrawTexture(hb, white); GUI.color = hornPick ? Color.black : Color.white; Lb(hb, $"HORN  x{sim.HornLeft}", stBig2); GUI.color = Color.white;
        if (hornPick)
        {
            string[] t = { "<<\nHORN", "HORN\n>>", "HORN  vv" };
            for (int k = 0; k < 3; k++) { var r = G(HornArrow(k)); GUI.color = new Color(1f, .78f, .2f, .85f); GUI.DrawTexture(r, white); GUI.color = Color.black; Lb(r, t[k], stBig2); }
            GUI.color = Color.white;
            Lb(new Rect(0, Screen.height * .5f + 44 * Ui, Screen.width, 24 * Ui), "relief horse: pick the edge they ride in from", stBig2);
        }
        if (sim.hornCalls == 0) return;
        float age = sim.time - sim.hornT[sim.hornCalls - 1];
        if (age < 4f)
        {
            GUI.color = new Color(1f, .85f, .3f, Mathf.Clamp01(4f - age));
            Lb(new Rect(0, Screen.height * .2f, Screen.width, 50 * Ui), "HORN!  The relief horse rides in", stBig);
            GUI.color = Color.white;
        }
        if (age < 25f)
        {   // where they are: a gold tag on the riders, pinned to the screen edge while they are out of view
            var c = HornCentroid(out int n); if (n == 0) return;
            var p = cam.WorldToScreenPoint(new Vector3(c.x, W.Height(c.x, c.y) + 4f, c.y));
            bool behind = p.z < 0; if (behind) { p.x = Screen.width - p.x; p.y = 0; }
            float m = 30 * Ui; bool off = behind || p.x < m || p.x > Screen.width - m || p.y < BarH + m || p.y > Screen.height - m;
            float x = Mathf.Clamp(p.x, m, Screen.width - m), y = Mathf.Clamp(p.y, BarH + m, Screen.height - m);
            var r = new Rect(x - 34 * Ui, Screen.height - y - 11 * Ui, 68 * Ui, 22 * Ui);
            GUI.color = new Color(1f, .78f, .2f, .9f); GUI.DrawTexture(r, white); GUI.color = Color.black;
            Lb(r, off ? $"HORN {n} >" : $"HORN {n}", stTag); GUI.color = Color.white;
        }
    }

    static Rect G(Rect r) => new Rect(r.x, Screen.height - r.y - r.height, r.width, r.height); // screen rect -> GUI rect

    void OnGUI()
    {
        if (st == null) Styles();
        if (sim == null) { if (camp != null) UpkeepGui(); return; }
        if (lordMode) { LordGui(); return; }
        var white = Texture2D.whiteTexture;
        // HUD
        GUI.color = new Color(0, 0, 0, .45f); GUI.DrawTexture(new Rect(4, 4, 330 * Ui, 72 * Ui), white); GUI.color = Color.white;
        Lb(new Rect(10, 6, 340 * Ui, 80 * Ui), $"FPS {fps:0}   sim {simMs:0.0} ms   units {sim.alive[0] + sim.alive[1]}\n" +
            $"<color=#ff8a7a>ATT {sim.alive[0]}/{sim.start[0]}</color>   <color=#8ab4ff>DEF {sim.alive[1]}/{sim.start[1]}</color>   t {sim.time:0}s   keep {sim.inKeep}/25\n" + SiegeHud(), st);
        if (sim.outcome != 0) Lb(new Rect(0, Screen.height * .3f, Screen.width, 60 * Ui), sim.outcome == 1 ? "VICTORY — the siege is broken" : "DEFEAT — the keep has fallen", stBig);
        HornGui(white);
        CampaignGui(white);
        if (boxMode) Lb(new Rect(10, 80 * Ui, 300 * Ui, 24 * Ui), "BOX SELECT: drag over your squads", st);
        // banner icons: selected first, then own squads, then nearest; a label that would overlap is stacked once, else hidden
        labelOrder.Clear(); placed.Clear();
        for (int s = 0; s < sim.S; s++)
        {
            var q = sim.sq[s]; if (q.alive == 0) continue;
            var p = cam.WorldToScreenPoint(new Vector3(q.centroid.x, q.cy + 6.6f, q.centroid.y));
            if (p.z <= 0 || p.z > 350) continue;
            labelOrder.Add((s, p, (q.sel != 0 ? 0 : q.team == 1 ? 1000 : 2000) + p.z));
        }
        labelOrder.Sort((a, b) => a.key.CompareTo(b.key));
        foreach (var (s, p, _) in labelOrder)
        {
            var q = sim.sq[s]; bool big = q.sel != 0;
            float w = (big ? 58 : 30) * Ui, h = (big ? 20 : 14) * Ui;
            var r = new Rect(p.x - w * .5f, Screen.height - p.y - h * .5f, w, h);
            bool ok = Free(r);
            if (!ok && !big) { r.y -= h + 2; ok = Free(r); }
            if (!ok && !big) continue;
            placed.Add(r);
            GUI.color = big ? new Color(1, .9f, .2f, .9f) : q.team == 0 ? new Color(.7f, .15f, .1f, .7f) : new Color(.15f, .3f, .8f, .75f);
            GUI.DrawTexture(r, white); GUI.color = big ? Color.black : Color.white;
            string nm = sim.IsHorn(s) ? "HRN" : ShortQ(q);
            Lb(r, big ? $"{nm} {q.alive}" : nm, big ? stBig2 : stTag);
            GUI.color = Color.white;
        }
        // ladder push progress (spearmen toppling a ladder)
        for (int k = 0; k < sim.lad.Length; k++)
        {
            float pr = sim.LadderPushProgress(k); if (pr <= 0 || sim.lad[k].y <= 0) continue;
            var p = cam.WorldToScreenPoint(new Vector3(sim.lad[k].x, W.WallTop + 3f, W.WallZ));
            if (p.z <= 0) continue;
            var r = new Rect(p.x - 20 * Ui, Screen.height - p.y, 40 * Ui, 5 * Ui);
            GUI.color = new Color(0, 0, 0, .6f); GUI.DrawTexture(r, white);
            GUI.color = new Color(.4f, .85f, 1f, .95f); GUI.DrawTexture(new Rect(r.x, r.y, r.width * Mathf.Clamp01(pr), r.height), white);
            GUI.color = Color.white;
        }
        // drag box
        if (boxActive) { GUI.color = new Color(1, 1, .3f, .2f); GUI.DrawTexture(G(Rect.MinMaxRect(Mathf.Min(boxA.x, boxB.x), Mathf.Min(boxA.y, boxB.y), Mathf.Max(boxA.x, boxB.x), Mathf.Max(boxA.y, boxB.y))), white); GUI.color = Color.white; }
        // squad bar
        GUI.color = new Color(0, 0, 0, .55f); GUI.DrawTexture(new Rect(0, Screen.height - BarH, Screen.width, BarH), white); GUI.color = Color.white;
        string[] ctl = { boxMode ? "[BOX]" : "BOX", "ALL", "CLEAR" };
        for (int k = 0; k < 3; k++) { var r = G(CtrlRect(k)); GUI.color = new Color(.3f, .3f, .3f, .8f); GUI.DrawTexture(Shrink(r), white); GUI.color = Color.white; Lb(r, ctl[k], stBtn); }
        for (int k = 0; k < defSquads.Count; k++)
        {
            var q = sim.sq[defSquads[k]]; var r = Shrink(G(SquadRect(k)));
            GUI.color = q.alive == 0 ? new Color(.2f, .2f, .2f, .6f) : q.sel != 0 ? new Color(.85f, .7f, .15f, .9f) : new Color(.15f, .25f, .55f, .85f);
            GUI.DrawTexture(r, white);
            GUI.color = q.morale > 50 ? Color.green : q.morale > 25 ? Color.yellow : Color.red;
            GUI.DrawTexture(new Rect(r.x + 2, r.yMax - 6 * Ui, (r.width - 4) * q.morale / 100f, 4 * Ui), white);
            GUI.color = Color.white;
            string state = q.order == (byte)Ord.Rout ? "ROUT" : q.cy > 5 ? "wall" : ((Ord)q.order).ToString().ToLower();
            Lb(r, $"{ShortQ(q)} {q.alive}\n<size={(int)(10 * Ui)}>{state}</size>", stBtn);
        }
        // demo finger
        foreach (var p in demoPtr) { GUI.color = new Color(1, 1, 1, .8f); GUI.DrawTexture(new Rect(p.x - 14 * Ui, Screen.height - p.y - 14 * Ui, 28 * Ui, 28 * Ui), dot); }
        GUI.color = Color.white;
    }

    // gate 2b: every label goes to the screen through the language table (Loc.cs) and in the Korean UI font
    static Font uiFont;
    static void Lb(Rect r, string s, GUIStyle g) { var t = Loc.T(s); if (spDir != "") TextAudit(t); GUI.Label(r, t, g); }
    static void Lb(Rect r, string s) { var t = Loc.T(s); if (spDir != "") TextAudit(t); GUI.Label(r, t); }

    void Styles()
    {
        Loc.Ko = Arg("-warLang", PlayerPrefs.GetString("lang", "ko")) != "en";   // Korean by default; English is picked on the day screen (saved)
        if (uiFont == null) uiFont = Resources.Load<Font>("Fonts/NotoSansKR-UI");
        st = new GUIStyle(GUI.skin.label) { fontSize = (int)(13 * Ui), richText = true, wordWrap = true }; st.normal.textColor = Color.white;
        if (uiFont != null) st.font = uiFont;   // its Latin letters serve the English too
        stBig = new GUIStyle(st) { fontSize = (int)(26 * Ui), alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        stBtn = new GUIStyle(st) { alignment = TextAnchor.UpperCenter, fontSize = (int)(12 * Ui) };
        stTag = new GUIStyle(st) { alignment = TextAnchor.MiddleCenter, fontSize = (int)(10 * Ui) };
        stBig2 = new GUIStyle(st) { alignment = TextAnchor.MiddleCenter, fontSize = (int)(13 * Ui), fontStyle = FontStyle.Bold };
    }

    static Rect Shrink(Rect r) => new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4);

    // ---------------- benchmark & scripted demo ----------------
    void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.Exit(0);
#else
        Application.Quit();
#endif
    }

    IEnumerator FpsBench()
    {
        pivot = float3(0, 0, 150); yaw = 180; pitch = 35; dist = 170;
        while (sim.time < ffTo) yield return null;
        for (int k = 0; k < 60; k++) yield return null; // settle
        float t0 = Time.realtimeSinceStartup; int frames = 0; double simSum = 0; float worst = 0; int fightMin = int.MaxValue;
        while (Time.realtimeSinceStartup - t0 < 15f)
        {
            yield return null; frames++; simSum += simMs; worst = Mathf.Max(worst, Time.unscaledDeltaTime);
            fightMin = Mathf.Min(fightMin, sim.fighting[0] + sim.fighting[1]);
            yaw += 6f * Time.unscaledDeltaTime;
        }
        ScreenCapture.CaptureScreenshot(outPath + ".png"); yield return null; yield return null;
        float el = Time.realtimeSinceStartup - t0;
        File.WriteAllText(outPath, $"avgFps={frames / el:0.0} worstFrameMs={worst * 1000:0.0} avgSimMs={simSum / frames:0.00} units={sim.N} alive={sim.alive[0] + sim.alive[1]} inCombatMin={fightMin} screen={Screen.width}x{Screen.height} gpu={SystemInfo.graphicsDeviceName} t={sim.time:0}\n");
        Quit();
    }


    IEnumerator Capture()
    {
        while (true)
        {
            yield return new WaitForEndOfFrame();
            if (recPause) continue;
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(recDir, $"f{recFrame++:0000}.jpg"), tex.EncodeToJPG(88));
            Destroy(tex);
        }
    }

    Vector2 BarPoint(int squad) { int k = defSquads.IndexOf(squad); return SquadRect(k).center; }
    Vector2 SquadPoint(int s) { var q = sim.sq[s]; return cam.WorldToScreenPoint(new Vector3(q.centroid.x, q.cy + 5.4f, q.centroid.y)); }

    IEnumerator Wait(float s) { float e = 0; while (e < s) { e += Time.deltaTime; yield return null; } }

    IEnumerator Tap(Vector2 p)
    {
        demoPtr.Add(p); yield return Wait(.25f);
        TapScreen(p, true);
        yield return Wait(.2f); demoPtr.Clear();
    }

    IEnumerator Drag(Vector2 a, Vector2 b, float dur)
    {
        for (float e = 0; e < dur; e += Time.deltaTime)
        {
            var p = Vector2.Lerp(a, b, e / dur); demoPtr.Clear(); demoPtr.Add(p); UpdatePreview(a, p); yield return null;
        }
        CommitFormation(a, b); demoPtr.Clear();
    }

    IEnumerator CamTo(float3 pv, float yw, float pt, float ds, float dur)
    {
        float3 p0 = pivot; float y0 = yaw, t0 = pitch, d0 = dist;
        for (float e = 0; e < dur; e += Time.deltaTime)
        {
            float k = smoothstep(0, 1, e / dur);
            pivot = lerp(p0, pv, k); yaw = lerp(y0, yw, k); pitch = lerp(t0, pt, k); dist = lerp(d0, ds, k); yield return null;
        }
    }

    // 30 s: the assault massed at the wall; the finger blows the horn and picks the edge nearest the crowd; from the
    // crowd's flank, the relief horse comes in, bowls the stormers over and breaks them; then a wide view of the rout.
    IEnumerator Demo()
    {
        sim.WallCrowd(out float2 c);
        float side = c.x < 0 ? -1f : 1f;
        pivot = float3(c.x, W.Height(c.x, c.y - 4f), c.y - 4f); yaw = 0; pitch = 32; dist = 95; UpdateCamera();
        yield return Wait(2.5f);
        yield return Tap(HornBtn().center);
        yield return Wait(.4f);
        yield return Tap(HornArrow(side < 0 ? 0 : 1).center);
        float t0 = sim.time;
        yield return CamTo(float3(c.x + side * 22f, 2, c.y - 6f), side < 0 ? 270 : 90, 15, 52, 1.8f);
        while (sim.time - t0 < 12.5f)
        {
            var h = HornCentroid(out int n); if (n > 0) { float2 m = lerp(h, c, .5f); pivot.x = lerp(pivot.x, m.x, .04f); pivot.z = lerp(pivot.z, m.y, .04f); }
            yield return null;
        }
        for (float e = 0; e < 7f; e += Time.deltaTime)
        {
            var h = HornCentroid(out int n); if (n > 0) { pivot.x = lerp(pivot.x, h.x, .03f); pivot.z = lerp(pivot.z, h.y, .03f); }
            yaw -= side * 9f * Time.deltaTime; dist = lerp(dist, 62f, .02f); pitch = lerp(pitch, 26f, .02f);
            yield return null;
        }
        yield return CamTo(float3(c.x, 0, W.WallZ - 34f), 0, 52, 165, 2.5f);
        while (recFrame < 900 && recDir != "") yield return null;
        if (recDir == "") yield return Wait(3f);
    }}
