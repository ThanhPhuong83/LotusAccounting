import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/session.dart';
import '../../core/ui.dart';
import '../field/field_apps.dart';
import '../purchase/advances_page.dart';
import '../requests/request_form_page.dart';
import '../requests/requests_page.dart';
import '../sales/order_form_page.dart';
import '../sales/sales_data.dart';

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
    this.screen,
  });

  final String id;
  final String group;
  final String title;
  final String? hint;
  final IconData icon;
  final Color color;
  final bool Function(Session s) visible;
  final void Function(BuildContext context, WidgetRef ref) open;

  /// Màn web tương ứng: đơn vị tắt phân hệ của màn đó thì ẩn chức năng (như menu web).
  final String? screen;
}

/// Thứ tự nhóm trên lưới Chức năng.
const featureGroups = ['Bán hàng', 'Mua hàng, tạm ứng', 'Hiện trường', 'Báo cáo', 'Thu chi', 'Tra cứu'];

/// Danh mục chức năng — thêm chức năng mới: thêm một dòng ở đây (và đường dẫn ở router.dart).
final List<AppFeature> appFeatures = [
  for (final r in const [
    ('rep-pl', 'Kết quả kinh doanh', 'Doanh thu, chi phí, lợi nhuận (B02)', Icons.query_stats, Brand.green, '/reports/pl'),
    ('rep-cash', 'Tồn quỹ', 'Tiền mặt, ngân hàng; thu chi từng ngày', Icons.account_balance_wallet_outlined, Brand.blue, '/reports/cash'),
    ('rep-ar', 'Phải thu', 'Tuổi nợ, khách quá hạn', Icons.call_received, Brand.teal, '/reports/debt/131'),
    ('rep-ap', 'Phải trả', 'Tuổi nợ nhà cung cấp', Icons.call_made, Brand.orange, '/reports/debt/331'),
    ('rep-top', 'Khách, mặt hàng', 'Mua nhiều nhất, bán chạy', Icons.leaderboard_outlined, Brand.purple, '/reports/top/customers'),
  ])
    AppFeature(
      id: r.$1,
      group: 'Báo cáo',
      title: r.$2,
      hint: r.$3,
      icon: r.$4,
      color: r.$5,
      visible: (s) => s.can(Perm.reportView),
      open: (context, ref) => context.go(r.$6),
    ),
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
  for (final k in const [
    ('quote-new', 'QT', 'Lập báo giá', Icons.request_page_outlined, Brand.teal),
    ('order-new', 'SO', 'Lập đơn bán', Icons.add_shopping_cart, Brand.blue),
  ])
    AppFeature(
      id: k.$1,
      group: 'Bán hàng',
      title: k.$3,
      hint: 'Chọn khách, mặt hàng; giá theo bảng giá của khách',
      icon: k.$4,
      color: k.$5,
      visible: (s) => s.can(Perm.voucherEdit) && (s.can(Perm.catView) || s.can(Perm.reportView)),
      open: (context, ref) async {
        final id = await openOrderForm(context, kind: k.$2);
        ref.invalidate(ordersProvider);
        if (id != null && context.mounted) context.push('/doc/order/$id');
      },
    ),
  for (final k in const [
    ('quotes', 'QT', 'Báo giá', Icons.description_outlined, Brand.teal),
    ('sales-orders', 'SO', 'Đơn bán hàng', Icons.shopping_bag_outlined, Brand.blue),
  ])
    AppFeature(
      id: k.$1,
      group: 'Bán hàng',
      title: k.$3,
      hint: 'Trạng thái, tiến độ giao hàng, lập hoá đơn',
      icon: k.$4,
      color: k.$5,
      visible: (s) => s.can(Perm.voucherView),
      open: (context, ref) => context.go('/apps/orders/${k.$2}'),
    ),
  AppFeature(
    id: 'einvoices',
    group: 'Bán hàng',
    title: 'Hoá đơn điện tử',
    hint: 'Tra cứu, xem PDF, gửi lại cho khách',
    icon: Icons.receipt_long_outlined,
    color: Brand.indigo,
    visible: (s) => s.can(Perm.voucherView),
    open: (context, ref) => context.go('/apps/einvoices'),
  ),
  AppFeature(
    id: 'partners',
    group: 'Bán hàng',
    title: 'Khách hàng',
    hint: 'Hồ sơ, gọi, chỉ đường, công nợ, lịch sử mua',
    icon: Icons.account_balance_wallet_outlined,
    color: Brand.blue,
    visible: (s) => s.can(Perm.reportView) || s.can(Perm.catView),
    open: (context, ref) => context.go('/apps/partners'),
  ),
  AppFeature(
    id: 'pr-new',
    group: 'Mua hàng, tạm ứng',
    title: 'Lập đề nghị mua',
    hint: 'Mặt hàng, số lượng, ngày cần; gửi duyệt',
    icon: Icons.playlist_add,
    color: Brand.purple,
    visible: (s) => s.can(Perm.voucherEdit) && (s.can(Perm.catView) || s.can(Perm.reportView)),
    open: (context, ref) async {
      final id = await openOrderForm(context, kind: 'PR');
      ref.invalidate(ordersProvider);
      if (id != null && context.mounted) context.push('/doc/order/$id');
    },
  ),
  for (final k in const [
    ('purchase-requests', 'PR', 'Đề nghị mua hàng', 'Trạng thái duyệt, đã đặt mua', Icons.assignment_outlined, Brand.purple),
    ('purchase-orders', 'PO', 'Đơn mua hàng', 'Nhà cung cấp, ngày giao, đã nhận hoá đơn', Icons.local_shipping_outlined, Brand.brown),
  ])
    AppFeature(
      id: k.$1,
      group: 'Mua hàng, tạm ứng',
      title: k.$3,
      hint: k.$4,
      icon: k.$5,
      color: k.$6,
      visible: (s) => s.can(Perm.voucherView),
      open: (context, ref) => context.go('/apps/orders/${k.$2}'),
    ),
  AppFeature(
    id: 'advance-new',
    group: 'Mua hàng, tạm ứng',
    title: 'Đề nghị tạm ứng',
    hint: 'Số tiền, lý do, nhân viên nhận; gửi duyệt',
    icon: Icons.payments_outlined,
    color: Brand.orange,
    visible: (s) => s.can(Perm.voucherEdit) && (s.can(Perm.catView) || s.can(Perm.reportView)),
    open: (context, ref) async {
      final id = await openAdvanceRequestForm(context);
      ref.invalidate(myRequestsProvider);
      ref.invalidate(myAdvancesProvider);
      if (id != null && context.mounted) context.push('/doc/cash_request/$id');
    },
  ),
  AppFeature(
    id: 'my-advances',
    group: 'Mua hàng, tạm ứng',
    title: 'Tạm ứng của tôi',
    hint: 'Còn phải hoàn ứng, nộp chứng từ chi',
    icon: Icons.savings_outlined,
    color: Brand.teal,
    visible: (s) => s.can(Perm.voucherView),
    open: (context, ref) => context.go('/apps/advances'),
  ),
  // Trang điện thoại có sẵn của ERP: bán hàng hiện trường theo quyền của tài khoản; kho, xưởng theo mã máy / mã trạm do quản trị cấp
  // (hiện cho người xem được chứng từ — như màn Thiết lập kho theo việc, Điều hành xưởng trên web).
  for (final f in const [
    ('field-ban', 'ban', 'Bán hàng hiện trường', 'Tuyến, ghé điểm bán, đặt hàng, thu tiền; giao hàng'),
    ('field-kho', 'kho', 'Kho — máy cầm tay', 'Nhận, cất, soạn, kiểm kê bằng quét mã'),
    ('field-xuong', 'xuong', 'Trạm sản xuất', 'Màn hình tại trạm: lệnh, sản lượng, dừng máy'),
  ])
    AppFeature(
      id: f.$1,
      group: 'Hiện trường',
      title: f.$3,
      hint: f.$4,
      icon: fieldVisual(f.$2).$1,
      color: fieldVisual(f.$2).$2,
      screen: fieldApps[f.$2]!.screen,
      visible: (s) => f.$2 == 'ban' ? s.can(Perm.dmsField) || s.can(Perm.dmsDeliver) : s.can(Perm.voucherView),
      open: (context, ref) => openFieldApp(context, ref, f.$2),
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
