using System;
using UnityEditor;
using UnityEngine;

namespace FlutterUnityIntegration.Editor
{
    /// <summary>
    /// Where the Flutter project is.
    ///
    /// That is two folders above the Unity project by default: '&lt;flutter-project&gt;/unity/&lt;unity-project-folder&gt;'.
    /// You can choose another one in 'Flutter > Export Window', or with -flutterProject on the command line.
    /// </summary>
    public static class FlutterProject
    {
        private const string PathKey = "flutter-unity-widget-project";

        public static string DefaultPath => System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../../../"));

        /// <summary>The path that you have chosen, null for the default. Only you use it, it is not in version control.</summary>
        public static string CustomPath
        {
            get
            {
                var path = EditorUserSettings.GetConfigValue(PathKey);
                return string.IsNullOrEmpty(path) ? null : path;
            }
            set => EditorUserSettings.SetConfigValue(PathKey, value ?? "");
        }

        public static string Path
        {
            get
            {
                var path = GetArgument("-flutterProject") ?? CustomPath;
                if (path == null) return DefaultPath;
                // A relative path starts at the Unity project.
                return System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", path));
            }
        }

        public static string GetFolder(string platform)
        {
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, platform));
        }

        /// <summary>The value after an argument on the command line, null when it is not there.</summary>
        internal static string GetArgument(string name)
        {
            var arguments = Environment.GetCommandLineArgs();
            var index = Array.IndexOf(arguments, name);
            return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
        }

        internal static bool HasArgument(string name)
        {
            return Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0;
        }
    }
}
