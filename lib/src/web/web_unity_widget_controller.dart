import 'dart:developer';
import 'dart:async';
import 'dart:convert';
import 'dart:js_interop';

import 'package:web/web.dart' as web;
import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:flutter_web_plugins/flutter_web_plugins.dart';
import 'package:stream_transform/stream_transform.dart';

import '../facade_controller.dart';
import '../helpers/custom_event.dart';
import '../helpers/events.dart';
import '../helpers/misc.dart';
import '../helpers/types.dart';
import '../helpers/unity_batch.dart';
import 'unity_widget.dart';

class UnityWebEvent {
  UnityWebEvent({
    required this.name,
    this.data,
  });
  final String name;
  final dynamic data;
}

// use JSON.stringify to turn JS objects into strings which we can json decode.
@JS('JSON.stringify')
external JSString jsonStringify(JSAny value);

class WebUnityWidgetController extends UnityWidgetController {
  final WebUnityWidgetState _unityWidgetState;

  static Registrar? webRegistrar;

  late JSFunction _messageListener;

  bool unityReady = false;
  bool unityPause = true;

  // The Unity page only listens once it has sent `unityReady`,
  // what is sent before that waits here.
  final List<void Function()> _pendingCalls = [];
  final List<void Function()> _pendingUnloads = [];
  Completer<bool> _ready = Completer<bool>();
  // Set when loading failed, and after an unload.
  bool _needsReload = false;
  bool _unloaded = false;
  bool _disposed = false;

  late final UnityMessageDispatcher _dispatcher =
      UnityMessageDispatcher((gameObject, methodName, message) {
    if (!_disposed) postMessage(gameObject, methodName, message);
  });

  // Loads the Unity page again.
  final void Function()? _reloadPage;

  // Whether a message comes from the page of this widget.
  final bool Function(web.MessageEvent event)? _isFromPage;

  MethodChannel? _channel;

  /// used for cancel the subscription
  StreamSubscription? _onUnityMessageSub,
      _onUnitySceneLoadedSub,
      _onUnityUnloadedSub,
      _onUnityErrorSub,
      _onUnityProgressSub;

  // The controller we need to broadcast the different events coming
  // from handleMethodCall.
  //
  // It is a `broadcast` because multiple controllers will connect to
  // different stream views of this Controller.
  final StreamController<UnityEvent> _unityStreamController =
      StreamController<UnityEvent>.broadcast();

  // Returns a filtered view of the events in the _controller, by unityId.
  Stream<UnityEvent> get _events => _unityStreamController.stream;

  WebUnityWidgetController._(
      this._unityWidgetState, this._reloadPage, this._isFromPage) {
    _channel = ensureChannelInitialized();
    _connectStreams();
    _registerEvents();
  }

  /// Accesses the MethodChannel associated to the passed unityId.
  MethodChannel get channel {
    MethodChannel? channel = _channel;
    if (channel == null) {
      throw UnknownUnityIDError(0);
    }
    return channel;
  }

  // /// Initialize [UnityWidgetController] with [id]
  // /// Mainly for internal use when instantiating a [UnityWidgetController] passed
  // /// in [UnityWidget.onUnityCreated] callback.
  static Future<WebUnityWidgetController> init(
      int id, WebUnityWidgetState unityWidgetState,
      {void Function()? reloadPage,
      bool Function(web.MessageEvent event)? isFromPage}) async {
    return WebUnityWidgetController._(unityWidgetState, reloadPage, isFromPage);
  }

  /// Method required for web initialization
  static void registerWith(Registrar registrar) {
    webRegistrar = registrar;
  }

  MethodChannel ensureChannelInitialized() {
    MethodChannel? channel = _channel;
    if (channel == null) {
      channel = MethodChannel(
        'plugin.xraph.com/unity_view',
        const StandardMethodCodec(),
        webRegistrar,
      );

      channel.setMethodCallHandler(_handleMessages);
      _channel = channel;
    }
    return channel;
  }

  void _registerEvents() {
    if (kIsWeb) {
      _messageListener = ((web.Event event) {
        final JSAny? jsEvent = event.jsify();
        if (_isJsObjectOfType(jsEvent, 'MessageEvent')) {
          final messageEvent = event as web.MessageEvent;
          if (_isFromPage?.call(messageEvent) == false) return;
          final jsData = messageEvent.data;
          String data = "";

          // Handle a raw JS Object [Object object] instead of a json string.
          if (_isJsObject(jsData)) {
            try {
              data = jsonStringify(jsData as JSObject).toDart;
            } catch (e) {
              log('Failed to stringify JS object', error: e);
              return;
            }
          }
          // this can be either a raw string like "unityReady" or a json string "{\"name\":\"\", ..}"
          else if (_isJsString(jsData)) {
            data = (jsData as JSString).toDart;
          }

          if (data.isNotEmpty) {
            if (data == 'unityReady') {
              _onUnityReady();
              return;
            } else {
              try {
                final decoded = json.decode(data);
                if (decoded is Map<String, dynamic> &&
                    decoded.containsKey("name") &&
                    decoded.containsKey("data")) {
                  _processEvents(UnityWebEvent(
                    name: decoded['name'],
                    data: decoded['data'],
                  ));
                } else {
                  log('Unexpected json object', error: data);
                }
              } catch (e) {
                log('Unexpected json object', error: e);
              }
            }
          }
        }
      }).toJS;
      web.window.addEventListener('message', _messageListener);
    }
  }

