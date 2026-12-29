package com.xraph.plugin.flutter_unity_widget

import android.app.Activity
import android.content.Context
import android.widget.FrameLayout
import com.unity3d.player.IUnityPlayerLifecycleEvents
import com.unity3d.player.UnityPlayer
import java.lang.reflect.InvocationTargetException

/**
 * Hides the differences between the Java API of Unity 2019 - 2022 and that of Unity 2023 / Unity 6.
 *
 * Until Unity 2022 `UnityPlayer` is a FrameLayout that can be created directly.
 * Since Unity 2023 it is an abstract class that is not a view. `UnityPlayerForActivityOrService`
 * has to be created instead, and the view comes from `getFrameLayout()`.
 *
 * Everything that exists in only one of the two is called with reflection,
 * so that the plugin compiles against both.
 */
internal object UnityPlayerCompat {
    private const val UNITY_6_PLAYER = "com.unity3d.player.UnityPlayerForActivityOrService"

    fun createPlayer(activity: Activity, events: IUnityPlayerLifecycleEvents): UnityPlayer {
        val playerClass = try {
            Class.forName(UNITY_6_PLAYER, true, UnityPlayer::class.java.classLoader)
        } catch (e: ClassNotFoundException) {
            UnityPlayer::class.java
        }

        try {
            return playerClass
                    .getConstructor(Context::class.java, IUnityPlayerLifecycleEvents::class.java)
                    .newInstance(activity, events) as UnityPlayer
        } catch (e: InvocationTargetException) {
            // Report what went wrong inside Unity, not that reflection was used.
            throw e.targetException ?: e
        }
    }

    fun getView(player: UnityPlayer): FrameLayout {
        // `player is FrameLayout` does not compile when UnityPlayer is not a view.
        val playerObject: Any = player
        if (playerObject is FrameLayout) {
            return playerObject
        }

        return player.javaClass.getMethod("getFrameLayout").invoke(player) as FrameLayout
    }

    fun quit(player: Any?) {
        if (player == null) return
        // Unity 2023 removed quit(), which did the same as destroy().
        if (!callIfPresent(player, "quit")) {
            callIfPresent(player, "destroy")
        }
    }

    fun lowMemory(player: Any?) {
        if (player == null) return
        // Unity 2023 replaced lowMemory(), its own activity already forwards onTrimMemory.
        callIfPresent(player, "lowMemory")
    }

    private fun callIfPresent(target: Any, name: String): Boolean {
        val method = try {
            target.javaClass.getMethod(name)
        } catch (e: NoSuchMethodException) {
            return false
        }

        try {
            method.invoke(target)
        } catch (e: InvocationTargetException) {
            throw e.targetException ?: e
        }
        return true
    }
}
