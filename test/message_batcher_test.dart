import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_unity_widget/flutter_unity_widget.dart';

class RecordingController extends UnityWidgetController {
  final List<List<String>> batches = [];

  @override
  Future<void>? postMessages(List<UnityMessage> messages) async {
    batches.add([
      for (final m in messages) '${m.gameObject}.${m.methodName}(${m.message})'
    ]);
  }
}

/// Only has what every controller had before `postMessages` was added.
class OldController extends UnityWidgetController {
  final List<String> messages = [];

  @override
  Future<void>? postMessage(String gameObject, methodName, message) async {
    messages.add('$gameObject.$methodName($message)');
  }
}

void main() {
  late RecordingController controller;
  setUp(() => controller = RecordingController());

  testWidgets('messages go out together, once, in order', (tester) async {
    final batcher = UnityMessageBatcher(controller);
    batcher.send('A', 'x', '1');
    batcher.send('A', 'x', '1');
    batcher.sendJson('B', 'y', {'k': 2});
    expect(batcher.pendingCount, 3);
    await tester.pump(const Duration(milliseconds: 15));
    expect(controller.batches, isEmpty);

    await tester.pump(const Duration(milliseconds: 1));
    expect(controller.batches, [
      ['A.x(1)', 'A.x(1)', 'B.y({"k":2})']
    ]);

    // Nothing keeps running while there is nothing to send.
    await tester.pump(const Duration(seconds: 1));
    expect(controller.batches, hasLength(1));
  });

  testWidgets('sendLatest replaces only its own waiting messages',
      (tester) async {
    final batcher = UnityMessageBatcher(controller);
    batcher.sendLatest('A', 'pos', '1');
    batcher.send('A', 'pos', 'kept');
    batcher.send('A', 'fire', '');
    batcher.sendLatest('B', 'pos', '7');
    batcher.sendLatest('A', 'pos', '2');
    await batcher.flush();
    expect(controller.batches, [
      ['A.pos(kept)', 'A.fire()', 'B.pos(7)', 'A.pos(2)']
    ]);
  });

  testWidgets('a full batch is sent right away', (tester) async {
    final batcher = UnityMessageBatcher(controller, maxMessages: 2);
    batcher.send('A', 'x', '1');
    batcher.send('A', 'x', '2');
    batcher.send('A', 'x', '3');
    expect(controller.batches, [
      ['A.x(1)', 'A.x(2)']
    ]);
    await tester.pump(const Duration(milliseconds: 16));
    expect(controller.batches.last, ['A.x(3)']);
  });

  testWidgets('dispose drops what is waiting and stops', (tester) async {
    final batcher = UnityMessageBatcher(controller);
    batcher.send('A', 'x', '1');
    batcher.dispose();
    batcher.send('A', 'x', '2');
    await tester.pump(const Duration(seconds: 1));
    expect(controller.batches, isEmpty);
    expect(batcher.pendingCount, 0);
  });

  test('postMessages works on controllers that only have postMessage',
      () async {
    final old = OldController();
    await old.postMessages(const [
      UnityMessage('A', 'x', '1'),
      UnityMessage('A', 'x', '2'),
    ]);
    expect(old.messages, ['A.x(1)', 'A.x(2)']);
  });

  testWidgets('add takes complete messages', (tester) async {
    final batcher = UnityMessageBatcher(controller);
    batcher.add(const UnityMessage('A', 'x', '1'));
    batcher.add(UnityMessage.method('Player', 'SetSpeed', 2.5));
    await batcher.flush();
    expect(controller.batches, [
      [
        'A.x(1)',
        'FlutterMethods.Receive('
            '{"target":"Player","method":"SetSpeed","argument":2.5})',
      ]
    ]);
  });

  test('callMethod works on controllers that only have postMessage', () async {
    final old = OldController();
    await old.callMethod('Player', 'Say', 'a "quote"');
    await old.callMethod('Player', 'Jump');
    expect(old.messages, [
      r'FlutterMethods.Receive({"target":"Player","method":"Say",'
          r'"argument":"a \"quote\""})',
      'FlutterMethods.Receive('
          '{"target":"Player","method":"Jump","argument":null})',
    ]);
    expect(
        () => old.callMethod('Player', 'Say', Object()), throwsA(isA<Error>()));
  });
}
