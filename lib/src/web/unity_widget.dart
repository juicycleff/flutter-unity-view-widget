import 'dart:developer';

import 'package:flutter/foundation.dart';
import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:web/web.dart' as web;

import '../facade_controller.dart';
import '../helpers/misc.dart';
import '../helpers/types.dart';
import 'web_unity_widget_controller.dart';
import 'web_unity_widget_view.dart';

class UnityWidget extends StatefulWidget {
  const UnityWidget({
    super.key,
    required this.onUnityCreated,
    this.onUnityMessage,
    this.onUnityEvent,
    this.fullscreen = false,
    this.enablePlaceholder = false,
    this.runImmediately = false,
    this.unloadOnDispose = false,
    this.printSetupLog = true,
    this.onUnityUnloaded,
    this.onUnityError,
    this.onUnityProgress,
    this.gestureRecognizers,
    this.placeholder,
    this.useAndroidViewSurface = false,
    this.onUnitySceneLoaded,
    this.uiLevel = 1,
    this.borderRadius = BorderRadius.zero,
    this.layoutDirection,
    this.hideStatus = false,
  });

  ///Event fires when the unity player is created.
  final UnityCreatedCallback onUnityCreated;

  ///Event fires when the [UnityWidget] gets a message from unity.
  final UnityMessageCallback? onUnityMessage;

  /// Event fires for messages that Unity sends with `FlutterEvents`, or with the
  /// `SendToFlutter` methods of a `FlutterBehaviour`.
  ///
  /// Without this callback, [onUnityMessage] gets them as a string.
  final UnityEventCallback? onUnityEvent;

  ///Event fires when the [UnityWidget] gets a scene loaded from unity.
  final UnitySceneChangeCallback? onUnitySceneLoaded;

  ///Event fires when the [UnityWidget] unity player gets unloaded.
  final UnityUnloadCallback? onUnityUnloaded;

  /// Event fires when something goes wrong, for example when Unity can't be
  /// started. [onUnityCreated] is still called in that case.
  final UnityErrorCallback? onUnityError;

  /// Event fires while Unity is loading, with a value from 0 to 1. (Web only)
  final UnityProgressCallback? onUnityProgress;

  final Set<Factory<OneSequenceGestureRecognizer>>? gestureRecognizers;

  /// Set to true to force unity to fullscreen
  final bool fullscreen;

  /// Set to true to force unity to fullscreen
  final bool hideStatus;

  /// Controls the layer in which unity widget is rendered in flutter (defaults to 1)
  final int uiLevel;

  /// This flag tells android to load unity as the flutter app starts (Android only)
  final bool runImmediately;

  /// This flag tells Android and iOS to unload unity when the last [UnityWidget]
  /// is disposed
  final bool unloadOnDispose;

  /// This flag enables placeholder widget
  final bool enablePlaceholder;

  /// This flag enables placeholder widget
  final bool printSetupLog;

  /// This flag allows you use AndroidView instead of PlatformViewLink for android
  final bool? useAndroidViewSurface;

  /// This is just a helper to render a placeholder widget
  final Widget? placeholder;

  /// Border radius
  final BorderRadius borderRadius;

  /// The layout direction to use for the embedded view.
  ///
  /// If this is null, the ambient [Directionality] is used instead. If there is
  /// no ambient [Directionality], [TextDirection.ltr] is used.
  final TextDirection? layoutDirection;

  @override
  State<UnityWidget> createState() => _UnityWidgetState();
}

typedef WebUnityWidgetState = _UnityWidgetState;

class _UnityWidgetState extends State<UnityWidget> {
  WebUnityWidgetController? _controller;
  UnityError? _pageError;

  @override
  Future<void> dispose() async {
    _controller?.dispose();
    _controller = null;
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final Map<String, dynamic> unityOptions = <String, dynamic>{
      'fullscreen': widget.fullscreen,
      'uiLevel': widget.uiLevel,
      'hideStatus': widget.hideStatus,
      'unloadOnDispose': widget.unloadOnDispose,
      'runImmediately': widget.runImmediately,
    };

    if (widget.enablePlaceholder) {
      return widget.placeholder ??
          const Text('Placeholder mode enabled, no native code will be called');
    }

    return WebUnityWidgetView(
      onWebViewCreated: _onPlatformViewCreated,
      onError: _onPageError,
      unityOptions: unityOptions,
    );
  }

  void _onPageError(UnityError error) {
    final controller = _controller;
    if (controller == null) {
      _pageError = error;
    } else if (!controller.unityReady) {
      controller.handleError(error);
    }
  }

  @override
  void didUpdateWidget(UnityWidget oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.enablePlaceholder && !oldWidget.enablePlaceholder) {
      // The placeholder takes the place of the page.
      _controller?.dispose();
      _controller = null;
      _pageError = null;
    }
  }

  Future<void> _onPlatformViewCreated(void Function() reloadPage,
      bool Function(web.MessageEvent event) isFromPage) async {
    final controller = await WebUnityWidgetController.init(0, this,
        reloadPage: reloadPage, isFromPage: isFromPage);
    if (!mounted || widget.enablePlaceholder) {
      controller.dispose();
      return;
    }

    _controller = controller;
    try {
      widget.onUnityCreated(controller);
    } finally {
      final pageError = _pageError;
      if (pageError != null) {
        _pageError = null;
        controller.handleError(pageError);
      }
    }

    if (widget.printSetupLog) {
      log('*********************************************');
      log('** flutter unity controller setup complete **');
      log('*********************************************');
    }
  }
}
