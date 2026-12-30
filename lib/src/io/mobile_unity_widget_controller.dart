import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../facade_controller.dart';
import '../helpers/custom_event.dart';
import '../helpers/events.dart';
import '../helpers/types.dart';
import 'device_method.dart';
import 'unity_widget.dart';
import 'unity_widget_platform.dart';

class MobileUnityWidgetController extends UnityWidgetController {
  final MobileUnityWidgetState _unityWidgetState;

  /// The unityId for this controller
  final int unityId;

  /// used for cancel the subscription
  StreamSubscription? _onUnityMessageSub,
      _onUnitySceneLoadedSub,
      _onUnityUnloadedSub,
      _onUnityErrorSub;

  // Events that arrive before the widget has received this controller, they have
  // to wait for `onUnityCreated`. Null once that is done.
  List<void Function()>? _heldEvents = [];
  bool _disposed = false;

  late final UnityMessageDispatcher _dispatcher =
      UnityMessageDispatcher((gameObject, methodName, message) {
    if (!_disposed) postMessage(gameObject, methodName, message);
  });

  MobileUnityWidgetController._(this._unityWidgetState,
      {required this.unityId}) {
    _connectStreams(unityId);
  }

  /// Initialize [UnityWidgetController] with [id]
  /// Mainly for internal use when instantiating a [UnityWidgetController] passed
  /// in [UnityWidget.onUnityCreated] callback.
  static Future<MobileUnityWidgetController> init(
      int id, MobileUnityWidgetState unityWidgetState) async {
    // Native code sends its first events while it answers init, so listen first.
    final controller = MobileUnityWidgetController._(
      unityWidgetState,
      unityId: id,
    );
    try {
      await UnityWidgetPlatform.instance.init(id);
    } catch (_) {
      controller.dispose();
      rethrow;
    }
    return controller;
  }

  /// Mainly for internal use. Delivers the events that arrived before
  /// [UnityWidget.onUnityCreated] was called, and every event from now on.
  void deliverEvents() {
    final events = _heldEvents ?? const [];
    _heldEvents = null;
    for (final event in events) {
      if (_disposed) return;
      try {
        event();
      } catch (error, stackTrace) {
        // Like for a normal event, an error in a callback does not stop the next.
        Zone.current.handleUncaughtError(error, stackTrace);
      }
    }
  }

  void _deliver(void Function() event) {
    final events = _heldEvents;
    if (events == null) {
      event();
    } else {
      events.add(event);
    }
  }

  @visibleForTesting
  MethodChannel? get channel {
    if (UnityWidgetPlatform.instance is MethodChannelUnityWidget) {
      return (UnityWidgetPlatform.instance as MethodChannelUnityWidget)
          .channel(unityId);
    }
    return null;
  }

  // The callbacks are looked up for every event, because a rebuild of the parent
  // can add, change or remove them.
  void _connectStreams(int unityId) {
    final platform = UnityWidgetPlatform.instance;

    _onUnityMessageSub = platform
        .onUnityMessage(unityId: unityId)
        .listen((UnityMessageEvent e) => _deliver(() => _dispatcher.dispatch(
              e.value,
              onMessage: _unityWidgetState.widget.onUnityMessage,
              onEvent: _unityWidgetState.widget.onUnityEvent,
            )));

    _onUnitySceneLoadedSub = platform
        .onUnitySceneLoaded(unityId: unityId)
        .listen((UnitySceneLoadedEvent e) => _deliver(
            () => _unityWidgetState.widget.onUnitySceneLoaded?.call(e.value)));

    _onUnityUnloadedSub = platform.onUnityUnloaded(unityId: unityId).listen(
        (_) =>
            _deliver(() => _unityWidgetState.widget.onUnityUnloaded?.call()));

    _onUnityErrorSub = platform.onUnityError(unityId: unityId).listen(
        (UnityErrorEvent e) => _deliver(
            () => _unityWidgetState.widget.onUnityError?.call(e.value!)));
  }

