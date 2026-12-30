// The browser has its own controller, see web_controller_test.dart.
@TestOn('vm')
library;

import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_unity_widget/flutter_unity_widget.dart';

/// Stands in for the native side of a single Unity widget.
class NativeSide {
  NativeSide(this.tester);

  final WidgetTester tester;
  final List<MethodCall> calls = [];
  int? viewId;

  /// Events that native code sends right after it answers `unity#waitForUnity`.
  final List<MethodCall> queuedEvents = [];

  /// Events that Dart gets before the answer to `unity#waitForUnity`. That is
  /// what happens when Flutter runs Dart on the platform thread.
  final List<MethodCall> earlyEvents = [];
  Future<void> Function()? beforeReady;

  TestDefaultBinaryMessenger get messenger =>
      tester.binding.defaultBinaryMessenger;

  MethodChannel get channel =>
      MethodChannel('plugin.xraph.com/unity_view_$viewId');

  void install() {
    messenger.setMockMethodCallHandler(SystemChannels.platform_views,
        (call) async {
      if (call.method == 'create') {
        viewId = call.arguments['id'] as int;
        messenger.setMockMethodCallHandler(channel, _onCall);
        return 1;
      }
      return null;
    });
    addTearDown(() {
      messenger.setMockMethodCallHandler(SystemChannels.platform_views, null);
      messenger.setMockMethodCallHandler(channel, null);
    });
  }

  Future<Object?> _onCall(MethodCall call) async {
    calls.add(call);
    switch (call.method) {
      case 'unity#waitForUnity':
        await beforeReady?.call();
        for (final event in earlyEvents) {
          send(event.method, event.arguments);
        }
        for (final event in queuedEvents) {
          // Separate events, like messages from the engine.
          Future<void>(() => send(event.method, event.arguments));
        }
        return null;
      case 'unity#createPlayer':
      case 'unity#isPaused':
      case 'unity#inBackground':
        return true;
    }
    return null;
  }

  Future<void> send(String method, [Object? arguments]) async {
    await messenger.handlePlatformMessage(
      channel.name,
      channel.codec.encodeMethodCall(MethodCall(method, arguments)),
      (_) {},
    );
  }

  List<String> get methods => [for (final call in calls) call.method];
}

