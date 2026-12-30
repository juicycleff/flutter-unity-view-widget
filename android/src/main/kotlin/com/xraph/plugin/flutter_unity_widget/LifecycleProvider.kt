package com.xraph.plugin.flutter_unity_widget

import androidx.lifecycle.Lifecycle

interface LifecycleProvider {
    /** null while there is no activity */
    fun getLifecycle(): Lifecycle?
}
