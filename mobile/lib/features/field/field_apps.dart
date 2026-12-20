import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/config.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import '../home/home_page.dart';
import 'field_open.dart';

/// Trang điện thoại có sẵn của ERP (bản web, cùng máy chủ) gộp vào app.
/// [session]: trang dùng tài khoản người dùng (/#/ban) — app chuyển phiên đang đăng nhập sang, không đăng nhập lại;
/// trang /#/kho, /#/xuong gắn với máy / trạm bằng mã do quản trị cấp (theo thiết kế), không dùng tài khoản.
/// [screen]: màn web mở trang này — đơn vị tắt phân hệ của màn đó thì ẩn (như menu web).
class FieldApp {
  const FieldApp({required this.id, required this.hash, required this.title, required this.screen, required this.session});

  final String id;
  final String hash;
  final String title;
  final String screen;
  final bool session;

  String get url => '${AppConfig.server}/$hash';
}

const fieldApps = {
  'ban': FieldApp(id: 'ban', hash: '#/ban', title: 'Bán hàng hiện trường', screen: 'sales/dms-setup', session: true),
  'kho': FieldApp(id: 'kho', hash: '#/kho', title: 'Kho — máy cầm tay', screen: 'inventory/wms-setup', session: false),
  'xuong': FieldApp(id: 'xuong', hash: '#/xuong', title: 'Trạm sản xuất', screen: 'costing/shopfloor', session: false),
};

/// Phạm vi dữ liệu / phân hệ của đơn vị đang làm việc (/data-scope/me — như web). Lỗi thì coi như không ẩn gì.
final dataScopeProvider = FutureProvider<Map<String, dynamic>?>((ref) async {
  watchCompany(ref);
  try {
    return await ref.read(apiProvider).get<Map<String, dynamic>>('/data-scope/me');
  } catch (_) {
    return null;
  }
});

/// Màn thuộc phân hệ đơn vị đã tắt — cùng quy tắc screenHidden của web (mã màn hoặc nhóm kết thúc bằng "/", trừ ngoại lệ shown_screens).
bool screenHidden(Map<String, dynamic>? scope, String key) {
  if (scope == null) return false;
  final shown = ((scope['shown_screens'] as List?) ?? const []).map((e) => '$e');
  if (shown.contains(key)) return false;
  final hidden = ((scope['hidden_screens'] as List?) ?? const []).map((e) => '$e');
  return hidden.any((h) => h == key || (h.endsWith('/') && key.startsWith(h)));
}

/// Phiên theo dạng trang web lưu (localStorage "erp.session"): cùng token với app nên là cùng một phiên — chính sách "một phiên mỗi tài khoản"
/// không kết thúc phiên của app; đăng xuất ở một bên thì bên kia cũng hết phiên. Danh sách đơn vị đầy đủ lấy từ /auth/me như web.
Future<Map<String, dynamic>> webSession(WidgetRef ref) async {
  final s = ref.read(sessionProvider);
  if (s == null) throw 'Phiên đăng nhập đã hết. Hãy đăng nhập lại.';
  final me = await ref.read(apiProvider).get<Map<String, dynamic>>('/auth/me');
  return {'token': s.token, 'expires': s.expires.toUtc().toIso8601String(), 'user': me['user'], 'companies': me['companies'], 'companyId': s.companyId};
}

/// Mở trang hiện trường: app cài đặt — trình duyệt nhúng trong app; Web ESS — thẻ mới cùng máy chủ.
Future<void> openFieldApp(BuildContext context, WidgetRef ref, String id) async {
  final app = fieldApps[id]!;
  try {
    await openField(context, app, app.session ? () => webSession(ref) : null);
  } catch (e) {
    if (context.mounted) toast(context, '$e', error: true);
  }
}

/// Biểu tượng, màu của từng trang trên lưới Chức năng.
(IconData, Color) fieldVisual(String id) => switch (id) {
  'ban' => (Icons.storefront_outlined, Brand.blue),
  'kho' => (Icons.qr_code_scanner, Brand.orange),
  _ => (Icons.precision_manufacturing_outlined, Brand.brown),
};
