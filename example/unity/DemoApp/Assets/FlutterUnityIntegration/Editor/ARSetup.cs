using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEditor.SceneManagement;
#if UNITY_2021_2_OR_NEWER
using UnityEditor.Build;
#endif
using UnityEngine;

namespace FlutterUnityIntegration.Editor
{
    /// <summary>
    /// Does most of the steps under 'Setup AR' in the readme for you.
    ///
    /// It doesn't need AR Foundation itself, so projects without AR still compile.
    /// </summary>
    internal static class ARSetup
    {
        private static readonly string[] Packages = { "com.unity.xr.arfoundation", "com.unity.xr.arcore", "com.unity.xr.arkit" };
        private static Request _request;

        [MenuItem("Flutter/AR Foundation/Add Packages", false, 461)]
        private static void AddPackages()
        {
            var missing = Packages.Where(name => !IsInstalled(name)).ToArray();
            if (missing.Length == 0)
            {
                Debug.Log("AR Foundation, ARCore and ARKit are installed already.");
                return;
            }
#if UNITY_2021_2_OR_NEWER
            if (!Application.isBatchMode &&
                !EditorUtility.DisplayDialog("Set up AR", $"This adds {string.Join(", ", missing)} to your project.", "Add", "Cancel")) return;
            _request = Client.AddAndRemove(missing);
            EditorApplication.update += Wait;
#else
            // This version of Unity can only add one at a time, and compiles everything again after each of them.
            UnityEditor.PackageManager.UI.Window.Open(missing[0]);
            Debug.Log($"Add these packages: {string.Join(", ", missing)}");
#endif
        }

        private static void Wait()
        {
            if (!_request.IsCompleted) return;
            EditorApplication.update -= Wait;
            if (_request.Status == StatusCode.Failure) Debug.LogError($"Could not add the packages: {_request.Error?.message}");
        }

        [MenuItem("Flutter/AR Foundation/Change Project Settings", false, 462)]
        private static void ChangeSettings()
        {
            if (!Application.isBatchMode && !EditorUtility.DisplayDialog("Set up AR",
                    "This changes the player settings:\n\n" +
                    "Android: IL2CPP, ARM64, API level 24 or higher and OpenGLES3 as the only graphics API.\n\n" +
                    "iOS: IL2CPP, iOS 13 or higher and a camera usage description.", "Change", "Cancel")) return;

            PlayerSettings.Android.targetArchitectures |= AndroidArchitecture.ARM64;
            // Newer versions of Unity don't have a name for 24 anymore, their minimum is higher.
            if ((int)PlayerSettings.Android.minSdkVersion < 24) PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)24;
            // Not every version of ARCore can use Vulkan.
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3 });

            if (!System.Version.TryParse(PlayerSettings.iOS.targetOSVersionString, out var version) || version.Major < 13)
                PlayerSettings.iOS.targetOSVersionString = "13.0";
            // Your own text is better, the App Store shows it to the user.
            if (string.IsNullOrEmpty(PlayerSettings.iOS.cameraUsageDescription))
                PlayerSettings.iOS.cameraUsageDescription = "The camera is used for augmented reality.";

#if UNITY_2021_2_OR_NEWER
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
#else
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.iOS, ScriptingImplementation.IL2CPP);
#endif
            AssetDatabase.SaveAssets();

            Debug.Log("Now turn on ARCore (Android) and ARKit (iOS) in 'Project settings > XR Plug-in Management'. " +
                      "Also add the camera permission to your Flutter app, see 'Setup AR' in the readme of flutter_unity_widget.");
            if (!Application.isBatchMode) SettingsService.OpenProjectSettings("Project/XR Plug-in Management");
        }

        [MenuItem("Flutter/AR Foundation/Create Scene", false, 463)]
        private static void CreateScene()
        {
            if (!IsInstalled(Packages[0]))
            {
                Debug.LogError("Use 'Flutter > AR Foundation > Add Packages' first.");
                return;
            }
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Directional Light").AddComponent<Light>().type = LightType.Directional;

            // The second one is from before AR Foundation 5.
            var created = EditorApplication.ExecuteMenuItem("GameObject/XR/AR Session") &&
                          (EditorApplication.ExecuteMenuItem("GameObject/XR/XR Origin (Mobile AR)") ||
                           EditorApplication.ExecuteMenuItem("GameObject/XR/XR Origin (AR)") ||
                           EditorApplication.ExecuteMenuItem("GameObject/XR/AR Session Origin"));
            if (!created) Debug.LogError("This version of AR Foundation has another menu, add an AR Session and XR Origin yourself.");

            var path = AssetDatabase.GenerateUniqueAssetPath("Assets/ARScene.unity");
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), path);
            EditorBuildSettings.scenes = EditorBuildSettings.scenes.Append(new EditorBuildSettingsScene(path, true)).ToArray();
            Debug.Log($"Created '{path}' and added it to the build settings.");
        }

        private static bool IsInstalled(string package)
        {
            return UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/" + package) != null;
        }
    }
}
