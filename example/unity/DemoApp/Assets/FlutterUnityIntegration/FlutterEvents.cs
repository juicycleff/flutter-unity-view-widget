using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using CompressionLevel = System.IO.Compression.CompressionLevel;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// Sends events with data to the onUnityEvent callback of the UnityWidget in Flutter.
    ///
    /// A <see cref="FlutterBehaviour"/> has methods like SendToFlutter that fill in the source for you.
    ///
    /// The events go through <see cref="FlutterMessageBatcher"/>, so they arrive once per frame, in order.
    /// Except for <see cref="Request{T}"/> you can use every method on any thread.
    /// </summary>
    /// <example>
    /// <code>
    /// FlutterEvents.Send("Player", "died", new { score = 12, at = transform.position });
    /// </code>
    /// </example>
    public static class FlutterEvents
    {
        // The Dart code recognizes an event by this prefix.
        public const string EventPrefix = "@UnityEvent@";

        // Larger data is spread over several frames, encoding it in one go would make Unity stutter.
        private const int PartSize = 256 * 1024;

        private static readonly Dictionary<string, Dictionary<string, string>> LastValues = new Dictionary<string, Dictionary<string, string>>();
        private static int _lastTransfer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Initialize()
        {
            // Static fields can survive a restart of Unity, but Flutter starts without the old values.
            lock (LastValues)
            {
                LastValues.Clear();
            }
        }

        /// <summary>
        /// Sends an event. The data can be anything that Newtonsoft.Json can write, or a type like Vector3 or Color.
        /// </summary>
        public static void Send(string source, string name, object data = null)
        {
            FlutterMessageBatcher.Send(Create(source, name, data));
        }

        /// <summary>
        /// Sends an event that replaces the previous one when Flutter didn't get that yet.
        /// Use this for something that changes all the time, like a position.
        /// </summary>
        public static void SendLatest(string source, string name, object data)
        {
            FlutterMessageBatcher.SendLatest(GetKey(source, name), Create(source, name, data));
        }

        /// <summary>
        /// Sends only the fields that are different from the previous call, or nothing when all are the same.
        ///
        /// The first time Flutter gets every field. A field that is gone is sent as null.
        /// Call <see cref="ResetChanges"/> when Flutter needs all of them again, for example for a new UnityWidget.
        /// </summary>
        public static void SendChanges(string source, string name, object data)
        {
            CheckNames(source, name);
            if (!(FlutterJson.ToToken(data) is JObject current))
                throw new ArgumentException("The data has to be an object with fields", nameof(data));

            // Compare the text that Flutter gets. JToken.DeepEquals ignores small differences, and json of your own script can change later on.
            var values = new Dictionary<string, string>();
            foreach (var field in current.Properties())
            {
                values[field.Name] = field.Value.ToString(Formatting.None);
            }

            var key = GetKey(source, name);
            // Keep the lock while sending, so that two threads can't change the order.
            lock (LastValues)
            {
                if (!LastValues.TryGetValue(key, out var last))
                {
                    Send(source, name, current);
                    LastValues[key] = values;
                    return;
                }

                var changes = new JObject();
                foreach (var field in current.Properties())
                {
                    if (!last.TryGetValue(field.Name, out var value) || value != values[field.Name]) changes[field.Name] = field.Value.DeepClone();
                }
                foreach (var field in last.Keys)
                {
                    if (!values.ContainsKey(field)) changes[field] = null;
                }
                if (changes.Count == 0) return;

                FlutterMessageBatcher.Send(Create(source, name, changes, "changes"));
                LastValues[key] = values;
            }
        }

        /// <summary>
        /// Makes the next <see cref="SendChanges"/> send every field.
        /// </summary>
        public static void ResetChanges(string source, string name)
        {
            lock (LastValues)
            {
                LastValues.Remove(GetKey(source, name));
            }
        }

        /// <summary>
        /// Sends bytes, which arrive as a Uint8List.
        ///
        /// More than 256 KB is sent in parts, one per frame. Flutter gets a single event after the last part,
        /// other events can arrive before that one.
        /// Compressing takes time as well. It's worth it for text or meshes, but not for a png or jpg.
        /// </summary>
        public static void SendBytes(string source, string name, byte[] data, bool compress = false)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            CheckNames(source, name);

            var type = "bytes";
#if !UNITY_WEBGL || UNITY_EDITOR
            // Flutter can't decompress on web, and the bytes don't leave the browser there.
            if (compress)
            {
                var compressed = Compress(data);
                if (compressed.Length < data.Length)
                {
                    data = compressed;
                    type = "gzip";
                }
            }
#endif

            if (data.Length <= PartSize)
            {
                FlutterMessageBatcher.Send(Create(source, name, Convert.ToBase64String(data), type));
                return;
            }

            // Your script can use the array for something else while the parts are being sent.
            if (type == "bytes") data = (byte[])data.Clone();
            FlutterMessageBatcher.SendParts(CreateParts(source, name, data, type));
        }

        /// <summary>
        /// Asks Flutter something. The onUnityEvent callback answers with event.reply(value).
        ///
        /// Only use this on the main thread, the callbacks run there as well. Exactly one of them is called:
        /// onError when there was no answer in time, or when the answer doesn't fit your type.
        /// The time that Unity is paused doesn't count, and none is called when Unity is unloaded before the answer.
        /// </summary>
        public static void Request<T>(string source, string name, object data, Action<T> onReply,
            Action<string> onError = null, float timeout = 10)
        {
            if (onReply == null) throw new ArgumentNullException(nameof(onReply));

            // Create the message first, that fails when the data can't be written.
            var json = CreateObject(source, name, data);
            json["request"] = FlutterMethods.AddRequest($"{source}.{name}", onReply, onError, timeout);
            FlutterMessageBatcher.Send(EventPrefix + json.ToString(Formatting.None));
        }

        private static IEnumerator<string> CreateParts(string source, string name, byte[] data, string type)
        {
            var transfer = System.Threading.Interlocked.Increment(ref _lastTransfer);
            var parts = (data.Length + PartSize - 1) / PartSize;
            for (var part = 0; part < parts; part++)
            {
                var start = part * PartSize;
                var json = CreateObject(source, name,
                    Convert.ToBase64String(data, start, Math.Min(PartSize, data.Length - start)));
                json["type"] = type;
                json["transfer"] = transfer;
                json["part"] = part;
                json["parts"] = parts;
                yield return EventPrefix + json.ToString(Formatting.None);
            }
        }

        private static string Create(string source, string name, object data, string type = null)
        {
            var json = CreateObject(source, name, data);
            if (type != null) json["type"] = type;
            return EventPrefix + json.ToString(Formatting.None);
        }

        private static JObject CreateObject(string source, string name, object data)
        {
            CheckNames(source, name);

            var json = new JObject { ["source"] = source, ["name"] = name };
            // Json can only be part of one object, so leave the json of your script alone.
            if (data != null) json["data"] = data is JToken token ? token.DeepClone() : FlutterJson.ToToken(data);
            return json;
        }

        private static void CheckNames(string source, string name)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (name == null) throw new ArgumentNullException(nameof(name));
        }

        private static string GetKey(string source, string name)
        {
            return $"{source.Length}:{source}.{name}";
        }

        private static byte[] Compress(byte[] data)
        {
            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, CompressionLevel.Fastest, true))
                {
                    gzip.Write(data, 0, data.Length);
                }
                return output.ToArray();
            }
        }
    }
}
