using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Scripting;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// Calls methods with a <see cref="FlutterMethodAttribute"/> for messages from Flutter.
    ///
    /// You normally don't use this directly, extend <see cref="FlutterBehaviour"/> instead.
    /// It exists in the scene once a script has registered, projects that don't use it are not affected.
    /// </summary>
    public class FlutterMethods : MonoBehaviour
    {
        // The Dart code sends its messages to this game object.
        public const string GameObjectName = "FlutterMethods";

        private class Method
        {
            public string Name;
            public MethodInfo Info;
            public Type ParameterType;
            public float Interval;
            public FlutterMethodLimit Limit;
        }

        private class Call
        {
            public Target Target;
            public Method Method;
            public float NextTime;
            public bool IsWaiting;
            public JToken WaitingArgument;
        }

        private class Target
        {
            public MonoBehaviour Script;
            public Func<string> GetName;
            public bool IsRegistered = true;
            public readonly Dictionary<string, Call> Calls = new Dictionary<string, Call>();
            private string _name;

            public string Name
            {
                get
                {
                    try
                    {
                        // A script can also destroy itself during a call.
                        if (Script != null) _name = GetName();
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e, Script);
                    }
                    return _name;
                }
            }
        }

        private static readonly List<Target> Targets = new List<Target>();
        private static readonly List<Call> WaitingCalls = new List<Call>();
        private static readonly Dictionary<Type, List<Method>> MethodCache = new Dictionary<Type, List<Method>>();
        private static FlutterMethods _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Initialize()
        {
            // Static fields can survive a restart of Unity, or play mode without a domain reload.
            Targets.Clear();
            WaitingCalls.Clear();
            _instance = null;
        }

        /// <summary>
        /// Lets Flutter call the methods of a script that can't extend <see cref="FlutterBehaviour"/>.
        /// Call <see cref="Unregister"/> in OnDisable or OnDestroy.
        /// </summary>
        public static void Register(MonoBehaviour script, string name)
        {
            Register(script, () => name);
        }

        internal static void Register(MonoBehaviour script, Func<string> getName)
        {
            if (script == null) throw new ArgumentNullException(nameof(script));

            Unregister(script);

            var target = new Target { Script = script, GetName = getName };
            if (string.IsNullOrEmpty(target.Name)) throw new ArgumentException("The name can't be empty", "name");

            foreach (var method in GetMethods(script.GetType()))
            {
                target.Calls[method.Name] = new Call { Target = target, Method = method };
            }
            Targets.Add(target);

            if (_instance == null)
            {
                var owner = new GameObject(GameObjectName);
                DontDestroyOnLoad(owner);
                _instance = owner.AddComponent<FlutterMethods>();
            }
        }

        public static void Unregister(MonoBehaviour script)
        {
            for (var i = Targets.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(Targets[i].Script, script)) continue;
                Targets[i].IsRegistered = false;
                Targets.RemoveAt(i);
            }
            WaitingCalls.RemoveAll(call => !call.Target.IsRegistered);
        }

        /// <summary>
        /// Describes the mistakes in the use of <see cref="FlutterMethodAttribute"/> in a class.
        /// </summary>
        public static List<string> FindProblems(Type type)
        {
            var problems = new List<string>();
            FindMethods(type, problems);
            return problems;
        }

        private static List<Method> GetMethods(Type type)
        {
            if (MethodCache.TryGetValue(type, out var methods)) return methods;

            var problems = new List<string>();
            methods = FindMethods(type, problems);
            foreach (var problem in problems) Debug.LogError(problem);
            MethodCache[type] = methods;
            return methods;
        }

        private static List<Method> FindMethods(Type type, List<string> problems)
        {
            var methods = new List<Method>();
            var seen = new HashSet<MethodInfo>();

            // GetMethods does not return private methods of a base class, so look at each class.
            for (var current = type; current != null && current != typeof(MonoBehaviour); current = current.BaseType)
            {
                foreach (var info in current.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                                                        BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    var attribute = info.GetCustomAttribute<FlutterMethodAttribute>(true);
                    // An override replaces the method of the base class.
                    if (attribute == null || !seen.Add(info.GetBaseDefinition())) continue;

                    var name = string.IsNullOrEmpty(attribute.Name) ? info.Name : attribute.Name;
                    if (info.IsStatic)
                    {
                        problems.Add($"[FlutterMethod] {current.Name}.{info.Name} is ignored, it can't be static.");
                        continue;
                    }

                    var parameters = info.GetParameters();
                    if (info.ContainsGenericParameters || parameters.Length > 1 ||
                        parameters.Any(parameter => parameter.ParameterType.IsByRef))
                    {
                        problems.Add($"[FlutterMethod] {current.Name}.{info.Name} is ignored, " +
                                     "it can have one parameter at most, and can't be generic or use ref or out.");
                        continue;
                    }

                    if (methods.Any(method => method.Name == name))
                    {
                        problems.Add($"[FlutterMethod] {current.Name}.{info.Name} is ignored, " +
                                     $"{type.Name} has another method with the name '{name}'.");
                        continue;
                    }

                    methods.Add(new Method
                    {
                        Name = name,
                        Info = info,
                        ParameterType = parameters.Length == 0 ? null : parameters[0].ParameterType,
                        Interval = attribute.MaxPerSecond > 0 ? 1 / attribute.MaxPerSecond : 0,
                        Limit = attribute.WhenLimited
                    });
                }
            }

            return methods;
        }

        // Unity calls this for messages from Flutter.
        [Preserve]
        private void Receive(string message)
        {
            string targetName, methodName;
            JToken argument;
            try
            {
                // By default Newtonsoft changes strings that look like a date.
                using (var reader = new JsonTextReader(new StringReader(message)) { DateParseHandling = DateParseHandling.None })
                {
                    var json = JObject.Load(reader);
                    targetName = (string)json["target"];
                    methodName = (string)json["method"];
                    argument = json["argument"];
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[FlutterMethod] Could not read the message from Flutter: {e.Message}\n{message}");
                return;
            }

            // Scripts that were destroyed without calling Unregister.
            Targets.RemoveAll(target => target.Script == null);

            // A method can register or unregister scripts, so go through a copy.
            var targets = Targets.Where(target => target.Name == targetName).ToList();
            var found = false;
            foreach (var target in targets)
            {
                if (!target.Calls.TryGetValue(methodName ?? "", out var call)) continue;
                found = true;
                Handle(call, argument);
            }

            if (!found) LogNotFound(targetName, methodName, targets);
        }

        private static void Handle(Call call, JToken argument)
        {
            if (call.Method.Interval > 0)
            {
                if (call.IsWaiting || Time.realtimeSinceStartup < call.NextTime)
                {
                    if (call.Method.Limit == FlutterMethodLimit.Drop) return;
                    if (!call.IsWaiting) WaitingCalls.Add(call);
                    call.IsWaiting = true;
                    call.WaitingArgument = argument;
                    return;
                }
                call.NextTime = Time.realtimeSinceStartup + call.Method.Interval;
            }

            Invoke(call, argument);
        }

        private void Update()
        {
            if (WaitingCalls.Count == 0) return;

            var now = Time.realtimeSinceStartup;
            foreach (var call in WaitingCalls.Where(call => now >= call.NextTime).ToList())
            {
                WaitingCalls.Remove(call);
                call.IsWaiting = false;
                call.NextTime = now + call.Method.Interval;
                Invoke(call, call.WaitingArgument);
            }
        }

        private static void Invoke(Call call, JToken argument)
        {
            var script = call.Target.Script;
            // An earlier call can have disabled or destroyed this script.
            if (!call.Target.IsRegistered || script == null) return;

            var method = call.Method;
            object[] arguments = null;
            if (method.ParameterType != null)
            {
                try
                {
                    arguments = new[] { Convert(argument, method.ParameterType) };
                }
                catch (Exception e)
                {
                    Debug.LogError($"[FlutterMethod] {call.Target.Name}.{method.Name} needs a {method.ParameterType.Name}, " +
                                   $"but Flutter sent {argument?.ToString(Formatting.None) ?? "nothing"}: {e.Message}", script);
                    return;
                }
            }

            try
            {
                // Like SendMessage, start a method that is a coroutine.
                if (method.Info.Invoke(script, arguments) is IEnumerator coroutine) script.StartCoroutine(coroutine);
            }
            catch (TargetInvocationException e)
            {
                Debug.LogException(e.InnerException ?? e, script);
            }
        }

        private static object Convert(JToken argument, Type type)
        {
            if (type == typeof(JToken)) return argument;
            if (argument == null || argument.Type == JTokenType.Null)
            {
                if (type.IsValueType && Nullable.GetUnderlyingType(type) == null)
                    throw new ArgumentException("null is not allowed");
                return null;
            }
            // Give a script that wants a string the json of other values, like postJsonMessage does.
            if (type == typeof(string) && argument.Type != JTokenType.String) return argument.ToString(Formatting.None);
            return argument.ToObject(type);
        }

        private static void LogNotFound(string targetName, string methodName, List<Target> targets)
        {
            if (targets.Count > 0)
            {
                var methods = targets.SelectMany(target => target.Calls.Keys).Distinct().ToList();
                Debug.LogError($"[FlutterMethod] '{targetName}' has no method '{methodName}'. " +
                               (methods.Count == 0 ? "It has no [FlutterMethod] methods." : $"It has: {string.Join(", ", methods)}."));
                return;
            }

            var names = Targets.Select(target => target.Name).Distinct().ToList();
            Debug.LogError($"[FlutterMethod] There is no active script with the name '{targetName}', so '{methodName}' was not called. " +
                           (names.Count == 0 ? "No scripts are active." : $"Active are: {string.Join(", ", names)}."));
        }
    }
}
