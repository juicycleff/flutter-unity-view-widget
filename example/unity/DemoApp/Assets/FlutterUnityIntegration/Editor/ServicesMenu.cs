using UnityEditor;
using UnityEngine;

namespace FlutterUnityIntegration.Editor
{
    /// <summary>
    /// Adds the scripts in the folder Services to the open scene.
    /// </summary>
    internal static class ServicesMenu
    {
        private const string Root = "Flutter/Add to Scene/";

        [MenuItem(Root + "App Events and Settings", false, 420)]
        private static void AddApp() => Add<FlutterApp>();

        [MenuItem(Root + "Scene Loading", false, 421)]
        private static void AddScenes() => Add<FlutterScenes>();

        [MenuItem(Root + "Performance", false, 422)]
        private static void AddPerformance() => Add<FlutterPerformance>();

        [MenuItem(Root + "Logs", false, 423)]
        private static void AddLogs() => Add<FlutterLogs>();

        [MenuItem(Root + "Touches", false, 424)]
        private static void AddTouches() => Add<FlutterTouches>();

#if FLUTTER_ADDRESSABLES
        [MenuItem(Root + "Addressables", false, 425)]
        private static void AddAddressables() => Add<FlutterAddressables>();
#endif

        private static void Add<T>() where T : FlutterService<T>
        {
#if UNITY_2022_3_OR_NEWER
            var existing = Object.FindAnyObjectByType<T>();
#else
            var existing = Object.FindObjectOfType<T>();
#endif
            if (existing == null)
            {
                existing = new GameObject(typeof(T).Name).AddComponent<T>();
                Undo.RegisterCreatedObjectUndo(existing.gameObject, "Add " + typeof(T).Name);
            }
            Selection.activeGameObject = existing.gameObject;
        }
    }
}
