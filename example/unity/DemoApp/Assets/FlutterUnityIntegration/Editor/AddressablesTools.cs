using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.PackageManager;
#if UNITY_2021_2_OR_NEWER
using UnityEditor.Build;
#endif
using UnityEngine;
#if FLUTTER_ADDRESSABLES
using UnityEngine.AddressableAssets;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
#endif

namespace FlutterUnityIntegration.Editor
{
    /// <summary>
    /// Sets up Unity Addressables for content that your app downloads, and builds it with every export.
    ///
    /// Addressables decides for each group if it is part of the app or on a server. Change that in
    /// 'Window > Asset Management > Addressables > Groups', there are no separate settings for Flutter.
    /// </summary>
    public static class AddressablesTools
    {
        private const string PackageName = "com.unity.addressables";
        private const string Define = "FLUTTER_ADDRESSABLES";
        private const string ContinueKey = "flutter-unity-widget-addressables";

        public const string RemoteGroup = "Flutter Remote";
        /// <summary>Lists the files for your server, next to those files.</summary>
        public const string ManifestName = "flutter_content.json";
        internal const string ReportPath = "Library/FlutterContentReport.json";

        // These are for json.
        public class ContentFile
        {
            public string name;
            public long size;
            public string sha256;
            public string group;
        }

        public class ContentManifest
        {
            public string version;
            public string platform;
            public long size;
            public List<ContentFile> files = new List<ContentFile>();
        }

        internal class Report
        {
            public ContentManifest remote;
            public ContentManifest local;
        }

        private static bool IsInstalled => UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/" + PackageName) != null;

        [MenuItem("Flutter/Addressables/Set Up", false, 451)]
        public static void SetUp()
        {
            if (!IsInstalled)
            {
                if (!Application.isBatchMode && !EditorUtility.DisplayDialog("Set up Addressables",
                        $"This adds the package {PackageName} to your project.", "Add", "Cancel")) return;
                // Unity compiles the scripts again after this, Continue does the rest.
                SessionState.SetBool(ContinueKey, true);
                _add = Client.Add(PackageName);
                EditorApplication.update += WaitForPackage;
                return;
            }

#if FLUTTER_ADDRESSABLES
            Configure();
#else
            SessionState.SetBool(ContinueKey, true);
            AddDefine();
#endif
        }

        private static UnityEditor.PackageManager.Requests.AddRequest _add;

        private static void WaitForPackage()
        {
            if (!_add.IsCompleted) return;
            EditorApplication.update -= WaitForPackage;
            if (_add.Status == StatusCode.Success) return;
            SessionState.EraseBool(ContinueKey);
            Debug.LogError($"Could not add {PackageName}: {_add.Error?.message}");
        }

        [InitializeOnLoadMethod]
        private static void Continue()
        {
            if (!SessionState.GetBool(ContinueKey, false)) return;
            EditorApplication.delayCall += () =>
            {
                if (!IsInstalled) return;
                SessionState.EraseBool(ContinueKey);
                SetUp();
            };
        }

        // The platforms that Flutter can use, and the one that is active for the play mode of the editor.
        private static void AddDefine()
        {
            var groups = new[]
            {
                BuildTargetGroup.Android, BuildTargetGroup.iOS, BuildTargetGroup.WebGL, BuildTargetGroup.Standalone,
                EditorUserBuildSettings.selectedBuildTargetGroup
            };
            foreach (var group in groups.Distinct())
            {
#if UNITY_2021_2_OR_NEWER
                var target = NamedBuildTarget.FromBuildTargetGroup(group);
                var defines = PlayerSettings.GetScriptingDefineSymbols(target);
#else
                var defines = PlayerSettings.GetScriptingDefineSymbolsForGroup(group);
#endif
                if (defines.Split(';').Contains(Define)) continue;
                defines = string.IsNullOrEmpty(defines) ? Define : defines + ";" + Define;
#if UNITY_2021_2_OR_NEWER
                PlayerSettings.SetScriptingDefineSymbols(target, defines);
#else
                PlayerSettings.SetScriptingDefineSymbolsForGroup(group, defines);
#endif
            }
            AssetDatabase.SaveAssets();
        }

