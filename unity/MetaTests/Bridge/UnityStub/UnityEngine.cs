// Signatures copied from the UnityEngine API (Application, Debug) for a compile-only check. Not shipped.
namespace UnityEngine
{
    public static class Application
    {
        public static string persistentDataPath { get { return "."; } }
        public static event System.Action quitting { add { } remove { } }
        public static event System.Action<bool> focusChanged { add { } remove { } }
    }
    public static class Debug { public static void LogWarning(object message) { } }
}
