using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Makes the unitypackage that users of flutter_unity_widget import. This script is not part of it.
///
/// Unity -batchmode -quit -projectPath example/unity/DemoApp -executeMethod CreateUnityPackage.FromCommandLine -packagePath path
/// </summary>
public static class CreateUnityPackage
{
    private const string Folder = "Assets/FlutterUnityIntegration";

    [MenuItem("Flutter/Create unitypackage", false, 601)]
    private static void FromMenu()
    {
        var path = EditorUtility.SaveFilePanel("Create unitypackage", "../../../unitypackages", "fuw", "unitypackage");
        if (!string.IsNullOrEmpty(path)) Create(path);
    }

    public static void FromCommandLine()
    {
        var arguments = Environment.GetCommandLineArgs();
        var index = Array.IndexOf(arguments, "-packagePath");
        if (index < 0 || index + 1 >= arguments.Length) throw new ArgumentException("Add -packagePath with the file to create");
        Create(arguments[index + 1]);
    }

    private static void Create(string path)
    {
        AssetDatabase.Refresh();
        // Without dependencies, those would add your own files that the demo scenes use.
        var assets = AssetDatabase.FindAssets("", new[] { Folder }).Select(AssetDatabase.GUIDToAssetPath).Append(Folder).Distinct().ToArray();
        // Without this macOS adds a second file for every file in the package.
        Environment.SetEnvironmentVariable("COPYFILE_DISABLE", "1");
        AssetDatabase.ExportPackage(assets, path, ExportPackageOptions.Default);
        if (!File.Exists(path)) throw new Exception($"Unity did not create '{path}'");
        Debug.Log($"Created '{Path.GetFullPath(path)}' with {assets.Length} assets");
    }
}
