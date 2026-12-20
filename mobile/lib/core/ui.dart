import 'package:flutter/material.dart';

/// Bộ thành phần giao diện chung của app: dải màu thương hiệu, thẻ trắng bo góc, biểu tượng tròn có màu, nút lối tắt, khung chờ tải.
class Brand {
  /// Xanh rêu trùng web ERP.
  static const green = Color(0xFF55692E);
  static const greenDark = Color(0xFF34431A);
  static const greenSoft = Color(0xFFE4EBD3);

  /// Tiền vào / ra, cảnh báo.
  static const inflow = Color(0xFF2E7D32);
  static const outflow = Color(0xFFC0392B);
  static const warn = Color(0xFFB7791F);

  /// Bảng màu phân biệt nhóm chức năng (biểu tượng tròn).
  static const blue = Color(0xFF2F6FB3);
  static const teal = Color(0xFF1F8A84);
  static const orange = Color(0xFFD9822B);
  static const purple = Color(0xFF7B5EA7);
  static const red = Color(0xFFC0392B);
  static const brown = Color(0xFF8D6E4C);
  static const indigo = Color(0xFF3F51B5);
}

/// Dải đầu trang màu thương hiệu (trang chủ, Tôi, Báo cáo…). [bottomSpace] chừa chỗ cho thẻ nổi đè lên mép dưới.
class BrandHeader extends StatelessWidget {
  const BrandHeader({super.key, required this.child, this.bottomSpace = 24});
  final Widget child;
  final double bottomSpace;

  @override
  Widget build(BuildContext context) => Container(
        decoration: const BoxDecoration(
          gradient: LinearGradient(begin: Alignment.topLeft, end: Alignment.bottomRight, colors: [Brand.greenDark, Brand.green]),
          borderRadius: BorderRadius.vertical(bottom: Radius.circular(28)),
        ),
        child: SafeArea(
          bottom: false,
          child: Padding(padding: EdgeInsets.fromLTRB(20, 12, 12, bottomSpace), child: child),
        ),
      );
}

/// Thẻ trắng bo góc, bóng nhẹ — khối nội dung chính.
class Panel extends StatelessWidget {
  const Panel({super.key, required this.child, this.padding = const EdgeInsets.all(16), this.margin = const EdgeInsets.fromLTRB(16, 0, 16, 12), this.onTap, this.color});
  final Widget child;
  final EdgeInsets padding;
  final EdgeInsets margin;
  final VoidCallback? onTap;
  final Color? color;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final dark = Theme.of(context).brightness == Brightness.dark;
    return Padding(
      padding: margin,
      child: Material(
        color: color ?? (dark ? cs.surfaceContainer : Colors.white),
        borderRadius: BorderRadius.circular(16),
        elevation: dark ? 0 : 0.6,
        shadowColor: Colors.black26,
        clipBehavior: Clip.antiAlias,
        child: InkWell(onTap: onTap, child: Padding(padding: padding, child: child)),
      ),
    );
  }
}

/// Biểu tượng trong vòng tròn nền nhạt cùng màu.
class IconDot extends StatelessWidget {
  const IconDot(this.icon, {super.key, this.color = Brand.green, this.size = 40});
  final IconData icon;
  final Color color;
  final double size;

  @override
  Widget build(BuildContext context) => Container(
        width: size,
        height: size,
        decoration: BoxDecoration(color: color.withValues(alpha: .13), borderRadius: BorderRadius.circular(size * .32)),
        child: Icon(icon, color: color, size: size * .55),
      );
}

/// Nút lối tắt: biểu tượng tròn + nhãn (+ số đếm).
class QuickAction extends StatelessWidget {
  const QuickAction({super.key, required this.icon, required this.label, required this.onTap, this.color = Brand.green, this.badge = 0});
  final IconData icon;
  final String label;
  final VoidCallback onTap;
  final Color color;
  final int badge;

  @override
  Widget build(BuildContext context) => InkWell(
        borderRadius: BorderRadius.circular(14),
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.symmetric(vertical: 8, horizontal: 2),
          child: Column(mainAxisSize: MainAxisSize.min, children: [
            Badge(
              isLabelVisible: badge > 0,
              label: Text(badge > 99 ? '99+' : '$badge'),
              child: IconDot(icon, color: color, size: 48),
            ),
            const SizedBox(height: 6),
            Text(label, maxLines: 2, textAlign: TextAlign.center, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.labelMedium?.copyWith(height: 1.2)),
          ]),
        ),
      );
}

