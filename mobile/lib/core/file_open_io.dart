import 'dart:io';
import 'dart:typed_data';

import 'package:open_filex/open_filex.dart';
import 'package:path_provider/path_provider.dart';

Future<void> openFileBytes(Uint8List bytes, String fileName, String contentType) async {
  final dir = await getTemporaryDirectory();
  final safe = fileName.replaceAll(RegExp(r'[\\/:*?"<>|]'), '_');
  final f = File('${dir.path}/$safe');
  await f.writeAsBytes(bytes, flush: true);
  final r = await OpenFilex.open(f.path, type: contentType);
  if (r.type != ResultType.done) throw Exception('Máy không có ứng dụng mở được tệp này (${r.message}).');
}
