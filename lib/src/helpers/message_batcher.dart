import 'dart:async';
import 'dart:convert';

import 'package:flutter/services.dart';

import '../facade_controller.dart';
import 'types.dart';

/// Collects messages for Unity and sends them together, once per [interval].
///
/// Every call from Flutter to native code has a fixed cost, which adds up when
/// you send many small messages, for example while the user drags a slider.
///
/// ```dart
/// final batcher = UnityMessageBatcher(controller);
/// batcher.send('Player', 'Fire', 'left');
/// batcher.sendLatest('Player', 'SetSpeed', '$speed');
/// ```
///
/// Unity still receives separate messages, in the order you sent them.
/// No changes are needed in your Unity project.
class UnityMessageBatcher {
  UnityMessageBatcher(
    this._controller, {
    this.interval = const Duration(milliseconds: 16),
    this.maxMessages = 200,
  }) : assert(maxMessages > 0);

  final UnityWidgetController _controller;

  /// How long to collect messages, starting at the first one.
  final Duration interval;

  /// Send right away when this many messages are waiting.
  final int maxMessages;

  final List<_QueuedMessage> _queue = [];
  Timer? _timer;
  bool _disposed = false;

  /// The number of messages that have not been sent yet.
  int get pendingCount => _queue.length;

  /// Adds a message to the batch. All of them reach Unity.
  void send(String gameObject, String methodName, String message) {
    _add(_QueuedMessage(UnityMessage(gameObject, methodName, message)));
  }

  /// Like [send], for example for a [UnityMessage.method].
  void add(UnityMessage message) => _add(_QueuedMessage(message));

  /// Like [send], with [message] encoded as json.
  void sendJson(
      String gameObject, String methodName, Map<String, dynamic> message) {
    send(gameObject, methodName, json.encode(message));
  }

  /// Adds a message that replaces a waiting [sendLatest] message for the same
  /// [gameObject] and [methodName].
  ///
  /// Use this for values where only the latest one matters, like a position.
  /// The message is sent in the order of its last update.
  void sendLatest(String gameObject, String methodName, String message) {
    _queue.removeWhere((queued) =>
        queued.replaceable &&
        queued.message.gameObject == gameObject &&
        queued.message.methodName == methodName);
    _add(_QueuedMessage(
      UnityMessage(gameObject, methodName, message),
      replaceable: true,
    ));
  }

  void _add(_QueuedMessage queued) {
    if (_disposed) return;

    _queue.add(queued);
    if (_queue.length >= maxMessages) {
      _autoFlush();
    } else {
      _timer ??= Timer(interval, _autoFlush);
    }
  }

  Future<void> _autoFlush() async {
    try {
      await flush();
    } on MissingPluginException {
      // The widget was removed, so there is no Unity to send to.
    }
  }

  /// Sends the waiting messages now.
  Future<void> flush() async {
    _timer?.cancel();
    _timer = null;
    if (_queue.isEmpty) return;

    final messages = [for (final queued in _queue) queued.message];
    _queue.clear();
    await _controller.postMessages(messages);
  }

  /// Stops the batcher. Messages that are still waiting are dropped,
  /// call [flush] first if Unity has to receive them.
  void dispose() {
    _disposed = true;
    _timer?.cancel();
    _timer = null;
    _queue.clear();
  }
}

class _QueuedMessage {
  _QueuedMessage(this.message, {this.replaceable = false});

  final UnityMessage message;
  final bool replaceable;
}
