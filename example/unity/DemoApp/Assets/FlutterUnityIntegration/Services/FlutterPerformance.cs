using System;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Profiling;
#if UNITY_2020_2_OR_NEWER
using Unity.Profiling;
#endif

namespace FlutterUnityIntegration
{
    /// <summary>
    /// Measures how well Unity runs, for Flutter and on the screen.
    ///
    /// Methods: start, with the seconds between two reports (or nothing for the current value), stop, reset,
    /// getStats, showOverlay with true or false, and setWarning with a number of frames per second (0 is off).
    ///
    /// Events: stats, with the fields of <see cref="Stats"/>, slow when the frame rate drops below the warning,
    /// and recovered when it is back.
    /// </summary>
    public class FlutterPerformance : FlutterService<FlutterPerformance>
    {
        public class Stats
        {
            /// <summary>The average since the previous report.</summary>
            public float fps;
            /// <summary>The report with the lowest and the highest frame rate, since the start or a reset.</summary>
            public float minFps;
            public float maxFps;
            /// <summary>The average since the start or a reset.</summary>
            public float averageFps;
            public float frameMs;
            /// <summary>The slowest frame since the previous report. This is what you notice as a stutter.</summary>
            public float worstFrameMs;
            /// <summary>Used by Unity itself, for things like textures and meshes.</summary>
            public float unityMemoryMB;
            /// <summary>Used by your scripts.</summary>
            public float scriptMemoryMB;
            /// <summary>Null when Unity doesn't have these, which is normal for a release build.</summary>
            public long? drawCalls;
            public long? triangles;
        }

        [Tooltip("Start measuring right away, without waiting for Flutter")]
        [SerializeField] private bool startOnAwake;
        [Tooltip("The number of seconds between two reports")]
        [SerializeField] private float interval = 1;
        [Tooltip("Send a slow event below this number of frames per second, 0 is off")]
        [SerializeField] private float warnBelowFps;
        [SerializeField] private bool overlay;

        /// <summary>The latest report, null when there is none yet.</summary>
        public Stats Latest { get; private set; }

