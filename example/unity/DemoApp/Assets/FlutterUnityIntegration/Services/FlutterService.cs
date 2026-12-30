using UnityEngine;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// A script of which there is only one, that stays when another scene is loaded.
    ///
    /// None of these exist until you add one: with 'Flutter > Add to Scene' in the menu of Unity,
    /// or with <see cref="Create"/>. Flutter uses the name of the class, like 'FlutterScenes'.
    /// </summary>
    public abstract class FlutterService<T> : FlutterBehaviour where T : FlutterService<T>
    {
        /// <summary>Null when you haven't added one.</summary>
        public static T Instance { get; private set; }

        protected override string FlutterName => typeof(T).Name;

        /// <summary>Returns the existing one, or adds it.</summary>
        public static T Create()
        {
            return Instance != null ? Instance : Create<T>(typeof(T).Name);
        }

        protected virtual void Awake()
        {
            if (Instance != null && Instance != this)
            {
                // The scene with this script is loaded again. A disabled script is never registered.
                enabled = false;
                Destroy(this);
                return;
            }

            Instance = (T)this;
            transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
        }
    }
}