/// Tiêu đề nhóm trong trang (chữ đậm + nút phụ bên phải).
class GroupTitle extends StatelessWidget {
  const GroupTitle(this.text, {super.key, this.action, this.onAction});
  final String text;
  final String? action;
  final VoidCallback? onAction;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.fromLTRB(20, 8, 12, 8),
        child: Row(children: [
          Expanded(child: Text(text, style: Theme.of(context).textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700))),
          if (action != null) TextButton(onPressed: onAction, child: Text(action!)),
        ]),
      );
}

/// Khung xám chờ tải (thay vòng quay) cho danh sách.
class SkeletonList extends StatefulWidget {
  const SkeletonList({super.key, this.count = 5, this.height = 92});
  final int count;
  final double height;

  @override
  State<SkeletonList> createState() => _SkeletonListState();
}

class _SkeletonListState extends State<SkeletonList> with SingleTickerProviderStateMixin {
  late final _c = AnimationController(vsync: this, duration: const Duration(milliseconds: 900))..repeat(reverse: true);

  @override
  void dispose() {
    _c.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final base = Theme.of(context).colorScheme.surfaceContainerHighest;
    return FadeTransition(
      opacity: Tween(begin: .45, end: 1.0).animate(_c),
      child: Column(children: [
        for (var i = 0; i < widget.count; i++)
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
            child: Container(height: widget.height, decoration: BoxDecoration(color: base, borderRadius: BorderRadius.circular(16))),
          ),
      ]),
    );
  }
}

/// Màn trống: biểu tượng lớn trong vòng tròn + lời nhắn (+ nút).
class EmptyState extends StatelessWidget {
  const EmptyState({super.key, required this.text, this.icon = Icons.inbox_outlined, this.action, this.onAction});
  final String text;
  final IconData icon;
  final String? action;
  final VoidCallback? onAction;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    return ListView(padding: const EdgeInsets.all(32), children: [
      const SizedBox(height: 40),
      Center(child: IconDot(icon, color: Brand.green, size: 88)),
      const SizedBox(height: 16),
      Text(text, textAlign: TextAlign.center, style: Theme.of(context).textTheme.bodyLarge?.copyWith(color: cs.onSurfaceVariant)),
      if (action != null) ...[
        const SizedBox(height: 16),
        Center(child: FilledButton.tonal(onPressed: onAction, child: Text(action!))),
      ],
    ]);
  }
}

/// Số tiền có màu: thu xanh, chi đỏ.
class AmountText extends StatelessWidget {
  const AmountText(this.text, {super.key, this.inflow, this.style});
  final String text;
  final bool? inflow;
  final TextStyle? style;

  @override
  Widget build(BuildContext context) => Text(
        text,
        style: (style ?? Theme.of(context).textTheme.titleSmall)?.copyWith(
          fontWeight: FontWeight.w700,
          color: inflow == null ? null : (inflow! ? Brand.inflow : Brand.outflow),
        ),
      );
}

/// Biểu tượng + màu theo loại chứng từ.
(IconData, Color) docVisual(String kind, String? type) {
  if (kind == 'cash_request') return type == 'receipt' ? (Icons.south_west, Brand.inflow) : (Icons.north_east, Brand.outflow);
  if (kind == 'order') {
    return switch (type) {
      'SO' => (Icons.shopping_bag_outlined, Brand.blue),
      'QT' => (Icons.request_page_outlined, Brand.teal),
      'PO' => (Icons.local_shipping_outlined, Brand.orange),
      'PR' => (Icons.playlist_add_check, Brand.purple),
      _ => (Icons.receipt_long_outlined, Brand.blue),
    };
  }
  return switch (type) {
    'PT' || 'BC' => (Icons.south_west, Brand.inflow),
    'PC' || 'BN' => (Icons.north_east, Brand.outflow),
    'NK' || 'NM' => (Icons.move_to_inbox_outlined, Brand.orange),
    'XK' || 'BH' || 'HD' => (Icons.outbox_outlined, Brand.blue),
    _ => (Icons.description_outlined, Brand.brown),
  };
}

/// Lời chào theo giờ.
String greeting([DateTime? now]) {
  final h = (now ?? DateTime.now()).hour;
  if (h < 11) return 'Chào buổi sáng';
  if (h < 14) return 'Chào buổi trưa';
  if (h < 18) return 'Chào buổi chiều';
  return 'Chào buổi tối';
}

/// Chữ cái đầu của tên (ảnh đại diện).
String initials(String name) {
  final parts = name.trim().split(RegExp(r'\s+')).where((p) => p.isNotEmpty).toList();
  if (parts.isEmpty) return '?';
  return parts.last.characters.first.toUpperCase();
}