  void _onUnityReady() {
    _needsReload = false;
    unityReady = true;
    unityPause = false;
    _unityStreamController.add(UnityCreatedEvent(0));

    final calls = List.of(_pendingCalls);
    _pendingCalls.clear();
    _pendingUnloads.clear();
    for (final call in calls) {
      call();
      // It was an unload, nothing can receive the other calls.
      if (!unityReady) break;
    }

    // Unity can still start after an error, that answer is outdated then.
    if (_ready.isCompleted) _ready = Completer<bool>();
    _ready.complete(unityReady);
  }

  /// Mainly for internal use. Reports that the Unity page could not be loaded.
  void handleError(UnityError error) {
    if (_disposed) return;

    _unityStreamController.add(UnityErrorEvent(0, error));
    if (!unityReady) {
      _needsReload = true;
      if (!_ready.isCompleted) _ready.complete(false);
    }
  }

  void _whenReady(void Function() call) {
    if (_disposed || _unloaded) return;

    if (unityReady) {
      call();
    } else {
      _pendingCalls.add(call);
    }
  }

  // The callbacks are looked up for every event, because a rebuild of the parent
  // can add, change or remove them.
  void _connectStreams() {
    _onUnityMessageSub = _events
        .whereType<UnityMessageEvent>()
        .listen((UnityMessageEvent e) => _dispatcher.dispatch(
              e.value,
              onMessage: _unityWidgetState.widget.onUnityMessage,
              onEvent: _unityWidgetState.widget.onUnityEvent,
            ));

    _onUnitySceneLoadedSub = _events.whereType<UnitySceneLoadedEvent>().listen(
        (UnitySceneLoadedEvent e) =>
            _unityWidgetState.widget.onUnitySceneLoaded?.call(e.value));

    _onUnityUnloadedSub = _events
        .whereType<UnityLoadedEvent>()
        .listen((_) => _unityWidgetState.widget.onUnityUnloaded?.call());

    _onUnityErrorSub = _events.whereType<UnityErrorEvent>().listen(
        (UnityErrorEvent e) =>
            _unityWidgetState.widget.onUnityError?.call(e.value!));

    _onUnityProgressSub = _events.whereType<UnityProgressEvent>().listen(
        (UnityProgressEvent e) =>
            _unityWidgetState.widget.onUnityProgress?.call(e.value!));
  }

  void _processEvents(UnityWebEvent e) {
    switch (e.name) {
      case 'onUnityMessage':
        for (final message in unpackUnityMessage(e.data)) {
          _unityStreamController.add(UnityMessageEvent(0, message));
        }
        break;
      case 'onUnitySceneLoaded':
        _unityStreamController
            .add(UnitySceneLoadedEvent(0, SceneLoaded.fromMap(e.data)));
        break;
      case 'onUnityError':
        handleError(UnityError.fromMap(e.data));
        break;
      case 'onUnityProgress':
        final progress = e.data;
        if (progress is num) {
          _unityStreamController
              .add(UnityProgressEvent(0, progress.toDouble().clamp(0.0, 1.0)));
        }
        break;
    }
  }

  Future<dynamic> _handleMessages(MethodCall call) {
    switch (call.method) {
      case "unity#waitForUnity":
        return Future.value(null);
      case "unity#dispose":
        dispose();
        return Future.value(null);
      case "unity#postMessage":
        messageUnity(
          gameObject: call.arguments['gameObject'],
          methodName: call.arguments['methodName'],
          message: call.arguments['message'],
        );
        return Future.value(null);
      case "unity#resumePlayer":
        callUnityFn(fnName: 'resume');
        return Future.value(null);
      case "unity#pausePlayer":
        callUnityFn(fnName: 'pause');
        return Future.value(null);
      case "unity#unloadPlayer":
        callUnityFn(fnName: 'unload');
        return Future.value(null);
      case "unity#quitPlayer":
        callUnityFn(fnName: 'quit');
        return Future.value(null);
      default:
        throw UnimplementedError("Unimplemented ${call.method} method");
    }
  }

  void callUnityFn({required String fnName}) {
    void call() => _callUnityFn(fnName);

    if (_isUnload(fnName) && !unityReady) _pendingUnloads.add(call);
    _whenReady(call);
  }

  bool _isUnload(String fnName) => fnName == 'unload' || fnName == 'quit';

