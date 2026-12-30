using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// The json that Flutter and Unity exchange, with support for types like Vector3 and Color.
    ///
    /// Newtonsoft.Json can't write a Vector3 by itself, it also writes properties like normalized and never ends.
    /// Here it is {"x": 1.0, "y": 2.0, "z": 3.0}, and a Color is {"r": 1.0, "g": 1.0, "b": 1.0, "a": 1.0}.
    /// </summary>
    public static class FlutterJson
    {
        // A JsonSerializer can't be used by two threads at the same time.
        [ThreadStatic] private static JsonSerializer _reader;
        [ThreadStatic] private static JsonSerializer _writer;
        [ThreadStatic] private static Func<JsonSerializerSettings> _settings;

        private static void CreateSerializers()
        {
            // Like JsonConvert, use the settings of your project when there are any.
            if (_reader != null && _settings == JsonConvert.DefaultSettings) return;
            _settings = JsonConvert.DefaultSettings;
            _reader = JsonSerializer.CreateDefault();
            _reader.Converters.Add(new UnityTypeConverter());
            _writer = JsonSerializer.CreateDefault();
            _writer.Converters.Add(new UnityTypeConverter());
            // Only here, Newtonsoft reads a list of numbers as bytes by itself, but not with a converter.
            _writer.Converters.Add(new BytesConverter());
        }

        private static JsonSerializer Reader
        {
            get
            {
                CreateSerializers();
                return _reader;
            }
        }

        private static JsonSerializer Writer
        {
            get
            {
                CreateSerializers();
                return _writer;
            }
        }

        public static string Serialize(object value)
        {
            return ToToken(value).ToString(Formatting.None);
        }

        public static T Deserialize<T>(string json)
        {
            return (T)ToObject(Parse(json), typeof(T));
        }

        internal static JToken ToToken(object value)
        {
            return value == null ? JValue.CreateNull() : value as JToken ?? JToken.FromObject(value, Writer);
        }

        internal static JToken Parse(string json)
        {
            // By default Newtonsoft changes strings that look like a date.
            using (var reader = new JsonTextReader(new System.IO.StringReader(json)) { DateParseHandling = DateParseHandling.None })
            {
                return JToken.Load(reader);
            }
        }

        internal static object ToObject(JToken token, Type type)
        {
            if (type == typeof(JToken)) return token;
            if (token == null || token.Type == JTokenType.Null)
            {
                if (type.IsValueType && Nullable.GetUnderlyingType(type) == null)
                    throw new ArgumentException("null is not allowed");
                return null;
            }
            // Give a script that wants a string the json of other values, like postJsonMessage does.
            if (type == typeof(string) && token.Type != JTokenType.String) return token.ToString(Formatting.None);
            // Without a serializer Newtonsoft accepts more for simple types, like "1.5" for a float.
            var simpleType = Nullable.GetUnderlyingType(type) ?? type;
            return simpleType.IsPrimitive || simpleType.IsEnum ? token.ToObject(type) : token.ToObject(type, Reader);
        }

        // The text is the same as without this, but it doesn't change when your script writes to the array later on.
        private class BytesConverter : JsonConverter
        {
            public override bool CanRead => false;

            public override bool CanConvert(Type type)
            {
                return type == typeof(byte[]);
            }

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
            {
                writer.WriteValue(Convert.ToBase64String((byte[])value));
            }

            public override object ReadJson(JsonReader reader, Type type, object existingValue, JsonSerializer serializer)
            {
                throw new NotSupportedException();
            }
        }

        private class UnityTypeConverter : JsonConverter
        {
            public override bool CanConvert(Type type)
            {
                return GetFields(Nullable.GetUnderlyingType(type) ?? type) != null;
            }

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
            {
                var fields = GetFields(value.GetType());
                writer.WriteStartObject();
                for (var i = 0; i < fields.Length; i++)
                {
                    writer.WritePropertyName(fields[i]);
                    Write(writer, value, i);
                }
                writer.WriteEndObject();
            }

            public override object ReadJson(JsonReader reader, Type type, object existingValue, JsonSerializer serializer)
            {
                if (reader.TokenType == JsonToken.Null)
                {
                    if (Nullable.GetUnderlyingType(type) != null) return null;
                    throw new JsonSerializationException($"null is not allowed for a {type.Name}");
                }

                type = Nullable.GetUnderlyingType(type) ?? type;
                var token = JToken.Load(reader);
                if (type == typeof(Color) || type == typeof(Color32))
                {
                    // Also accept the notation of html.
                    if (token.Type == JTokenType.String)
                    {
                        if (!ColorUtility.TryParseHtmlString((string)token, out var color))
                            throw new JsonSerializationException($"'{token}' is not a color");
                        return type == typeof(Color) ? color : (object)(Color32)color;
                    }
                }

                var fields = GetFields(type);
                var values = new double[4];
                var isRequired = true;
                for (var i = 0; i < fields.Length; i++)
                {
                    // A color without alpha is opaque.
                    if (fields[i] == "a")
                    {
                        values[i] = type == typeof(Color32) ? 255 : 1;
                        isRequired = false;
                    }

                    var field = token.Type == JTokenType.Array
                        ? (i < ((JArray)token).Count ? token[i] : null)
                        : (token as JObject)?.GetValue(fields[i], StringComparison.OrdinalIgnoreCase);
                    if (field == null)
                    {
                        if (isRequired) throw new JsonSerializationException($"A {type.Name} needs {string.Join(", ", fields)}");
                        continue;
                    }
                    values[i] = field.ToObject<double>();
                }
                return Create(type, values);
            }

            private static readonly string[] XY = { "x", "y" };
            private static readonly string[] XYZ = { "x", "y", "z" };
            private static readonly string[] XYZW = { "x", "y", "z", "w" };
            private static readonly string[] RGBA = { "r", "g", "b", "a" };

            private static string[] GetFields(Type type)
            {
                if (type == typeof(Vector2) || type == typeof(Vector2Int)) return XY;
                if (type == typeof(Vector3) || type == typeof(Vector3Int)) return XYZ;
                if (type == typeof(Vector4) || type == typeof(Quaternion)) return XYZW;
                if (type == typeof(Color) || type == typeof(Color32)) return RGBA;
                return null;
            }

            private static void Write(JsonWriter writer, object value, int index)
            {
                switch (value)
                {
                    case Vector2 v: writer.WriteValue(v[index]); break;
                    case Vector3 v: writer.WriteValue(v[index]); break;
                    case Vector4 v: writer.WriteValue(v[index]); break;
                    case Quaternion q: writer.WriteValue(q[index]); break;
                    case Vector2Int v: writer.WriteValue(v[index]); break;
                    case Vector3Int v: writer.WriteValue(v[index]); break;
                    case Color c: writer.WriteValue(c[index]); break;
                    case Color32 c: writer.WriteValue(index == 0 ? c.r : index == 1 ? c.g : index == 2 ? c.b : c.a); break;
                }
            }

            private static object Create(Type type, double[] v)
            {
                if (type == typeof(Vector2)) return new Vector2((float)v[0], (float)v[1]);
                if (type == typeof(Vector3)) return new Vector3((float)v[0], (float)v[1], (float)v[2]);
                if (type == typeof(Vector4)) return new Vector4((float)v[0], (float)v[1], (float)v[2], (float)v[3]);
                if (type == typeof(Quaternion)) return new Quaternion((float)v[0], (float)v[1], (float)v[2], (float)v[3]);
                if (type == typeof(Vector2Int)) return new Vector2Int(ToInt(v[0]), ToInt(v[1]));
                if (type == typeof(Vector3Int)) return new Vector3Int(ToInt(v[0]), ToInt(v[1]), ToInt(v[2]));
                if (type == typeof(Color)) return new Color((float)v[0], (float)v[1], (float)v[2], (float)v[3]);
                return new Color32(ToByte(v[0]), ToByte(v[1]), ToByte(v[2]), ToByte(v[3]));
            }

            private static int ToInt(double value)
            {
                return (int)CheckWhole(value, int.MinValue, int.MaxValue);
            }

            private static byte ToByte(double value)
            {
                return (byte)CheckWhole(value, byte.MinValue, byte.MaxValue);
            }

            // A cast would silently turn 1.9 into 1, and 300 into another color.
            private static double CheckWhole(double value, double min, double max)
            {
                if (value >= min && value <= max && Math.Floor(value) == value) return value;
                throw new JsonSerializationException(
                    $"{value.ToString(System.Globalization.CultureInfo.InvariantCulture)} is not a whole number from {min} to {max}");
            }
        }
    }

    /// <summary>
    /// The position, rotation and scale of an object, to send to Flutter or to get as the parameter of a
    /// <see cref="FlutterMethodAttribute"/> method. Flutter can leave out what doesn't have to change.
    /// </summary>
    public class FlutterTransform
    {
        [UnityEngine.Scripting.Preserve]
        public FlutterTransform() { }

        /// <summary>Copies the local values of a transform.</summary>
        public FlutterTransform(Transform transform)
        {
            position = transform.localPosition;
            rotation = transform.localRotation;
            scale = transform.localScale;
        }

        [UnityEngine.Scripting.Preserve] public Vector3? position;
        [UnityEngine.Scripting.Preserve] public Quaternion? rotation;
        [UnityEngine.Scripting.Preserve] public Vector3? scale;

        public void ApplyTo(Transform transform)
        {
            if (position.HasValue) transform.localPosition = position.Value;
            if (rotation.HasValue) transform.localRotation = rotation.Value;
            if (scale.HasValue) transform.localScale = scale.Value;
        }
    }
}
