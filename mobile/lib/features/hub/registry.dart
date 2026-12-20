import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/session.dart';
import '../../core/ui.dart';
import '../requests/request_form_page.dart';
import '../requests/requests_page.dart';

/// Một chức năng của app: hiện ở lưới Chức năng (theo nhóm) và có thể làm lối tắt ở trang chủ.
class AppFeature {
  const AppFeature({
    required this.id,
    required this.group,
    required this.title,
    required this.icon,
    required this.color,
    required this.visible,
    required this.open,
    this.hint,
  });

  final String id;
  final String group;
  final String title;
  final String? hint;
  final IconData icon;
  final Color color;
  final bool Function(Session s) visible;
  final void Function(BuildContext context, WidgetRef ref) open;
}

/// Thứ tự nhóm trên lưới Chức năng.
const featureGroups = ['Thu chi', 'Tra cứu'];

/// Danh mục chức năng — thêm chức năng mới: thêm một dòng ở đây (và đường dẫn ở router.dart).
final List<AppFeature> appFeatures = [
  AppFeature(
    id: 'request-new',
    group: 'Thu chi',
    title: 'Lập đề nghị',
    hint: 'Đề nghị chi / thu, chụp chứng từ, gửi duyệt',
    icon: Icons.add_card_outlined,
    color: Brand.green,
    visible: (s) => s.can(Perm.voucherEdit),
    open: (context, ref) async {
      final id = await openRequestForm(context);
      ref.invalidate(myRequestsProvider);
      if (id != null && context.mounted) context.push('/doc/cash_request/$id');
    },
  ),
  AppFeature(
    id: 'requests',
    group: 'Thu chi',
    title: 'Đề nghị thu chi',
    hint: 'Theo dõi đề nghị của tôi và đơn vị',
    icon: Icons.request_quote_outlined,
    color: Brand.teal,
    visible: (s) => s.can(Perm.voucherView),
    open: (context, ref) => context.go('/apps/requests'),
  ),
  AppFeature(
    id: 'partners',
    group: 'Tra cứu',
    title: 'Công nợ',
    hint: 'Phải thu, phải trả, hạn mức nợ',
    icon: Icons.account_balance_wallet_outlined,
    color: Brand.blue,
    visible: (s) => s.can(Perm.reportView) || s.can(Perm.catView),
    open: (context, ref) => context.go('/apps/partners'),
  ),
  AppFeature(
    id: 'items',
    group: 'Tra cứu',
    title: 'Tồn kho, giá',
    hint: 'Tồn theo kho, giá bán, mã vạch',
    icon: Icons.inventory_2_outlined,
    color: Brand.orange,
    visible: (s) => s.can(Perm.reportView),
    open: (context, ref) => context.go('/apps/items'),
  ),
];

/// Lối tắt trang chủ (theo thứ tự, chỉ chức năng được quyền).
const homeShortcuts = ['request-new', 'requests', 'partners', 'items'];
