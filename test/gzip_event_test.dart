@TestOn('vm')
library;

import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_unity_widget/src/helpers/custom_event.dart';

void main() {
  test('compressed bytes, also in parts', () {
    final bytes = Uint8List.fromList(List.generate(5000, (i) => i % 7));
    final zipped = gzip.encode(bytes);
    final events = <UnityCustomEvent>[];
    final dispatcher = UnityMessageDispatcher((_, __, ___) {});

    void send(List<int> bytes, [Map<String, Object?> extra = const {}]) =>
        dispatcher.dispatch(
          '@UnityEvent@${jsonEncode({
                'source': 'S',
                'name': 'n',
                'type': 'gzip',
                'data': base64.encode(bytes),
                ...extra,
              })}',
          onEvent: events.add,
        );

    send(zipped);
    send(zipped.sublist(0, 10), {'transfer': 1, 'part': 0, 'parts': 2});
    send(zipped.sublist(10), {'transfer': 1, 'part': 1, 'parts': 2});
    expect(events, hasLength(2));
    expect(events[0].data, isA<Uint8List>());
    expect(events[0].data, bytes);
    expect(events[1].data, bytes);

    // An incomplete one is passed on as it is.
    final messages = <dynamic>[];
    for (final length in [0, 5, 12, zipped.length - 8, zipped.length - 1]) {
      dispatcher.dispatch(
        '@UnityEvent@${jsonEncode({
              'source': 'S',
              'name': 'n',
              'type': 'gzip',
              'data': base64.encode(zipped.sublist(0, length)),
            })}',
        onEvent: events.add,
        onMessage: messages.add,
      );
    }
    expect(events, hasLength(2));
    expect(messages, hasLength(5));
  });
}
