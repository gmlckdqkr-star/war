using System.Linq;
using UnityEditor;
using UnityEngine;

// Gate 1c art: the Blender-built FBX in Assets/Models is geometry only (vertex colours + part ids in uv).
public class WarModelImport : AssetPostprocessor
{
    void OnPreprocessModel()
    {
        if (!assetPath.StartsWith("Assets/Models/")) return;
        var mi = (ModelImporter)assetImporter;
        mi.materialImportMode = ModelImporterMaterialImportMode.None;
        mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None;
        mi.importCameras = false; mi.importLights = false; mi.importBlendShapes = false;
        mi.importNormals = ModelImporterNormals.Import; mi.importTangents = ModelImporterTangents.None;
        mi.bakeAxisConversion = true; mi.useFileScale = true; mi.globalScale = 1f;
        mi.isReadable = true;   // scenery is merged into one mesh at load
        mi.meshCompression = ModelImporterMeshCompression.Off;
        mi.weldVertices = true; mi.optimizeMeshVertices = true; mi.optimizeMeshPolygons = true;
    }

    public static Mesh[] Meshes() =>
        AssetDatabase.LoadAllAssetsAtPath("Assets/Models/WarModels.fbx").OfType<Mesh>().OrderBy(m => m.name).ToArray();

    // -executeMethod WarModelImport.Check: bounds, vertex colours and uv of every model (orientation / scale check)
    public static void Check()
    {
        AssetDatabase.ImportAsset("Assets/Models/WarModels.fbx", ImportAssetOptions.ForceUpdate);
        foreach (var m in Meshes())
        {
            var c = m.colors; var uv = m.uv;
            float maxPart = 0; foreach (var u in uv) maxPart = Mathf.Max(maxPart, u.x);
            Debug.Log($"[Art] {m.name} tris={m.triangles.Length / 3} v={m.vertexCount} bounds min={m.bounds.min:F2} max={m.bounds.max:F2} colors={c.Length} c0={(c.Length > 0 ? c[0].ToString("F2") : "-")} uv={uv.Length} maxPart={maxPart}");
        }
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }
}
