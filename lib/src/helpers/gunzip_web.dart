import 'dart:typed_data';

/// FlutterEvents.cs doesn't compress on web, there is nothing to gain there.
Uint8List gunzip(Uint8List bytes) =>
    throw UnsupportedError('Compressed bytes are not supported on web');
