using System;
using System.Diagnostics;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// Sends the log of Unity to Flutter, so you can see it in the Flutter console or in your crash reports.
    ///
    /// Event: log {level, message, stackTrace, skipped}, where level is log, warning or error.
    /// Method: setLevel, with the lowest level that you want, or none.
    /// </summary>
    public class FlutterLogs : FlutterService<FlutterLogs>
    {
        public enum Level
        {
            Log,
            Warning,
            Error,
            None
        }

        [SerializeField] private Level lowestLevel = Level.Warning;
        [Tooltip("A script that logs in every frame would otherwise slow down your app")]
        [SerializeField] private int maxPerSecond = 50;

        [ThreadStatic] private static bool _isSending;

        private readonly object _lock = new object();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _second;
        private int _count;
        private int _skipped;

        protected override void OnEnable()
        {
            base.OnEnable();
            Application.logMessageReceivedThreaded += OnLog;
        }

        protected override void OnDisable()
        {
            Application.logMessageReceivedThreaded -= OnLog;
            base.OnDisable();
        }

        [FlutterMethod("setLevel")]
        public void SetLevel(Level level)
        {
            lowestLevel = level;
        }

        // This can be any thread.
        private void OnLog(string message, string stackTrace, LogType type)
        {
            var level = type == LogType.Log ? Level.Log : type == LogType.Warning ? Level.Warning : Level.Error;
            if (level < lowestLevel) return;
            // Sending can log an error too, now or later on when the batch is sent.
            if (_isSending || FlutterMessageBatcher.IsSending) return;

            int skipped;
            lock (_lock)
            {
                var second = _clock.ElapsedMilliseconds / 1000;
                if (second != _second)
                {
                    _second = second;
                    _count = 0;
                }
                if (++_count > maxPerSecond)
                {
                    _skipped++;
                    return;
                }
                skipped = _skipped;
                _skipped = 0;
            }

            _isSending = true;
            try
            {
                FlutterEvents.Send(nameof(FlutterLogs), "log", new JObject
                {
                    ["level"] = level == Level.Log ? "log" : level == Level.Warning ? "warning" : "error",
                    ["message"] = message,
                    ["stackTrace"] = stackTrace,
                    ["skipped"] = skipped
                });
            }
            finally
            {
                _isSending = false;
            }
        }
    }
}
