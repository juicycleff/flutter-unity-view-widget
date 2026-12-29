using UnityEngine;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// A MonoBehaviour with methods that Flutter can call, see <see cref="FlutterMethodAttribute"/>.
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

        protected virtual void OnEnable()
        {
            // The game object can get another name later on.
            FlutterMethods.Register(this, () => FlutterName);
        }

        protected virtual void OnDisable()
        {
            FlutterMethods.Unregister(this);
        }
    }
}
