import 'dart:convert';

import 'custom_event.dart';

/// A single message for a method on a Unity game object.
class UnityMessage {
  const UnityMessage(this.gameObject, this.methodName, this.message);

  /// Calls a C# method that has the `[FlutterMethod]` attribute.
  ///
  /// [target] is the name of a `FlutterBehaviour` in Unity, by default that is
  /// the name of its game object. [argument] can be anything that [json.encode]
  /// accepts, Unity converts it to the parameter type of the method.
  /// Use a `Uint8List` for a `byte[]` parameter.
  ///
  /// ```dart
  /// UnityMessage.method('Player', 'SetSpeed', 2.5)
  /// ```
  UnityMessage.method(String target, String method, [Object? argument])
      : this(
          'FlutterMethods',
          'Receive',
          json.encode({
            'target': target,
            'method': method,
            'argument': encodeUnityArgument(argument),
          }),
        );

  /// The name of an active game object in the scene.
  final String gameObject;

  /// The name of a public method in a script on that game object.
  final String methodName;

  /// The argument for that method.
  final String message;

  /// Mainly for internal use.
  Map<String, dynamic> toMap() => <String, dynamic>{
        'gameObject': gameObject,
        'methodName': methodName,
        'message': message,
      };
}

/// Describes what went wrong in the native part of the plugin.
class UnityError {
  const UnityError({required this.code, required this.message});

  /// Unity could not be started.
  static const String createFailed = 'UNITY_CREATE_FAILED';

  /// The web page with the Unity export does not exist. (Web only)
  static const String pageNotFound = 'UNITY_PAGE_NOT_FOUND';

  /// A constant that identifies the kind of error, such as [createFailed].
  final String code;

  /// A description for developers.
  final String message;

  /// Mainly for internal use.
  static UnityError fromMap(dynamic json) {
    return UnityError(
      code: '${json?['code'] ?? 'UNKNOWN'}',
      message: '${json?['message'] ?? ''}',
    );
  }

  @override
  String toString() => 'UnityError($code, $message)';
}

class SceneLoaded {
  final String? name;
  final int? buildIndex;
  final bool? isLoaded;
  final bool? isValid;

  SceneLoaded({this.name, this.buildIndex, this.isLoaded, this.isValid});

  /// Mainly for internal use when calling [CameraUpdate.newCameraPosition].
  dynamic toMap() => <String, dynamic>{
        'name': name,
        'buildIndex': buildIndex,
        'isLoaded': isLoaded,
        'isValid': isValid,
      };

  /// Deserializes [SceneLoaded] from a map.
  ///
  /// Mainly for internal use.
  static SceneLoaded? fromMap(dynamic json) {
    if (json == null) {
      return null;
    }
    return SceneLoaded(
      name: json['name'],
      buildIndex: json['buildIndex'],
      isLoaded: json['isLoaded'],
      isValid: json['isValid'],
    );
  }
}