        internal static void FindProblems(List<ProjectValidator.Problem> problems)
        {
#if FLUTTER_ADDRESSABLES
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
            {
                problems.Add(new ProjectValidator.Problem
                {
                    Severity = ProjectValidator.Severity.Error,
                    Message = "(Addressables) There are no Addressables settings yet.",
                    Fix = Configure
                });
                return;
            }

            foreach (var group in settings.groups.Where(group => group != null && GetServerFolder(settings, group) != null && group.entries.Count > 0))
            {
                var loadPath = group.GetSchema<BundledAssetGroupSchema>().LoadPath;
                var url = loadPath.GetValue(settings);
                // A path that you have typed in the group has no name.
                var name = settings.profileSettings.GetVariableNames()
                    .Find(variable => settings.profileSettings.GetProfileDataByName(variable)?.Id == loadPath.Id);
                // Your own scripts fill in the parts between braces while the app runs.
                if (!string.IsNullOrEmpty(url) && (url.StartsWith("http") && !url.Contains("://localhost") || url.Contains("{"))) continue;
                problems.Add(new ProjectValidator.Problem
                {
                    Severity = ProjectValidator.Severity.Warning,
                    Message = $"(Addressables) '{group.Name}' comes from a server, but the address of the server is '{url}'. " +
                              (name == null
                                  ? "Change the load path in the settings of this group."
                                  : $"Set '{name}' in 'Window > Asset Management > Addressables > Profiles'.")
                });
            }
#else
            if (!IsInstalled) return;
            problems.Add(new ProjectValidator.Problem
            {
                Severity = ProjectValidator.Severity.Warning,
                Message = "(Addressables) The package is installed, but an export doesn't build its content yet. " +
                          "Ignore this if you build it yourself.",
                Fix = SetUp
            });
#endif
        }