        private bool _isRunning;
        // It was running when this script was disabled.
        private bool _continue;
        // What Flutter knows, so this also stays after a stop.
        private bool _isSlow;
        private bool _skipFrame;
        private int _frames;
        private float _time;
        private float _worstFrame;
        private long _totalFrames;
        private double _totalTime;
        private float _minFps;
        private float _maxFps;
        private Overlay _overlay;

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this) return;
            if (overlay) ShowOverlay(true);
            if (startOnAwake) Begin();
        }

        [FlutterMethod("start")]
        public void Begin(float? seconds = null)
        {
            if (seconds.HasValue) interval = Mathf.Max(0.1f, seconds.Value);
            if (_isRunning) return;
            _isRunning = true;
            ResetStats();
            StartRecorders();
        }

        [FlutterMethod("stop")]
        public void Stop()
        {
            _isRunning = false;
            _continue = false;
            StopRecorders();
        }

        [FlutterMethod("reset")]
        public void ResetStats()
        {
            _totalFrames = 0;
            _totalTime = 0;
            _minFps = float.MaxValue;
            _maxFps = 0;
            Latest = null;
            StartReport();
            // The current frame started before this.
            _skipFrame = true;
        }

        /// <summary>Sends the latest report again, or null when there is none.</summary>
        [FlutterMethod("getStats")]
        public void SendStats()
        {
            SendToFlutter("stats", Latest);
        }

        [FlutterMethod("setWarning")]
        public void SetWarning(float framesPerSecond)
        {
            // The next report compares with this, and sends an event if that makes a difference.
            warnBelowFps = framesPerSecond;
        }

        [FlutterMethod("showOverlay")]
        public void ShowOverlay(bool show)
        {
            if (show && _overlay == null)
            {
                _overlay = gameObject.AddComponent<Overlay>();
                _overlay.Owner = this;
            }
            else if (!show && _overlay != null)
            {
                Destroy(_overlay);
                _overlay = null;
            }
            if (show) Begin();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            if (_continue) Begin();
            _continue = false;
        }

        protected override void OnDisable()
        {
            var isRunning = _isRunning;
            Stop();
            _continue = isRunning;
            base.OnDisable();
        }

        private void OnApplicationPause(bool isPaused)
        {
            // The time that Unity was paused is not a slow frame.
            _skipFrame = true;
        }

        private void Update()
        {
            if (!_isRunning) return;
            if (_skipFrame)
            {
                _skipFrame = false;
                return;
            }

            var frame = Time.unscaledDeltaTime;
            _frames++;
            _time += frame;
            _worstFrame = Mathf.Max(_worstFrame, frame);
            if (_time < interval) return;

            Report();
            StartReport();
        }

        private void StartReport()
        {
            _frames = 0;
            _time = 0;
            _worstFrame = 0;
        }

        private void Report()
        {
            var fps = _frames / _time;
            _totalFrames += _frames;
            _totalTime += _time;
            _minFps = Mathf.Min(_minFps, fps);
            _maxFps = Mathf.Max(_maxFps, fps);

            Latest = new Stats
            {
                fps = Round(fps),
                minFps = Round(_minFps),
                maxFps = Round(_maxFps),
                averageFps = Round((float)(_totalFrames / _totalTime)),
                frameMs = Round(_time / _frames * 1000),
                worstFrameMs = Round(_worstFrame * 1000),
                unityMemoryMB = ToMB(Profiler.GetTotalAllocatedMemoryLong()),
                scriptMemoryMB = ToMB(GC.GetTotalMemory(false)),
                drawCalls = GetDrawCalls(),
                triangles = GetTriangles()
            };
            SendToFlutter("stats", Latest);

            var isSlow = warnBelowFps > 0 && fps < warnBelowFps;
            if (isSlow == _isSlow) return;
            _isSlow = isSlow;
            SendToFlutter(isSlow ? "slow" : "recovered", new JObject { ["fps"] = Latest.fps, ["warnBelowFps"] = warnBelowFps });
        }

        private static float Round(float value)
        {
            return Mathf.Round(value * 100) / 100;
        }

        private static float ToMB(long bytes)
        {
            return Round(bytes / 1024f / 1024f);
        }

#if UNITY_2020_2_OR_NEWER
        private ProfilerRecorder _drawCalls;
        private ProfilerRecorder _triangles;

        private void StartRecorders()
        {
            _drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            _triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        }

        private void StopRecorders()
        {
            _drawCalls.Dispose();
            _triangles.Dispose();
        }

        private long? GetDrawCalls()
        {
            return _drawCalls.Valid ? _drawCalls.LastValue : (long?)null;
        }

        private long? GetTriangles()
        {
            return _triangles.Valid ? _triangles.LastValue : (long?)null;
        }
#else
        private static void StartRecorders() { }
        private static void StopRecorders() { }
        private static long? GetDrawCalls() => null;
        private static long? GetTriangles() => null;
#endif

        // A script with OnGUI costs time in every frame, so it only exists while you use it.
        private class Overlay : MonoBehaviour
        {
            public FlutterPerformance Owner;
            private GUIStyle _style;

            private void OnGUI()
            {
                var stats = Owner.Latest;
                if (stats == null) return;

                if (_style == null) _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft };
                _style.fontSize = Mathf.Max(12, Screen.height / 50);
                var text = new GUIContent($"{stats.fps:0} fps ({stats.minFps:0} to {stats.maxFps:0})\n" +
                                          $"{stats.frameMs:0.0} ms, worst {stats.worstFrameMs:0.0} ms\n" +
                                          $"{stats.unityMemoryMB:0} MB + {stats.scriptMemoryMB:0} MB scripts" +
                                          (stats.drawCalls.HasValue ? $"\n{stats.drawCalls} draw calls" : ""));
                var size = _style.CalcSize(text);
                GUI.Box(new Rect(Screen.safeArea.x + 8, Screen.height - Screen.safeArea.yMax + 8, size.x, size.y), text, _style);
            }
        }
    }
}
