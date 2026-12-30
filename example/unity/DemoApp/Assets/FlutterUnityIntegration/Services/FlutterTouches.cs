using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FlutterUnityIntegration
{
    /// <summary>
    /// Tells Flutter where the user touches Unity.
    ///
    /// Events: began, moved, ended and canceled, each with {finger, x, y, target}. The position goes from 0 to 1,
    /// with 0, 0 in the top left corner, so in Flutter you multiply it with the size of your UnityWidget.
    /// The moved event is sent once per frame for every finger, and only when it did move.
    ///
    /// Extend this class and override <see cref="FindTarget"/> to also send what was touched.
    /// It needs the old input manager, use 'Input Manager (Old)' or 'Both' in the player settings.
    /// </summary>
    public class FlutterTouches : FlutterService<FlutterTouches>
    {
        /// <summary>For example the name of the object that a Physics.Raycast finds. By default this is null.</summary>
        protected virtual string FindTarget(Vector2 screenPosition)
        {
            return null;
        }

#if ENABLE_LEGACY_INPUT_MANAGER || !UNITY_2019_3_OR_NEWER
        private Vector3 _mouse;

        private void Update()
        {
            for (var i = 0; i < Input.touchCount; i++)
            {
                var touch = Input.GetTouch(i);
                switch (touch.phase)
                {
                    case TouchPhase.Began: Send("began", touch.fingerId, touch.position); break;
                    case TouchPhase.Moved: Send("moved", touch.fingerId, touch.position); break;
                    case TouchPhase.Ended: Send("ended", touch.fingerId, touch.position); break;
                    case TouchPhase.Canceled: Send("canceled", touch.fingerId, touch.position); break;
                }
            }

            // Unity also simulates a mouse for the first finger.
            if (Input.touchCount > 0 || Input.touchSupported && Application.isMobilePlatform || !Input.mousePresent) return;
            // A click can begin and end in the same frame, and so can the end of one and the begin of the next.
            var isDown = Input.GetMouseButton(0);
            var isEnded = Input.GetMouseButtonUp(0);
            if (isEnded && isDown) Send("ended", 0, Input.mousePosition);
            if (Input.GetMouseButtonDown(0)) Send("began", 0, Input.mousePosition);
            else if (isDown && Input.mousePosition != _mouse) Send("moved", 0, Input.mousePosition);
            if (isEnded && !isDown) Send("ended", 0, Input.mousePosition);
            _mouse = Input.mousePosition;
        }

        private void Send(string eventName, int finger, Vector2 position)
        {
            var point = FlutterUtilities.ScreenToFlutter(position);
            SendToFlutter(eventName, new JObject
            {
                ["finger"] = finger,
                ["x"] = point.x,
                ["y"] = point.y,
                ["target"] = FindTarget(position)
            });
        }
#else
        private void Start()
        {
            Debug.LogError("[FlutterTouches] This needs 'Input Manager (Old)' or 'Both' in 'Player settings > Active Input Handling'.");
        }
#endif
    }
}
