import 'dart:io';
import 'dart:typed_data';

Uint8List gunzip(Uint8List bytes) {
  final result = gzip.decode(bytes);
  // The decoder accepts data that ends too early. The last 4 bytes are the size.
  if (bytes.length < 18 ||
      ByteData.sublistView(bytes).getUint32(bytes.length - 4, Endian.little) !=
          result.length % 0x100000000) {
    throw const FormatException('The compressed bytes are not complete');
  }
  return Uint8List.fromList(result);
}
