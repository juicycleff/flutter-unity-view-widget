package com.xraph.plugin.flutter_unity_widget

import android.annotation.SuppressLint
import android.content.Context
import android.view.InputDevice
import android.view.MotionEvent
import android.widget.FrameLayout

/** The view Flutter displays. It holds the Unity view and corrects touches on their way to Unity. */
@SuppressLint("ViewConstructor")
class UnityContainerView(context: Context) : FrameLayout(context) {
    private var gestureDeviceId = -1

    override fun dispatchTouchEvent(event: MotionEvent): Boolean {
        /*
          Flutter creates motion events with deviceId 0 (https://github.com/flutter/flutter/blob/34b454f42dd6f8721dfe43fc7de5d215705b5e52/packages/flutter/lib/src/services/platform_views.dart#L639)
          Unity's new Input System package does not detect those touches, so 0 becomes -1.

          Flutter can also mix its own events with the original ones of Android in a single gesture.
          Unity would see 2 devices, one of which never gets its "up" event, so every event
          of a gesture gets the device that the gesture started with.
        */
        if (event.actionMasked == MotionEvent.ACTION_DOWN) {
            gestureDeviceId = if (event.deviceId == 0) -1 else event.deviceId
        }

        if (event.deviceId == gestureDeviceId) {
            event.source = InputDevice.SOURCE_TOUCHSCREEN
            return super.dispatchTouchEvent(event)
        }

        // The deviceId is immutable. The original belongs to the caller, so it is not recycled here.
        return super.dispatchTouchEvent(
                event.copy(deviceId = gestureDeviceId, source = InputDevice.SOURCE_TOUCHSCREEN))
    }
}
