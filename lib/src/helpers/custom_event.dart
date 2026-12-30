import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/foundation.dart';

import 'gunzip_io.dart' if (dart.library.js_interop) 'gunzip_web.dart';

// The same prefix as in FlutterEvents.cs.
const String _eventPrefix = '@UnityEvent@';

/// An event that a script in Unity has sent with `FlutterEvents`, or with one of
/// the `SendToFlutter` methods of a `FlutterBehaviour`.
///
/// ```dart
/// UnityWidget(
///   onUnityCreated: (controller) {},
///   onUnityEvent: (event) {
///     if (event.source == 'Player' && event.name == 'died') {
///       print(event.data['score']);
///     }
///   },
/// )
/// ```
class UnityCustomEvent {
  const UnityCustomEvent({
    required this.source,
    required this.name,
    this.data,
    this.isPartial = false,
    void Function(Object? value)? onReply,
  }) : _onReply = onReply;

  /// The script that sent the event, by default the name of its game object.
  final String source;

  /// What happened.
  final String name;

  /// The decoded json: a map, list, string, number, bool or null.
  /// This is a [Uint8List] for an event that was sent with `SendBytes`.
  final dynamic data;

  /// Whether [data] only has the fields that changed since the previous event.
  /// That is the case for `SendChanges`, except the first time.
  final bool isPartial;

  final void Function(Object? value)? _onReply;

  /// Whether Unity waits for a [reply], because it was sent with `Request`.
  bool get needsReply => _onReply != null;

  /// Answers a `Request` from Unity. [value] can be anything that [json.encode]
  /// accepts, or a [Uint8List]. Unity ignores every answer after the first.
  void reply([Object? value]) {
    final onReply = _onReply;
    if (onReply == null) {
      throw StateError('Unity does not wait for a reply to $source.$name');
    }
    onReply(value);
  }

  @override
  String toString() => 'UnityCustomEvent($source, $name, $data)';
}

/// Encodes a value for C#, where a byte[] is a base64 string in json.
Object? encodeUnityArgument(Object? value) =>
    value is Uint8List ? base64.encode(value) : value;

/// Turns messages from Unity into events, and passes on the other messages.
class UnityMessageDispatcher {
  UnityMessageDispatcher(this._postMessage);

  final void Function(String gameObject, String methodName, String message)
      _postMessage;

  // Unity sends the parts of large data one by one.
  final BytesBuilder _bytes = BytesBuilder(copy: false);
  int? _transfer;
  int _nextPart = 0;

  void dispatch(
    dynamic message, {
    void Function(dynamic message)? onMessage,
    void Function(UnityCustomEvent event)? onEvent,
  }) {
    // Without a listener the event is a normal message, so it doesn't get lost
    // without a trace.
    if (onEvent != null &&
        message is String &&
        message.startsWith(_eventPrefix)) {
      final UnityCustomEvent? event;
      try {
        event = _read(json.decode(message.substring(_eventPrefix.length)));
      } catch (e) {
        // Not an event after all.
        if (onMessage == null) {
          debugPrint('UnityWidget: could not read an event from Unity: $e');
        }
        onMessage?.call(message);
        return;
      }
      if (event != null) onEvent(event);
      return;
    }

    onMessage?.call(message);
  }

  /// Returns null when there are parts to come.
  UnityCustomEvent? _read(dynamic json) {
    final type = json['type'];
    dynamic data = json['data'];

    if (type == 'bytes' || type == 'gzip') {
      final bytes = _readBytes(json, base64.decode(data as String));
      if (bytes == null) return null;
      data = type == 'gzip' ? gunzip(bytes) : bytes;
    }

    final request = json['request'];
    return UnityCustomEvent(
      source: json['source'] as String,
      name: json['name'] as String,
      data: data,
      isPartial: type == 'changes',
      onReply: request == null ? null : (value) => _reply(request, value),
    );
  }

  Uint8List? _readBytes(dynamic json, Uint8List bytes) {
    final parts = json['parts'] as int?;
    if (parts == null) return bytes;

    final transfer = json['transfer'] as int;
    final part = json['part'] as int;
    if (part == 0) {
      _bytes.clear();
      _transfer = transfer;
      _nextPart = 0;
    }
    // This widget was not there yet for the first part, or Unity has restarted.
    if (transfer != _transfer || part != _nextPart) {
      _bytes.clear();
      _transfer = null;
      return null;
    }

    _bytes.add(bytes);
    _nextPart++;
    if (_nextPart < parts) return null;
    _transfer = null;
    return _bytes.takeBytes();
  }

  void _reply(dynamic request, Object? value) {
    _postMessage(
      'FlutterMethods',
      'ReceiveReply',
      json.encode({'request': request, 'data': encodeUnityArgument(value)}),
    );
  }
}
