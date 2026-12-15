using Unity.Mathematics;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

// Batchmode entry points:  Unity.exe -batchmode -quit -projectPath <p> -executeMethod WarEditor.<Method> -logFile <f>
public static class WarEditor
{
    const string Scene = "Assets/Scenes/Battle.unity", LordScene = "Assets/Scenes/LordBanner.unity";
    static string[] Scenes => File.Exists(LordScene) ? new[] { LordScene, Scene } : new[] { Scene };   // gate 1: the lord banner opens the build

    static string Arg(string name, string def)
    {
        var a = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
        return def;
    }

    [MenuItem("War/Setup Battle Scene")]
    public static void SetupScene()
    {
        Directory.CreateDirectory("Assets/Scenes");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(.62f, .7f, .78f);
        cam.nearClipPlane = .5f; cam.farClipPlane = 1500f; cam.fieldOfView = 50f;
        var go = new GameObject("Battle");
        var v = go.AddComponent<BattleView>();
        v.instShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/WarInstanced.shader");
        v.flatShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/WarFlat.shader");
        EditorSceneManager.SaveScene(scene, Scene);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(Scene, true) };
        PlayerSettings.productName = "WarProto";
        PlayerSettings.companyName = "GG";
        AssetDatabase.SaveAssets();
        Debug.Log("[War] scene ready");
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    static void EnsureScene()
    {
        if (File.Exists(Scene)) return;
        bool b = Application.isBatchMode;
        Directory.CreateDirectory("Assets/Scenes");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.SaveScene(scene, Scene);
        if (!b) SetupScene();
    }

