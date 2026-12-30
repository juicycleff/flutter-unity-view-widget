using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
#if UNITY_2021_2_OR_NEWER
using UnityEditor.Build;
#endif
using UnityEngine;

namespace FlutterUnityIntegration.Editor
{
    /// <summary>
    /// Checks the project for mistakes that make an export fail, or make it unusable in Flutter.
    ///
    /// Use 'Flutter > Validate Project' in the menu, or run it on a build server:
    /// Unity -batchmode -projectPath path -executeMethod FlutterUnityIntegration.Editor.ProjectValidator.ValidateFromCommandLine
    /// </summary>
    public class ProjectValidator : EditorWindow
    {
        public enum Severity
        {
            Warning,
            Error
        }

        public class Problem
        {
            public Severity Severity;
            public string Message;
            // Null when it needs a decision from the user.
            public Action Fix;
        }

        private List<Problem> _problems = new List<Problem>();
        private Vector2 _scroll;

        private const string CheckOnPlayMenu = "Flutter/Validate When You Press Play";
        private const string CheckOnPlayKey = "flutter-unity-widget-check-on-play";

        [MenuItem(CheckOnPlayMenu, false, 402)]
        private static void ToggleCheckOnPlay()
        {
            EditorPrefs.SetBool(CheckOnPlayKey, !EditorPrefs.GetBool(CheckOnPlayKey, false));
        }

        [MenuItem(CheckOnPlayMenu, true)]
        private static bool ShowCheckOnPlay()
        {
            Menu.SetChecked(CheckOnPlayMenu, EditorPrefs.GetBool(CheckOnPlayKey, false));
            return true;
        }

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            EditorApplication.playModeStateChanged += change =>
            {
                if (change != PlayModeStateChange.ExitingEditMode || !EditorPrefs.GetBool(CheckOnPlayKey, false)) return;
                Log(FindProblems());
            };
        }

        private static void Log(List<Problem> problems)
        {
            foreach (var problem in problems)
            {
                if (problem.Severity == Severity.Error) Debug.LogError("[Flutter Validator] " + problem.Message);
                else Debug.LogWarning("[Flutter Validator] " + problem.Message);
            }
        }

        [MenuItem("Flutter/Validate Project", false, 401)]
        public static void ShowWindow()
        {
            GetWindow<ProjectValidator>("Flutter Validator").Refresh();
        }

        /// <summary>Exits with code 1 when there are errors, so that a build server stops.</summary>
        public static void ValidateFromCommandLine()
        {
            var problems = FindProblems();
            Log(problems);

            var errors = problems.Count(problem => problem.Severity == Severity.Error);
            Debug.Log($"[Flutter Validator] {errors} errors, {problems.Count - errors} warnings");
            EditorApplication.Exit(errors > 0 ? 1 : 0);
        }

        /// <summary>
        /// Only looks at platforms that are installed in this Unity editor, and that the Flutter project has.
        /// </summary>
        public static List<Problem> FindProblems()
        {
            var problems = new List<Problem>();
            CheckLocation(problems);
            CheckScenes(problems);
            CheckFlutterMethods(problems);
            AddressablesTools.FindProblems(problems);
            if (IsInstalled(BuildTargetGroup.Android, BuildTarget.Android)) CheckAndroid(problems);
            if (IsInstalled(BuildTargetGroup.iOS, BuildTarget.iOS)) CheckIOS(problems);
            if (IsInstalled(BuildTargetGroup.WebGL, BuildTarget.WebGL)) CheckWebGL(problems);
            return problems;
        }

        private static bool IsInstalled(BuildTargetGroup group, BuildTarget target)
        {
            return BuildPipeline.IsBuildTargetSupported(group, target);
        }

        private static void CheckLocation(List<Problem> problems)
        {
            if (new[] { "android", "ios", "web" }.Any(platform => Directory.Exists(GetProjectFolder(platform)))) return;

            problems.Add(new Problem
            {
                Severity = Severity.Error,
                Message = $"There is no Flutter project in '{GetProjectFolder("")}'. " +
                          "The Unity project has to be in '<flutter-project>/unity/<unity-project-folder>', " +
                          "or you can choose the Flutter project in 'Flutter > Export Window'."
            });
        }

        private static void CheckScenes(List<Problem> problems)
        {
            var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).ToList();
            if (scenes.Count == 0)
            {
                problems.Add(new Problem
                {
                    Severity = Severity.Error,
                    Message = "No scene is enabled in the build settings, add the scenes that you want to export."
                });
            }

