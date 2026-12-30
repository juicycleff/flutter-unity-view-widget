using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace FlutterUnityIntegration.Editor
{
    /// <summary>
    /// Exports with other options than those in the menu, like another location of the Flutter project.
    /// </summary>
    public class ExportWindow : EditorWindow
    {
        private enum Platform
        {
            Android,
            IOS,
            Web
        }

        private Platform _platform;
        private bool _isRelease = true;
        private bool _validate = true;
        private Vector2 _scroll;

        [MenuItem("Flutter/Export Window", false, 1)]
        private static void ShowWindow()
        {
            GetWindow<ExportWindow>("Flutter Export");
        }

        private void OnEnable()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            _platform = target == BuildTarget.iOS ? Platform.IOS : target == BuildTarget.WebGL ? Platform.Web : Platform.Android;
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            _platform = (Platform)EditorGUILayout.EnumPopup("Platform", _platform);
            using (new EditorGUI.DisabledScope(_platform == Platform.Web))
            {
                _isRelease = EditorGUILayout.Toggle(new GUIContent("Release", "A debug export is slower, but you can debug the scripts"), _isRelease);
            }
            _validate = EditorGUILayout.Toggle(new GUIContent("Validate first", "Stop when 'Flutter > Validate Project' finds an error"), _validate);

            EditorGUILayout.Space();
            ShowProject();
            EditorGUILayout.Space();
            ShowScenes();
            EditorGUILayout.EndScrollView();

            using (new EditorGUI.DisabledScope(!Directory.Exists(FlutterProject.GetFolder(GetFolderName()))))
            {
                // An export takes long, and Unity doesn't like that while it draws a window.
                if (GUILayout.Button("Export", GUILayout.Height(32))) EditorApplication.delayCall += Export;
            }
        }

        private string GetFolderName()
        {
            return _platform == Platform.Android ? "android" : _platform == Platform.IOS ? "ios" : "web";
        }

        private void ShowProject()
        {
            GUILayout.Label("Flutter project", EditorStyles.boldLabel);
            EditorGUILayout.SelectableLabel(FlutterProject.Path, GUILayout.Height(EditorGUIUtility.singleLineHeight));

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Choose"))
            {
                var path = EditorUtility.OpenFolderPanel("Choose your Flutter project", FlutterProject.Path, "");
                if (!string.IsNullOrEmpty(path)) FlutterProject.CustomPath = Path.GetFullPath(path);
            }
            using (new EditorGUI.DisabledScope(FlutterProject.CustomPath == null))
            {
                if (GUILayout.Button("Use the default")) FlutterProject.CustomPath = null;
            }
            EditorGUILayout.EndHorizontal();

            if (!Directory.Exists(FlutterProject.GetFolder(GetFolderName())))
            {
                EditorGUILayout.HelpBox($"There is no folder '{GetFolderName()}' in this project.", MessageType.Error);
            }
        }

        private static void ShowScenes()
        {
            GUILayout.Label("Scenes", EditorStyles.boldLabel);
            var scenes = EditorBuildSettings.scenes;
            var changed = false;
            foreach (var scene in scenes)
            {
                var isEnabled = EditorGUILayout.ToggleLeft(scene.path, scene.enabled);
                changed |= isEnabled != scene.enabled;
                scene.enabled = isEnabled;
            }
            // These are the scenes of the build settings, the menu uses them too.
            if (changed) EditorBuildSettings.scenes = scenes;
            if (!scenes.Any(scene => scene.enabled))
                EditorGUILayout.HelpBox("Add at least one scene in the build settings.", MessageType.Warning);
        }

        private void Export()
        {
            if (_validate)
            {
                var errors = ProjectValidator.FindProblems().Where(problem => problem.Severity == ProjectValidator.Severity.Error &&
                                                                              Applies(problem.Message)).ToList();
                if (errors.Count > 0)
                {
                    foreach (var error in errors) Debug.LogError("[Flutter Validator] " + error.Message);
                    ProjectValidator.ShowWindow();
                    return;
                }
            }

            Build.Export(_platform == Platform.Android ? BuildTarget.Android : _platform == Platform.IOS ? BuildTarget.iOS : BuildTarget.WebGL, _isRelease);
        }

        // A mistake for another platform doesn't matter for this export.
        private bool Applies(string message)
        {
            var other = new[] { "(Android)", "(iOS)", "(Web)" }.Where((_, index) => index != (int)_platform);
            return !other.Any(name => message.StartsWith(name, StringComparison.Ordinal));
        }
    }
}
