## Unreleased

**New**
* Add `onUnityError` to `UnityWidget`. You now get told when Unity can't be started, where you used to get a blank widget.
* [Web] `onUnityError` also reports a missing export and failed downloads. `create()` returns `false` when that happens, and you can call it again to retry.
* [Web] Add `onUnityProgress` to `UnityWidget`, so you can show your own loading indicator.
* Add `controller.callMethod()`, which calls C# methods that have the new `[FlutterMethod]` attribute. Unity converts the argument to the type of your parameter, and logs what went wrong if there's no such object or method.
* Messages that you send with the new `FlutterMessageBatcher` in Unity arrive in one go, and still reach `onUnityMessage` one by one.
* Add `onUnityEvent` to `UnityWidget`. Unity sends events with real data to it, like objects, vectors and bytes, so you don't have to parse strings. Unity can also send only what changed, and ask Flutter something that you answer with `event.reply()`.
* `callMethod()` can send a `Uint8List`, which arrives as a `byte[]` in Unity.
* Add ready-made Unity scripts for loading scenes, performance, logs, touches, app events and Addressables. Nothing runs until you add one.
* Add **Flutter > Export Window** and an export from the command line to Unity. Your Unity project no longer has to be inside your Flutter project.
* Add `controller.postMessages()` to send a list of messages with a single call to native code.
* Add `UnityMessageBatcher`, which collects messages and sends them once per frame. No changes are needed in your Unity project.
* [Android] The same plugin code now targets Unity 2019.4 up to Unity 6. Unity 6000.3 is tested on a Pixel 11 Pro with Android 17. If you use another version, please report how it goes in [#967](https://github.com/juicycleff/flutter-unity-view-widget/issues/967).
* [Android] Add proguard rules to the plugin, so you don't have to add them to your app.
* [Web] Implement `isReady()`, `isPaused()`, `isLoaded()`, `inBackground()` and `create()`. [#892](https://github.com/juicycleff/flutter-unity-view-widget/issues/892)

The errors and progress for web, and everything above that uses new Unity scripts, need [fuw-6000.1.0.unitypackage](/unitypackages/README.md). For web you also have to export again.

**Fixed**
* Messages, errors and scene events that Unity sends while Flutter is still connecting are no longer lost. They arrive after `onUnityCreated`, in order.
* `create()` returns `false` when you call `unload()` before Unity has started.
* Callbacks that you add, change or remove in a rebuild now work, and removing one no longer crashes.
* A widget that is removed while Unity is starting is now cleaned up.
* `enablePlaceholder` can now be turned on and off. The old controller used to stay active, so every message arrived twice.
* `inBackground()` now works on Android and iOS.
* `unloadOnDispose` now works, on Android and iOS. Unity is unloaded when the last `UnityWidget` is disposed. [#862](https://github.com/juicycleff/flutter-unity-view-widget/issues/862)
* [iOS] `isPaused()` no longer resumes Unity, and neither does sending a message to a paused player.
* [iOS] A paused player also stays paused when another `UnityWidget` is disposed.
* [iOS] `resume()` or `create()` right after `unload()` now starts Unity again, and `unload()` works while Unity is still starting.
* [iOS] Messages from different Unity threads arrive in the order they were sent.
* [iOS] `create()` no longer throws a `MissingPluginException`.
* [iOS] `onUnitySceneLoaded` is now called for the scene with build index 0.
* [iOS] `onUnityUnloaded` is now called.
* [iOS] App lifecycle events are no longer sent to Unity several times after an unload and reload.
* [iOS] With several widgets, only the one that shows Unity can resize it.
* [Android] Fix a crash when Unity couldn't be created. [#984](https://github.com/juicycleff/flutter-unity-view-widget/issues/984)
* [Android] Every widget now gets `onUnityUnloaded`, not only the one that created the player. A widget that needs Unity again before the unload is done doesn't.
* [Android] With Unity 6, Unity now fills the whole widget. It used to leave space for the status and navigation bar, wherever the widget was on the screen.
* [Android] All touches of a gesture now have the same device id, which fixes stuck touches with Unity's New Input System. Based on [#1057](https://github.com/juicycleff/flutter-unity-view-widget/pull/1057).
* [Web] Messages sent before Unity has loaded now wait until it is ready.
* [Web] `create()` after `unload()` loads Unity again, and `onUnityUnloaded` is called.
* [Web] A `UnityWidget` no longer reacts to messages from the page of another one.

**Behaviour to check when you upgrade**
* `unloadOnDispose: true` used to do nothing. If you have it set, Unity now really unloads.
* [iOS] Only `create()` and `resume()` start Unity again after an `unload()`. Other calls used to do that by accident.
* [Android] `CustomUnityPlayer` is gone. If your own Kotlin code uses `UnityPlayerUtils.unityPlayer`, it's now a plain `UnityPlayer`, with its view in `UnityPlayerUtils.unityView`.
* If your tests implement `UnityWidgetController`, add `postMessages()` and `callMethod()`. Classes that extend it don't need changes.

## 2022.3.1

This is the first pub.dev release since 2022.2.1. It includes everything listed under 2022.3.0 and 2022.2.2 below, which were only tagged on GitHub.

* [iOS] Only forward memory warnings to Unity if it can handle them, to avoid an `unrecognized selector` crash. [#1057](https://github.com/juicycleff/flutter-unity-view-widget/pull/1057)

**Note:**  
> This version doesn't support Unity 6 on Android. Check [this github issue](https://github.com/juicycleff/flutter-unity-view-widget/issues/967) for your options.

## 2022.3.0 (GitHub only)
* [Web] Switch to `package:web` to support WebAssembly (WASM).
* Updates minimum supported SDK version to Flutter 3.16/Dart 3.2.
* Fix lint warnings to improve static analysis.
* Small ReadMe fixes.

**Note:**  
> This release is unrelated to an old version `2022.3.0-alpha1`, which was based on the `feat/global_unity_controller` git branch.

## 2022.2.2 (GitHub only)
* [Android] Fix touch detection when using Unity's New Input System. [#938](https://github.com/juicycleff/flutter-unity-view-widget/pull/938)
* [Android] Workaround for mUnityplayer error in Unity plugins using the AndroidJavaProxy. [#908](https://github.com/juicycleff/flutter-unity-view-widget/pull/908)
* [Android] Add namespace for Android gradle plugin (AGP) 8 compatibility.
* [Android] Fix kotlin compilation error with Flutter 3.24 and newer. [#973](https://github.com/juicycleff/flutter-unity-view-widget/issues/973)
* [Android] Update documentation for new `.gradle.kts` files.
* [Android] Update some ancient build.gradle values to match Unity 2022.3. Like CompileSdk to 34 and Java to 11.
* [iOS] Add an empty privacy manifest.
* [Web] Don't crash on unknown event data from Unity.
* Disable windows support in `pubspec.yaml` to avoid confusion. Windows support was never completed.

## 2022.2.1

* [iOS] Fix Unity not receiving Lifecycle events on iOS. [#704](https://github.com/juicycleff/flutter-unity-view-widget/pull/704)
* [Android] Remove the white background color to allow Unity transparency like on iOS. [#719](https://github.com/juicycleff/flutter-unity-view-widget/pull/719)
* [Web] Replace webview package to update `webview_flutter` dependency from 2.x to 4.x. [#761](https://github.com/juicycleff/flutter-unity-view-widget/pull/761)
* [Web] Add support for web base not being on the root [#865](https://github.com/juicycleff/flutter-unity-view-widget/pull/865)

## 2022.2.0

* Enable AndroidView due to native view improvement in flutter 3.3.0

## 2022.1.7+1

* **BREAKING-CHANGE**:
    * `webUrl` is now removed!
    * You don't need to pass webUrl anymore! This plugin is automatically reading it from your `Uri` -> this means that everything is prepared for your Debug and Release Apps!
* Update dependencies
* Override `webview_flutter` to `^2.8.0` (compatible)

## 2022.1.7

* Fix latest Android Build and Run Performance (see [#643](https://github.com/juicycleff/flutter-unity-view-widget/issues/643) -> Thank to: [@timbotimbo](https://github.com/timbotimbo))
* Add iOS Debug and Release Builds
* Add Android Debug and Release Builds
* Fix iOS XCode Settings for Unity < 2020
* Update actual compatibility to Unity 2022.1.7f1

## 2022.1.1+4

* 🌎 Web is now stable 🚀:
    * Refactored WebView
    * Refactored webUrl -> we are handling now everything for you!
        * use now: `webUrl: http://localhost:${Uri.base.port}` (for Debug only) 
        * for production remember to leave out the last `/` at the end of your url!
    * Refactored Interfaces
    * Use PointerInterceptor if you need stacked widgets (see `/examples` and Readme)
    * Performance Improvements (Communication between HTMLElementView and Flutter)
* 🛠️ Fix Android Crash if you use ARFoundation (ARCore)
* 🛠️ Add updated UnityPackage: `few-2022.1.1-v2.unitypackage` -> use this for latest web and android fixes

## 2022.1.1+3

* Fixed array index range crash on ios

## 2022.1.1+2

* Fixed android screen offset

## 2022.1.1+1

* Fixed issue with unity crashing on ios when screen is pushed into stack

## 2022.1.1

* Fixed issues [#35](https://github.com/juicycleff/flutter-unity-view-widget/pull/595) by [@jamesncl](https://github.com/juicycleff/flutter-unity-view-widget/issues?q=is%3Apr+author%3Ajamesncl)
* Force expensive surface as default for android

## 2022.1.0+6

* Pre Flutter 3.0.0 release

## 2022.1.0+5

* Migrated to Flutter 3.0.0
* Issues with Android with AndroidView now exists

## 2022.1.0+4

* Fixed unity screen turning white on scene load (Android)

## 2022.1.0+2

* Fixed analysis errors

## 2022.1.0+1

* Full support for web
* Fixed android view refocus issue when detached or diposed

## 2022.1.0

* Fixed android freezing with AndroidView
* Fixed FUW export scripts

CHANGELOG.md

## 4.2.5+1

* Removed MultiWindowSupport due to issus on Windows machine export not containing the class

## 4.2.5

* Fixed ios crashing on screen change and on hot reload

## 4.2.4

* Fixed issue with android freezing when screen loses focus

## 4.2.3

* Fixed iOS Run/Build errors: [471](https://github.com/juicycleff/flutter-unity-view-widget/issues/471)

## 4.2.2

* Added support for border radius
* Exposed UI Level for iOS for rendering some UI components ontop of Android

## 4.2.1

* Improved nullsafety

## 4.2.0

* Null safe merged to master

## 4.1.0-null-safe

* Fixed bitcode enabled issue on iOS. [369](https://github.com/juicycleff/flutter-unity-view-widget/issues/369)

## 4.1.0

* Fixed bitcode enabled issue on iOS. [369](https://github.com/juicycleff/flutter-unity-view-widget/issues/369)

## 4.0.2

* Fixing project not compiling though to not overriding class member properly. [@xcxooxl](https://github.com/xcxooxl)
* Removed register-unregister mismatch and removed duplicate calls. [@jakeobrien](https://github.com/jakeobrien)
* Fix for unityDidUnload callback not firing. [@jakeobrien](https://github.com/jakeobrien)
* Docs improvement. [@shinriyo](https://github.com/shinriyo)

## 4.0.1+1

* Fix issue with gestureRecogniser being null

## 4.0.1

* Allow optional use of AndroidView over PlatformViewLink on android

## 4.0.0

* Stable release for v4

## 4.0.0-alpha.4

* Fixed ios method channel ID bug

## 4.0.0-alpha.3

* Small improvements

## 4.0.0-alpha.2

* Fixed communication issues on Android
* Fixed plugin not found on Android

## 4.0.0-alpha.1

* Fixed unload crash on iOS (Requires Unity 2019.4.3 or later)
* Migrated from Objective-c to Swift for iOS
* Migrated from Java to Kotlin on Android
* Fixed issues with channel ID
* Small bug fixes
* Improved iOS performance
* Removed boilerplate code from Android native code

## 3.0.2

* Fixed leaked stream bug

## 3.0.1

* Fixed minor bugs

## 3.0.0

* Lots of breaking changes
* Deprecated APIs
* Fixed [Issue 231](https://github.com/juicycleff/flutter-unity-view-widget/issues/231)
* Fixed [Issue 230](https://github.com/juicycleff/flutter-unity-view-widget/issues/230)


## 2.0.0+2

* fixed some bugs

## 2.0.0+1

* delete duplicated UnityPlayerActivity

## 2.0.0

* Added support for unity scene loaded events [@juicycleff](https://github.com/juicycleff)
* Exposed core unity player api such as quit and unload [@juicycleff](https://github.com/juicycleff)
* Complete rewrite of package to fix bugs [@juicycleff](https://github.com/juicycleff)
* Improved build scripts [@juicycleff](https://github.com/juicycleff)
* Support for large teams with flutter unity cli [@juicycleff](https://github.com/juicycleff)
* Plug and play support for Android [@juicycleff](https://github.com/juicycleff)

## 0.1.6+8

* Breaking change for unityframework iOS

## 0.1.6+7

* Breaking change for unityframework iOS

## 0.1.6+6

* Breaking change for unityframework iOS

## 0.1.6+5

* Reworked onUnityMessage for iOS [@krispypen](https://github.com/krispypen)

## 0.1.6+4

* Improved description

## 0.1.6+3

* Better communication between flutter and unity [@thomas-stockx](https://github.com/thomas-stockx) (Android) & [@krispypen](https://github.com/krispypen) (iOS)
* Fixed issues [#35](https://github.com/snowballdigital/flutter-unity-view-widget/issues/35) by [@thomas-stockx](https://github.com/thomas-stockx)
* Fixed issues [#36](https://github.com/snowballdigital/flutter-unity-view-widget/issues/36) by [@thomas-stockx](https://github.com/thomas-stockx)
* Fixed issues [#33](https://github.com/snowballdigital/flutter-unity-view-widget/issues/33) by [@thomas-stockx](https://github.com/thomas-stockx)
* Fixed issues [#41](https://github.com/snowballdigital/flutter-unity-view-widget/issues/41) by [@thomas-stockx](https://github.com/thomas-stockx)
  
* Fixed issues [#38](https://github.com/snowballdigital/flutter-unity-view-widget/issues/38) by [@krispypen](https://github.com/krispypen)
* Fixed issues [#56](https://github.com/snowballdigital/flutter-unity-view-widget/issues/38) by [@krispypen](https://github.com/krispypen)

## 0.1.6+2

* Fixed issues with `onUnityMessage` [@thomas-stockx](https://github.com/thomas-stockx)

## 0.1.6+1

* Adding Metal renderer support (on iOS) [@krispypen](https://github.com/krispypen)

## 0.1.6

* iOS support for the Unity 2019.3 new export format Unity as a Library [@krispypen](https://github.com/krispypen)

## 0.1.5

* Android support for the Unity 2019.3 new export format Unity as a Library [@thomas-stockx](https://github.com/thomas-stockx)

## 0.1.4

* Support for AR on Android thanks to [@thomas-stockx](https://github.com/thomas-stockx)

## 0.1.3+4

* Change input source of Flutter touch events so they work in Unity [@thomas-stockx](https://github.com/thomas-stockx)
* Instructions on how to implement Vuforia AR
* Fix postMessage throwing exceptions on Android [@thomas-stockx](https://github.com/thomas-stockx)
* Add video tutorial, replace `unity-player` with `unity-classes` in example [@lorant-csonka-planorama](https://github.com/lorant-csonka-planorama)
* Remove java and UnityPlayer changes to the windowmanager [@thomas-stockx](https://github.com/thomas-stockx)
