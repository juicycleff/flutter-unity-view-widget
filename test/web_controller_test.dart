@TestOn('browser')
library;

import 'dart:convert';
import 'dart:js_interop';
import 'dart:js_interop_unsafe';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_unity_widget/src/helpers/types.dart';
import 'package:flutter_unity_widget/src/web/unity_widget.dart';
import 'package:flutter_unity_widget/src/web/web_unity_widget_controller.dart';
import 'package:flutter_unity_widget/src/web/web_unity_widget_view.dart';
import 'package:flutter_web_plugins/flutter_web_plugins.dart';
import 'package:web/web.dart' as web;
import 'package:webview_flutter_web/webview_flutter_web.dart';

/// Records what the Unity page would receive.
class UnityPage {
  UnityPage() {
    web.window.addEventListener('unityFlutterBiding', _onMessage);
    web.window.addEventListener('unityFlutterBidingFnCal', _onFunction);
    addTearDown(() {
      web.window.removeEventListener('unityFlutterBiding', _onMessage);
      web.window.removeEventListener('unityFlutterBidingFnCal', _onFunction);
    });
  }

  final List<String> received = [];

  late final JSFunction _onMessage = ((web.MessageEvent event) {
    final data = json.decode((event.data as JSString).toDart) as Map;
    received
        .add('${data['gameObject']}.${data['methodName']}(${data['message']})');
  }).toJS;

  late final JSFunction _onFunction = ((web.MessageEvent event) {
    received.add((event.data as JSString).toDart);
  }).toJS;

  void post(Object data) {
    web.window.dispatchEvent(
        web.MessageEvent('message', web.MessageEventInit(data: data.jsify())));
  }
}

/// Replaces a function of the browser until the end of the test.
void replaceFunction(
    JSObject owner, String name, JSFunction Function(JSFunction) replacement) {
  final original = owner[name] as JSFunction;
  owner[name] = replacement(original);
  addTearDown(() => owner[name] = original);
}

/// A [UnityWidget] whose state exists without loading the Unity page.
Future<WebUnityWidgetController> createController(
  WidgetTester tester, {
  void Function(dynamic)? onMessage,
  void Function(UnityError)? onError,
  void Function(double)? onProgress,
  void Function()? onUnloaded,
  void Function()? reloadPage,
  bool Function(web.MessageEvent)? isFromPage,
}) async {
  await tester.pumpWidget(Directionality(
    textDirection: TextDirection.ltr,
    child: UnityWidget(
      enablePlaceholder: true,
      onUnityCreated: (_) {},
      onUnityMessage: onMessage,
      onUnityError: onError,
      onUnityProgress: onProgress,
      onUnityUnloaded: onUnloaded,
    ),
  ));
  return WebUnityWidgetController.init(
      0, tester.state<WebUnityWidgetState>(find.byType(UnityWidget)),
      reloadPage: reloadPage, isFromPage: isFromPage);
}

