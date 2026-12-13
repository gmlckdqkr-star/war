// Minimal UnityEngine surface so ChronicleScreen.cs type-checks outside Unity. Compile-only; never shipped.
namespace UnityEngine
{
    public class Object { }
    public class Component : Object { }
    public class Behaviour : Component { }
    public class MonoBehaviour : Behaviour { }
    public struct Vector2 { public float x, y; }
    public struct Vector3 { public float x, y, z; public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; } }
    public struct Rect { public Rect(float x, float y, float w, float h) { } }
    public struct Matrix4x4 { public static Matrix4x4 Scale(Vector3 v) => default; }
    public class GUILayoutOption { }
    public static class Screen { public static int width, height; }
    public static class PlayerPrefs { public static string GetString(string k, string d) => d; public static void SetString(string k, string v) { } public static void Save() { } }
    public static class GUIUtility { public static string systemCopyBuffer; }
    public static class GUI { public static Matrix4x4 matrix; }
    public static class GUILayout
    {
        public static void BeginArea(Rect r) { } public static void EndArea() { }
        public static void BeginHorizontal(params GUILayoutOption[] o) { } public static void EndHorizontal() { }
        public static Vector2 BeginScrollView(Vector2 p, params GUILayoutOption[] o) => p; public static void EndScrollView() { }
        public static bool Toggle(bool v, string t, string style, params GUILayoutOption[] o) => v;
        public static bool Button(string t, params GUILayoutOption[] o) => false;
        public static void Label(string t, params GUILayoutOption[] o) { }
        public static string TextField(string t, int max, params GUILayoutOption[] o) => t;
        public static GUILayoutOption Height(float h) => null; public static GUILayoutOption Width(float w) => null;
    }
}
