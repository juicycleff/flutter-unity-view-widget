package com.xraph.plugin.flutter_unity_widget

import android.annotation.SuppressLint
import android.app.Activity
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.util.Log
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.widget.FrameLayout
import com.unity3d.player.IUnityPlayerLifecycleEvents
import com.unity3d.player.UnityPlayer
import java.util.concurrent.CopyOnWriteArraySet


class UnityPlayerUtils {

    companion object {
        private const val LOG_TAG = "UnityPlayerUtils"

        var controllers: ArrayList<FlutterUnityWidgetController> = ArrayList()
        var unityPlayer: UnityPlayer? = null
            private set

        /** The view of [unityPlayer]. Up to Unity 2022 that is the player itself. */
        var unityView: FrameLayout? = null
            private set
        var activity: Activity? = null
        var prevActivityRequestedOrientation: Int? = null

        var options: FlutterUnityWidgetOptions = FlutterUnityWidgetOptions()

        var unityPaused: Boolean = false
        var unityLoaded: Boolean = false
        var viewStaggered: Boolean = false

        // The widgets that an unload is for. It finishes later on, and before that a new widget, or
        // one that calls create(), can need Unity again. Those are not in this list.
        // Only used on the main thread.
        private var unloadingControllers: List<FlutterUnityWidgetController>? = null

        private val mUnityEventListeners = CopyOnWriteArraySet<UnityEventListener>()
        private val mainHandler = Handler(Looper.getMainLooper())

        // The player outlives the widget that created it, so its events go to every widget.
        private val lifecycleEvents = object : IUnityPlayerLifecycleEvents {
            override fun onUnityPlayerUnloaded() {
                Log.d(LOG_TAG, "onUnityPlayerUnloaded")
                mainHandler.post { onUnloaded() }
            }

            override fun onUnityPlayerQuitted() {
                Log.d(LOG_TAG, "onUnityPlayerQuitted")
                unityLoaded = false
            }
        }

        private fun onUnloaded() {
            // Without unload() it was a Unity script that did this, for every widget.
            val affected = unloadingControllers ?: controllers.toList()
            val restart = unityPlayer != null && controllers.any { it !in affected }
            unloadingControllers = null

            unityLoaded = restart
            for (controller in affected) {
                if (controller in controllers) controller.onUnityPlayerUnloaded()
            }
            if (restart) {
                resume()
                pause()
                resume()
            }
        }

        /** Call this when a widget needs Unity, also if it is being unloaded right now. */
        fun keepAfterUnload(controller: FlutterUnityWidgetController) {
            unloadingControllers = unloadingControllers?.minus(controller)
        }

        private val attachListener = object : View.OnAttachStateChangeListener {
            override fun onViewAttachedToWindow(view: View) {
                resume()
                pause()
                resume()
            }

            override fun onViewDetachedFromWindow(view: View) {
                // todo: fix more than one unity view, don't add to background.
            }
        }

        fun focus() {
            val player = unityPlayer ?: return
            val view = unityView ?: return
            try {
                player.windowFocusChanged(view.requestFocus())
                resume()
            } catch (e: Exception) {
                Log.e(LOG_TAG, e.toString())
            }
        }

        /**
         * Create a new unity player with callback. Throws if Unity can't be started.
         */
        @SuppressLint("NewApi")
        fun createUnityPlayer(callback: OnCreateUnityViewCallback?) {
            val currentActivity = activity ?: throw IllegalStateException("Unity activity is null")

            val currentView = unityView
            if (unityPlayer != null && currentView != null) {
                unityLoaded = true
                currentView.bringToFront()
                currentView.requestLayout()
                currentView.invalidate()
                focus()
                callback?.onReady()
                return
            }

            val player = UnityPlayerCompat.createPlayer(currentActivity, lifecycleEvents)
            val view = UnityPlayerCompat.getView(player)
            view.addOnAttachStateChangeListener(attachListener)
            unityPlayer = player
            unityView = view

            // Assign mUnityPlayer in the Activity, see FlutterUnityActivity.kt for more details
            if (currentActivity is FlutterUnityActivity) {
                currentActivity.mUnityPlayer = (player as java.lang.Object?)
            } else if (currentActivity is IFlutterUnityActivity) {
                currentActivity.setUnityPlayer(player as java.lang.Object?)
            } else {
                Log.w(LOG_TAG, "Could not set mUnityPlayer in activity")
            }

            unityLoaded = true

            if (!options.fullscreenEnabled) {
                currentActivity.window.addFlags(WindowManager.LayoutParams.FLAG_FORCE_NOT_FULLSCREEN)
                currentActivity.window.clearFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN)
            } else {
                currentActivity.window.clearFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN)
            }