        internal static string ComputeSha256(string path)
        {
            using (var sha256 = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            }
        }

#if FLUTTER_ADDRESSABLES
        private static void Configure()
        {
            var isNew = !AddressableAssetSettingsDefaultObject.SettingsExists;
            var hasGroup = !isNew && AddressableAssetSettingsDefaultObject.Settings.FindGroup(RemoteGroup) != null;
            var hasCatalog = !isNew && AddressableAssetSettingsDefaultObject.Settings.BuildRemoteCatalog;
            if (!isNew && !(hasGroup && hasCatalog) && !Application.isBatchMode &&
                !EditorUtility.DisplayDialog("Set up Addressables", "Your project has Addressables settings already. This changes them:\n" +
                    (hasGroup ? "" : $"\nAdd the group '{RemoteGroup}', with the paths of your remote catalog.") +
                    (hasCatalog ? "" : "\nTurn on 'Build Remote Catalog'."), "Change", "Cancel")) return;

            var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
            // These stay as they are when you have chosen them already. The second name is from old versions of Addressables.
            if (!SetPath(settings, settings.RemoteCatalogBuildPath, AddressableAssetSettings.kRemoteBuildPath, "RemoteBuildPath") ||
                !SetPath(settings, settings.RemoteCatalogLoadPath, AddressableAssetSettings.kRemoteLoadPath, "RemoteLoadPath"))
            {
                Debug.LogError("Addressables has no paths for content on a server. Choose the 'Build & Load Paths' of the remote catalog in " +
                               "'Window > Asset Management > Addressables > Settings', then use 'Flutter > Addressables > Set Up' again.");
                return;
            }
            // Without this your app can't find content that you change after its release.
            settings.BuildRemoteCatalog = true;

            if (!hasGroup)
            {
                var group = settings.CreateGroup(RemoteGroup, false, false, true, null,
                    typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
                var schema = group.GetSchema<BundledAssetGroupSchema>();
                CopyPaths(settings, schema);
                // Only the assets that change have to be downloaded again.
                schema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackSeparately;
                schema.Compression = BundledAssetGroupSchema.BundleCompressionMode.LZ4;
                group.GetSchema<ContentUpdateGroupSchema>().StaticContent = false;
            }
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();

            Debug.Log($"Addressables is ready. Right click an asset and use 'Flutter' to add it to the app or to the group '{RemoteGroup}'. " +
                      $"The address of your server is '{settings.RemoteCatalogLoadPath.GetValue(settings)}' now, change it in " +
                      "'Window > Asset Management > Addressables > Profiles'.");
        }

        // Settings from Unity's own button have paths that are empty.
        private static bool SetPath(AddressableAssetSettings settings, ProfileValueReference path, params string[] names)
        {
            if (!string.IsNullOrEmpty(path.Id)) return true;
            var name = names.FirstOrDefault(settings.profileSettings.GetVariableNames().Contains);
            return name != null && path.SetVariableByName(settings, name);
        }

        private static void CopyPaths(AddressableAssetSettings settings, BundledAssetGroupSchema schema)
        {
            // SetVariableById doesn't accept a path that you have typed.
            var group = new SerializedObject(schema);
            group.FindProperty("m_BuildPath.m_Id").stringValue = settings.RemoteCatalogBuildPath.Id;
            group.FindProperty("m_LoadPath.m_Id").stringValue = settings.RemoteCatalogLoadPath.Id;
            group.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>The folder with the files that you have to upload, null when the content is part of the app.</summary>
        private static string GetServerFolder(AddressableAssetSettings settings, AddressableAssetGroup group)
        {
            var schema = group.GetSchema<BundledAssetGroupSchema>();
            if (schema == null) return null;
            var folder = GetFolder(settings, schema.BuildPath);
            // Addressables only copies its own folder to the app. Packages like Play Asset Delivery use one in Assets.
            if (folder == null || folder.StartsWith(ToFolder(Addressables.BuildPath)) || folder.StartsWith(ToFolder("Assets"))) return null;
            var loadPath = string.IsNullOrEmpty(schema.LoadPath.Id) ? null : schema.LoadPath.GetValue(settings);
            var isInApp = loadPath != null && (loadPath.Contains("Addressables.RuntimePath}") || loadPath.Contains("Application.streamingAssetsPath}"));
            return isInApp ? null : folder;
        }

        private static string GetFolder(AddressableAssetSettings settings, ProfileValueReference path)
        {
            var folder = string.IsNullOrEmpty(path.Id) ? null : path.GetValue(settings);
            return string.IsNullOrEmpty(folder) ? null : ToFolder(folder);
        }

        /// <summary>Unity would otherwise build the content twice, and use another one than the manifest lists.</summary>
        internal static IDisposable SkipContentInPlayerBuild()
        {
            return new SkipContent();
        }

        private class SkipContent : IDisposable
        {
#if UNITY_2021_2_OR_NEWER
            private readonly AddressableAssetSettings _settings = AddressableAssetSettingsDefaultObject.Settings;
            private readonly AddressableAssetSettings.PlayerBuildOption _option;

            public SkipContent()
            {
                _option = _settings.BuildAddressablesWithPlayerBuild;
                _settings.BuildAddressablesWithPlayerBuild = AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer;
            }

            public void Dispose()
            {
                _settings.BuildAddressablesWithPlayerBuild = _option;
            }
#else
            public void Dispose() { }
#endif
        }

        [MenuItem("Assets/Flutter/Download This from a Server (Addressables)", false, 1000)]
        private static void MarkAsRemote()
        {
            if (!AddressableAssetSettingsDefaultObject.SettingsExists ||
                AddressableAssetSettingsDefaultObject.Settings.FindGroup(RemoteGroup) == null) Configure();
            // Null after a cancel.
            var group = AddressableAssetSettingsDefaultObject.Settings.FindGroup(RemoteGroup);
            if (group != null) MoveSelection(group);
        }

        [MenuItem("Assets/Flutter/Include This in the App (Addressables)", false, 1001)]
        private static void MarkAsLocal()
        {
            if (!AddressableAssetSettingsDefaultObject.SettingsExists) Configure();
            MoveSelection(AddressableAssetSettingsDefaultObject.Settings.DefaultGroup);
        }

        [MenuItem("Assets/Flutter/Download This from a Server (Addressables)", true)]
        [MenuItem("Assets/Flutter/Include This in the App (Addressables)", true)]
        private static bool HasSelection()
        {
            return Selection.assetGUIDs.Length > 0;
        }

        private static void MoveSelection(AddressableAssetGroup group)
        {
            foreach (var guid in Selection.assetGUIDs)
            {
                var entry = group.Settings.CreateOrMoveEntry(guid, group);
                if (entry != null) Debug.Log($"'{entry.address}' is in the group '{group.Name}' now");
            }
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// Builds the content for the active platform. An export does this for you, so you only need it
        /// to update the content on your server without a new version of your app.
        ///
        /// Upload the files that <see cref="ManifestName"/> lists, and that file as well if your app downloads them itself.
        /// </summary>
        [MenuItem("Flutter/Addressables/Build Content", false, 452)]
        public static void BuildContent()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null) throw new Exception("There are no Addressables settings, use 'Flutter > Addressables > Set Up'");

            AddressableAssetSettings.CleanPlayerContent(settings.ActivePlayerDataBuilder);
            AddressableAssetSettings.BuildPlayerContent(out var result);
            if (!string.IsNullOrEmpty(result.Error)) throw new Exception("Could not build the Addressables content: " + result.Error);

            var platform = EditorUserBuildSettings.activeBuildTarget.ToString();
            var report = new Report
            {
                remote = new ContentManifest { version = Application.version, platform = platform },
                local = new ContentManifest { version = Application.version, platform = platform }
            };

            // Groups can have their own folder.
            var folders = settings.groups.Where(group => group != null).Select(group => GetServerFolder(settings, group))
                .Append(settings.BuildRemoteCatalog ? GetFolder(settings, settings.RemoteCatalogBuildPath) : null)
                .Where(folder => folder != null).Distinct().OrderByDescending(folder => folder.Length).ToList();
            var manifests = new Dictionary<string, ContentManifest>();

            var bundles = result.AssetBundleBuildResults.ToDictionary(bundle => Normalize(bundle.FilePath), bundle => bundle.SourceAssetGroup);
            foreach (var path in result.FileRegistry.GetFilePaths().Select(Normalize).Distinct().OrderBy(path => path))
            {
                var folder = folders.Find(remote => path.StartsWith(remote));
                bundles.TryGetValue(path, out var group);
                // Next to the bundles there are files that only Unity needs.
                if (!File.Exists(path) || folder == null && group == null) continue;

                var file = new ContentFile
                {
                    name = folder == null ? Path.GetFileName(path) : path.Substring(folder.Length),
                    size = new FileInfo(path).Length,
                    sha256 = ComputeSha256(path),
                    group = group == null ? null : group.Name
                };
                Add(folder == null ? report.local : report.remote, file);
                if (folder == null) continue;

                if (!manifests.ContainsKey(folder)) manifests[folder] = new ContentManifest { version = Application.version, platform = platform };
                Add(manifests[folder], file);
            }

            File.WriteAllText(ReportPath, JsonConvert.SerializeObject(report));
            foreach (var manifest in manifests)
            {
                File.WriteAllText(Path.Combine(manifest.Key, ManifestName), JsonConvert.SerializeObject(manifest.Value, Formatting.Indented));
                Debug.Log($"The files for your server are in '{manifest.Key}', {ManifestName} lists the {manifest.Value.files.Count} files of this build.");
            }

            void Add(ContentManifest manifest, ContentFile file)
            {
                manifest.files.Add(file);
                manifest.size += file.size;
            }
        }

        // Unity adds a slash to the build path, also when it ends with one already.
        private static string Normalize(string path)
        {
            return Regex.Replace(Path.GetFullPath(path).Replace('\\', '/'), "(?<=.)/{2,}", "/");
        }

        private static string ToFolder(string path)
        {
            return Normalize(path).TrimEnd('/') + "/";
        }

        [MenuItem("Flutter/Addressables/Show Content Sizes", false, 453)]
        private static void ShowSizes()
        {
            EditorWindow.GetWindow<ContentWindow>("Flutter Content");
        }
#endif
    }

