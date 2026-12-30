using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// Lets Flutter load and unload the scenes of the build settings, without a script of your own.
    ///
    /// Methods:
    /// load, with a name, a build index, or {"scene": name or index, "additive": true};
    /// unload and setActive, with a name; getScenes, which is answered with a scenes event.
    ///
    /// Events, also for scenes that your own scripts load:
    /// progress {scene, progress}, loaded {scene, index, isAdditive}, unloaded {scene, index},
    /// activeChanged {scene, index}, failed {scene, error} and scenes {active, loaded, available}.
    /// </summary>
    // The events use JObject, because Unity can strip the properties of anonymous types from a release build.
    public class FlutterScenes : FlutterService<FlutterScenes>
    {
        protected override void OnEnable()
        {
            base.OnEnable();
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
        }

        protected override void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            base.OnDisable();
        }

        [FlutterMethod("load")]
        private void Load(JToken argument)
        {
            var options = argument as JObject;
            var scene = options == null ? argument : options["scene"];
            var isAdditive = options?["additive"]?.Type == JTokenType.Boolean && (bool)options["additive"];

            switch (scene?.Type)
            {
                case JTokenType.String:
                    Load((string)scene, isAdditive);
                    break;
                case JTokenType.Integer:
                    // Compare json numbers as a double, they can be larger than an int.
                    var index = (double)scene;
                    if (index < 0 || index >= SceneManager.sceneCountInBuildSettings)
                    {
                        Fail(scene, $"There is no scene with build index {scene}");
                        break;
                    }
                    // The path also works when two scenes have the same name.
                    var path = SceneUtility.GetScenePathByBuildIndex((int)index);
                    StartCoroutine(LoadScene(GetName(path), path, isAdditive));
                    break;
                default:
                    Fail(scene, "Send the name or the build index of a scene");
                    break;
            }
        }

        public void Load(string scene, bool isAdditive = false)
        {
            if (!Application.CanStreamedLevelBeLoaded(scene)) Fail(scene, "It is not in the build settings");
            else StartCoroutine(LoadScene(scene, scene, isAdditive));
        }

        [FlutterMethod("unload")]
        public void Unload(string scene)
        {
            var loaded = Find(scene);
            if (!loaded.IsValid())
            {
                Fail(scene, "It is not loaded");
                return;
            }

            // Unity needs at least one scene, it only logs a warning for the last one.
            if (IsUnloading(loaded)) return;
            if (IsLastScene()) Fail(scene, "The last scene can't be unloaded, load another one first");
            else if (SceneManager.UnloadSceneAsync(loaded) == null) Fail(scene, "Unity can't unload it now");
            else Unloading.Add(loaded);
        }

        // An unload takes a few frames. FlutterAddressables unloads scenes too.
        internal static readonly List<Scene> Unloading = new List<Scene>();

        private static bool IsUnloading(Scene scene)
        {
            Unloading.RemoveAll(unloading => !unloading.isLoaded);
            return Unloading.Contains(scene);
        }

        /// <summary>Whether nothing would be left after another unload.</summary>
        internal static bool IsLastScene()
        {
            var count = 0;
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && !IsUnloading(scene)) count++;
            }
            return count < 2;
        }

        [FlutterMethod("setActive")]
        public void SetActive(string scene)
        {
            var loaded = Find(scene);
            if (!loaded.IsValid()) Fail(scene, "It is not loaded");
            else SceneManager.SetActiveScene(loaded);
        }

        [FlutterMethod("getScenes")]
        public void SendScenes()
        {
            var loaded = new JArray();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).isLoaded) loaded.Add(SceneManager.GetSceneAt(i).name);
            }

            var available = new JArray();
            for (var i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
            {
                available.Add(GetName(SceneUtility.GetScenePathByBuildIndex(i)));
            }

            SendToFlutter("scenes", new JObject
            {
                ["active"] = SceneManager.GetActiveScene().name,
                ["loaded"] = loaded,
                ["available"] = available
            });
        }

        private IEnumerator LoadScene(string scene, string path, bool isAdditive)
        {
            var operation = SceneManager.LoadSceneAsync(path, isAdditive ? LoadSceneMode.Additive : LoadSceneMode.Single);
            if (operation == null)
            {
                Fail(scene, "Unity can't load it");
                yield break;
            }

            var sent = -1;
            while (!operation.isDone)
            {
                // Unity goes from 0 to 0.9, and activates the scene after that.
                var percent = Mathf.RoundToInt(Mathf.Clamp01(operation.progress / 0.9f) * 100);
                if (percent != sent)
                {
                    sent = percent;
                    SendToFlutter("progress", new JObject { ["scene"] = scene, ["progress"] = percent / 100.0 });
                }
                yield return null;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            SendToFlutter("loaded", new JObject
            {
                ["scene"] = scene.name,
                ["index"] = scene.buildIndex,
                ["isAdditive"] = mode == LoadSceneMode.Additive
            });
        }

        private void OnSceneUnloaded(Scene scene)
        {
            SendToFlutter("unloaded", new JObject { ["scene"] = scene.name, ["index"] = scene.buildIndex });
        }

        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            SendToFlutter("activeChanged", new JObject { ["scene"] = next.name, ["index"] = next.buildIndex });
        }

        private void Fail(JToken scene, string error)
        {
            Debug.LogError($"[FlutterScenes] Scene '{scene}': {error}");
            SendToFlutter("failed", new JObject { ["scene"] = scene, ["error"] = error });
        }

        private static Scene Find(string name)
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && scene.name == name) return scene;
            }
            return default;
        }

        private static string GetName(string path)
        {
            return Path.GetFileNameWithoutExtension(path);
        }
    }
}