  /// Checks to see if unity player is ready to be used
  /// Returns `true` if unity player is ready.
  @override
  Future<bool?>? isReady() {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.isReady(unityId: unityId);
    }
    return null;
  }

  /// Get the current pause state of the unity player
  /// Returns `true` if unity player is paused.
  @override
  Future<bool?>? isPaused() {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.isPaused(unityId: unityId);
    }
    return null;
  }

  /// Get the current load state of the unity player
  /// Returns `true` if unity player is loaded.
  @override
  Future<bool?>? isLoaded() {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.isLoaded(unityId: unityId);
    }
    return null;
  }

  /// Helper method to know if Unity has been put in background mode (WIP) unstable
  /// Returns `true` if unity player is in background.
  @override
  Future<bool?>? inBackground() {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.inBackground(unityId: unityId);
    }
    return null;
  }

  /// Creates a unity player if it's not already created. Please only call this if unity is not ready,
  /// or is in unloaded state. Use [isLoaded] to check.
  /// Returns `true` if unity player was created succesfully.
  @override
  Future<bool?>? create() {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.createUnityPlayer(unityId: unityId);
    }
    return null;
  }

  /// Post message to unity from flutter. This method takes in a string [message].
  /// The [gameObject] must match the name of an actual unity game object in a scene at runtime, and the [methodName],
  /// must exist in a `MonoDevelop` `class` and also exposed as a method. [message] is an parameter taken by the method
  ///
  /// ```dart
  /// postMessage("GameManager", "openScene", "ThirdScene")
  /// ```
  @override
  Future<void>? postMessage(String gameObject, methodName, message) {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.postMessage(
        unityId: unityId,
        gameObject: gameObject,
        methodName: methodName,
        message: message,
      );
    }
    return null;
  }

  /// Post message to unity from flutter. This method takes in a Json or map structure as the [message].
  /// The [gameObject] must match the name of an actual unity game object in a scene at runtime, and the [methodName],
  /// must exist in a `MonoDevelop` `class` and also exposed as a method. [message] is an parameter taken by the method
  ///
  /// ```dart
  /// postJsonMessage("GameManager", "openScene", {"buildIndex": 3, "name": "ThirdScene"})
  /// ```
  @override
  Future<void>? postJsonMessage(
      String gameObject, String methodName, Map<String, dynamic> message) {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.postJsonMessage(
        unityId: unityId,
        gameObject: gameObject,
        methodName: methodName,
        message: message,
      );
    }
    return null;
  }

  /// Post several messages to unity with a single call to native code.
  /// Unity receives them as separate messages, in the order of the list.
  @override
  Future<void>? postMessages(List<UnityMessage> messages) {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.postMessages(
        unityId: unityId,
        messages: messages,
      );
    }
    return null;
  }

  /// Pause the unity in-game player with this method
  @override
  Future<void>? pause() {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.pausePlayer(unityId: unityId);
    }
    return null;
  }

  /// Resume the unity in-game player with this method idf it is in a paused state
  @override
  Future<void>? resume() {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.resumePlayer(unityId: unityId);
    }
    return null;
  }

  /// Sometimes you want to open unity in it's own process and openInNativeProcess does just that.
  /// It works for Android and iOS is WIP
  @override
  Future<void>? openInNativeProcess() {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.openInNativeProcess(unityId: unityId);
    }
    return null;
  }

  /// Unloads unity player from the current process, use [create] to start it again.
  /// For more information please read [Unity Docs](https://docs.unity3d.com/2020.2/Documentation/Manual/UnityasaLibrary.html)
  @override
  Future<void>? unload() {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.unloadPlayer(unityId: unityId);
    }
    return null;
  }

  /// Quits unity player. Note that this kills the current flutter process, thus quiting the app
  @override
  Future<void>? quit() {
    if (!_unityWidgetState.widget.enablePlaceholder) {
      return UnityWidgetPlatform.instance.quitPlayer(unityId: unityId);
    }
    return null;
  }

  /// cancel the subscriptions when dispose called
  void _cancelSubscriptions() {
    _onUnityMessageSub?.cancel();
    _onUnitySceneLoadedSub?.cancel();
    _onUnityUnloadedSub?.cancel();
    _onUnityErrorSub?.cancel();

    _onUnityMessageSub = null;
    _onUnitySceneLoadedSub = null;
    _onUnityUnloadedSub = null;
    _onUnityErrorSub = null;
  }

  @override
  void dispose() {
    _disposed = true;
    _cancelSubscriptions();
    _heldEvents?.clear();
    UnityWidgetPlatform.instance.dispose(unityId: unityId);
  }
}
