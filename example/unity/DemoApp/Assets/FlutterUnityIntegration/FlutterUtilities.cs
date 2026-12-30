using System;
using System.Collections;
using UnityEngine;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// Small helpers for things that you often need next to a Flutter app.
    /// </summary>
    public static class FlutterUtilities
    {
        /// <summary>
        /// Converts a position on the screen of Unity, in pixels from the bottom left corner,
        /// to one from 0 to 1 from the top left corner. Multiply it with the size of your UnityWidget in Flutter.
        /// </summary>
        public static Vector2 ScreenToFlutter(Vector2 position)
        {
            return new Vector2(position.x / Screen.width, 1 - position.y / Screen.height);
        }

        /// <summary>The opposite of <see cref="ScreenToFlutter"/>.</summary>
        public static Vector2 FlutterToScreen(Vector2 position)
        {
            return new Vector2(position.x * Screen.width, (1 - position.y) * Screen.height);
        }

        /// <summary>
        /// Where an object is in your UnityWidget, from 0 to 1. Use it to show a Flutter widget on top of the object.
        /// This is null when the object is behind the camera.
        /// </summary>
        public static Vector2? WorldToFlutter(Camera camera, Vector3 position)
        {
            var point = camera.WorldToViewportPoint(position);
            if (point.z <= 0) return null;
            // The camera can fill a part of the screen.
            var area = camera.pixelRect;
            return ScreenToFlutter(new Vector2(area.x + point.x * area.width, area.y + point.y * area.height));
        }

        /// <summary>Calls something later. It also works while Time.timeScale is 0.</summary>
        public static Coroutine RunLater(this MonoBehaviour script, float seconds, Action action)
        {
            return script.StartCoroutine(Wait(seconds, action));
        }

        /// <summary>
        /// Calls something until it returns true. It waits twice as long after every attempt,
        /// and calls <paramref name="onFailed"/> after the last one.
        /// </summary>
        public static Coroutine Retry(this MonoBehaviour script, Func<bool> action, int attempts = 5, float seconds = 0.5f, Action onFailed = null)
        {
            return script.StartCoroutine(RunUntilTrue(action, attempts, seconds, onFailed));
        }

        private static IEnumerator Wait(float seconds, Action action)
        {
            yield return new WaitForSecondsRealtime(seconds);
            action();
        }

        private static IEnumerator RunUntilTrue(Func<bool> action, int attempts, float seconds, Action onFailed)
        {
            for (var attempt = 0; attempt < attempts; attempt++)
            {
                if (attempt > 0)
                {
                    yield return new WaitForSecondsRealtime(seconds);
                    seconds *= 2;
                }
                if (action()) yield break;
            }
            onFailed?.Invoke();
        }
    }
}