void main() {
  testWidgets('what is sent before Unity is ready arrives once it is, in order',
      (tester) async {
    final page = UnityPage();
    final controller = await createController(tester);

    controller.postMessage('A', 'x', '1');
    controller.postMessages(const [
      UnityMessage('A', 'x', '2'),
      UnityMessage('A', 'x', '3'),
    ]);
    controller.pause();
    await tester.pump();
    expect(page.received, isEmpty);
    expect(await controller.isReady(), isFalse);
    expect(await controller.isLoaded(), isFalse);

    page.post('unityReady');
    await tester.pump();
    expect(page.received, ['A.x(1)', 'A.x(2)', 'A.x(3)', 'pause']);
    expect(await controller.isReady(), isTrue);
    expect(await controller.isPaused(), isTrue);

    controller.resume();
    expect(await controller.isPaused(), isFalse);
    expect(await controller.inBackground(), isA<bool>());
    controller.dispose();
  });

  testWidgets('create waits for Unity, or for dispose', (tester) async {
    final page = UnityPage();
    final first = await createController(tester);
    final created = first.create();
    page.post('unityReady');
    expect(await created, isTrue);
    first.dispose();

    final second = await createController(tester);
    final never = second.create();
    second.dispose();
    expect(await never, isFalse);
  });

  testWidgets('messages from Unity reach the current callback', (tester) async {
    final page = UnityPage();
    final received = <dynamic>[];
    final controller = await createController(tester, onMessage: received.add);
    page.post({'name': 'onUnityMessage', 'data': 'hi'});
    page.post({
      'name': 'onUnityMessage',
      'data': '@UnityMessageBatch@["1","2"]',
    });
    await tester.pump();
    expect(received, ['hi', '1', '2']);
    controller.dispose();
  });

  testWidgets('a failed load is reported, and create tries again',
      (tester) async {
    final page = UnityPage();
    final errors = <UnityError>[];
    var reloads = 0;
    final controller = await createController(tester,
        onError: errors.add, reloadPage: () => reloads++);

    controller.postMessage('A', 'x', '1');
    final first = controller.create();
    page.post({
      'name': 'onUnityError',
      'data': {'code': UnityError.createFailed, 'message': 'HTTP 404'},
    });
    expect(await first, isFalse);
    await tester.pump();
    expect(errors.single.code, UnityError.createFailed);
    expect(errors.single.message, 'HTTP 404');
    expect(await controller.isReady(), isFalse);
    expect(reloads, 0);

    final second = controller.create();
    final third = controller.create();
    expect(reloads, 1);
    page.post('unityReady');
    expect(await second, isTrue);
    expect(await third, isTrue);
    expect(page.received, ['A.x(1)']);
    expect(await controller.create(), isTrue);
    expect(reloads, 1);
    controller.dispose();
  });

  testWidgets('an error while Unity runs does not make it unavailable',
      (tester) async {
    final page = UnityPage();
    var reloads = 0;
    final controller =
        await createController(tester, reloadPage: () => reloads++);
    page.post('unityReady');
    page.post({'name': 'onUnityError', 'data': null});
    expect(await controller.isReady(), isTrue);
    expect(await controller.create(), isTrue);
    expect(reloads, 0);
    controller.dispose();
  });

  testWidgets('loading progress stays between 0 and 1', (tester) async {
    final page = UnityPage();
    final progress = <double>[];
    final controller = await createController(tester, onProgress: progress.add);
    for (final value in [0, 0.5, 'x', null, 1.2]) {
      page.post({'name': 'onUnityProgress', 'data': value});
    }
    await tester.pump();
    expect(progress, [0.0, 0.5, 1.0]);
    controller.dispose();
  });

  testWidgets('create loads the page again after an unload', (tester) async {
    final page = UnityPage();
    var unloads = 0, reloads = 0;
    final controller = await createController(tester,
        onUnloaded: () => unloads++, reloadPage: () => reloads++);
    page.post('unityReady');

    await controller.unload();
    await tester.pump();
    expect(page.received, ['unload']);
    expect(unloads, 1);
    expect(await controller.isReady(), isFalse);
    expect(await controller.isLoaded(), isFalse);

    // Like on Android and iOS, there is no Unity that can get this.
    controller.postMessage('A', 'x', 'lost');
    final created = controller.create();
    expect(reloads, 1);
    controller.postMessage('A', 'x', '1');
    page.post('unityReady');
    expect(await created, isTrue);
    expect(await controller.isLoaded(), isTrue);
    expect(page.received, ['unload', 'A.x(1)']);
    controller.dispose();
  });

  testWidgets('the page of another widget is ignored', (tester) async {
    final page = UnityPage();
    var mine = false;
    final controller = await createController(tester, isFromPage: (_) => mine);
    controller.postMessage('A', 'x', '1');
    page.post('unityReady');
    expect(await controller.isReady(), isFalse);
    expect(page.received, isEmpty);

    mine = true;
    page.post('unityReady');
    expect(await controller.isReady(), isTrue);
    expect(page.received, ['A.x(1)']);
    controller.dispose();
  });

  testWidgets('an unload before Unity is ready waits, unless create follows',
      (tester) async {
    final page = UnityPage();
    final first = await createController(tester);
    first.unload();
    page.post('unityReady');
    expect(page.received, ['unload']);
    expect(await first.isLoaded(), isFalse);
    first.dispose();

    page.received.clear();
    final second = await createController(tester);
    second.unload();
    final created = second.create();
    page.post('unityReady');
    expect(await created, isTrue);
    expect(page.received, isEmpty);
    second.dispose();

    final third = await createController(tester, reloadPage: () {});
    page.post({'name': 'onUnityError', 'data': null});
    third.unload();
    third.create();
    page.post('unityReady');
    expect(await third.isLoaded(), isTrue);
    expect(page.received, isEmpty);
    third.dispose();
  });

  testWidgets('create cancels every unload that still waits', (tester) async {
    final page = UnityPage();
    var unloads = 0;
    final controller =
        await createController(tester, onUnloaded: () => unloads++);
    controller.unload();
    controller.unload();
    controller.quit();
    final created = controller.create();
    page.post('unityReady');
    expect(await created, isTrue);
    expect(await controller.isLoaded(), isTrue);
    await tester.pump();
    expect(page.received, isEmpty);
    expect(unloads, 0);
    controller.dispose();
  });

  testWidgets('create returns false when an unload follows', (tester) async {
    final page = UnityPage();
    var unloads = 0;
    final controller =
        await createController(tester, onUnloaded: () => unloads++);
    final created = controller.create();
    controller.unload();
    controller.unload();
    controller.postMessage('A', 'x', 'lost');
    page.post('unityReady');
    expect(await created, isFalse);
    expect(await controller.isLoaded(), isFalse);
    await tester.pump();
    expect(page.received, ['unload']);
    expect(unloads, 1);
    controller.dispose();
  });

  testWidgets('Unity that still starts after an error is ready',
      (tester) async {
    final page = UnityPage();
    var reloads = 0;
    final controller =
        await createController(tester, reloadPage: () => reloads++);
    final first = controller.create();
    controller.handleError(
        const UnityError(code: UnityError.pageNotFound, message: 'wrong'));
    expect(await first, isFalse);

    page.post('unityReady');
    expect(await controller.isReady(), isTrue);
    expect(await controller.create(), isTrue);
    expect(reloads, 0);
    controller.dispose();
  });

  testWidgets('an unload after an error counts if Unity still starts',
      (tester) async {
    final page = UnityPage();
    final controller = await createController(tester, reloadPage: () {});
    controller.handleError(
        const UnityError(code: UnityError.createFailed, message: 'wrong'));
    controller.unload();
    page.post('unityReady');
    expect(page.received, ['unload']);
    expect(await controller.isLoaded(), isFalse);
    controller.dispose();
  });

  test('a response that is not the Unity page is an error', () {
    String? code(int status, String body) =>
        findUnityPageError('u', status, body)?.code;
    const unity = "<title>Unity WebGL Player</title><script>x('unityReady')";

    expect(code(200, unity), isNull);
    expect(code(404, unity), UnityError.pageNotFound);
    expect(code(500, unity), UnityError.createFailed);
    expect(code(403, ''), UnityError.createFailed);
    // The page of the app itself, or of the server.
    expect(
        code(200,
            '<title>unity_app</title><script src="flutter_bootstrap.js" async>'),
        UnityError.pageNotFound);
    expect(code(200, '<h1>Not found</h1>'), UnityError.pageNotFound);
    expect(code(200, '<title>unity_app</title><script>_flutter.loader.load()'),
        UnityError.pageNotFound);
    // A custom template can have its code in another file.
    expect(code(200, '<canvas id="unity-canvas"></canvas><script src="a.js">'),
        isNull);
    expect(
        code(200,
            '<canvas id="unity-canvas"></canvas><script src="flutter.js">'),
        isNull);
  });

  testWidgets('the page of the app is cleared before the frame is shown',
      (tester) async {
    WebWebViewPlatform.registerWith(webPluginRegistrar);
    final frames = <web.HTMLIFrameElement>[];
    replaceFunction(
        web.document as JSObject,
        'createElement',
        (original) => ((JSString tag) {
              final element = original.callAsFunction(web.document, tag);
              if (tag.toDart == 'iframe') {
                frames.add(element as web.HTMLIFrameElement);
              }
              return element;
            }).toJS);
    replaceFunction(
        web.window as JSObject,
        'fetch',
        (_) => ((JSAny url) => Future<web.Response>.value(web.Response(
                '<script src="flutter_bootstrap.js"></script>'.toJS))
            .toJS).toJS);

    final errors = <String>[];
    await tester.pumpWidget(Directionality(
      textDirection: TextDirection.ltr,
      child: WebUnityWidgetView(
        onWebViewCreated: (_, __) {},
        onError: (error) => errors.add(error.code),
        unityOptions: const {},
      ),
    ));
    for (var i = 0; i < 5; i++) {
      await tester.runAsync(
          () => Future<void>.delayed(const Duration(milliseconds: 20)));
      await tester.pump();
    }
    expect(errors, [UnityError.pageNotFound]);
    expect(frames.single.contentWindow, isNull);
    expect(frames.single.src, 'about:blank');
  });

  testWidgets('loading the page again adds nothing to the browser history',
      (tester) async {
    WebWebViewPlatform.registerWith(webPluginRegistrar);
    // Tests don't show platform views, but a frame only loads in the document.
    replaceFunction(
        web.document as JSObject,
        'createElement',
        (original) => ((JSString tag) {
              final element = original.callAsFunction(web.document, tag);
              if (tag.toDart == 'iframe') {
                web.document.body!.append(element as web.HTMLElement);
              }
              return element;
            }).toJS);

    late void Function() reload;
    await tester.pumpWidget(Directionality(
      textDirection: TextDirection.ltr,
      child: WebUnityWidgetView(
        onWebViewCreated: (reloadPage, _) => reload = reloadPage,
        onError: (_) {},
        unityOptions: const {},
      ),
    ));
    await tester.runAsync(() async {
      Future<void> wait() =>
          Future<void>.delayed(const Duration(milliseconds: 500));
      await wait();
      final frame = web.document.querySelector('body > iframe')!;
      final length = web.window.history.length;
      for (var i = 0; i < 2; i++) {
        reload();
        await wait();
      }
      expect(web.window.history.length, length);
      frame.remove();
    });
  });

  testWidgets('a page that answers works, even if checking it failed',
      (tester) async {
    var hasAnswered = false, isBrowserError = false;
    bool? works;
    void wait() {
      works = null;
      waitForUnityPage(
        hasAnswered: () => hasAnswered,
        isBrowserError: () => isBrowserError,
      ).then((value) => works = value);
    }

    // An older export, it only answers when Unity has started.
    wait();
    await tester.pump(const Duration(seconds: 4));
    expect(works, isNull);
    hasAnswered = true;
    await tester.pump(const Duration(seconds: 1));
    expect(works, isTrue);

    hasAnswered = false;
    wait();
    for (var i = 0; i < 10; i++) {
      await tester.pump(const Duration(seconds: 1));
    }
    expect(works, isFalse);

    isBrowserError = true;
    wait();
    await tester.pump(const Duration(seconds: 1));
    expect(works, isFalse);
  });
}