    [MenuItem("War/Build Android APK")]
    public static void BuildAndroid()
    {
        var t = NamedBuildTarget.Android;
        PlayerSettings.SetScriptingBackend(t, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.SetApplicationIdentifier(t, "com.gg.warproto");
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        EditorUserBuildSettings.buildAppBundle = false;
        Build(BuildTarget.Android, "Build/Android/WarProto.apk");
    }

    [MenuItem("War/Build Windows (recording)")]
    public static void BuildWindows()
    {
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 540; PlayerSettings.defaultScreenHeight = 960;
        PlayerSettings.resizableWindow = true;
        Build(BuildTarget.StandaloneWindows64, "Build/Win/WarProto.exe");
    }

    static void Build(BuildTarget target, string path)
    {
        var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = Scenes, locationPathName = path, target = target });
        var s = r.summary;
        Debug.Log($"[War] build {target} result={s.result} errors={s.totalErrors} size={s.totalSize} time={s.totalTime} out={s.outputPath}");
        if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
    }

    // Headless balance test: for each seed, defenders do nothing vs the defender bot.
    [MenuItem("War/Sim Test")]
    public static void SimTest()
    {
        var outPath = Arg("-warOut", "Logs/simtest.txt");
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        float scale = float.Parse(Arg("-warScale", "1"), inv);
        int seeds = int.Parse(Arg("-warSeeds", "5"), inv);
        BattleSim.ArcherPriority = int.Parse(Arg("-warArcherPri", "1"), inv);
        var lines = new List<string>(); var table = new List<string>();
        string modes = Arg("-warModes", "012");   // 0 no input, 1 bot without the horn, 2 bot with the horn
        string[] names = { "no input", "bot, no horn", "bot + horn", "bot + horn into the spears", "horn only", "horn only, into the spears" };   // 3: same riders, called at 30 s / 75 s head-on, charging the spear blocks
        int[] wins = new int[6];
        foreach (char mc in modes)
            for (uint seed = uint.Parse(Arg("-warFrom", "1"), inv); seed <= seeds; seed++)
            {
                int mi = mc - '0'; bool auto = mi >= 1 && mi <= 3;
                var s = new BattleSim { autoDefend = auto, hornEnabled = mi >= 2, botHorn = mi == 2 || mi == 4, hornOnly = mi == 4, hornBlunt = mi == 3 || mi == 5 };
                s.Build(scale, seed);
                float every = float.Parse(Arg("-warEvery", "60"), inv); var sw = Stopwatch.StartNew(); float next = every; int steps = 0;
                string mode = names[mi];
                lines.Add($"## seed={seed} defenders={mode} units={s.N} (att {s.start[0]}, def {s.start[1]}) squads={s.S}");
                while (s.time < 900f && s.outcome == 0)
                {
                    s.Step(.05f); steps++;
                    if ((mi == 3 || mi == 5) && s.CanHorn && s.time >= (s.hornCalls == 0 ? 30f : 75f))
                    {   // the wrong call: early, before the assault is stuck at the wall, straight into the attacking spears' faces
                        float2 c = 0; int n = 0;
                        for (int q = 0; q < s.S; q++) { var r = s.sq[q]; if (r.team == 0 && r.alive > 0 && r.cls == (byte)Cls.Spear) { c += r.centroid * r.alive; n += r.alive; } }
                        if (n > 0) { c /= n; s.CallHorn(BattleSim.HornEntry(c, new float2(0, 1)), c); }
                    }
                    if (s.time >= next) { next += every; lines.Add(Line(s)); if (s.time > 262 && s.time < 292 && Arg("-warDbg", "") != "") for (int q = 0; q < s.S; q++) { var r = s.sq[q]; if (r.team == 1 && r.alive > 0) lines.Add($"  sq{q} cls{r.cls} n{r.alive} ord{r.order} wall{r.wall} c({r.centroid.x:0},{r.centroid.y:0}) d({r.dest.x:0},{r.dest.y:0}) m{r.morale:0} cb{r.combat} tgt{r.target}"); } }
                }
                string res = s.outcome == 1 ? "DEFENDERS WIN" : s.outcome == 2 ? "ATTACKERS WIN" : "TIMEOUT";
                if (s.outcome == 1) wins[mi]++;
                if (s.outcome == 0)
                {
                    var sb = new System.Text.StringBuilder("  stall ladders:");
                    for (int k = 0; k < s.lad.Length; k++) sb.Append($" {s.lad[k].x:0}:{s.lad[k].y:0}");
                    sb.Append($" pass={s.pass[0]:0}");
                    lines.Add(sb.ToString());
                }
                if (s.outcome == 0)
                    for (int q = 0; q < s.S; q++)
                    {
                        var r = s.sq[q]; if (r.alive == 0) continue;
                        lines.Add($"  stall sq{q} team={r.team} cls={(Cls)r.cls} ord={(Ord)r.order} alive={r.alive} c=({r.centroid.x:0},{r.centroid.y:0}) cy={r.cy:0.0} mor={r.morale:0} ammo={Mathf.Min(r.ammo, 999):0} tgt={r.target} lad={r.ladder} fire={r.fire} anchor=({r.anchor.x:0},{r.anchor.y:0})");
                    }
                lines.Add($"RESULT {res} at t={s.time:0}s | {Line(s)} | avg step {sw.Elapsed.TotalMilliseconds / steps:0.00} ms");
                int burnt = 0; for (int e = 0; e < s.eng.Length; e++) if (s.eng[e].kind == 1 && !s.EngineWorks(e)) burnt++;
                string gate = s.gateOpen ? $"broken {s.gateOpenT:0}s" : $"{s.gateHp / s.gateMax * 100:0}%";
                string horn = s.hornCalls == 0 ? "-" : string.Join(", ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Take(s.hornT, s.hornCalls), x => $"{x:0}s")) + $" (riders lost {s.HornLost}/{BattleSim.HornPool}, sent/back {s.hornSent[0]}/{s.hornBack[0]}{(s.hornCalls > 1 ? $" + {s.hornSent[1]}/{s.hornBack[1]}" : "")}, knocked {s.kills[4]}, braces {s.braces})";
                table.Add($"| {seed} | {mode} | {res} | {s.time:0} | {s.alive[0]}/{s.start[0]} | {s.alive[1]}/{s.start[1]} | {s.breaches}{(s.firstBreachT >= 0 ? $" ({s.firstBreachT:0}s)" : "")} | {gate} | {s.entWall}/{s.entGap}/{s.entGate}/{s.entBad} | {burnt}/3 | {horn} | {s.pushes} | {s.laddersBuilt} | {s.kills[0]}/{s.kills[2]} | {s.kills[1]}/{s.kills[3]} | {s.stoneKills}/{s.gateKills} |");
                s.Dispose();
            }
        var head = new List<string>
        {
            $"# Stage 7 (horn cavalry, siege follow-up) sim test  scale={scale} seeds={seeds} modes={modes} archerPriority={BattleSim.ArcherPriority}",
            $"defender wins: no input {wins[0]}/{seeds}, bot without horn {wins[1]}/{seeds}, bot with horn {wins[2]}/{seeds}" + (modes.Contains("3") ? $", bot + horn into the spears {wins[3]}/{seeds}" : "") + (modes.Contains("4") ? $", horn only {wins[4]}/{seeds}" : "") + (modes.Contains("5") ? $", horn only into the spears {wins[5]}/{seeds}" : ""),
            "",
            "| seed | defenders | result | t (s) | attackers alive | defenders alive | breaches (first) | gate | attackers in via wall/gap/gate/other | catapults stopped | horn calls | ladders toppled | ladders rebuilt | att deaths arrow/melee | def deaths arrow/melee | stone/gatehouse kills |",
            "|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|"
        };
        head.AddRange(table); head.Add(""); head.Add("## timelines (every 60 s)"); head.AddRange(lines);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
        File.WriteAllLines(outPath, head);
        foreach (var l in head) if (l.StartsWith("|") || l.StartsWith("def") || l.StartsWith("#")) Debug.Log("[War] " + l);
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    // Stage 8: three-battle campaigns, the castle carried from battle to battle. "no upgrades" spends nothing (only the
    // free partial mending happens); "bot upgrades" spends everything by Campaign.BotSpend. The defenders are the bot
    // (with the horn) in every battle; the attackers grow 20 % a battle.
    public static void CampaignTest()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int seeds = int.Parse(Arg("-warSeeds", "5"), inv);
        string outPath = Arg("-warOut", "campaign_test.txt");
        string[] pol = { "no upgrades", "bot upgrades" };
        var table = new List<string>(); var lines = new List<string>();
        int[] won = new int[2]; int[,] held = new int[2, 4]; int[,] fought = new int[2, 4];
        string sample = null;
        for (int p = 0; p < 2; p++)
            for (uint seed = 1; seed <= seeds; seed++)
            {
                var cs = new CampaignState(); var row = new List<string>();
                lines.Add($"## seed={seed} {pol[p]}");
                while (!cs.Over)
                {
                    int b = cs.battle;
                    var s = new BattleSim { autoDefend = true };
                    s.Build(Campaign.AttackScale(b), seed * 10u + (uint)b, cs);
                    int gar = 0; for (int q = 0; q < s.S; q++) if (s.GarrisonIndex(q) >= 0) gar += s.sq[q].alive;
                    int start1 = s.alive[1], start0 = s.start[0];
                    while (s.time < 900f && s.outcome == 0) s.Step(.05f);
                    string res = s.outcome == 1 ? "held" : s.outcome == 2 ? "**FELL**" : "timeout";
                    string gate = s.gateOpen ? "gate broken" : $"gate {s.gateHp / s.gateMax * 100:0}%";
                    row.Add($"{res} {s.time:0}s, def {s.alive[1]}/{start1}, {s.breaches} br, {gate}");
                    lines.Add($"battle {b}: attackers {start0}, garrison at start {gar} (+tower archers, horn), {res} at {s.time:0}s, attackers left {s.alive[0]}, defenders left {s.alive[1]}, breaches {s.breaches}, {gate}, horn lost {s.HornLost}/{BattleSim.HornPool}");
                    fought[p, b]++; if (s.outcome == 1) held[p, b]++;
                    Campaign.AfterBattle(cs, s); s.Dispose();
                    lines.Add($"  after: gold {cs.gold} wood {cs.wood} stone {cs.stone}, garrison {Campaign.GarrisonMen(cs)}/{Campaign.GarrisonSize(cs)}, section rows [{string.Join(",", cs.secRows)}], gate {Campaign.GateNow(cs):0}/{Campaign.GateMax(cs):0}");
                    if (!cs.Over && p == 1)
                    {
                        var did = Campaign.BotSpend(cs);
                        lines.Add($"  spent: {string.Join(", ", did)} -> gold {cs.gold} wood {cs.wood} stone {cs.stone}, garrison {Campaign.GarrisonMen(cs)}/{Campaign.GarrisonSize(cs)}, towers {cs.tower.Count(t => t)}, gate lvl {cs.gateLvl}, section lvl [{string.Join(",", cs.secLvl)}], armour sp/sw/ar {cs.classLvl[0]}/{cs.classLvl[1]}/{cs.classLvl[2]}");
                    }
                }
                bool all = cs.results.Count == Campaign.Battles && cs.results.TrueForAll(r => r == 1);
                if (all) won[p]++;
                table.Add($"| {seed} | {pol[p]} | {row[0]} | {(row.Count > 1 ? row[1] : "-")} | {(row.Count > 2 ? row[2] : "-")} | {(all ? "**won**" : cs.results[cs.results.Count - 1] == 2 ? $"lost in battle {cs.results.Count}" : "unfinished")} |");
                if (p == 1 && seed == 1) sample = JsonUtility.ToJson(cs, true);
            }
        var head = new List<string>
        {
            $"# Stage 8 campaign test  seeds={seeds}  battles={Campaign.Battles}  attacker scale per battle 1.0/1.2/1.4",
            $"campaigns won (all 3 battles held): no upgrades {won[0]}/{seeds}, bot upgrades {won[1]}/{seeds}",
            $"battles held by battle number (held/fought): no upgrades {held[0,1]}/{fought[0,1]}, {held[0,2]}/{fought[0,2]}, {held[0,3]}/{fought[0,3]}; bot upgrades {held[1,1]}/{fought[1,1]}, {held[1,2]}/{fought[1,2]}, {held[1,3]}/{fought[1,3]}",
            "",
            "| seed | policy | battle 1 | battle 2 | battle 3 | campaign |",
            "|---|---|---|---|---|---|"
        };
        head.AddRange(table); head.Add(""); head.Add("## per battle"); head.AddRange(lines);
        File.WriteAllLines(outPath, head);
        if (sample != null) File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outPath)), "campaign_save_sample.json"), sample);
        foreach (var l in head) if (l.StartsWith("|") || l.StartsWith("#") || l.StartsWith("camp") || l.StartsWith("batt")) Debug.Log("[War] " + l);
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    static string Line(BattleSim s)
    {
        int lad = 0; for (int k = 0; k < s.lad.Length; k++) if (s.lad[k].y > 0) lad++;
        int rout0 = 0, rout1 = 0, onWall0 = 0;
        for (int q = 0; q < s.S; q++) if (s.sq[q].alive > 0 && s.sq[q].order == (byte)Ord.Rout) { if (s.sq[q].team == 0) rout0++; else rout1++; }
        for (int i = 0; i < s.N; i++) if (s.u[i].team == 0 && s.u[i].state != 2 && s.u[i].onWall != 0) onWall0++;
        var dc = new int[6]; var dz = new int[3];
        for (int i = 0; i < s.N; i++) { var a = s.u[i]; if (a.team != 1 || a.state == 2) continue; dc[a.cls]++; dz[a.onWall != 0 ? 2 : a.pos.z > W.WallZ ? 1 : 0]++; }
        return $"def[sp {dc[0]} sw {dc[1]} ar {dc[2]} cv {dc[3]} | out {dz[0]} in {dz[1]} wall {dz[2]}] t={s.time:0} att={s.alive[0]} def={s.alive[1]} ladders={lad} attOnWall={onWall0} inKeep={s.inKeep} inside={s.breachN} routing att={rout0} def={rout1} deaths(arrow/melee) att={s.kills[0]}/{s.kills[2]} def={s.kills[1]}/{s.kills[3]} toppled={s.pushes} falls={s.falls} breaches={s.breaches} gate={s.gateHp:0}{(s.gateOpen ? "(open)" : "")} stones={s.stonesOnWall}/{s.stonesFired} burnt={s.enginesBurnt} spare={s.spareLadders} built={s.laddersBuilt}";
    }

    // Opens the battle scene and enters play mode (non-batch editor launch with -warDemo fps|record).
    public static void Play()
    {
        EditorSceneManager.OpenScene(Arg("-warScene", "") == "lord" ? LordScene : Scene);
        EditorApplication.isPlaying = true;
    }

    // Gate 1 scene: the same castle and sim, the BattleView in lord mode. Build order: LordBanner first.
    [MenuItem("War/Setup Lord Banner Scene")]
    public static void SetupLordScene()
    {
        Directory.CreateDirectory("Assets/Scenes");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(.62f, .7f, .78f);
        cam.nearClipPlane = .3f; cam.farClipPlane = 1500f; cam.fieldOfView = 55f;
        var go = new GameObject("LordBanner");
        var v = go.AddComponent<BattleView>();
        v.lordMode = true;
        v.instShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/WarInstanced.shader");
        v.flatShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/WarFlat.shader");
        v.modelShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/WarModel.shader");
        v.art = WarModelImport.Meshes();   // gate 1c: the Blender models
        EditorSceneManager.SaveScene(scene, LordScene);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(LordScene, true), new EditorBuildSettingsScene(Scene, true) };
        AssetDatabase.SaveAssets();
        Debug.Log("[War] lord scene ready");
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    // Gate 1 bot check: no input must lose, a lord who stays at one threat must lose 80 %+, one who rides to the
    // worst threat must win 80 %+. 10 seeds, 5-minute battles.
    public static void LordTest()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int seeds = int.Parse(Arg("-warSeeds", "10"), inv);
        string outPath = Arg("-warOut", "lord_test.txt");
        string modes = Arg("-warModes", "012");
        string[] names = { "no input", "stays at the gate", "rides to the worst threat" };
        var table = new List<string>(); int[] wins = new int[3], runs = new int[3], repel = new int[3];
        float[] sumBreak = new float[3]; int[] nBreak = new int[3]; float sumHot = 0; int nHot = 0;
        foreach (char mc in modes)
        {
            int mi = mc - '0';
            for (uint seed = 1; seed <= seeds; seed++)
            {
                var s = new BattleSim { lordMode = true, botHorn = false };
                s.Build(1f, seed);
                while (s.outcome == 0 && s.time < 330f) { s.LordBot(mi); s.Step(.05f); }
                runs[mi]++; if (s.outcome == 1) wins[mi]++; if (s.repelledAll) repel[mi]++;
                string res = s.repelledAll ? "VICTORY (waves broken)" : s.outcome == 1 ? "HELD (dawn)" : s.LordDown ? "**LORD FELL**" : s.outcome == 2 ? "**KEEP FELL**" : "unfinished";
                string WB() { var w = new List<string>(); for (int k = 0; k < BattleSim.Waves; k++) w.Add(s.waveDoneT[k] < 0 ? "-" : $"{s.waveDoneT[k]:0}"); return string.Join("/", w); }
                string B(int k) => s.breakT[k] < 0 ? "-" : $"{s.breakT[k]:0}s";
                if (mi == 0) for (int k = 0; k < 2; k++) if (s.breakT[k] >= 0) { sumBreak[k] += s.breakT[k]; nBreak[k]++; }
                sumHot += s.hot2T; nHot++;
                table.Add($"| {seed} | {names[mi]} | {res} | {s.time:0} | {s.LordHpFrac * 100:0}% | {B(0)} | {B(1)} | {B(2)}{(s.tunnelDone ? " (collapsed)" : "")} | {s.hot2T:0}s | {WB()} | {s.enemyLeft} | {s.lordSlashes} | {s.lordImpacts}/{s.lordKnocks}/{s.lordKills} | {s.champKills} ({(s.champByLord[0] ? 1 : 0) + (s.champByLord[1] ? 1 : 0) + (s.champByLord[2] ? 1 : 0)}) | {s.rallies}/{s.flags} | {(s.hornCalls > 0 ? $"{s.hornT[0]:0}s" : "-")} | {s.alive[0]}/{s.start[0]} | {s.alive[1]}/{s.start[1]} | {s.maxInKeep} | {s.GateHpFrac * 100:0}% |");
                s.Dispose();
            }
        }
        var head = new List<string>
        {
            $"# Gate 2 (lord banner) bot check  seeds={seeds}  battle={BattleSim.LordTime:0}s",
            $"defender wins: no input {wins[0]}/{runs[0]}, stays at the gate {wins[1]}/{runs[1]}, rides to the worst threat {wins[2]}/{runs[2]}",
            $"of those, all three waves broken before dawn: no input {repel[0]}, stays at the gate {repel[1]}, rides to the worst threat {repel[2]}",
            $"unattended (no input): gate broke at avg {(nBreak[0] > 0 ? sumBreak[0] / nBreak[0] : -1):0}s (ram starts at 4 s), east broke at avg {(nBreak[1] > 0 ? sumBreak[1] / nBreak[1] : -1):0}s (ladders start ~10 s); tunnel opens at {BattleSim.TunnelStart + BattleSim.TunnelDig:0}s by design",
            $"two or more threats past half way after 2:00: avg {(nHot > 0 ? sumHot / nHot : 0):0} s per battle",
            "",
            "| seed | lord | result | t (s) | lord hp | gate broke | east broke | tunnel open | 2+ hot after 2:00 | waves broken at (s) | enemies left | sword cuts | charges hit/knocked/killed | champions down (by lord) | war cries/banners | horn | attackers | defenders | max in keep | gate hp |",
            "|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|"
        };
        head.AddRange(table);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
        File.WriteAllLines(outPath, head);
        foreach (var l in head) Debug.Log("[War] " + l);
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    // Gate 2 campaign check: the roaming lord through five nights, once building nothing (recruits and repairs only)
    // and once building up the castle. Building should be what carries the late nights.
    public static void LordCampaignTest()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int seeds = int.Parse(Arg("-warSeeds", "6"), inv);
        string outPath = Arg("-warOut", "lord_campaign_test.txt");
        var rows = new List<string>(); int[] full = new int[3]; float[] nightsSum = new float[3], fallenSum = new float[3], killSum = new float[3];
        string[] pol = { "builds nothing", "builds, first troops only", "builds, new troops" };
        string pols = Arg("-warPolicies", "012");
        foreach (char pc in pols)
            for (uint seed = 1; seed <= seeds; seed++)
            {
                int b = pc - '0';
                var c = LordCampaign.New(); var res = new List<string>(); var built = new List<string>(); int fallen = 0, killed = 0, oil = 0, bolts = 0, mended = 0;
                while (!c.Over)
                {
                    int night = c.battle;
                    var s = new BattleSim { lordMode = true, botHorn = false };
                    s.Build(1f, seed * 10u + (uint)night, c);
                    while (s.outcome == 0 && s.time < 330f) { s.LordBot(2); s.Step(.05f); }
                    res.Add(s.outcome == 1 ? (s.repelledAll ? "W" : "D") : s.LordDown ? "Ll" : s.time >= 329f ? "Lt" : "Lk");
                    LordCampaign.AfterNight(c, s); fallen += c.lastFallen; killed += c.lastKills; oil += s.oilKills; bolts += s.boltKills; mended += (int)s.wallMended; s.Dispose();
                    if (!c.Over) foreach (var d in LordCampaign.BotDay(c, b)) if (d.StartsWith("build") || d.StartsWith("form") || d.StartsWith("retrain")) built.Add($"n{night}:{d}");
                }
                int survived = 0; foreach (var r in res) if (r[0] != 'L') survived++;
                nightsSum[b] += survived; fallenSum[b] += fallen; killSum[b] += killed; if (survived == LordCampaign.Nights) full[b]++;
                var mix = new List<string>(); foreach (var g in c.squads) mix.Add(((Tp)g.typ).ToString() + (g.guard ? "*" : ""));
                rows.Add($"| {pol[b]} | {seed} | {string.Join(" ", res)} | {survived}/{LordCampaign.Nights} | {killed} | {fallen} | {oil}/{bolts}/{mended} | {c.gold} | {new[] { "palisade", "stone", "stone + outer" }[c.wallStage]} | {string.Join(" ", mix)} | {string.Join(", ", built)} |");
            }
        var head = new List<string>
        {
            $"# Gate 2 campaign check: roaming lord bot, {LordCampaign.Nights} nights, seeds={seeds}",
            $"survived all five nights: {pol[0]} {full[0]}/{seeds} (avg {nightsSum[0] / seeds:0.0} nights), {pol[1]} {full[1]}/{seeds} (avg {nightsSum[1] / seeds:0.0} nights, {killSum[1] / seeds:0} killed, {fallenSum[1] / seeds:0} fallen), {pol[2]} {full[2]}/{seeds} (avg {nightsSum[2] / seeds:0.0} nights, {killSum[2] / seeds:0} killed, {fallenSum[2] / seeds:0} fallen)",
            "nights: W all three waves broken, D held to dawn, L fell (the campaign ends). oil/bolts/mended: men killed by boiling oil, by ballista bolts, wall HP mended by engineers (whole campaign). squads: last garrison, * = the lord's knights",
            "",
            "| policy | seed | nights | survived | enemies killed | our fallen | oil/bolts/mended | gold left | walls | squads | built, formed, retrained |",
            "|---|---|---|---|---|---|---|---|---|---|---|"
        };
        head.AddRange(rows);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
        File.WriteAllLines(outPath, head);
        foreach (var l in head) Debug.Log("[War] " + l);
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }
    // Gate 5b: how the lord answers the stick, measured on the sim at 60 steps a second, on open ground outside the walls.
    public static string FeelReport()
    {
        string[] nm = { "quick (default)", "smooth", "old horse (gate 5)" };
        var o = new List<string> { "| feel | turn 90 deg (s) | turn 180 deg (s) | 0 -> squads' pace 4.6 m/s (s) | 0 -> gallop 9 m/s (s) | stop from gallop (s) | stop from 4.6 m/s (s) |", "|---|---|---|---|---|---|---|" };
        for (int f = 0; f < 3; f++)
        {
            float Turn(float deg)
            {
                var s = new BattleSim { lordMode = true, botHorn = false }; s.Build(1f, 1); s.lordFeel = f;
                Place(s); s.lordYaw = 0; float want = math.radians(deg); s.lordIn = new float2(math.sin(want), math.cos(want)) * .3f;   // a light push: turn on the spot
                float t = 0; while (t < 5f && math.abs(Wrap(s.lordYaw - want)) > math.radians(5f)) { s.Step(1f / 60f); t += 1f / 60f; }
                s.Dispose(); return t;
            }
            float Speed(float top, out float stop)
            {
                var s = new BattleSim { lordMode = true, botHorn = false }; s.Build(1f, 1); s.lordFeel = f; s.lordSprint = true;   // the gallop held: no squads' pace in the way
                Place(s); s.lordYaw = math.PI; s.lordIn = new float2(0, -1);   // away from the wall, onto the open field
                float t = 0; while (t < 5f && s.lordSpeed < top * .95f) { s.Step(1f / 60f); t += 1f / 60f; }
                s.lordIn = 0; stop = 0; while (stop < 5f && s.lordSpeed > .2f) { s.Step(1f / 60f); stop += 1f / 60f; }
                s.Dispose(); return t;
            }
            float a1 = Speed(4.6f, out float st1), a2 = Speed(BattleSim.LordMax, out float st2);
            o.Add($"| {nm[f]} | {Turn(90):0.00} | {Turn(180):0.00} | {a1:0.00} | {a2:0.00} | {st2:0.00} | {st1:0.00} |");
        }
        return string.Join("\n", o);
    }
    static float Wrap(float a) { a %= 2 * math.PI; if (a > math.PI) a -= 2 * math.PI; if (a < -math.PI) a += 2 * math.PI; return a; }
    static void Place(BattleSim s) { var a = s.u[s.lordU]; a.pos = new float3(0, W.Height(0, 120), 120); s.u[s.lordU] = a; s.lordSpeed = 0; }
    public static void FeelTest() { var r = FeelReport(); Debug.Log("[Feel]\n" + r); System.IO.File.WriteAllText(Arg("-warOut", "feel.txt"), r + "\n"); if (Application.isBatchMode) EditorApplication.Exit(0); }

    // Gate 3: the realm, ten waves with the preparations between them, played by bots.
    // 0 no input. 1 builds, the lord never moves. 2 good: builds, new troops, the lord rides out to raiders and to the worst threat.
    // 3 the same as 2 with first troops only. 4 the same as 2 but the raiders are let be.
    public static void RealmTest()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int seeds = int.Parse(Arg("-warSeeds", "10"), inv);
        string outPath = Arg("-warOut", "realm_test.txt"), pols = Arg("-warPolicies", "01234");
        string[] pol = { "no input", "builds, lord idle", "good bot", "good bot, first troops only", "good bot, raiders let be" };
        var rows = new List<string>(); var sum = new List<string>();
        foreach (char pc in pols)
        {
            int b = pc - '0'; int full = 0; float wavesSum = 0, prodSum = 0, stolenSum = 0, burntSum = 0, plunderSum = 0, endRes = 0, mendSum = 0;
            float idleS = 0, nearS = 0, fDmg = 0, fFree = 0; int wavesRun = 0;
            for (uint seed = 1; seed <= seeds; seed++)
            {
                var c = Realm.New(); var res = new List<string>(); int produced = 0; float plunderSec = 0; int mendWood = 0;
                while (!c.Over)
                {
                    int w = c.battle;
                    // the preparation, in real time
                    int w0 = c.wood; if (b > 0) Realm.BotSpend(c, b); 
                    var p = new BattleSim { lordMode = true, botHorn = false, realmPrep = true };
                    p.Build(1f, seed * 100u + (uint)w, c);
                    float T = Realm.PrepTime(w); c.lastProduced = 0; c.lastStolen = 0;
                    bool spentMid = false;
                    while (p.time < T && p.outcome == 0)
                    {
                        p.PrepBot(b); p.Step(.05f);
                        Realm.Produce(c, .05f, p.plundered); Realm.Plunder(c, .05f, p.plundered);
                        for (int k = 0; k < Realm.Plots; k++) if (p.plundered[k]) plunderSec += .05f;
                        if (!spentMid && p.time > T * .5f) { spentMid = true; }
                    }
                    produced += c.lastProduced;
                    Realm.AfterPrep(c, p); p.Dispose();
                    int wm = c.wood; if (b > 0) Realm.BotSpend(c, b);   // what the preparation brought in, spent before the wave
                    // the wave, from the lord
                    var s = new BattleSim { lordMode = true, botHorn = false };
                    s.Build(1f, seed * 10u + (uint)w, c);
                    int lm = b == 0 || b == 1 ? 0 : 2;
                    if (lm == 2)   // gate 5: the good bots lead the foot and horse of their buildings (the bows keep the wall)
                        for (int q = 0; q < s.S; q++) { int gi = s.GarrisonIndex(q); if (gi >= 0 && c.squads[gi].bld > 0 && s.sq[q].wall == 0 && !c.squads[gi].yard) s.LordOrder(q, 0); }
                    while (s.outcome == 0 && s.time < 330f) { s.LordBot(lm); s.Step(.05f); }
                    idleS += s.idleNearT; nearS += s.nearT; fDmg += s.follDmg; fFree += s.follDmgFree; wavesRun++;
                    if (Arg("-warIdle", "") != "") { var who = new List<string>(); for (int q = 0; q < s.S; q++) if (s.idleWho[q] >= 5f) { var x = s.sq[q]; int gi = s.GarrisonIndex(q); who.Add($"{(Tp)x.typ}{(gi >= 0 && c.squads[gi].bld > 0 ? "#" : "")}{(s.Following(q) ? "F" : "")} {s.idleWho[q]:0}s int{s.intent[q]} ord{x.order} at {x.centroid.x:0},{x.centroid.y:0}"); } Debug.Log($"[Idle] pol{b} seed{seed} wave{w}: " + string.Join(" | ", who)); }
                    res.Add((s.outcome == 1 ? (s.repelledAll ? "W" : "D") : s.LordDown ? "Ll" : "Lk") + (w == 10 ? (s.dragonDown ? "+" : "-") : ""));
                    Realm.AfterWave(c, s); s.Dispose();
                }
                int held = 0; foreach (var r in res) if (r[0] != 'L') held++;
                wavesSum += held; if (held == Realm.Waves) full++;
                prodSum += produced; stolenSum += c.stolen; burntSum += c.burnt; plunderSum += plunderSec; endRes += c.gold + c.food + c.wood + c.stone;
                var mix = new List<string>(); foreach (var g in c.squads) mix.Add(((Tp)g.typ).ToString() + (g.guard ? "*" : g.yard ? "^" : ""));
                rows.Add($"| {pol[b]} | {seed} | {string.Join(" ", res)} | {held}/{Realm.Waves} | {produced} | {c.stolen} | {plunderSec:0} | {c.burnt} | {c.raidsBeaten}/{c.raidsTotal} | {c.gold}/{c.food}/{c.wood}/{c.stone} | {new[] { "palisade", "stone", "stone + outer" }[c.wallStage]} hero{c.heroLvl} blds{string.Join("", System.Linq.Enumerable.Select(c.blds, x => "BRS"[x.kind].ToString() + x.lvl))} works{System.Linq.Enumerable.Count(System.Linq.Enumerable.Range(0, Realm.Plots), k => c.prod[k] > 0)} far{System.Linq.Enumerable.Count(System.Linq.Enumerable.Range(0, Realm.Plots), k => Realm.Ring(k) == 2 && c.prod[k] > 0)} watch{System.Linq.Enumerable.Count(System.Linq.Enumerable.Range(0, Realm.Plots), k => c.watch[k])} | {string.Join(" ", mix)} |");
            }
            sum.Add($"| {pol[b]} | {full}/{seeds} | {wavesSum / seeds:0.0} | {prodSum / seeds:0} | {stolenSum / seeds:0} | {plunderSum / seeds:0} | {burntSum / seeds:0.0} | {idleS / System.Math.Max(1, wavesRun):0.0} / {nearS / System.Math.Max(1, wavesRun):0} | {(fDmg > 0 ? $"{100f * fFree / fDmg:0}% of {fDmg / System.Math.Max(1, wavesRun):0}" : "-")} |");
        }
        var head = new List<string>
        {
            $"# Gate 5 realm check: 10 waves, seeds={seeds}. Each wave: a real-time preparation (raiders at the works) then the wave from the lord.",
            "Gate 5: the castle grows by itself; the bots build barracks / archery ranges / stables on grid cells; the good bots lead the foot and horse of them (follow = formation).",
            "idle: squad-seconds a wave that a ground squad stood without fighting while a foe was within 20 m / squad-seconds with a foe within 20 m. free blows: share of the following squads' damage dealt without a charge order (of the damage per wave).",
            "waves: W all three parts broken, D held to the end, L fell (the chapter ends: Ll the lord fell, Lk the keep was taken). On wave 10: + the dragon was brought down, - it was not.",
            "",
            "| policy | won the chapter (10/10) | waves held (avg) | produced (avg) | stolen by raiders (avg) | seconds a work was plundered (avg) | works burnt out (avg) | idle near a foe (squad-s per wave) | free blows of the following squads |",
            "|---|---|---|---|---|---|---|---|---|",
        };
        head.AddRange(sum);
        head.Add("");
        head.Add("| policy | seed | waves | held | produced | stolen | plundered s | burnt | bands beaten | gold/food/wood/stone left | castle | squads (* knights, ^ in the yard) |");
        head.Add("|---|---|---|---|---|---|---|---|---|---|---|---|");
        head.AddRange(rows);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
        File.WriteAllLines(outPath, head);
        foreach (var l in head) Debug.Log("[War] " + l);
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    // Gate 3 counter table: one wave fought again and again with the counter to one enemy present or not.
    public static void FantasyCounterTest()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int seeds = int.Parse(Arg("-warSeeds", "5"), inv);
        string outPath = Arg("-warOut", "fantasy_counter_test.txt");
        CampaignState Base(int wave)
        {
            var c = Realm.New(); c.battle = wave; c.wallStage = 1; c.barracks = 1; c.smithy = 1; c.tower[0] = c.tower[1] = true;
            c.squads = new[]
            {
                Q(Tp.Archer, 45), Q(Tp.Archer, 45), Q(Tp.Archer, 45), Q(Tp.Militia, 45), Q(Tp.Militia, 45), Q(Tp.Militia, 45), Q(Tp.Militia, 45), Q(Tp.Archer, 45), Q(Tp.Militia, 45),
                new CampaignSquad { cls = (byte)Cls.Cavalry, typ = (byte)Cls.Cavalry, size = 30, men = 30, guard = true },
            };
            Campaign.Derive(c); return c;
        }
        var rows = new List<string>();
        void Run(string enemy, string counter, int wave, System.Action<CampaignState> with, int lordMode, System.Func<BattleSim, string> measure, bool counterOn)
        {
            int held = 0; var vals = new List<string>(); float fallen = 0;
            for (uint seed = 1; seed <= seeds; seed++)
            {
                var c = Base(wave); if (counterOn) with(c); Campaign.Derive(c);
                int men0 = 0; foreach (var g in c.squads) men0 += g.men;
                var s = new BattleSim { lordMode = true, botHorn = false };
                s.Build(1f, seed * 7u + 3u, c);
                while (s.outcome == 0 && s.time < 330f) { s.LordBot(lordMode); s.Step(.05f); }
                if (s.outcome == 1) held++;
                vals.Add(measure(s));
                int alive = 0; for (int q = 0; q < s.S; q++) if (s.GarrisonIndex(q) >= 0) alive += s.sq[q].alive;
                fallen += men0 - alive; s.Dispose();
            }
            rows.Add($"| {enemy} | {(counterOn ? counter : "without")} | {held}/{seeds} | {fallen / seeds:0} | {string.Join(" · ", vals)} |");
        }
        int ix(Tp t) => (int)t - (int)Tp.Orc;
        // orcs at the gate: militia vs pikemen at the gate posts (braced spear wall)
        System.Action<CampaignState> pikes = c => { c.squads[3].typ = (byte)Tp.Pike; c.squads[4].typ = (byte)Tp.Pike; c.squads[3].cls = c.squads[4].cls = 0; c.wallStage = 2; };
        System.Func<BattleSim, string> orcM = s => $"orcs killed {s.fantasyDead[ix(Tp.Orc)]}";
        Run("orc horde (wave 2)", "pikemen at the gate", 2, pikes, 2, orcM, false); Run("orc horde (wave 2)", "pikemen at the gate", 2, pikes, 2, orcM, true);
        // trolls: no ballista vs two
        System.Action<CampaignState> ball = c => { c.wallStage = 2; c.squads[7].typ = (byte)Tp.Ballista; c.squads[8].typ = (byte)Tp.Ballista; c.squads[8].cls = 2; };
        System.Func<BattleSim, string> trM = s => $"trolls down {s.fantasyDead[ix(Tp.Troll)]}, troll dmg to gate/wall {s.trollGateDmg + s.trollWallDmg:0}, bolts into trolls {s.trollStuns} ({s.boltTrollDmg:0} HP)";
        Run("trolls (wave 8)", "two ballistae", 8, ball, 2, trM, false); Run("trolls (wave 8)", "two ballistae", 8, ball, 2, trM, true);
        // the dead: no oil vs oil
        System.Func<BattleSim, int, string> gMen = (s, g) => { for (int q = 0; q < s.S; q++) if (s.GarrisonIndex(q) == g) return $"{s.sq[q].alive}/{s.sq[q].size}"; return "-"; };
        System.Action<CampaignState> oil = c => { c.wallStage = 2; c.squads[7].typ = (byte)Tp.Oil; c.squads[8].typ = (byte)Tp.Oil; c.squads[8].cls = 2; };
        System.Func<BattleSim, string> skM = s => $"rose again {s.risen}, burnt for good {s.burnt} (oil pours {s.oilPours}, on the dead {s.oilOnDead}, lay field/foot/walk/inside {s.skelLay[0]}/{s.skelLay[1]}/{s.skelLay[2]}/{s.skelLay[3]}, sq7/sq8 standing {gMen(s, 7)}/{gMen(s, 8)})";
        Run("the dead (wave 6)", "boiling oil", 6, oil, 2, skM, false); Run("the dead (wave 6)", "boiling oil", 6, oil, 2, skM, true);
        // harpies: no bowmen in the yard vs one squad there
        System.Action<CampaignState> yard = c => { c.squads[7].yard = true; };
        System.Func<BattleSim, string> hpM = s => $"harpies killed {s.fantasyDead[ix(Tp.Harpy)]}, last fell at {(s.harpyClearT < 0 ? "never" : s.harpyClearT.ToString("0") + "s")}{(s.yardUp > 0 ? ", yard bowmen back on the wall" : "")}, sq7 standing {gMen(s, 7)}";
        Run("harpies (wave 9)", "bowmen in the yard", 9, yard, 2, hpM, false); Run("harpies (wave 9)", "bowmen in the yard", 9, yard, 2, hpM, true);
        // goblin bombers: the lord stays in vs rides out (lord idle vs roaming)
        System.Func<BattleSim, string> gbM = s => $"bombs at the wall {s.bombs}, wall HP blown {s.bombDmg:0}";
        Run("goblin bombers (wave 8)", "the lord rides them down", 8, c => { }, 0, gbM, false); Run("goblin bombers (wave 8)", "the lord rides them down", 8, c => { }, 2, gbM, true);
        // the dragon: plain bows vs crossbows and ballistae
        System.Action<CampaignState> drag = c => { c.wallStage = 2; c.squads[0].typ = c.squads[1].typ = c.squads[2].typ = (byte)Tp.Crossbow; c.squads[7].typ = c.squads[8].typ = (byte)Tp.Ballista; c.squads[8].cls = 2; };
        System.Func<BattleSim, string> drM = s => $"dragon HP {s.DragonHpFrac * 100:0}% {(s.dragonDown ? "DOWN" : "")} breaths {s.breaths}";
        Run("the dragon (wave 10)", "crossbows + ballistae", 10, drag, 2, drM, false); Run("the dragon (wave 10)", "crossbows + ballistae", 10, drag, 2, drM, true);
        var head = new List<string> { $"# Gate 3 counter table: seeds={seeds}, one wave each, the good lord bot unless noted", "", "| enemy | counter | held | our fallen (avg) | per seed |", "|---|---|---|---|---|" };
        head.AddRange(rows);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
        File.WriteAllLines(outPath, head);
        foreach (var l in head) Debug.Log("[War] " + l);
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }
    static CampaignSquad Q(Tp t, int n) => new CampaignSquad { cls = W.Base((byte)t), typ = (byte)t, size = n, men = n };

    // Gate 2b counter check: one night (default the 4th: men in plate at the gate, their horse waiting for it to break)
    // fought again and again with one thing changed. Does the counter do what its card says?
    public static void CounterTest()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int seeds = int.Parse(Arg("-warSeeds", "5"), inv), night = int.Parse(Arg("-warNight", "4"), inv);
        string outPath = Arg("-warOut", "counter_test.txt");
        CampaignSquad Sq(Tp t, int n) => new CampaignSquad { cls = W.Base((byte)t), typ = (byte)t, size = n, men = n };
        var variants = new List<(string name, System.Action<CampaignState> mod)>
        {
            ("gate wall: archers (base)", c => { }),
            ("gate wall: crossbows", c => { c.squads[0] = Sq(Tp.Crossbow, 40); }),
            ("gate wall: longbows", c => { c.squads[0] = Sq(Tp.Longbow, 40); }),
            ("gate ground: spearmen", c => { c.squads[3] = Sq(Tp.Spear, 40); }),
            ("gate ground: pikemen", c => { c.squads[3] = Sq(Tp.Pike, 40); }),
            ("gate ground: swords", c => { c.squads[3] = Sq(Tp.Sword, 40); }),
            ("+ boiling oil (east ladders)", c => { Add(c, Sq(Tp.Oil, 30)); }),
            ("+ ballista", c => { Add(c, Sq(Tp.Ballista, 30)); }),
            ("+ engineers", c => { Add(c, Sq(Tp.Engineer, 30)); }),
        };
        var rows = new List<string>();
        foreach (var (name, mod) in variants)
        {
            float won = 0, heavyK = 0, horseK = 0, gateLost = 0, oilK = 0, ladT = 0, boltK = 0, towerT = 0, towerN = 0, gateHp = 0, mended = 0, killed = 0, fallen = 0;
            for (uint seed = 1; seed <= seeds; seed++)
            {
                var c = LordCampaign.New(); c.battle = night; c.wallStage = 1; Campaign.Derive(c); mod(c);
                var s = new BattleSim { lordMode = true, botHorn = false };
                s.Build(1f, seed * 10u + (uint)night, c);
                int gateSq = -1; for (int q = 0; q < s.S; q++) if (s.GarrisonIndex(q) == 3) gateSq = q;
                int gate0 = gateSq >= 0 ? s.sq[gateSq].alive : 0; float tUp = -1;
                while (s.outcome == 0 && s.time < 330f) { s.LordBot(2); s.Step(.05f); if (tUp < 0 && s.towerUp) tUp = s.time; }
                if (s.outcome == 1) won++;
                for (int i = 0; i < s.N; i++) { var u = s.u[i]; if (u.team != 0 || u.state != 2 || u.hp > 0) continue; if (u.typ == (byte)Tp.Heavy) heavyK++; if (u.cls == (byte)Cls.Cavalry) horseK++; }
                if (gateSq >= 0) gateLost += gate0 - s.sq[gateSq].alive;
                oilK += s.oilKills; ladT += s.ladBurnt; boltK += s.boltKills; mended += s.wallMended; gateHp += s.GateHpFrac;
                if (tUp >= 0) { towerT += tUp; towerN++; }
                killed += s.start[0] - s.alive[0]; fallen += s.start[1] - s.alive[1];
                s.Dispose();
            }
            float n = seeds;
            rows.Add($"| {name} | {won}/{seeds} | {killed / n:0} | {fallen / n:0} | {heavyK / n:0.0} | {horseK / n:0.0} | {gateLost / n:0.0} | {gateHp / n * 100:0}% | {oilK / n:0.0} / {ladT / n:0.0} | {boltK / n:0.0} | {(towerN > 0 ? $"{towerT / towerN:0}s ({towerN}/{seeds})" : "never")} | {mended / n:0} |");
        }
        var head = new List<string>
        {
            $"# Gate 2b counter check: night {night}, stone wall, roaming lord bot, seeds={seeds} (averages per night)",
            "Each row changes one thing from the first. gate ground = the squad posted inside the gate (militia in the base).",
            "",
            "| variant | held | enemies killed | our fallen | men in plate killed | their horse killed | gate squad lost | gate HP left | oil kills / ladders toppled | bolt kills | siege tower up at | wall HP mended |",
            "|---|---|---|---|---|---|---|---|---|---|---|---|"
        };
        head.AddRange(rows);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
        File.WriteAllLines(outPath, head);
        foreach (var l in head) Debug.Log("[War] " + l);
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }
    static void Add(CampaignState c, CampaignSquad g) { var l = new List<CampaignSquad>(c.squads); int at = l.FindIndex(x => x.guard); l.Insert(at < 0 ? l.Count : at, g); c.squads = l.ToArray(); }
}
