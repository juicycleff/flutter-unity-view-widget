import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_unity_widget/flutter_unity_widget.dart';
import 'package:flutter_unity_widget/src/helpers/custom_event.dart';

String event(Map<String, Object?> json) => '@UnityEvent@${jsonEncode(json)}';

void main() {
  late List<UnityCustomEvent> events;
  late List<dynamic> messages;
  late List<String> posted;
  late UnityMessageDispatcher dispatcher;

  setUp(() {
    events = [];
    messages = [];
    posted = [];
    dispatcher = UnityMessageDispatcher(
        (object, method, message) => posted.add('$object.$method($message)'));
  });

  void dispatch(dynamic message) => dispatcher.dispatch(message,
      onMessage: messages.add, onEvent: events.add);

  Map<String, Object?> part(int transfer, int part, int parts, List<int> bytes,
          {String type = 'bytes'}) =>
      {
        'source': 'Cam',
        'name': 'shot',
        'type': type,
        'data': base64.encode(bytes),
        'transfer': transfer,
        'part': part,
        'parts': parts,
      };

  test('an event has its decoded data', () {
    dispatch(event({
      'source': 'Player',
      'name': 'moved',
      'data': {
        'at': {'x': 1.5}
      }
    }));
    dispatch(event({'source': 'Player', 'name': 'died'}));

    expect(messages, isEmpty);
    expect(events[0].source, 'Player');
    expect(events[0].name, 'moved');
    expect(events[0].data['at']['x'], 1.5);
    expect(events[0].isPartial, isFalse);
    expect(events[0].needsReply, isFalse);
    expect(events[0].reply, throwsStateError);
    expect(events[1].data, isNull);
  });

  test('only the changed fields', () {
    dispatch(event({
      'source': 'S',
      'name': 'state',
      'type': 'changes',
      'data': {'score': 2}
    }));
    expect(events.single.isPartial, isTrue);
    expect(events.single.data, {'score': 2});
  });

  test('without a listener for events they are normal messages', () {
    final message = event({'source': 'S', 'name': 'n'});
    dispatcher.dispatch(message, onMessage: messages.add);
    expect(messages, [message]);
  });

  test('other and broken messages are passed on', () {
    final broken = [
      '@UnityEvent@',
      '@UnityEvent@{',
      '@UnityEvent@[]',
      event({'name': 'no source'}),
      event({'source': 'S', 'name': 'n', 'type': 'bytes', 'data': '!'}),
      event({'source': 'S', 'name': 'n', 'type': 'bytes'}),
    ];
    for (final message in ['hi', null, 3, ...broken]) {
      dispatch(message);
    }
    expect(messages, ['hi', null, 3, ...broken]);
    expect(events, isEmpty);
  });

  test('an error in the callback is not mistaken for a broken message', () {
    expect(
        () => dispatcher.dispatch(event({'source': 'S', 'name': 'n'}),
            onMessage: messages.add, onEvent: (_) => throw StateError('app')),
        throwsStateError);
    expect(messages, isEmpty);
  });

  test('bytes', () {
    dispatch(event({
      'source': 'S',
      'name': 'n',
      'type': 'bytes',
      'data': base64.encode([1, 2, 255])
    }));
    expect(events.single.data, isA<Uint8List>());
    expect(events.single.data, [1, 2, 255]);
  });

  test('bytes in parts arrive once, in one piece', () {
    dispatch(event(part(1, 0, 3, [1, 2])));
    dispatch(event(part(1, 1, 3, [3, 4])));
    expect(events, isEmpty);
    dispatch(event({'source': 'S', 'name': 'between'}));
    dispatch(event(part(1, 2, 3, [5])));
    expect([for (final event in events) event.name], ['between', 'shot']);
    expect(events.last.data, [1, 2, 3, 4, 5]);
    expect(messages, isEmpty);
  });

  test('incomplete parts are dropped', () {
    // This widget was added halfway.
    dispatch(event(part(1, 1, 3, [3])));
    dispatch(event(part(1, 2, 3, [5])));
    // Unity was unloaded halfway, and starts counting again.
    dispatch(event(part(2, 0, 2, [9])));
    dispatch(event(part(1, 0, 2, [1])));
    dispatch(event(part(1, 1, 2, [2])));
    // A part is missing.
    dispatch(event(part(2, 0, 3, [7])));
    dispatch(event(part(2, 2, 3, [8])));
    expect(messages, isEmpty);
    expect(events.single.data, [1, 2]);
  });

  test('a reply reaches Unity', () {
    dispatch(event({'source': 'S', 'name': 'ask', 'request': 'a1-7'}));
    expect(events.single.needsReply, isTrue);
    events.single.reply({'name': 'Ada'});
    events.single.reply(Uint8List.fromList([1, 2]));
    events.single.reply();
    expect(posted, [
      'FlutterMethods.ReceiveReply({"request":"a1-7","data":{"name":"Ada"}})',
      'FlutterMethods.ReceiveReply({"request":"a1-7","data":"AQI="})',
      'FlutterMethods.ReceiveReply({"request":"a1-7","data":null})',
    ]);
  });

  test('bytes for a C# method are sent as base64', () {
    final message =
        UnityMessage.method('Cam', 'Load', Uint8List.fromList([1, 2]));
    expect(jsonDecode(message.message)['argument'], 'AQI=');
  });
}
