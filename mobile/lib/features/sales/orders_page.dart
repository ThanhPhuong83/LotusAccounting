import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import 'order_form_page.dart';
import 'sales_data.dart';

/// Tên loại đơn hiển thị.
String orderKindTitle(String kind) => switch (kind) {
  'SO' => 'Đơn bán hàng',
  'QT' => 'Báo giá',
  'PR' => 'Đề nghị mua hàng',
  'PO' => 'Đơn mua hàng',
  _ => 'Đơn hàng',
};

/// Danh sách báo giá / đơn bán / đề nghị mua / đơn mua trong khoảng ngày gần đây: lọc trạng thái, tìm theo số, khách, diễn giải; nút + lập mới.
class OrdersPage extends ConsumerStatefulWidget {
  const OrdersPage({super.key, required this.kind});
  final String kind;

  @override
  ConsumerState<OrdersPage> createState() => _OrdersPageState();
}

class _OrdersPageState extends ConsumerState<OrdersPage> {
  int _days = 90;
  String? _status;
  String _q = '';

  @override
  Widget build(BuildContext context) {
    final s = ref.watch(sessionProvider);
    if (s == null) return const SizedBox.shrink();
    final key = '${widget.kind}|${recentRange(_days)}';
    final v = ref.watch(ordersProvider(key));
    // Đơn mua lập ở web (từ đề nghị mua / báo giá nhà cung cấp); app chỉ theo dõi.
    final canEdit = s.can(Perm.voucherEdit) && widget.kind != 'PO';
    return Scaffold(
      appBar: AppBar(title: Text(orderKindTitle(widget.kind))),
      floatingActionButton: canEdit
          ? FloatingActionButton.extended(
              key: const Key('order-new'),
              onPressed: () async {
                final id = await openOrderForm(context, kind: widget.kind);
                ref.invalidate(ordersProvider);
                if (id != null && context.mounted) context.push('/doc/order/$id');
              },
              icon: const Icon(Icons.add),
              label: Text('Lập ${orderKindTitle(widget.kind).toLowerCase()}'),
            )
          : null,
      body: RefreshIndicator(
        onRefresh: () async {
          ref.invalidate(ordersProvider(key));
          await ref.read(ordersProvider(key).future).catchError((_) => <Map<String, dynamic>>[]);
        },
        child: ListView(
          padding: const EdgeInsets.only(bottom: 96),
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 4, 16, 8),
              child: TextField(
                key: const Key('orders-q'),
                decoration: const InputDecoration(prefixIcon: Icon(Icons.search), hintText: 'Tìm số, khách hàng, diễn giải', isDense: true),
                onChanged: (x) => setState(() => _q = x),
              ),
            ),
            SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              padding: const EdgeInsets.symmetric(horizontal: 16),
              child: Row(
                children: [
                  for (final d in const [30, 90, 365])
                    Padding(
                      padding: const EdgeInsets.only(right: 6),
                      child: ChoiceChip(label: Text(d == 365 ? '1 năm' : '$d ngày'), selected: _days == d, onSelected: (_) => setState(() => _days = d)),
                    ),
                  const SizedBox(width: 10),
                  for (final st in const [null, 'draft', 'open', 'done', 'cancelled'])
                    Padding(
                      padding: const EdgeInsets.only(right: 6),
                      child: FilterChip(
                        label: Text(st == null ? 'Tất cả' : orderStatus(st).$1),
                        selected: _status == st,
                        onSelected: (_) => setState(() => _status = st),
                      ),
                    ),
                ],
              ),
            ),
            const SizedBox(height: 8),
            AsyncBody(
              value: v,
              onRetry: () => ref.invalidate(ordersProvider(key)),
              data: (rows) {
                final q = _q.trim().toLowerCase();
                final list = rows
                    .where((o) => _status == null || o['status'] == _status)
                    .where((o) => q.isEmpty || '${o['order_no']} ${o['partner_code']} ${o['partner_name']} ${o['description'] ?? ''}'.toLowerCase().contains(q))
                    .toList();
                if (list.isEmpty) {
                  return SizedBox(
                    height: 360,
                    child: EmptyState(
                      text: rows.isEmpty ? 'Chưa có ${orderKindTitle(widget.kind).toLowerCase()} trong $_days ngày qua.' : 'Không có dòng phù hợp.',
                    ),
                  );
                }
                return Column(
                  children: [for (final o in list) OrderTile(o: o, onTap: () => context.push('/doc/order/${o['id']}'))],
                );
              },
            ),
          ],
        ),
      ),
    );
  }
}
