using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using UnityEngine;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// Collects messages for Flutter and sends them together, once per frame.
    ///
    /// Every call from Unity to Flutter has a fixed cost, which adds up when you send many small messages.
    /// Flutter still gets a separate onUnityMessage call for each message, in the order you sent them.
    ///
    /// This needs a version of flutter_unity_widget that has UnityMessageBatcher in Dart.
    /// Older versions pass on a batch as one long message.
    ///
    /// All methods work on every thread. When Unity is unloaded the waiting messages are sent first, and new ones right away.
    /// Some messages arrive when Unity starts again: on Android those from other threads after an unload,
    /// and in Unity 2019.4 all of them, because it can't tell when an unload happens.
    /// </summary>
    /// <example>
    /// <code>
    /// FlutterMessageBatcher.Send("coin collected");
    /// FlutterMessageBatcher.SendLatest("position", transform.position.x.ToString());
    /// </code>
    /// </example>
    public static class FlutterMessageBatcher
    {
        // The Dart code recognizes a batch by this prefix.
        public const string BatchPrefix = "@UnityMessageBatch@";

        private struct QueuedMessage
        {
            public string Key;
            public string Message;
        }

        private static readonly object Lock = new object();
        private static readonly List<QueuedMessage> Queue = new List<QueuedMessage>();
        // Messages that are too large to send in a single frame.
        private static readonly Queue<IEnumerator<string>> Parts = new Queue<IEnumerator<string>>();
        // Kept between batches, so that a batch every frame doesn't leave much for the garbage collector.
        private static readonly StringBuilder Buffer = new StringBuilder();
        private const int MaxBufferSize = 256 * 1024;
        // Null when there is no next frame to wait for: in edit mode, before Unity has started and once it is unloaded.
        private static SynchronizationContext _mainThread;
        private static int _mainThreadId;
        private static bool _flushScheduled;
        [ThreadStatic] private static bool _isSending;

        /// <summary>Whether this thread is sending right now. A log at that time is about the sending itself.</summary>
        internal static bool IsSending => _isSending;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            lock (Lock)
            {
                _mainThread = SynchronizationContext.Current;
                _mainThreadId = Thread.CurrentThread.ManagedThreadId;
                // Static fields can survive a restart of Unity, but what an earlier run has scheduled does not.
                Flush();
                if (Parts.Count > 0) ScheduleFlush();
            }

            Application.quitting -= Stop;
            Application.quitting += Stop;
#if UNITY_2020_1_OR_NEWER
            Application.unloading -= Stop;
            Application.unloading += Stop;
#endif
        }

        // There is no next frame. Scripts can still send messages after this, in OnDisable and OnDestroy.
        private static void Stop()
        {
            lock (Lock)
            {
                while (Parts.Count > 0) AddNextPart();
                Flush();
                _mainThread = null;
            }
        }

        /// <summary>The number of messages that have not been sent yet.</summary>
        public static int PendingCount
        {
            get
            {
                lock (Lock)
                {
                    return Queue.Count + Parts.Count;
                }
            }
        }

        /// <summary>Adds a message to the batch. All of them reach Flutter.</summary>
        public static void Send(string message)
        {
            Add(null, message);
        }

        /// <summary>
        /// Adds a message that replaces a waiting message with the same key.
        ///
        /// Use this for values where only the latest one matters, like a position.
        /// Flutter gets the message without the key.
        /// </summary>
        public static void SendLatest(string key, string message)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            Add(key, message);
        }

        /// <summary>
        /// Sends the waiting messages now.
        ///
        /// Call this before UnityMessageManager.SendMessageToFlutter when that message has to arrive after the batch.
        /// On Android only the main thread can send, on other threads the messages wait for the next frame.
        /// </summary>
        public static void Flush()
        {
            // Keep the lock while sending, so that two threads can't change the order.
            lock (Lock)
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                if (Thread.CurrentThread.ManagedThreadId != _mainThreadId)
                {
                    if (Queue.Count > 0) ScheduleFlush();
                    return;
                }
#endif
                _flushScheduled = false;
                if (Queue.Count == 0) return;

                string message;
                if (Queue.Count == 1)
                {
                    message = Queue[0].Message;
                }
                else
                {
                    message = CreateBatch();
                }

                Queue.Clear();
                _isSending = true;
                try
                {
                    NativeAPI.SendMessageToFlutter(message);
                }
                finally
                {
                    _isSending = false;
                }
            }
        }

        /// <summary>Sends one of the parts in every frame, each part is only created when it is its turn.</summary>
        internal static void SendParts(IEnumerator<string> parts)
        {
            lock (Lock)
            {
                Parts.Enqueue(parts);
                if (_mainThread != null)
                {
                    ScheduleFlush();
                    return;
                }

                while (Parts.Count > 0) AddNextPart();
                Flush();
            }
        }

        private static void AddNextPart()
        {
            var parts = Parts.Peek();
            try
            {
                if (parts.MoveNext())
                {
                    Queue.Add(new QueuedMessage { Message = parts.Current });
                    return;
                }
            }
            catch (Exception e)
            {
                // The other messages still have to be sent.
                Debug.LogException(e);
            }
            Parts.Dequeue();
        }

        private static string CreateBatch()
        {
            Buffer.Append(BatchPrefix);
            using (var writer = new JsonTextWriter(new StringWriter(Buffer, CultureInfo.InvariantCulture)))
            {
                writer.WriteStartArray();
                foreach (var queued in Queue) writer.WriteValue(queued.Message);
                writer.WriteEndArray();
            }

            var message = Buffer.ToString();
            Buffer.Length = 0;
            if (Buffer.Capacity > MaxBufferSize) Buffer.Capacity = 0;
            return message;
        }

        private static void Add(string key, string message)
        {
            lock (Lock)
            {
                if (key != null) Queue.RemoveAll(queued => queued.Key == key);
                Queue.Add(new QueuedMessage { Key = key, Message = message ?? "" });

                if (_mainThread == null) Flush();
                else ScheduleFlush();
            }
        }

        private static void ScheduleFlush()
        {
            if (_mainThread == null || _flushScheduled) return;

            _flushScheduled = true;
            // Unity runs this on the main thread, after every Update.
            _mainThread.Post(_ => FlushFrame(), null);
        }

        private static void FlushFrame()
        {
            lock (Lock)
            {
                if (Parts.Count > 0) AddNextPart();
                Flush();
                if (Parts.Count > 0) ScheduleFlush();
            }
        }
    }
}
