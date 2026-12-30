using System;
using UnityEngine.Scripting;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// Lets Flutter call a method with <c>UnityMessage.method</c> or <c>controller.callMethod</c>.
    ///
    /// The method can have no parameter, or one of any type that Newtonsoft.Json can read, or a type like Vector3 or Color.
    /// Use byte[] for a Uint8List.
    /// The script has to extend <see cref="FlutterBehaviour"/>, or call <see cref="FlutterMethods.Register"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// public class Player : FlutterBehaviour
    /// {
    ///     [FlutterMethod]
    ///     void SetSpeed(float speed) { }
    ///
    ///     [FlutterMethod("moveTo", MaxPerSecond = 30)]
    ///     void OnMove(MoveData data) { }
    /// }
    /// </code>
    /// </example>
    // PreserveAttribute keeps the method when Unity strips unused code.
    [AttributeUsage(AttributeTargets.Method)]
    public class FlutterMethodAttribute : PreserveAttribute
    {
        /// <param name="name">The name that Flutter uses, by default the name of the method.</param>
        public FlutterMethodAttribute(string name = null)
        {
            Name = name;
        }

        public string Name { get; }

        /// <summary>
        /// Limits how often the method is called, 0 means no limit.
        /// See <see cref="WhenLimited"/> for what happens to the other calls.
        /// </summary>
        public float MaxPerSecond { get; set; }

        /// <summary>
        /// What to do with calls above <see cref="MaxPerSecond"/>.
        /// Calls that wait are dropped when the script is disabled.
        /// </summary>
        public FlutterMethodLimit WhenLimited { get; set; } = FlutterMethodLimit.KeepLatest;
    }

    public enum FlutterMethodLimit
    {
        /// <summary>Wait, then use the last value. Fits values like a position or volume.</summary>
        KeepLatest,

        /// <summary>Ignore the call. Fits actions like a button press.</summary>
        Drop,

        /// <summary>Wait, then use the first value that came in while waiting.</summary>
        KeepFirst,

        /// <summary>
        /// Wait, and use every value in order. Fits a list of steps that all have to happen.
        /// Calls keep piling up when Flutter sends more than <see cref="FlutterMethodAttribute.MaxPerSecond"/> all the time.
        /// </summary>
        Queue
    }
}
