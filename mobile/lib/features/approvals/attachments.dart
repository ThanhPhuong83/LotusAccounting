import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:image_picker/image_picker.dart';

import '../../core/file_open.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';

/// Đường dẫn API tệp đính kèm theo loại chủ (chứng từ / đề nghị thu chi / đơn hàng).
String attachmentRoute(String kind) => switch (kind) { 'cash_request' => 'cash-requests', 'order' => 'orders', _ => 'vouchers' };

final attachmentsProvider = FutureProvider.family<Map<String, dynamic>, String>((ref, key) async {
  ref.watch(sessionProvider.select((s) => s?.companyId));
  return ref.read(apiProvider).get<Map<String, dynamic>>(key);
});

/// Chụp / chọn ảnh hoá đơn, chứng từ giấy (nén về tối đa 2000 px, JPEG ~80%).
Future<({Uint8List bytes, String name})?> pickPhoto(BuildContext context) async {
  final source = await showModalBottomSheet<ImageSource>(
    context: context,
    builder: (c) => SafeArea(
      child: Wrap(children: [
        ListTile(leading: const Icon(Icons.photo_camera_outlined), title: const Text('Chụp ảnh'), onTap: () => Navigator.pop(c, ImageSource.camera)),
        ListTile(leading: const Icon(Icons.photo_library_outlined), title: const Text('Chọn ảnh có sẵn'), onTap: () => Navigator.pop(c, ImageSource.gallery)),
      ]),
    ),
  );
  if (source == null) return null;
  final f = await ImagePicker().pickImage(source: source, maxWidth: 2000, maxHeight: 2000, imageQuality: 80);
  if (f == null) return null;
  final bytes = await f.readAsBytes();
  // Bản web của thư viện chọn ảnh thêm "scaled_" vào tên ảnh đã thu nhỏ.
  var name = f.name.isEmpty ? 'anh.jpg' : f.name.replaceFirst(RegExp(r'^scaled_'), '');
  // Ảnh đã nén về JPEG; đặt đuôi khớp nội dung để máy chủ nhận.
  if (bytes.length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && !RegExp(r'\.jpe?g$', caseSensitive: false).hasMatch(name)) {
    name = '${name.replaceAll(RegExp(r'\.[^.]*$'), '')}.jpg';
  }
  return (bytes: bytes, name: name);
}

/// Danh sách tệp đính kèm: bấm để xem; thêm ảnh khi được phép.
class AttachmentsSection extends ConsumerStatefulWidget {
  const AttachmentsSection({super.key, required this.kind, required this.id});
  final String kind;
  final int id;

  @override
  ConsumerState<AttachmentsSection> createState() => _AttachmentsSectionState();
}

class _AttachmentsSectionState extends ConsumerState<AttachmentsSection> {
  var _busy = false;

  String get _key => '/${attachmentRoute(widget.kind)}/${widget.id}/attachments';

  Future<void> _add() async {
    final p = await pickPhoto(context);
    if (p == null || !mounted) return;
    setState(() => _busy = true);
    await runAction(context, () async {
      await ref.read(apiProvider).upload(_key, p.bytes, p.name);
      ref.invalidate(attachmentsProvider(_key));
    }, done: 'Đã đính kèm ${p.name}.');
    if (mounted) setState(() => _busy = false);
  }

  Future<void> _open(Map<String, dynamic> f) async {
    setState(() => _busy = true);
    await runAction(context, () async {
      final bytes = await ref.read(apiProvider).bytes('/attachments/${f['id']}/content');
      final type = '${f['content_type'] ?? 'application/octet-stream'}';
      if (type.startsWith('image/') && type != 'image/heic' && type != 'image/heif' && type != 'image/tiff' && mounted) {
        await showDialog<void>(
          context: context,
          builder: (c) => Dialog.fullscreen(
            child: Scaffold(
              appBar: AppBar(title: Text('${f['file_name']}')),
              body: InteractiveViewer(maxScale: 6, child: Center(child: Image.memory(bytes))),
            ),
          ),
        );
      } else {
        await openFileBytes(bytes, '${f['file_name']}', type);
      }
    });
    if (mounted) setState(() => _busy = false);
  }

  @override
  Widget build(BuildContext context) {
    final v = ref.watch(attachmentsProvider(_key));
    final data = v.value;
    final files = ((data?['files'] as List?) ?? []).cast<Map<String, dynamic>>();
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      GroupTitle('Tệp đính kèm (${files.length})'),
      Panel(
        padding: const EdgeInsets.fromLTRB(4, 6, 4, 6),
        child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          if (_busy) const LinearProgressIndicator(),
          if (v.hasError) Padding(padding: const EdgeInsets.all(12), child: Text('${v.error}')),
          if (data != null && files.isEmpty) const Padding(padding: EdgeInsets.all(12), child: Text('Chưa có tệp.')),
          for (final f in files)
            ListTile(
              leading: IconDot('${f['content_type']}'.startsWith('image/') ? Icons.image_outlined : Icons.description_outlined, color: Brand.blue, size: 36),
              title: Text('${f['file_name']}', overflow: TextOverflow.ellipsis, style: const TextStyle(fontWeight: FontWeight.w600)),
              subtitle: Text('${((f['size_bytes'] as num? ?? 0) / 1024).ceil()} KB · ${f['uploaded_by_name'] ?? ''} · ${dateTime(f['uploaded_at'])}'),
              trailing: const Icon(Icons.open_in_new, size: 18),
              onTap: _busy ? null : () => _open(f),
            ),
          if (data?['can_add'] == true)
            Padding(
              padding: const EdgeInsets.fromLTRB(12, 6, 12, 6),
              child: FilledButton.tonalIcon(
                key: const Key('att-add'),
                onPressed: _busy ? null : _add,
                icon: const Icon(Icons.add_a_photo_outlined, size: 18),
                label: const Text('Thêm ảnh'),
                style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(42)),
              ),
            ),
          if (data?['locked_reason'] != null)
            Padding(padding: const EdgeInsets.fromLTRB(12, 4, 12, 8), child: Text('${data!['locked_reason']}', style: Theme.of(context).textTheme.bodySmall)),
        ]),
      ),
    ]);
  }
}
