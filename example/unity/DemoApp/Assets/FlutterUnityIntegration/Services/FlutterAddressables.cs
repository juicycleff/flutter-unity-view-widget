// 'Flutter > Addressables > Set Up' adds this define. The Addressables package is not needed without it.
#if FLUTTER_ADDRESSABLES
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// Lets Flutter load and release content that is made with Unity Addressables.
    ///
    /// Methods, where a key is the address or label of an asset:
    /// load, download, getDownloadSize, release and cancel, with a key;
    /// loadScene, with a key or {"key": "...", "additive": true}, and unloadScene, with a key;
    /// setCacheFolder, with a folder that has files your app downloaded itself (see <see cref="SetCacheFolder"/>);
    /// loadCatalog, with a url; updateCatalogs, getLoaded and releaseAll.
    ///
    /// Events: progress {key, progress}, loaded {key, type}, downloaded {key}, downloadSize {key, bytes}, released {key},
    /// sceneLoaded {key, scene}, sceneUnloaded {key}, canceled {key}, catalogLoaded {url}, catalogsUpdated {count},
    /// assets {assets, scenes} and failed {key, error}.
    /// </summary>
    // The events use JObject, because Unity can strip the properties of anonymous types from a release build.
    public class FlutterAddressables : FlutterService<FlutterAddressables>
    {
        // A class, because Addressables gives equal handles when something is loaded more than once.
        private class Content
        {
            public string Key;
            public AsyncOperationHandle Handle;
            public Dictionary<string, Content> Owner;
            public Action<AsyncOperationHandle> OnLoaded;
            public int SentProgress = -1;
        }

        // Update follows these. A coroutine would stop for good when the game object is inactive for a moment.
        private readonly List<Content> _loading = new List<Content>();
        private readonly Dictionary<string, Content> _assets = new Dictionary<string, Content>();
        private readonly Dictionary<string, Content> _downloads = new Dictionary<string, Content>();
        private readonly Dictionary<string, Content> _scenes = new Dictionary<string, Content>();
        private string _cacheFolder;
        private bool _hasWarned;

        /// <summary>
        /// Returns an asset that is loaded, or null. The event 'loaded' tells Flutter when this is available.
        /// </summary>
        public T Get<T>(string key) where T : UnityEngine.Object
        {
            var asset = Find(_assets, key);
            if (asset == null || !asset.Handle.IsDone) return null;
            if (asset.Handle.Result is T result) return result;
            // The key of a prefab gives a GameObject, also when you want one of its components.
            return asset.Handle.Result is GameObject prefab ? prefab.GetComponent<T>() : null;
        }

        [FlutterMethod("load")]
        public void Load(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                Fail(key, "The key is empty");
                return;
            }
            var existing = Find(_assets, key);
            if (existing != null)
            {
                // It still sends its own events when it is loading.
                if (!_loading.Contains(existing)) SendLoaded(key, existing.Handle);
                return;
            }

            Follow(key, Addressables.LoadAssetAsync<UnityEngine.Object>(key), _assets, handle => SendLoaded(key, handle));
        }

        /// <summary>Downloads the files for a key without loading them, so that it loads right away later on.</summary>
        [FlutterMethod("download")]
        public void Download(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                Fail(key, "The key is empty");
                return;
            }
            if (Find(_downloads, key) != null) return;

            Follow(key, Addressables.DownloadDependenciesAsync(key), _downloads, handle =>
            {
                _downloads.Remove(key);
                // This doesn't remove the files.
                Addressables.Release(handle);
                SendToFlutter("downloaded", new JObject { ["key"] = key });
            });
        }

        /// <summary>The size is 0 when everything is on the device already.</summary>
        [FlutterMethod("getDownloadSize")]
        public void SendDownloadSize(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                Fail(key, "The key is empty");
                return;
            }

            Addressables.GetDownloadSizeAsync(key).Completed += handle =>
            {
                if (handle.Status == AsyncOperationStatus.Succeeded)
                    SendToFlutter("downloadSize", new JObject { ["key"] = key, ["bytes"] = handle.Result });
                else Fail(key, GetError(handle));
                Addressables.Release(handle);
            };
        }

        [FlutterMethod("loadScene")]
        private void LoadScene(JToken argument)
        {
            var options = argument as JObject;
            var isAdditive = options?["additive"]?.Type == JTokenType.Boolean && (bool)options["additive"];
            LoadScene((string)(options == null ? argument : options["key"]), isAdditive);
        }

        public void LoadScene(string key, bool isAdditive)
        {
            if (string.IsNullOrEmpty(key))
            {
                Fail(key, "The key is empty");
                return;
            }
            if (Find(_scenes, key) != null)
            {
                Fail(key, "This scene is loaded already");
                return;
            }

            Follow(key, Addressables.LoadSceneAsync(key, isAdditive ? LoadSceneMode.Additive : LoadSceneMode.Single), _scenes, handle =>
                SendToFlutter("sceneLoaded", new JObject { ["key"] = key, ["scene"] = ((SceneInstance)handle.Result).Scene.name }));
        }

        [FlutterMethod("unloadScene")]
        public void UnloadScene(string key)
        {
            var content = Find(_scenes, key);
            if (content == null || _loading.Contains(content))
            {
                Fail(key, "This scene is not loaded");
                return;
            }
            if (FlutterScenes.IsLastScene())
            {
                Fail(key, "The last scene can't be unloaded, load another one first");
                return;
            }

            _scenes.Remove(key);
            FlutterScenes.Unloading.Add(((SceneInstance)content.Handle.Result).Scene);
            Addressables.UnloadSceneAsync(content.Handle).Completed += handle =>
            {
                if (handle.Status == AsyncOperationStatus.Succeeded) SendToFlutter("sceneUnloaded", new JObject { ["key"] = key });
                else Fail(key, GetError(handle));
            };
        }

        /// <summary>Frees the memory of an asset, once nothing else uses it.</summary>
        [FlutterMethod("release")]
        public void Release(string key)
        {
            var asset = Find(_assets, key);
            if (asset == null)
            {
                Fail(key, "This asset is not loaded");
                return;
            }

            var isDone = !_loading.Contains(asset);
            _assets.Remove(key);
            Addressables.Release(asset.Handle);
            SendToFlutter(isDone ? "released" : "canceled", new JObject { ["key"] = key });
        }

        /// <summary>Stops waiting for a load or a download. Unity can't cancel a scene.</summary>
        [FlutterMethod("cancel")]
        public void Cancel(string key)
        {
            var isCanceled = Remove(_downloads) | Remove(_assets);
            if (isCanceled) SendToFlutter("canceled", new JObject { ["key"] = key });

            bool Remove(Dictionary<string, Content> contents)
            {
                var content = Find(contents, key);
                if (content == null || !_loading.Contains(content)) return false;
                contents.Remove(key);
                Addressables.Release(content.Handle);
                return true;
            }
        }

        [FlutterMethod("releaseAll")]
        public void ReleaseAll()
        {
            foreach (var key in new List<string>(_downloads.Keys)) Cancel(key);
            foreach (var key in new List<string>(_assets.Keys)) Release(key);
        }

        [FlutterMethod("getLoaded")]
        public void SendLoadedAssets()
        {
            SendToFlutter("assets", new JObject { ["assets"] = GetKeys(_assets), ["scenes"] = GetKeys(_scenes) });

            JArray GetKeys(Dictionary<string, Content> contents)
            {
                var keys = new JArray();
                foreach (var key in new List<string>(contents.Keys))
                {
                    var content = Find(contents, key);
                    if (content != null && !_loading.Contains(content)) keys.Add(key);
                }
                return keys;
            }
        }

        /// <summary>
        /// Uses files that your app has downloaded itself, for example with a list from flutter_content.json.
        /// Files that are not in the folder still come from the server.
        ///
        /// Only put complete files there. Unity can't tell that a file is broken or still being downloaded,
        /// so download to another folder, check the sha256, and move it after that.
        ///
        /// This sets Addressables.InternalIdTransformFunc, which can only have one function. When your project has its own,
        /// that one stays, and it has to call <see cref="GetCachedPath"/>.
        /// </summary>
        /// <param name="folder">Null to stop using a folder.</param>
        [FlutterMethod("setCacheFolder")]
        public void SetCacheFolder(string folder)
        {
            _cacheFolder = folder;
            UpdateTransform();
        }

        /// <summary>
        /// Returns the file in the folder of setCacheFolder for a url, or the url itself when it isn't there.
        /// Only call this on the main thread.
        /// You only need this when your project sets Addressables.InternalIdTransformFunc itself:
        /// <code>
        /// Addressables.InternalIdTransformFunc = location =>
        /// {
        ///     var path = FlutterAddressables.GetCachedPath(location.InternalId);
        ///     return path.StartsWith("http") ? path + "?token=" + token : path;
        /// };
        /// </code>
        /// </summary>
        public static string GetCachedPath(string url)
        {
            var folder = Instance != null && Instance.isActiveAndEnabled ? Instance._cacheFolder : null;
            if (string.IsNullOrEmpty(folder) || url == null || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return url;

            // Only bundles, a catalog on the server can be newer.
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.AbsolutePath.EndsWith(".bundle")) return url;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return url;
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            // The functions of Path throw an exception for these.
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return url;
            var file = Path.Combine(folder, Path.GetFileName(path));
            return File.Exists(file) ? file : url;
        }

        // Static, so that it still works for a script that kept it after this one is destroyed.
        private static string Transform(IResourceLocation location)
        {
            return GetCachedPath(location.InternalId);
        }

        // Never replaces or calls the function of your project: there is no way to know if that one calls this one too.
        private void UpdateTransform()
        {
            // A second one, which removes itself.
            if (Instance != this) return;
            if (!isActiveAndEnabled || string.IsNullOrEmpty(_cacheFolder))
            {
                RemoveTransform();
                return;
            }

            if (Addressables.InternalIdTransformFunc == null) Addressables.InternalIdTransformFunc = Transform;
            if (Addressables.InternalIdTransformFunc == Transform || _hasWarned) return;
            _hasWarned = true;
            Debug.LogWarning("[FlutterAddressables] Your project sets Addressables.InternalIdTransformFunc itself, so setCacheFolder doesn't. " +
                             "Call FlutterAddressables.GetCachedPath(location.InternalId) in your function to use the files in the folder. " +
                             "You can ignore this when it does that already.");
        }

        private static void RemoveTransform()
        {
            if (Addressables.InternalIdTransformFunc == Transform) Addressables.InternalIdTransformFunc = null;
        }

        /// <summary>Adds the content of another catalog, for example of content you made after the release of your app.</summary>
        [FlutterMethod("loadCatalog")]
        public void LoadCatalog(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                Fail(url, "The url is empty");
                return;
            }

            Addressables.LoadContentCatalogAsync(url, false).Completed += handle =>
            {
                if (handle.Status == AsyncOperationStatus.Succeeded) SendToFlutter("catalogLoaded", new JObject { ["url"] = url });
                else Fail(url, GetError(handle));
                Addressables.Release(handle);
            };
        }

        /// <summary>Checks the server for new content. Do this before you load something.</summary>
        [FlutterMethod("updateCatalogs")]
        public void UpdateCatalogs()
        {
            Addressables.CheckForCatalogUpdates(false).Completed += check =>
            {
                if (check.Status != AsyncOperationStatus.Succeeded)
                {
                    Fail(null, GetError(check));
                    Addressables.Release(check);
                    return;
                }

                var count = check.Result.Count;
                if (count == 0)
                {
                    Addressables.Release(check);
                    SendToFlutter("catalogsUpdated", new JObject { ["count"] = 0 });
                    return;
                }

                Addressables.UpdateCatalogs(check.Result, false).Completed += update =>
                {
                    if (update.Status == AsyncOperationStatus.Succeeded)
                        SendToFlutter("catalogsUpdated", new JObject { ["count"] = count });
                    else Fail(null, GetError(update));
                    Addressables.Release(update);
                    Addressables.Release(check);
                };
            };
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            UpdateTransform();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            // Unity also calls this for a second one, which removes itself.
            if (Instance == this) RemoveTransform();
        }

        // The scenes stay, Addressables frees their files when they are unloaded.
        private void OnDestroy()
        {
            _loading.Clear();
            foreach (var contents in new[] { _downloads, _assets })
            {
                foreach (var content in contents.Values)
                {
                    if (content.Handle.IsValid()) Addressables.Release(content.Handle);
                }
                contents.Clear();
            }
        }

        private static Content Find(Dictionary<string, Content> contents, string key)
        {
            if (key == null || !contents.TryGetValue(key, out var content)) return null;
            if (content.Handle.IsValid()) return content;
            // Addressables releases a scene itself when something else unloads it, like loading a scene that isn't additive.
            contents.Remove(key);
            return null;
        }

        private void Follow(string key, AsyncOperationHandle handle, Dictionary<string, Content> owner, Action<AsyncOperationHandle> onLoaded)
        {
            var content = new Content { Key = key, Handle = handle, Owner = owner, OnLoaded = onLoaded };
            owner[key] = content;
            _loading.Add(content);
        }

        private void Update()
        {
            // The events are only sent later on, so nothing changes this list in the meantime.
            for (var i = 0; i < _loading.Count; i++)
            {
                var content = _loading[i];
                // Released or canceled.
                var isCurrent = Find(content.Owner, content.Key) == content;
                if (isCurrent && !content.Handle.IsDone)
                {
                    SendProgress(content);
                    continue;
                }

                _loading.RemoveAt(i--);
                if (!isCurrent) continue;
                if (content.Handle.Status == AsyncOperationStatus.Succeeded)
                {
                    content.OnLoaded(content.Handle);
                    continue;
                }

                content.Owner.Remove(content.Key);
                var error = GetError(content.Handle);
                Addressables.Release(content.Handle);
                Fail(content.Key, error);
            }
        }

        private void SendProgress(Content content)
        {
            var percent = Mathf.RoundToInt(content.Handle.PercentComplete * 100);
            if (percent == content.SentProgress) return;
            content.SentProgress = percent;
            SendToFlutter("progress", new JObject { ["key"] = content.Key, ["progress"] = percent / 100.0 });
        }

        private void SendLoaded(string key, AsyncOperationHandle handle)
        {
            SendToFlutter("loaded", new JObject { ["key"] = key, ["type"] = handle.Result.GetType().Name });
        }

        private void Fail(string key, string error)
        {
            Debug.LogError($"[FlutterAddressables] '{key}': {error}");
            SendToFlutter("failed", new JObject { ["key"] = key, ["error"] = error });
        }

        private static string GetError(AsyncOperationHandle handle)
        {
            return handle.OperationException?.Message ?? "Unity gives no reason";
        }
    }
}
#endif