            foreach (var scene in scenes.Where(scene => !File.Exists(scene.path)))
            {
                problems.Add(new Problem
                {
                    Severity = Severity.Error,
                    Message = $"The scene '{scene.path}' in the build settings does not exist."
                });
            }
        }

        private static void CheckFlutterMethods(List<Problem> problems)
        {
            var types = TypeCache.GetMethodsWithAttribute<FlutterMethodAttribute>()
                .Select(method => method.DeclaringType)
                .Distinct()
                .ToList();

            // Also look at the classes that extend these, they can have another method with the same name.
            // A script in the scene is never an open generic class, only a class that extends it.
            var scripts = TypeCache.GetTypesDerivedFrom<MonoBehaviour>()
                .Where(type => !type.ContainsGenericParameters && GetClasses(type).Any(types.Contains));

            // A mistake in a base class shows up for every class that extends it.
            foreach (var message in scripts.SelectMany(FlutterMethods.FindProblems).Distinct())
            {
                problems.Add(new Problem { Severity = Severity.Error, Message = message });
            }

            foreach (var type in types)
            {
                if (!typeof(MonoBehaviour).IsAssignableFrom(type))
                {
                    problems.Add(new Problem
                    {
                        Severity = Severity.Error,
                        Message = $"[FlutterMethod] {type.Name} is not a MonoBehaviour, Flutter can't call its methods."
                    });
                }
            }
        }

        private static IEnumerable<Type> GetClasses(Type type)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                yield return current.IsGenericType ? current.GetGenericTypeDefinition() : current;
            }
        }

        private static void CheckAndroid(List<Problem> problems)
        {
            if (!CheckProjectFolder(problems, "android")) return;
            CheckInputHandling(problems);

            // Unity only supports arm64 with IL2CPP.
            var hasArm64 = (PlayerSettings.Android.targetArchitectures & AndroidArchitecture.ARM64) != 0;
            if (!UsesIL2CPP(BuildTargetGroup.Android) || !hasArm64)
            {
                problems.Add(new Problem
                {
                    Severity = Severity.Error,
                    Message = "(Android) Use the IL2CPP scripting backend and the ARM64 architecture. " +
                              "Google Play and most phones need arm64 libraries.",
                    Fix = () =>
                    {
                        UseIL2CPP(BuildTargetGroup.Android);
                        PlayerSettings.Android.targetArchitectures |= AndroidArchitecture.ARM64;
                    }
                });
            }
        }

        private static void CheckInputHandling(List<Problem> problems)
        {
            // There is no public API for this setting.
            var settings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset").FirstOrDefault();
            if (settings == null) return;

            var inputHandler = new SerializedObject(settings).FindProperty("activeInputHandler");
            if (inputHandler == null || inputHandler.intValue != 1) return;

            problems.Add(new Problem
            {
                Severity = Severity.Warning,
                Message = "(Android) Touch input can have issues with only the new input system. " +
                          "Set 'Player settings > Active Input Handling' to 'Input Manager (Old)' or 'Both'."
            });
        }

        private static void CheckIOS(List<Problem> problems)
        {
            if (!CheckProjectFolder(problems, "ios")) return;

            if (PlayerSettings.iOS.sdkVersion == iOSSdkVersion.SimulatorSDK)
            {
                problems.Add(new Problem
                {
                    Severity = Severity.Warning,
                    Message = "(iOS) The target SDK is the simulator, this export won't work on a real device.",
                    Fix = () => PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK
                });
            }
        }

        private static void CheckWebGL(List<Problem> problems)
        {
            if (!CheckProjectFolder(problems, "web")) return;

            // The export changes the page of this template.
            if (PlayerSettings.WebGL.template != "APPLICATION:Default")
            {
                problems.Add(new Problem
                {
                    Severity = Severity.Error,
                    Message = $"(Web) The WebGL template is '{PlayerSettings.WebGL.template}', the export only supports Default.",
                    Fix = () => PlayerSettings.WebGL.template = "APPLICATION:Default"
                });
            }

            // Unity 2019.4 always adds the fallback.
#if UNITY_2020_1_OR_NEWER
            if (PlayerSettings.WebGL.compressionFormat == WebGLCompressionFormat.Gzip && !PlayerSettings.WebGL.decompressionFallback)
            {
                problems.Add(new Problem
                {
                    Severity = Severity.Warning,
                    Message = "(Web) With Gzip compression Unity can get stuck on the loading screen, depending on your web server. " +
                              "Use Brotli or Disabled.",
                    Fix = () => PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled
                });
            }
#endif
        }

        private static string GetProjectFolder(string platform)
        {
            return FlutterProject.GetFolder(platform);
        }

        private static bool CheckProjectFolder(List<Problem> problems, string platform)
        {
            var path = GetProjectFolder(platform);
            if (Directory.Exists(path)) return true;

            problems.Add(new Problem
            {
                // A Flutter project does not need to have all platforms.
                Severity = Severity.Warning,
                Message = $"There is no folder '{path}', so you can't export for {platform}. " +
                          $"The Flutter project is '{FlutterProject.Path}'."
            });
            return false;
        }

        private static bool UsesIL2CPP(BuildTargetGroup group)
        {
#if UNITY_2021_2_OR_NEWER
            return PlayerSettings.GetScriptingBackend(NamedBuildTarget.FromBuildTargetGroup(group)) == ScriptingImplementation.IL2CPP;
#else
            return PlayerSettings.GetScriptingBackend(group) == ScriptingImplementation.IL2CPP;
#endif
        }

        private static void UseIL2CPP(BuildTargetGroup group)
        {
#if UNITY_2021_2_OR_NEWER
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.FromBuildTargetGroup(group), ScriptingImplementation.IL2CPP);
#else
            PlayerSettings.SetScriptingBackend(group, ScriptingImplementation.IL2CPP);
#endif
        }

        private void OnEnable()
        {
            Refresh();
        }

        private void Refresh()
        {
            _problems = FindProblems();
            Repaint();
        }

        private void OnGUI()
        {
            if (GUILayout.Button("Check again")) Refresh();

            if (_problems.Count == 0)
            {
                EditorGUILayout.HelpBox("No problems found.", MessageType.Info);
                return;
            }

            Action fix = null;
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var problem in _problems)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.HelpBox(problem.Message, problem.Severity == Severity.Error ? MessageType.Error : MessageType.Warning);
                if (problem.Fix != null && GUILayout.Button("Fix", GUILayout.Width(60))) fix = problem.Fix;
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();

            // Only change the list after everything is drawn.
            if (fix == null) return;
            fix();
            AssetDatabase.SaveAssets();
            Refresh();
        }
    }
}