void main() {
  Future<void> pump(WidgetTester tester, Widget child) => tester.pumpWidget(
        Directionality(textDirection: TextDirection.ltr, child: child),
      );

  testWidgets(
      'events sent as soon as Unity is ready arrive after onUnityCreated',
      (tester) async {
    final native = NativeSide(tester)..install();
    native.queuedEvents.addAll(const [
      MethodCall('events#onUnityMessage', 'first'),
      MethodCall('events#onUnitySceneLoaded',
          {'name': 'Main', 'buildIndex': 0, 'isLoaded': true, 'isValid': true}),
      MethodCall('events#onUnityMessage', 'second'),
    ]);

    final log = <String>[];
    await pump(
      tester,
      UnityWidget(
        printSetupLog: false,
        onUnityCreated: (_) => log.add('created'),
        onUnityMessage: (message) => log.add('$message'),
        onUnitySceneLoaded: (scene) =>
            log.add('scene ${scene?.name} ${scene?.buildIndex}'),
      ),
    );
    await tester.pumpAndSettle();

    expect(log, ['created', 'first', 'scene Main 0', 'second']);
  });

  testWidgets('events sent before the answer also wait for onUnityCreated',
      (tester) async {
    final native = NativeSide(tester)..install();
    native.earlyEvents.addAll(const [
      MethodCall('events#onUnityMessage', 'first'),
      MethodCall('events#onUnityMessage', 'second'),
      MethodCall('events#onUnityError', {'code': 'x', 'message': 'y'}),
      MethodCall('events#onUnitySceneLoaded', {'name': 'Main'}),
      MethodCall('events#onUnityMessage', 'third'),
    ]);
    native.queuedEvents.add(const MethodCall('events#onUnityMessage', 'last'));

    final log = <String>[];
    await pump(
      tester,
      UnityWidget(
        printSetupLog: false,
        onUnityCreated: (_) => log.add('created'),
        onUnityMessage: (message) => log.add('$message'),
        onUnitySceneLoaded: (scene) => log.add('scene ${scene?.name}'),
        onUnityError: (error) => log.add('error ${error.code}'),
      ),
    );
    await tester.pumpAndSettle();

    expect(log, [
      'created',
      'first',
      'second',
      'error x',
      'scene Main',
      'third',
      'last',
    ]);
  });

  testWidgets('an error in a callback does not stop the events that waited',
      (tester) async {
    final native = NativeSide(tester)..install();
    final started = Completer<void>();
    native.beforeReady = () => started.future;

    final log = <String>[];
    final errors = <Object>[];
    await runZonedGuarded(
      () => pump(
        tester,
        UnityWidget(
          printSetupLog: false,
          onUnityCreated: (_) => log.add('created'),
          onUnityMessage: (message) {
            if (message == 'bad') throw StateError('from the app');
            log.add('$message');
          },
          onUnitySceneLoaded: (scene) => log.add('scene ${scene?.name}'),
        ),
      ),
      (error, _) => errors.add(error),
    );
    await tester.pump();
    await native.send('events#onUnityMessage', 'bad');
    await native.send('events#onUnityMessage', 'second');
    await native.send('events#onUnitySceneLoaded', {'name': 'Main'});
    await tester.pump();
    expect(log, isEmpty);

    started.complete();
    await tester.pumpAndSettle();
    expect(errors, [isStateError]);

    expect(log, ['created', 'second', 'scene Main']);
  });

  testWidgets('a removed widget does not break a batch that still waits',
      (tester) async {
    NativeSide(tester).install();
    late UnityWidgetController controller;
    await pump(
        tester,
        UnityWidget(
            printSetupLog: false, onUnityCreated: (c) => controller = c));
    await tester.pumpAndSettle();

    final batcher = UnityMessageBatcher(controller);
    batcher.send('Player', 'SetName', 'Ada');
    await pump(tester, const SizedBox());
    await tester.pump(const Duration(milliseconds: 20));
    expect(batcher.pendingCount, 0);
    expect(tester.takeException(), isNull);

    // The same exception as in earlier versions.
    batcher.send('Player', 'SetName', 'Ada');
    await expectLater(batcher.flush(), throwsA(isA<MissingPluginException>()));
    await expectLater(
        controller.isReady(), throwsA(isA<MissingPluginException>()));
  });

  testWidgets('the placeholder replaces the native view and its controller',
      (tester) async {
    final native = NativeSide(tester)..install();
    final controllers = <UnityWidgetController>[];
    final log = <String>[];
    Widget build({required bool placeholder}) => UnityWidget(
          printSetupLog: false,
          enablePlaceholder: placeholder,
          onUnityCreated: controllers.add,
          onUnityMessage: (message) => log.add('$message'),
        );

    await pump(tester, build(placeholder: false));
    await tester.pumpAndSettle();
    final firstView = native.viewId;

    await pump(tester, build(placeholder: true));
    await tester.pumpAndSettle();
    expect(native.methods, ['unity#waitForUnity', 'unity#dispose']);

    await pump(tester, build(placeholder: false));
    await tester.pumpAndSettle();
    expect(native.viewId, isNot(firstView));
    expect(controllers, hasLength(2));
    await native.send('events#onUnityMessage', 'once');
    await tester.pump();
    expect(log, ['once']);

    // And while Unity is starting.
    await pump(tester, build(placeholder: true));
    await tester.pumpAndSettle();
    native.beforeReady = () => Future<void>.delayed(const Duration(seconds: 1));
    await pump(tester, build(placeholder: false));
    await tester.pump();
    await pump(tester, build(placeholder: true));
    await tester.pump(const Duration(seconds: 2));
    expect(controllers, hasLength(2));
    expect(native.methods.last, 'unity#dispose');
    expect(tester.takeException(), isNull);
  });

  testWidgets('a batch from Unity arrives as separate messages',
      (tester) async {
    final native = NativeSide(tester)..install();
    final log = <dynamic>[];
    await pump(
      tester,
      UnityWidget(
        printSetupLog: false,
        onUnityCreated: (_) {},
        onUnityMessage: log.add,
      ),
    );
    await tester.pumpAndSettle();

    const invalid = ['@UnityMessageBatch@[1', '@UnityMessageBatch@{"a":1}'];
    await native.send('events#onUnityMessage', 'before');
    await native.send('events#onUnityMessage',
        r'@UnityMessageBatch@["1","{\"a\":\"é\"}","@UnityMessage@x",""]');
    for (final message in invalid) {
      await native.send('events#onUnityMessage', message);
    }
    await tester.pump();
    expect(
        log, ['before', '1', '{"a":"é"}', '@UnityMessage@x', '', ...invalid]);
  });

  testWidgets('native errors reach onUnityError', (tester) async {
    final native = NativeSide(tester)..install();
    UnityError? error;
    await pump(
      tester,
      UnityWidget(
        printSetupLog: false,
        onUnityCreated: (_) {},
        onUnityError: (e) => error = e,
      ),
    );
    await tester.pumpAndSettle();

    await native.send('events#onUnityError',
        {'code': UnityError.createFailed, 'message': 'no framework'});
    expect(error?.code, UnityError.createFailed);
    expect(error?.message, 'no framework');

    // Errors without a listener, and events without a meaning in Dart, are fine.
    await pump(
        tester, UnityWidget(printSetupLog: false, onUnityCreated: (_) {}));
    await native.send('events#onUnityError', {'code': 'x', 'message': 'y'});
    await native.send('events#onViewReattached', '');
    expect(tester.takeException(), isNull);
  });

  testWidgets('callbacks can be added, replaced and removed by a rebuild',
      (tester) async {
    final native = NativeSide(tester)..install();
    final log = <String>[];

    Widget build({
      UnityMessageCallback? onMessage,
      UnityUnloadCallback? onUnloaded,
    }) =>
        UnityWidget(
          printSetupLog: false,
          onUnityCreated: (_) {},
          onUnityMessage: onMessage,
          onUnityUnloaded: onUnloaded,
        );

    await pump(tester, build());
    await tester.pumpAndSettle();
    await native.send('events#onUnityMessage', 'nobody listens');

    await pump(
        tester,
        build(
          onMessage: (m) => log.add('a $m'),
          onUnloaded: () => log.add('unloaded'),
        ));
    await native.send('events#onUnityMessage', '1');
    await native.send('events#onUnityUnloaded', true);

    await pump(tester, build(onMessage: (m) => log.add('b $m')));
    await native.send('events#onUnityMessage', '2');

    await pump(tester, build());
    await native.send('events#onUnityMessage', '3');

    expect(log, ['a 1', 'unloaded', 'b 2']);
    expect(tester.takeException(), isNull);
  });

  testWidgets('a widget removed while Unity starts is cleaned up',
      (tester) async {
    final native = NativeSide(tester)..install();
    native.beforeReady = () => Future<void>.delayed(const Duration(seconds: 1));
    var created = false;
    await pump(
        tester,
        UnityWidget(
            printSetupLog: false, onUnityCreated: (_) => created = true));
    await tester.pump();
    expect(native.methods, ['unity#waitForUnity']);

    await pump(tester, const SizedBox());
    await tester.pump(const Duration(seconds: 2));

    expect(created, isFalse);
    expect(native.methods, ['unity#waitForUnity', 'unity#dispose']);
    expect(tester.takeException(), isNull);
  });

  testWidgets('postMessages sends one call with every message in order',
      (tester) async {
    final native = NativeSide(tester)..install();
    late UnityWidgetController controller;
    await pump(
        tester,
        UnityWidget(
            printSetupLog: false, onUnityCreated: (c) => controller = c));
    await tester.pumpAndSettle();
    native.calls.clear();

    await controller.postMessages(const []);
    expect(native.calls, isEmpty);

    await controller.postMessages(const [
      UnityMessage('Player', 'SetName', 'Ada'),
      UnityMessage('Player', 'SetColor', 'red'),
    ]);
    expect(native.methods, ['unity#postMessages']);
    expect(native.calls.single.arguments, [
      {'gameObject': 'Player', 'methodName': 'SetName', 'message': 'Ada'},
      {'gameObject': 'Player', 'methodName': 'SetColor', 'message': 'red'},
    ]);
  });

  testWidgets('state calls use the names that native code handles',
      (tester) async {
    final native = NativeSide(tester)..install();
    late UnityWidgetController controller;
    await pump(
        tester,
        UnityWidget(
            printSetupLog: false, onUnityCreated: (c) => controller = c));
    await tester.pumpAndSettle();
    native.calls.clear();

    expect(await controller.create(), isTrue);
    expect(await controller.isPaused(), isTrue);
    expect(await controller.inBackground(), isTrue);
    expect(native.methods,
        ['unity#createPlayer', 'unity#isPaused', 'unity#inBackground']);
  });
}
