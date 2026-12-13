using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

// Batchmode entry points:
//   Unity.exe -batchmode -quit -projectPath <p> -executeMethod CiBuild.BuildAndroid -logFile -
public static class CiBuild
{
    const string ScenePath = "Assets/Scenes/Boot.unity";

    [MenuItem("War/Create Boot Scene")]
    public static void EnsureBootScene()
    {
        if (File.Exists(ScenePath)) return;
        Directory.CreateDirectory("Assets/Scenes");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "PipelineCube";
        cube.transform.rotation = Quaternion.Euler(20f, 35f, 0f);
        var cam = Camera.main;
        if (cam != null) cam.transform.position = new Vector3(0f, 1f, -5f);
        EditorSceneManager.SaveScene(scene, ScenePath);
    }

    [MenuItem("War/Build Android APK")]
    public static void BuildAndroid()
    {
        EnsureBootScene();
        var android = NamedBuildTarget.Android;
        PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.SetApplicationIdentifier(android, "com.gg.warproto");
        EditorUserBuildSettings.buildAppBundle = false;

        var opts = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = "Build/Android/WarProto.apk",
            target = BuildTarget.Android,
            options = BuildOptions.None,
        };
        var report = BuildPipeline.BuildPlayer(opts);
        var s = report.summary;
        Debug.Log($"[CiBuild] result={s.result} size={s.totalSize} errors={s.totalErrors} time={s.totalTime} out={s.outputPath}");
        if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
    }
}
