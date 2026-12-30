using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// Tells Flutter what happens to Unity, and lets Flutter change a few settings.
    ///
    /// Events: ready, focus, pause, lowMemory and quitting.
    /// Methods: setFrameRate, setTimeScale, setQuality and getInfo, which is answered with an info event.
    /// </summary>
    public class FlutterApp : FlutterService<FlutterApp>
    {
        private void Start()
        {
            SendToFlutter("ready", GetInfo());
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            Application.lowMemory += OnLowMemory;
            Application.quitting += OnQuitting;
        }

        protected override void OnDisable()
        {
            Application.lowMemory -= OnLowMemory;
            Application.quitting -= OnQuitting;
            base.OnDisable();
        }

        /// <summary>-1 is the default of the platform, which is 30 on phones.</summary>
        [FlutterMethod("setFrameRate")]
        public void SetFrameRate(int framesPerSecond)
        {
            // Unity ignores the frame rate while it waits for the screen.
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = framesPerSecond;
        }

        /// <summary>0 freezes the game, but Unity keeps drawing. Use controller.pause() to stop that as well.</summary>
        [FlutterMethod("setTimeScale")]
        public void SetTimeScale(float scale)
        {
            Time.timeScale = scale;
        }

        /// <summary>The name of a quality level in the project settings.</summary>
        [FlutterMethod("setQuality")]
        public void SetQuality(string level)
        {
            var index = System.Array.IndexOf(QualitySettings.names, level);
            if (index < 0)
            {
                Debug.LogError($"[FlutterApp] There is no quality level '{level}'. There are: {string.Join(", ", QualitySettings.names)}.");
                return;
            }
            QualitySettings.SetQualityLevel(index, true);
        }

        [FlutterMethod("getInfo")]
        public void SendInfo()
        {
            SendToFlutter("info", GetInfo());
        }

        private static JObject GetInfo()
        {
            // Unity can strip the properties of an anonymous type from a release build.
            return new JObject
            {
                ["unityVersion"] = Application.unityVersion,
                ["version"] = Application.version,
                ["platform"] = Application.platform.ToString(),
                ["scene"] = SceneManager.GetActiveScene().name,
                ["isDebug"] = Debug.isDebugBuild,
                ["frameRate"] = Application.targetFrameRate,
                ["timeScale"] = Time.timeScale,
                ["quality"] = QualitySettings.names[QualitySettings.GetQualityLevel()],
                ["width"] = Screen.width,
                ["height"] = Screen.height
            };
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            Send("focus", hasFocus);
        }

        private void OnApplicationPause(bool isPaused)
        {
            Send("pause", isPaused);
        }

        private void Send(string eventName, bool value)
        {
            // Unity also calls these for a script that is disabled.
            if (!isActiveAndEnabled) return;
            SendToFlutter(eventName, value);
            // There is no next frame while Unity is paused.
            FlutterMessageBatcher.Flush();
        }

        private void OnLowMemory()
        {
            SendToFlutter("lowMemory");
        }

        private void OnQuitting()
        {
            SendToFlutter("quitting");
            FlutterMessageBatcher.Flush();
        }
    }
}
