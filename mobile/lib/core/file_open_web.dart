import 'dart:js_interop';
import 'dart:typed_data';

import 'package:web/web.dart' as web;

Future<void> openFileBytes(Uint8List bytes, String fileName, String contentType) async {
  final blob = web.Blob([bytes.toJS].toJS, web.BlobPropertyBag(type: contentType));
  final url = web.URL.createObjectURL(blob);
  // Ảnh / PDF xem ngay trong thẻ mới; loại khác trình duyệt tải về theo tên tệp.
  final a = web.HTMLAnchorElement()
    ..href = url
    ..target = '_blank'
    ..rel = 'noopener';
  if (!contentType.startsWith('image/') && contentType != 'application/pdf') a.download = fileName;
  a.click();
  Future.delayed(const Duration(minutes: 1), () => web.URL.revokeObjectURL(url));
}