  void _callUnityFn(String fnName) {
    if (fnName == 'pause') unityPause = true;
    if (fnName == 'resume') unityPause = false;

    if (kIsWeb) {
      final web.MessageEvent unityFlutterBidingFn = web.MessageEvent(
        'unityFlutterBidingFnCal',
        web.MessageEventInit(
          data: fnName.toJS,
        ),
      );
      web.window.dispatchEvent(unityFlutterBidingFn);
    }

    if (_isUnload(fnName)) {
      unityReady = false;
      unityPause = false;
      _unloaded = true;
      _needsReload = true;
      _unityStreamController.add(UnityLoadedEvent(0));
    }
  }

  void messageUnity({
    required String gameObject,
    required String methodName,
    required String message,
  }) {
    _whenReady(() => _messageUnity(gameObject, methodName, message));
  }

  void _messageUnity(String gameObject, String methodName, String message) {
    if (kIsWeb) {
      final web.MessageEvent unityFlutterBiding = web.MessageEvent(
        'unityFlutterBiding',
        web.MessageEventInit(
          data: json.encode({
            "gameObject": gameObject,
            "methodName": methodName,
            "message": message,
          }).toJS,
        ),
      );
      web.window.dispatchEvent(unityFlutterBiding);
      postProcess();
    }
  }

  /// This method makes sure Unity has been refreshed and is ready to receive further messages.
  void postProcess() {
    web.Element? frame = web.window.document
        .querySelector('flt-platform-view')
        ?.querySelector('iframe');

    final JSAny? jsFrame = frame.jsify();
    if (frame != null && _isJsObjectOfType(jsFrame, 'HTMLIFrameElement')) {
      (frame as web.HTMLIFrameElement).focus();
    }
  }

  @override
  Future<bool?>? isReady() async => unityReady;

  @override
  Future<bool?>? isPaused() async => unityPause;

  @override
  Future<bool?>? isLoaded() async => unityReady;

  @override
  Future<bool?>? inBackground() async => web.document.hidden;

  /// The page starts Unity by itself, so this only waits until that is done.
  /// Returns `false` if Unity can't be started, or if it is unloaded or the
  /// widget is disposed first.
  ///
  /// Loads the page again after a failure or an [unload].
  @override
  Future<bool?>? create() {
    // Like on iOS, this cancels an unload that still waits for Unity to start.
    _pendingCalls.removeWhere(_pendingUnloads.contains);
    _pendingUnloads.clear();

    final reloadPage = _reloadPage;
    if (_needsReload && !_disposed && reloadPage != null) {
      _needsReload = false;
      _unloaded = false;
      _ready = Completer<bool>();
      reloadPage();
    }
    return _ready.future;
  }

  @override
  Future<void>? postMessage(
    String gameObject,
    dynamic methodName,
    dynamic message,
  ) async {
    messageUnity(
      gameObject: gameObject,
      methodName: methodName,
      message: message,
    );
  }

  @override
  Future<void> postJsonMessage(
    String gameObject,
    String methodName,
    Map<String, dynamic> message,
  ) async {
    messageUnity(
      gameObject: gameObject,
      methodName: methodName,
      message: json.encode(message),
    );
  }

  @override
  Future<void> pause() async {
    callUnityFn(fnName: 'pause');
  }

  @override
  Future<void> resume() async {
    callUnityFn(fnName: 'resume');
  }

  @override
  Future<void> openInNativeProcess() async {
    await channel.invokeMethod('unity#openInNativeProcess');
  }

  @override
  Future<void> unload() async {
    callUnityFn(fnName: 'unload');
  }

  @override
  Future<void> quit() async {
    callUnityFn(fnName: 'quit');
  }

  /// cancel the subscriptions when dispose called
  void _cancelSubscriptions() {
    _onUnityMessageSub?.cancel();
    _onUnitySceneLoadedSub?.cancel();
    _onUnityUnloadedSub?.cancel();
    _onUnityErrorSub?.cancel();
    _onUnityProgressSub?.cancel();

    _onUnityMessageSub = null;
    _onUnitySceneLoadedSub = null;
    _onUnityUnloadedSub = null;
    _onUnityErrorSub = null;
    _onUnityProgressSub = null;
  }

  @override
  void dispose() {
    _disposed = true;
    _cancelSubscriptions();
    _pendingCalls.clear();
    if (!_ready.isCompleted) _ready.complete(false);
    if (kIsWeb) {
      web.window.removeEventListener('message', _messageListener);
    }
  }

  // Manual type checks because `a is b` gives warning on js_interop types.
  // https://dart.dev/tools/linter-rules/invalid_runtime_check_with_js_interop_types

  // TODO: Replace these `_isJs()` checks with `a.isA<b>()` when upgrading to Dart >= 3.4.

  // This check could be replaced with `.isA<JSObject>()` on Dart 3.4+
  bool _isJsObject(JSAny? data) {
    return data?.typeofEquals('object') ?? false;
  }

  // This check could be simplified with `.isA<JSString>()` on Dart 3.4+
  bool _isJsString(JSAny? data) {
    return data?.typeofEquals('string') ?? false;
  }

  // This check could be simplified with `.isA<T>()` on Dart 3.4+
  bool _isJsObjectOfType(JSAny? data, String type) {
    return _isJsObject(data) && (data as JSObject).instanceOfString(type);
  }
}
