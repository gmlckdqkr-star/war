using Unity.Mathematics;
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
    const string Scene = "Assets/Scenes/Battle.unity";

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
        var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { Scene }, locationPathName = path, target = target });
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
        int[] wins = new int[2];
        foreach (bool auto in new[] { false, true })
            for (uint seed = 1; seed <= seeds; seed++)
            {
                var s = new BattleSim { autoDefend = auto };
                s.Build(scale, seed);
                var sw = Stopwatch.StartNew(); float next = 60f; int steps = 0;
                string mode = auto ? "bot" : "no input";
                lines.Add($"## seed={seed} defenders={mode} units={s.N} (att {s.start[0]}, def {s.start[1]}) squads={s.S}");
                while (s.time < 900f && s.outcome == 0)
                {
                    s.Step(.05f); steps++;
                    if (s.time >= next) { next += 60f; lines.Add(Line(s)); }
                }
                string res = s.outcome == 1 ? "DEFENDERS WIN" : s.outcome == 2 ? "ATTACKERS WIN" : "TIMEOUT";
                if (s.outcome == 1) wins[auto ? 1 : 0]++;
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
                string gate = s.gateOpen ? $"broken {s.gateOpenT:0}s" : $"{s.gateHp / W.GateHp * 100:0}%";
                table.Add($"| {seed} | {mode} | {res} | {s.time:0} | {s.alive[0]}/{s.start[0]} | {s.alive[1]}/{s.start[1]} | {s.breaches}{(s.firstBreachT >= 0 ? $" ({s.firstBreachT:0}s)" : "")} | {gate} | {s.stonesOnWall}/{s.stonesFired} | {burnt}/3 | {s.pushes} | {s.laddersBuilt} | {s.kills[0]}/{s.kills[2]} | {s.kills[1]}/{s.kills[3]} | {s.stoneKills}/{s.gateKills} |");
                s.Dispose();
            }
        var head = new List<string>
        {
            $"# Stage 6 (siege physics) sim test  scale={scale} seeds={seeds} archerPriority={BattleSim.ArcherPriority}",
            $"defender wins: no input {wins[0]}/{seeds}, bot {wins[1]}/{seeds}",
            "",
            "| seed | defenders | result | t (s) | attackers alive | defenders alive | breaches (first) | gate | stones on wall/fired | catapults stopped | ladders toppled | ladders rebuilt | att deaths arrow/melee | def deaths arrow/melee | stone/gatehouse kills |",
            "|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|"
        };
        head.AddRange(table); head.Add(""); head.Add("## timelines (every 60 s)"); head.AddRange(lines);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
        File.WriteAllLines(outPath, head);
        foreach (var l in head) if (l.StartsWith("|") || l.StartsWith("def") || l.StartsWith("#")) Debug.Log("[War] " + l);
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
        return $"def[sp {dc[0]} sw {dc[1]} ar {dc[2]} cv {dc[3]} | out {dz[0]} in {dz[1]} wall {dz[2]}] t={s.time:0} att={s.alive[0]} def={s.alive[1]} ladders={lad} attOnWall={onWall0} inKeep={s.inKeep} routing att={rout0} def={rout1} deaths(arrow/melee) att={s.kills[0]}/{s.kills[2]} def={s.kills[1]}/{s.kills[3]} toppled={s.pushes} falls={s.falls} breaches={s.breaches} gate={s.gateHp:0}{(s.gateOpen ? "(open)" : "")} stones={s.stonesOnWall}/{s.stonesFired} burnt={s.enginesBurnt} spare={s.spareLadders} built={s.laddersBuilt}";
    }

    // Opens the battle scene and enters play mode (non-batch editor launch with -warDemo fps|record).
    public static void Play()
    {
        EditorSceneManager.OpenScene(Scene);
        EditorApplication.isPlaying = true;
    }
}
