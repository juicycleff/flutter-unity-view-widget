package com.xraph.plugin.flutter_unity_widget

import android.annotation.SuppressLint
import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import android.content.Intent
import android.graphics.Color
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.util.Log
import android.view.Choreographer
import android.view.View
import android.view.ViewGroup
import androidx.lifecycle.DefaultLifecycleObserver
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import io.flutter.plugin.common.BinaryMessenger
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel
import io.flutter.plugin.common.MethodChannel.MethodCallHandler
import io.flutter.plugin.platform.PlatformView


@SuppressLint("NewApi")
class FlutterUnityWidgetController(
        private val id: Int,
        private val context: Context?,
        binaryMessenger: BinaryMessenger,
        lifecycleProvider: LifecycleProvider,
        private val options: FlutterUnityWidgetOptions = FlutterUnityWidgetOptions()
) :     PlatformView,
        DefaultLifecycleObserver,
        FlutterUnityWidgetOptionsSink,
        MethodCallHandler,
        UnityEventListener {

    //#region Members
    private val LOG_TAG = "FlutterUnityController"
    private var lifecycleProvider: LifecycleProvider = lifecycleProvider

    private val methodChannel: MethodChannel

    private val container: UnityContainerView
    private val mainHandler = Handler(Looper.getMainLooper())
    private var disposed: Boolean = false
    private var attached: Boolean = false
    private var loadedCallbackPending: Boolean = false

    // Unity can send messages before Dart has a handler on the channel, and those would be lost.
    // They are queued until Dart calls `unity#waitForUnity`. Only used on the main thread.
    private var dartIsListening: Boolean = false
    private val pendingEvents = ArrayDeque<Pair<String, Any?>>()

    init {
        val viewContext = context ?: UnityPlayerUtils.activity
                ?: throw IllegalStateException("A Unity widget needs a context or an activity")

        UnityPlayerUtils.controllers.add(this)

        // set layout view
        container = UnityContainerView(viewContext)
        container.setBackgroundColor(Color.TRANSPARENT)

        // setup method channel
        methodChannel = MethodChannel(binaryMessenger, "plugin.xraph.com/unity_view_$id")
        methodChannel.setMethodCallHandler(this)

        // Set unity listener
        UnityPlayerUtils.addUnityEventListener(this)

        if(UnityPlayerUtils.unityPlayer == null) {
            createPlayer()
            refocusUnity()
        } else if(!UnityPlayerUtils.unityLoaded) {
            createPlayer()
            attachToView()
        } else {
            // attach unity to controller
            attachToView()
        }
    }

    //#endregion

    //#region Flutter Overrides
    override fun getView(): View {
        return container
    }

    override fun dispose() {
        Log.d(LOG_TAG, "this controller disposed")
        UnityPlayerUtils.removeUnityEventListener(this)
        if (disposed) {
            return
        }

        disposed = true
        pendingEvents.clear()
        detachView()

        lifecycleProvider.getLifecycle()?.removeObserver(this)
    }

    override fun onMethodCall(methodCall: MethodCall, result: MethodChannel.Result) {
        when (methodCall.method) {
            "unity#waitForUnity" -> {
                // The player is created together with this controller, so there is nothing to wait for.
                // Dart has set its handler before this call, so events can flow from here.
                result.success(null)
                sendPendingEvents()
            }
            "unity#createPlayer" -> {
                invalidateFrameIfNeeded()
                val created = this.createPlayer()
                refocusUnity()
                result.success(created)
            }
            "unity#isReady" -> {
                result.success(UnityPlayerUtils.unityPlayer != null)
            }
            "unity#isLoaded" -> {
                result.success(UnityPlayerUtils.unityLoaded)
            }
            "unity#isPaused" -> {
                result.success(UnityPlayerUtils.unityPaused)
            }
            "unity#inBackground" -> {
                val state = lifecycleProvider.getLifecycle()?.currentState
                result.success(state == null || !state.isAtLeast(Lifecycle.State.STARTED))
            }
            "unity#postMessage" -> {
                invalidateFrameIfNeeded()
                postMessages(listOf(methodCall.arguments), result)
            }
            "unity#postMessages" -> {
                invalidateFrameIfNeeded()
                postMessages(methodCall.arguments as? List<*>, result)
            }
            "unity#pausePlayer" -> {
                invalidateFrameIfNeeded()
                UnityPlayerUtils.pause()
                result.success(true)
            }
            "unity#openInNativeProcess" -> {
                openNativeUnity()
                result.success(true)
            }
            "unity#resumePlayer" -> {
                invalidateFrameIfNeeded()
                UnityPlayerUtils.resume()
                result.success(true)
            }
            "unity#unloadPlayer" -> {
                invalidateFrameIfNeeded()
                UnityPlayerUtils.unload()
                result.success(true)
            }
            "unity#dispose" -> {
                // destroyUnityViewIfNecessary()
                // if ()
                // dispose()
                result.success(null)
            }
            "unity#silentQuitPlayer" -> {
                UnityPlayerUtils.quitPlayer()
                result.success(true)
            }
            "unity#quitPlayer" -> {
                UnityPlayerUtils.destroyPlayer()
                result.success(true)
            }
            else -> result.notImplemented()
        }
    }
    //#endregion

    //#region Options Override
    override fun setFullscreenEnabled(fullscreenEnabled: Boolean) {
        options.fullscreenEnabled = fullscreenEnabled
    }

    override fun setHideStatusBar(hideStatusBar: Boolean) {
        options.hideStatus = hideStatusBar
    }

    override fun setRunImmediately(runImmediately: Boolean) {
        options.runImmediately = runImmediately
    }

    override fun setUnloadOnDispose(unloadOnDispose: Boolean) {
        options.unloadOnDispose = unloadOnDispose
    }
    //#endregion

    //#region Unity Events
    override fun onMessage(message: String) {
        sendEvent("events#onUnityMessage", message)
    }

    override fun onSceneLoaded(name: String, buildIndex: Int, isLoaded: Boolean, isValid: Boolean) {
        val payload: MutableMap<String, Any> = HashMap()
        payload["name"] = name
        payload["buildIndex"] = buildIndex
        payload["isLoaded"] = isLoaded
        payload["isValid"] = isValid
        sendEvent("events#onUnitySceneLoaded", payload)
    }

    fun onUnityPlayerUnloaded() {
        sendEvent("events#onUnityUnloaded", true)
    }

    private fun onError(code: String, error: Throwable) {
        Log.e(LOG_TAG, code, error)
        sendEvent("events#onUnityError", mapOf(
                "code" to code,
                "message" to (error.message ?: error.toString())))
    }

    /** Can be called from any thread, events reach Dart in the order of these calls. */
    private fun sendEvent(name: String, arguments: Any?) {
        mainHandler.post {
            if (disposed) return@post

            if (dartIsListening) {
                methodChannel.invokeMethod(name, arguments)
                return@post
            }

            if (pendingEvents.size >= MAX_PENDING_EVENTS) {
                Log.w(LOG_TAG, "Too many events before Flutter was ready, dropping the oldest")
                pendingEvents.removeFirst()
            }
            pendingEvents.addLast(Pair(name, arguments))
        }
    }

    private fun sendPendingEvents() {
        dartIsListening = true
        while (pendingEvents.isNotEmpty()) {
            val (name, arguments) = pendingEvents.removeFirst()
            methodChannel.invokeMethod(name, arguments)
        }
    }

    //#endregion

    //#region Lifecycle Overrides
    override fun onCreate(owner: LifecycleOwner) {
        Log.d(LOG_TAG, "onCreate")
        owner.lifecycle.addObserver(this)
    }

    override fun onResume(owner: LifecycleOwner) {
        Log.d(LOG_TAG, "onResume")
        reattachToView()
        if(UnityPlayerUtils.viewStaggered && UnityPlayerUtils.unityLoaded) {
            this.createPlayer()
            refocusUnity()
            UnityPlayerUtils.viewStaggered = false
        }
    }

    override fun onPause(owner: LifecycleOwner) {
        Log.d(LOG_TAG, "onPause")
        UnityPlayerUtils.viewStaggered = true
        UnityPlayerUtils.pause()
    }

    override fun onDestroy(owner: LifecycleOwner) {
        Log.d(LOG_TAG, "onDestroy")
        if (disposed) {
            return
        }

        owner.lifecycle.removeObserver(this)
    }

    //#endregion

    //#region Member Methods
    fun bootstrap() {
        this.lifecycleProvider.getLifecycle()?.addObserver(this)
    }

    private fun openNativeUnity() {
        val activity = getActivity(null)
        if (activity != null) {
            val intent = Intent(getActivity(null)!!.applicationContext, OverrideUnityActivity::class.java)
            intent.flags = Intent.FLAG_ACTIVITY_REORDER_TO_FRONT
            intent.putExtra("fullscreen", options.fullscreenEnabled)
            intent.putExtra("flutterActivity", activity.javaClass)
            activity.startActivityForResult(intent, 1)
        }
    }

    /** Returns whether Unity is running. A failure is reported to the widget's onUnityError. */
    private fun createPlayer(): Boolean {
        try {
            UnityPlayerUtils.createUnityPlayer(object : OnCreateUnityViewCallback {
                override fun onReady() {
                    // attach unity to controller
                    attachToView()
                }
            })
            UnityPlayerUtils.keepAfterUnload(this)
            return true
        } catch (e: Throwable) {
            // Missing or broken native libraries throw an Error, not an Exception.
            onError("UNITY_CREATE_FAILED", e)
            return false
        }
    }

    private fun postMessages(messages: List<*>?, result: MethodChannel.Result) {
        var invalid = 0
        for (item in messages.orEmpty()) {
            val message = item as? Map<*, *>
            val gameObject = message?.get("gameObject") as? String
            val methodName = message?.get("methodName") as? String
            val text = message?.get("message") as? String
            if (gameObject == null || methodName == null || text == null) {
                invalid++
            } else {
                UnityPlayerUtils.postMessage(gameObject, methodName, text)
            }
        }

        if (messages == null || invalid > 0) {
            result.error("INVALID_MESSAGE", "$invalid messages have no gameObject, methodName or message", null)
        } else {
            result.success(true)
        }
    }

    private fun getActivity(context: Context?): Activity? {
        if (UnityPlayerUtils.activity != null) {
            return UnityPlayerUtils.activity
        }

        if (context == null) {
            return UnityPlayerUtils.activity
        } else if (context is ContextWrapper) {
            return if (context is Activity) {
                context
            } else {
                getActivity(context.baseContext)
            }
        }
        return UnityPlayerUtils.activity
    }

    private fun detachView() {
        UnityPlayerUtils.controllers.remove(this)
        methodChannel.setMethodCallHandler(null)

        // Other widgets share the same player, so only the last one may unload it.
        // Unity unloads from its own loop, which does not run while it is paused.
        val unload = options.unloadOnDispose && UnityPlayerUtils.controllers.isEmpty()
        if (unload) {
            UnityPlayerUtils.resume()
            UnityPlayerUtils.unload()
        }
        UnityPlayerUtils.removePlayer(this, pausePlayer = !unload)
    }

    private fun attachToView() {
        val unityView = UnityPlayerUtils.unityView ?: return
        Log.d(LOG_TAG, "Attaching unity to view")

        (unityView.parent as? ViewGroup)?.removeView(unityView)

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.LOLLIPOP) {
            unityView.z = -1f
        }

        // add unity to view
        UnityPlayerUtils.addUnityViewToGroup(container)
        UnityPlayerUtils.focus()
        attached = true
    }

    // DO NOT CHANGE THIS FUNCTION
    private fun refocusUnity() {
        UnityPlayerUtils.resume()
        UnityPlayerUtils.pause()
        UnityPlayerUtils.resume()
    }

    fun reattachToView() {
        val unityView = UnityPlayerUtils.unityView ?: return
        if (unityView.parent != container) {
            this.attachToView()
            sendEvent("events#onViewReattached", null)
        }
        container.requestLayout()
    }

    /// Reference solution to Google Maps implementation
    /// https://github.com/flutter/plugins/blob/b0bfab678f83bebd49e9f9d0a83fe9b40774e853/packages/google_maps_flutter/google_maps_flutter/android/src/main/java/io/flutter/plugins/googlemaps/GoogleMapController.java#L154
    private fun invalidateFrameIfNeeded() {
        if (UnityPlayerUtils.unityPlayer == null || loadedCallbackPending) {
            return
        }

        loadedCallbackPending = false
        postFrameCallback {
            postFrameCallback {
                container.invalidate()
            }
        }
    }

    private fun postFrameCallback(f: Runnable) {
        Choreographer.getInstance()
                .postFrameCallback { f.run() }
    }
    //#endregion

    companion object {
        /** Events held back for a Dart side that is not listening yet. */
        private const val MAX_PENDING_EVENTS = 500
    }
}
