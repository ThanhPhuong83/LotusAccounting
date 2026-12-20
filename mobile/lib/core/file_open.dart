import 'dart:typed_data';

import 'file_open_io.dart' if (dart.library.js_interop) 'file_open_web.dart' as impl;

/// Mở tệp đính kèm bằng ứng dụng của máy (điện thoại) / thẻ mới (trình duyệt).
Future<void> openFileBytes(Uint8List bytes, String fileName, String contentType) =>
    impl.openFileBytes(bytes, fileName, contentType);
