using System;
using System.Collections;
using System.Collections.Generic;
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
            public readonly Queue<JToken> WaitingArguments = new Queue<JToken>();
            public bool IsWaiting => WaitingArguments.Count > 0;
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

        private class PendingRequest
        {
            public string Id;
            public string Name;
            public float TimeLeft;
            public Action<JToken> OnReply;
            public Action<string> OnError;
        }

        private static readonly List<Target> Targets = new List<Target>();
        private static readonly Dictionary<string, Dictionary<string, Action<JToken>>> Handlers =
            new Dictionary<string, Dictionary<string, Action<JToken>>>();
        private static readonly List<PendingRequest> Requests = new List<PendingRequest>();
        // A late reply from before a restart of Unity must not answer a new request.
        private static readonly string Session = Guid.NewGuid().ToString("N");
        private static int _lastRequest;
        private static readonly List<Call> WaitingCalls = new List<Call>();
        private static readonly Dictionary<Type, List<Method>> MethodCache = new Dictionary<Type, List<Method>>();
        private static FlutterMethods _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Initialize()
        {
            // Static fields can survive a restart of Unity, or play mode without a domain reload.
            Targets.Clear();
            WaitingCalls.Clear();
            Handlers.Clear();
            Requests.Clear();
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
            CreateInstance();
        }

        private static void CreateInstance()
        {
            if (_instance != null) return;

            var owner = new GameObject(GameObjectName);
            DontDestroyOnLoad(owner);
            _instance = owner.AddComponent<FlutterMethods>();
        }

        /// <summary>
        /// Lets Flutter call code that is not in a MonoBehaviour, with the same Dart code as for a method.
        /// It replaces an earlier handler for the same target and method.
        /// </summary>
        /// <example>
        /// <code>
        /// FlutterMethods.AddHandler&lt;float&gt;("Audio", "SetVolume", volume => AudioListener.volume = volume);
        /// </code>
        /// </example>
        public static void AddHandler<T>(string target, string method, Action<T> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            AddHandler(target, method, argument =>
            {
                object value;
                try
                {
                    value = FlutterJson.ToObject(argument, typeof(T));
                }
                catch (Exception e)
                {
                    LogWrongType($"{target}.{method}", typeof(T), argument, e, null);
                    return;
                }
                handler((T)value);
            });
        }

        /// <summary>The same as the other AddHandler, for a method without a parameter.</summary>
        public static void AddHandler(string target, string method, Action handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            AddHandler(target, method, (JToken _) => handler());
        }

        private static void AddHandler(string target, string method, Action<JToken> handler)
        {
            if (string.IsNullOrEmpty(target)) throw new ArgumentException("The name can't be empty", nameof(target));
            if (string.IsNullOrEmpty(method)) throw new ArgumentException("The name can't be empty", nameof(method));

            if (!Handlers.TryGetValue(target, out var methods)) Handlers[target] = methods = new Dictionary<string, Action<JToken>>();
            methods[method] = handler;
            CreateInstance();
        }

        public static void RemoveHandler(string target, string method)
        {
            if (Handlers.TryGetValue(target, out var methods) && methods.Remove(method) && methods.Count == 0) Handlers.Remove(target);
        }

        internal static string AddRequest<T>(string name, Action<T> onReply, Action<string> onError, float timeout)
        {
            CreateInstance();
            var request = new PendingRequest
            {
                Id = $"{Session}-{++_lastRequest}",
                Name = name,
                TimeLeft = timeout,
                OnError = onError ?? (message => Debug.LogError($"[FlutterEvents] {message}"))
            };
            request.OnReply = data =>
            {
                object value;
                try
                {
                    value = FlutterJson.ToObject(data, typeof(T));
                }
                catch (Exception e)
                {
                    request.OnError($"The reply to {name} is not a {typeof(T).Name}: {e.Message}");
                    return;
                }
                onReply((T)value);
            };
            Requests.Add(request);
            return request.Id;
        }

        // Dart calls this for the reply to a request.
        [Preserve]
        private void ReceiveReply(string message)
        {
            string id;
            JToken data;
            try
            {
                var json = FlutterJson.Parse(message);
                id = (string)json["request"];
                data = json["data"];
            }
            catch (Exception e)
            {
                Debug.LogError($"[FlutterEvents] Could not read the reply from Flutter: {e.Message}\n{message}");
                return;
            }

            // It can be too late, or another UnityWidget has replied already.
            var request = Requests.Find(pending => pending.Id == id);
            if (request == null) return;
            Requests.Remove(request);
            request.OnReply(data);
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
                var json = (JObject)FlutterJson.Parse(message);
                targetName = (string)json["target"];
                methodName = (string)json["method"];
                argument = json["argument"];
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

            if (Handlers.TryGetValue(targetName ?? "", out var handlers) && handlers.TryGetValue(methodName ?? "", out var handler))
            {
                found = true;
                try
                {
                    handler(argument);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }

            if (!found) LogNotFound(targetName, methodName, targets);
        }

        private static void Handle(Call call, JToken argument)
        {
            if (call.Method.Interval > 0)
            {
                if (call.IsWaiting || Time.realtimeSinceStartup < call.NextTime)
                {
                    switch (call.Method.Limit)
                    {
                        case FlutterMethodLimit.Drop:
                            return;
                        case FlutterMethodLimit.KeepFirst:
                            if (call.IsWaiting) return;
                            break;
                        case FlutterMethodLimit.KeepLatest:
                            if (call.IsWaiting) call.WaitingArguments.Dequeue();
                            break;
                    }
                    if (!WaitingCalls.Contains(call)) WaitingCalls.Add(call);
                    call.WaitingArguments.Enqueue(argument);
                    return;
                }
                call.NextTime = Time.realtimeSinceStartup + call.Method.Interval;
            }

            Invoke(call, argument);
        }

        private void Update()
        {
            if (Requests.Count > 0) UpdateRequests();
            if (WaitingCalls.Count > 0) UpdateWaitingCalls();
        }

        private static void UpdateRequests()
        {
            // Unity was not running for the whole time after a pause, and neither was the reply.
            var elapsed = Mathf.Min(Time.unscaledDeltaTime, 0.5f);
            foreach (var request in Requests) request.TimeLeft -= elapsed;

            foreach (var request in Requests.Where(request => request.TimeLeft <= 0).ToList())
            {
                Requests.Remove(request);
                try
                {
                    request.OnError($"Flutter did not reply to {request.Name} in time");
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
        }

        private static void UpdateWaitingCalls()
        {
            var now = Time.realtimeSinceStartup;
            foreach (var call in WaitingCalls.Where(call => now >= call.NextTime).ToList())
            {
                // More than one call can fit in a frame, but don't catch up on the time that Unity was paused.
                call.NextTime = Mathf.Max(call.NextTime, now - 0.1f);
                while (call.IsWaiting && now >= call.NextTime)
                {
                    call.NextTime = call.Method.Limit == FlutterMethodLimit.Queue
                        ? call.NextTime + call.Method.Interval
                        : now + call.Method.Interval;
                    Invoke(call, call.WaitingArguments.Dequeue());
                }
                if (!call.IsWaiting) WaitingCalls.Remove(call);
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
                    arguments = new[] { FlutterJson.ToObject(argument, method.ParameterType) };
                }
                catch (Exception e)
                {
                    LogWrongType($"{call.Target.Name}.{method.Name}", method.ParameterType, argument, e, script);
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

        private static void LogWrongType(string name, Type type, JToken argument, Exception e, MonoBehaviour script)
        {
            Debug.LogError($"[FlutterMethod] {name} needs a {type.Name}, " +
                           $"but Flutter sent {argument?.ToString(Formatting.None) ?? "nothing"}: {e.Message}", script);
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

            if (Handlers.TryGetValue(targetName ?? "", out var handlers))
            {
                Debug.LogError($"[FlutterMethod] '{targetName}' has no method '{methodName}'. It has: {string.Join(", ", handlers.Keys)}.");
                return;
            }

            var names = Targets.Select(target => target.Name).Concat(Handlers.Keys).Distinct().ToList();
            Debug.LogError($"[FlutterMethod] There is no active script with the name '{targetName}', so '{methodName}' was not called. " +
                           (names.Count == 0 ? "No scripts are active." : $"Active are: {string.Join(", ", names)}."));
        }
    }
}
