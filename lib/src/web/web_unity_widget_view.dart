import 'dart:js_interop';

import 'package:flutter/material.dart';
import 'package:web/web.dart' as web;
import 'package:webview_flutter_platform_interface/webview_flutter_platform_interface.dart';
import 'package:webview_flutter_web/webview_flutter_web.dart';

import '../helpers/types.dart';

/// Mainly for internal use. Tells what is wrong with the response for the Unity
/// page, or returns null when it looks like a Unity page.
UnityError? findUnityPageError(String url, int status, String body) {
  if (status == 404) {
    return UnityError(
      code: UnityError.pageNotFound,
      message: '$url does not exist, export WebGL from Unity first.',
    );
  }
  if (status >= 400) {
    return UnityError(
      code: UnityError.createFailed,
      message: 'Failed to download $url (HTTP $status)',
    );
  }

  // Many servers answer with the page of the app when a file does not exist.
  // Be careful with other pages, they can come from a custom WebGL template.
  if (_isFlutterPage(body) ||
      (!body.contains('unityReady') && !body.toLowerCase().contains('unity'))) {
    return UnityError(
      code: UnityError.pageNotFound,
      message: 'The server returned another page for $url. '
          'Export WebGL from Unity first.',
    );
  }
  return null;
}

bool _isFlutterPage(String body) =>
    !body.contains('unityReady') &&
    !body.contains('createUnityInstance') &&
    (body.contains('flutter_bootstrap.js') ||
        body.contains('_flutter.loader') ||
        body.contains('main.dart.js'));

/// Mainly for internal use. Waits until the page has sent something, returns
/// false if it doesn't.
Future<bool> waitForUnityPage({
  required bool Function() hasAnswered,
  required bool Function() isBrowserError,
}) async {
  // Pages from older exports send nothing before Unity has started.
  for (var seconds = 0; seconds < 10; seconds++) {
    await Future<void>.delayed(const Duration(seconds: 1));
    if (hasAnswered()) return true;
    if (isBrowserError()) return false;
  }
  return false;
}

class WebUnityWidgetView extends StatefulWidget {
  const WebUnityWidgetView({
    super.key,
    required this.onWebViewCreated,
    required this.onError,
    required this.unityOptions,
  });

  final Map<String, dynamic> unityOptions;

  /// Gets a function that loads the page again, and one that tells if a message
  /// comes from this page.
  final void Function(void Function() reloadPage,
      bool Function(web.MessageEvent event) isFromPage) onWebViewCreated;
  final void Function(UnityError error) onError;

  @override
  State<WebUnityWidgetView> createState() => _WebUnityWidgetViewState();
}

class _WebUnityWidgetViewState extends State<WebUnityWidgetView> {
  final WebWebViewControllerCreationParams _params =
      WebWebViewControllerCreationParams();
  late final PlatformWebViewController _controller =
      PlatformWebViewController(_params);
  int _attempt = 0;
  // Whether the page of this attempt has sent something.
  bool _hasAnswered = false;

  late final JSFunction _messageListener = ((web.MessageEvent event) {
    if (_hasAnswered || !_isFromPage(event)) return;
    final message = '${event.data.dartify()}';
    _hasAnswered =
        message.contains('unityReady') || message.contains('onUnity');
  }).toJS;

  @override
  void initState() {
    super.initState();
    web.window.addEventListener('message', _messageListener);
    _loadPage();
    widget.onWebViewCreated(_loadPage, _isFromPage);
  }

  @override
  void dispose() {
    web.window.removeEventListener('message', _messageListener);
    super.dispose();
  }

  bool _isFromPage(web.MessageEvent event) {
    final page = _frame.contentWindow;
    return page != null && page == event.source;
  }

  // ignore: invalid_use_of_visible_for_testing_member
  web.HTMLIFrameElement get _frame => _params.iFrame;

  void _clearFrame() {
    final page = _frame.contentWindow;
    if (page == null) {
      // The widget isn't on the screen yet, so nothing has loaded.
      _frame.src = 'about:blank';
    } else {
      // Setting src would add an entry to the history of the browser, and going
      // back would then load an old page in the frame.
      page.location.replace('about:blank');
    }
  }

  Future<void> _loadPage() async {
    if (!mounted) return;

    final attempt = ++_attempt;
    if (attempt > 1) {
      // The frame can't go from the error page of the browser to the same page
      // again. This also stops messages from the page that it shows now.
      _clearFrame();
      await const web.EventStreamProvider<web.Event>('load')
          .forTarget(_frame)
          .first
          .timeout(const Duration(seconds: 1), onTimeout: () => web.Event(''));
      if (!mounted || attempt != _attempt) return;
    }

    _hasAnswered = false;
    final url = '${_getBasePath()}/UnityLibrary/index.html';
    _controller.loadRequest(LoadRequestParams(uri: Uri.parse(url)));
    _checkPage(url, attempt);
  }

  // An iframe does not tell when its page is missing.
  Future<void> _checkPage(String url, int attempt) async {
    UnityError? error;
    try {
      // Not HEAD, the server of `flutter run` always answers that with a 404.
      final response = await web.window.fetch(url.toJS).toDart;
      final body = (await response.text().toDart).toDart;
      error = findUnityPageError(url, response.status, body);
      if (mounted && attempt == _attempt && _isFlutterPage(body)) {
        // Otherwise the app would run in the frame, and load itself again there.
        _clearFrame();
      }
    } catch (e) {
      // The page can still work, for example when only this request is blocked.
      // It reports its own errors then.
      final works = await waitForUnityPage(
        hasAnswered: () => !mounted || attempt != _attempt || _hasAnswered,
        isBrowserError: () => _frame.contentDocument == null,
      );
      if (works) return;
      error = UnityError(
        code: UnityError.createFailed,
        message: 'Failed to download $url ($e)',
      );
    }

    if (error != null && mounted && attempt == _attempt) widget.onError(error);
  }

  @override
  Widget build(BuildContext context) {
    return PlatformWebViewWidget(
      PlatformWebViewWidgetCreationParams(controller: _controller),
    ).build(context);
  }

  static String _getBasePath() {
    var prefix = Uri.base.origin + Uri.base.path;
    if (prefix.endsWith("/")) prefix = prefix.substring(0, prefix.length - 1);
    return prefix;
  }
}