    /// <summary>Shows how large the content of the last build is, to find what makes your app or a download large.</summary>
    internal class ContentWindow : EditorWindow
    {
        private const long LargeFile = 50 * 1024 * 1024;

        private AddressablesTools.Report _report;
        private Vector2 _scroll;

        private void OnEnable()
        {
            Load();
        }

        private void OnFocus()
        {
            Load();
        }

        private void Load()
        {
            _report = File.Exists(AddressablesTools.ReportPath)
                ? JsonConvert.DeserializeObject<AddressablesTools.Report>(File.ReadAllText(AddressablesTools.ReportPath))
                : null;
        }

        private void OnGUI()
        {
            if (_report == null)
            {
                EditorGUILayout.HelpBox("There is nothing to show yet, use 'Flutter > Addressables > Build Content'.", MessageType.Info);
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            Show("In the app", _report.local);
            Show("On your server", _report.remote);
            EditorGUILayout.EndScrollView();
        }

        private static void Show(string title, AddressablesTools.ContentManifest content)
        {
            GUILayout.Label($"{title} ({content.platform}): {EditorUtility.FormatBytes(content.size)}", EditorStyles.boldLabel);
            foreach (var group in content.files.GroupBy(file => file.group ?? "Catalog").OrderByDescending(group => group.Sum(file => file.size)))
            {
                EditorGUILayout.LabelField(group.Key, EditorUtility.FormatBytes(group.Sum(file => file.size)));
                EditorGUI.indentLevel++;
                foreach (var file in group.OrderByDescending(file => file.size))
                {
                    EditorGUILayout.LabelField(file.name, EditorUtility.FormatBytes(file.size));
                    if (file.size > LargeFile)
                    {
                        EditorGUILayout.HelpBox("This is a large file to download at once. 'Pack Separately' in the settings of the group splits it.",
                            MessageType.Warning);
                    }
                }
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.Space();
        }
    }
}
