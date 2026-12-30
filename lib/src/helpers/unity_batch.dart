import 'dart:convert';

// The same prefix as in FlutterMessageBatcher.cs.
const String _batchPrefix = '@UnityMessageBatch@';

/// Splits a batch from `FlutterMessageBatcher` in Unity into its messages.
/// Every other message is returned as it is.
List<dynamic> unpackUnityMessage(dynamic message) {
  if (message is String && message.startsWith(_batchPrefix)) {
    try {
      return json.decode(message.substring(_batchPrefix.length)) as List;
    } catch (_) {
      // Not a batch after all.
    }
  }
  return [message];
}