            focus()
            callback?.onReady()
        }

        fun postMessage(gameObject: String, methodName: String, message: String) {
            // Unity's native code is only there once the player has been created.
            if (unityPlayer == null) {
                Log.w(LOG_TAG, "Unity is not running, dropped a message for $gameObject.$methodName")
                return
            }
            UnityPlayer.UnitySendMessage(gameObject, methodName, message)
        }

        fun pause() {
            val player = unityPlayer ?: return
            try {
                player.pause()
                unityPaused = true
            } catch (e: Exception) {
                Log.e(LOG_TAG, e.toString())
            }
        }

        fun resume() {
            val player = unityPlayer ?: return
            try {
                player.resume()
                unityPaused = false
            } catch (e: Exception) {
                Log.e(LOG_TAG, e.toString())
            }
        }

        fun unload() {
            val player = unityPlayer ?: return
            try {
                player.unload()
                unityLoaded = false
                unloadingControllers = controllers.toList()
            } catch (e: Exception) {
                Log.e(LOG_TAG, e.toString())
            }
        }

        fun quitPlayer() {
            val player = unityPlayer ?: return
            forgetPlayer()
            try {
                UnityPlayerCompat.quit(player)
            } catch (e: Throwable) {
                Log.e(LOG_TAG, e.toString())
            }
        }

        fun destroyPlayer() {
            val player = unityPlayer ?: return
            forgetPlayer()
            player.destroy()
        }

        /** A player that has quit can't be used again. */
        private fun forgetPlayer() {
            unityView?.let { view ->
                view.removeOnAttachStateChangeListener(attachListener)
                (view.parent as? ViewGroup)?.removeView(view)
            }
            unityPlayer = null
            unityView = null
            unityLoaded = false
            unityPaused = false
            unloadingControllers = null
        }

        /**
         * Invoke by unity C#
         */
        @JvmStatic
        fun onUnitySceneLoaded(name: String, buildIndex: Int, isLoaded: Boolean, isValid: Boolean) {
            for (listener in mUnityEventListeners) {
                try {
                    listener.onSceneLoaded(name, buildIndex, isLoaded, isValid)
                } catch (e: Exception) {
                    e.message?.let { Log.e(LOG_TAG, it) }
                }
            }
        }

        /**
         * Invoke by unity C#
         */
        @JvmStatic
        fun onUnityMessage(message: String) {
            for (listener in mUnityEventListeners) {
                try {
                    listener.onMessage(message)
                } catch (e: Exception) {
                    e.message?.let { Log.e(LOG_TAG, it) }
                }
            }
        }

        fun addUnityEventListener(listener: UnityEventListener) {
            mUnityEventListeners.add(listener)
        }

        fun removeUnityEventListener(listener: UnityEventListener) {
            mUnityEventListeners.remove(listener)
        }

        private fun shakeActivity() {
            unityPlayer?.windowFocusChanged(true)
            if (prevActivityRequestedOrientation != null) {
                activity?.requestedOrientation = prevActivityRequestedOrientation!!
            }
        }

        /**
         * Take the Unity view out of a widget that is going away, and give it to another widget
         * if there is one.
         */
        fun removePlayer(controller: FlutterUnityWidgetController, pausePlayer: Boolean = true) {
            val view = unityView ?: return
            val container = controller.getView()
            if (view.parent != container) return

            if (controllers.isEmpty()) {
                (container as ViewGroup).removeView(view)
                if (pausePlayer) {
                    pause()
                }
                shakeActivity()
            } else {
                controllers[controllers.size - 1].reattachToView()
            }
        }

        fun reset() {
            unityLoaded = false
        }

        fun addUnityViewToGroup(group: ViewGroup) {
            val view = unityView ?: return
            val layoutParams = FrameLayout.LayoutParams(FrameLayout.LayoutParams.WRAP_CONTENT, FrameLayout.LayoutParams.WRAP_CONTENT)
            group.addView(view, layoutParams)
        }

        fun addUnityViewToBackground() {
            val view = unityView ?: return
            val currentActivity = activity ?: return
            (view.parent as? ViewGroup)?.removeView(view)
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.LOLLIPOP) {
                view.z = -1f
            }
            val layoutParams = ViewGroup.LayoutParams(1, 1)
            currentActivity.addContentView(view, layoutParams)
        }
    }
}
