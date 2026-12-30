using System;
using UnityEngine;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// A MonoBehaviour with methods that Flutter can call, see <see cref="FlutterMethodAttribute"/>.
    /// It can also send events to the onUnityEvent callback in Flutter, see <see cref="FlutterEvents"/>.
    ///
    /// Flutter can reach it while it is enabled. When you need OnEnable or OnDisable yourself,
    /// override them and call the base method.
    /// </summary>
    public abstract class FlutterBehaviour : MonoBehaviour
    {
        /// <summary>
        /// The name that Flutter uses for this script, by default the name of the game object.
        /// When several scripts have the same name, all of them are called.
        /// </summary>
        protected virtual string FlutterName => gameObject.name;

        /// <summary>
        /// Creates a game object with this script that stays when another scene is loaded.
        ///
        /// Flutter can reach your script from the start with this, without adding it to a scene:
        /// <code>
        /// [RuntimeInitializeOnLoadMethod]
        /// static void Initialize() => Create&lt;Inventory&gt;("Inventory");
        /// </code>
        /// </summary>
        public static T Create<T>(string name = null) where T : FlutterBehaviour
        {
            var owner = new GameObject(name ?? typeof(T).Name);
            DontDestroyOnLoad(owner);
            return owner.AddComponent<T>();
        }

        protected virtual void OnEnable()
        {
            // The game object can get another name later on.
            FlutterMethods.Register(this, () => FlutterName);
        }

        protected virtual void OnDisable()
        {
            FlutterMethods.Unregister(this);
        }

        /// <inheritdoc cref="FlutterEvents.Send"/>
        protected void SendToFlutter(string eventName, object data = null)
        {
            FlutterEvents.Send(FlutterName, eventName, data);
        }

        /// <inheritdoc cref="FlutterEvents.SendLatest"/>
        protected void SendLatestToFlutter(string eventName, object data)
        {
            FlutterEvents.SendLatest(FlutterName, eventName, data);
        }

        /// <inheritdoc cref="FlutterEvents.SendChanges"/>
        protected void SendChangesToFlutter(string eventName, object data)
        {
            FlutterEvents.SendChanges(FlutterName, eventName, data);
        }

        /// <inheritdoc cref="FlutterEvents.ResetChanges"/>
        protected void ResetChangesToFlutter(string eventName)
        {
            FlutterEvents.ResetChanges(FlutterName, eventName);
        }

        /// <inheritdoc cref="FlutterEvents.SendBytes"/>
        protected void SendBytesToFlutter(string eventName, byte[] data, bool compress = false)
        {
            FlutterEvents.SendBytes(FlutterName, eventName, data, compress);
        }

        /// <inheritdoc cref="FlutterEvents.Request{T}"/>
        /// <remarks>The callbacks are not called when this script is destroyed before there is a reply.</remarks>
        protected void RequestFromFlutter<T>(string eventName, object data, Action<T> onReply,
            Action<string> onError = null, float timeout = 10)
        {
            if (onReply == null) throw new ArgumentNullException(nameof(onReply));

            FlutterEvents.Request<T>(FlutterName, eventName, data,
                value => { if (this != null) onReply(value); },
                error =>
                {
                    if (this == null) return;
                    if (onError != null) onError(error);
                    else Debug.LogError($"[FlutterEvents] {error}", this);
                }, timeout);
        }
    }
}
