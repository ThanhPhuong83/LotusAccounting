import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import 'einvoices_page.dart';
import 'order_form_page.dart';
import 'sales_data.dart';

/// Hồ sơ khách hàng / nhà cung cấp: gọi điện, chỉ đường, email; công nợ, quá hạn, doanh thu 12 tháng (có quyền xem báo cáo);
/// báo giá, đơn bán, hoá đơn 12 tháng gần đây; lập báo giá / đơn bán cho khách này.
class CustomerPage extends ConsumerWidget {
  const CustomerPage({super.key, required this.id});
  final int id;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    if (s == null) return const SizedBox.shrink();
    final v = ref.watch(partnerProfileProvider(id));
    final range = recentRange(365);
    Future<void> reload() async {
      ref.invalidate(partnerProfileProvider(id));
      ref.invalidate(ordersProvider);
      ref.invalidate(einvoicesProvider);
      await ref.read(partnerProfileProvider(id).future).catchError((_) => <String, dynamic>{});
    }

    return Scaffold(
      body: AsyncBody(
        value: v,
        onRetry: () => ref.invalidate(partnerProfileProvider(id)),
        data: (d) {
          final p = (d['partner'] as Map).cast<String, dynamic>();
          final b = (d['balances'] as Map?)?.cast<String, dynamic>();
          final customer = p['is_customer'] == true;
          return RefreshIndicator(
            onRefresh: reload,
            child: ListView(
              padding: const EdgeInsets.only(bottom: 24),
              children: [
                _Header(p: p),
                const SizedBox(height: 12),
                if (b != null) _Balances(b: b, p: p),
                if (customer && s.can(Perm.voucherEdit))
                  Padding(
                    padding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
                    child: Row(
                      children: [
                        Expanded(
                          child: OutlinedButton.icon(
                            key: const Key('cust-quote'),
                            onPressed: () => _create(context, ref, 'QT', p),
                            icon: const Icon(Icons.request_page_outlined),
                            label: const Text('Lập báo giá'),
                          ),
                        ),
                        const SizedBox(width: 10),
                        Expanded(
                          child: FilledButton.icon(
                            key: const Key('cust-order'),
                            onPressed: () => _create(context, ref, 'SO', p),
                            icon: const Icon(Icons.shopping_bag_outlined),
                            label: const Text('Lập đơn bán'),
                          ),
                        ),
                      ],
                    ),
                  ),
                if (customer && s.can(Perm.voucherView)) ...[
                  _Orders(title: 'Đơn bán 12 tháng', keyStr: 'SO|$range|$id'),
                  _Orders(title: 'Báo giá 12 tháng', keyStr: 'QT|$range|$id'),
                  _Invoices(keyStr: '$range|$id'),
                ],
              ],
            ),
          );
        },
      ),
    );
  }

  Future<void> _create(BuildContext context, WidgetRef ref, String kind, Map<String, dynamic> p) async {
    final oid = await openOrderForm(context, kind: kind, partner: p);
    ref.invalidate(ordersProvider);
    if (oid != null && context.mounted) context.push('/doc/order/$oid');
  }
}

class _Header extends StatelessWidget {
  const _Header({required this.p});
  final Map<String, dynamic> p;

  @override
  Widget build(BuildContext context) {
    final phone = '${p['phone'] ?? ''}'.trim();
    final address = '${p['address'] ?? ''}'.trim();
    final email = '${p['email'] ?? ''}'.trim();
    const white = Colors.white;
    Widget action(Key key, IconData i, String label, VoidCallback? onTap) => Expanded(
      child: Opacity(
        opacity: onTap == null ? .45 : 1,
        child: InkWell(
          key: key,
          borderRadius: BorderRadius.circular(14),
          onTap: onTap,
          child: Padding(
            padding: const EdgeInsets.symmetric(vertical: 8),
            child: Column(
              children: [
                Container(
                  width: 44,
                  height: 44,
                  decoration: BoxDecoration(color: white.withValues(alpha: .16), shape: BoxShape.circle),
                  child: Icon(i, color: white),
                ),
                const SizedBox(height: 6),
                Text(
                  label,
                  style: const TextStyle(color: white, fontWeight: FontWeight.w600),
                ),
              ],
            ),
          ),
        ),
      ),
    );
    return BrandHeader(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              IconButton(
                tooltip: 'Quay lại',
                onPressed: () => context.canPop() ? context.pop() : context.go('/apps'),
                icon: const Icon(Icons.arrow_back, color: white),
              ),
              Expanded(
                child: Text(
                  [if (p['is_customer'] == true) 'Khách hàng', if (p['is_supplier'] == true) 'Nhà cung cấp'].join(' · '),
                  style: const TextStyle(color: Colors.white70),
                ),
              ),
            ],
          ),
          Padding(
            padding: const EdgeInsets.only(left: 8, right: 8),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  '${p['name'] ?? ''}',
                  style: const TextStyle(color: white, fontSize: 21, fontWeight: FontWeight.w800),
                ),
                const SizedBox(height: 4),
                Text(
                  [p['code'], if (p['tax_code'] != null) 'MST ${p['tax_code']}', p['group_name']].whereType<Object>().join(' · '),
                  style: const TextStyle(color: Colors.white70),
                ),
                if (address.isNotEmpty)
                  Padding(
                    padding: const EdgeInsets.only(top: 4),
                    child: Text(address, style: const TextStyle(color: white)),
                  ),
                if ('${p['contact_person'] ?? ''}'.isNotEmpty)
                  Padding(
                    padding: const EdgeInsets.only(top: 2),
                    child: Text('Liên hệ: ${p['contact_person']}', style: const TextStyle(color: Colors.white70)),
                  ),
              ],
            ),
          ),
          const SizedBox(height: 12),
          Row(
            children: [
              action(const Key('cust-call'), Icons.call, 'Gọi', phone.isEmpty ? null : () => launchExternal(context, telUri(phone))),
              action(
                const Key('cust-sms'),
                Icons.sms_outlined,
                'Nhắn tin',
                phone.isEmpty ? null : () => launchExternal(context, Uri(scheme: 'sms', path: telUri(phone).path)),
              ),
              action(const Key('cust-map'), Icons.directions_outlined, 'Chỉ đường', address.isEmpty ? null : () => launchExternal(context, mapsUri(address))),
              action(
                const Key('cust-mail'),
                Icons.mail_outline,
                'Email',
                email.isEmpty ? null : () => launchExternal(context, Uri(scheme: 'mailto', path: email)),
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _Balances extends StatelessWidget {
  const _Balances({required this.b, required this.p});
  final Map<String, dynamic> b;
  final Map<String, dynamic> p;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    num n(Object? v) => v is num ? v : 0;
    final limit = p['credit_limit'];
    final over = limit != null && n(b['receivable']) > n(limit);
    Widget fig(String label, Object? v, {Color? c, String? sub}) => Expanded(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(label, style: tt.bodySmall),
          FittedBox(
            fit: BoxFit.scaleDown,
            alignment: Alignment.centerLeft,
            child: Text(
              compactMoney(v),
              style: TextStyle(fontSize: 18, fontWeight: FontWeight.w800, color: c),
            ),
          ),
          if (sub != null) Text(sub, style: tt.bodySmall),
        ],
      ),
    );
    return Panel(
      key: const Key('cust-balances'),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              fig('Phải thu', b['receivable']),
              fig(
                'Quá hạn',
                b['receivable_overdue'],
                c: n(b['receivable_overdue']) > 0 ? Brand.outflow : null,
                sub: n(b['receivable_max_days']) > 0 ? 'lâu nhất ${b['receivable_max_days']} ngày' : null,
              ),
              fig('Doanh thu 12 tháng', b['sales_12m'], c: Brand.green, sub: '${b['invoices_12m'] ?? 0} hoá đơn'),
            ],
          ),
          if (n(b['payable']) != 0) ...[
            const SizedBox(height: 10),
            Text(
              'Phải trả (nhà cung cấp): ${moneyVnd(b['payable'])}${n(b['payable_overdue']) > 0 ? ' · quá hạn ${moneyVnd(b['payable_overdue'])}' : ''}',
              style: tt.bodySmall,
            ),
          ],
          const Divider(height: 22),
          Wrap(
            spacing: 16,
            runSpacing: 4,
            children: [
              if (limit != null)
                Text(
                  'Hạn mức nợ ${moneyVnd(limit)}${over ? ' — đã vượt' : ''}',
                  style: tt.bodySmall?.copyWith(color: over ? Brand.red : null, fontWeight: over ? FontWeight.w700 : null),
                ),
              if (p['payment_terms_days'] != null) Text('Hạn thanh toán ${p['payment_terms_days']} ngày', style: tt.bodySmall),
              if (b['last_invoice'] != null) Text('Mua gần nhất ${date(b['last_invoice'])}', style: tt.bodySmall),
            ],
          ),
        ],
      ),
    );
  }
}

class _Orders extends ConsumerWidget {
  const _Orders({required this.title, required this.keyStr});
  final String title;
  final String keyStr;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(ordersProvider(keyStr));
    return AsyncBody(
      value: v,
      loading: const SkeletonList(count: 1, height: 80),
      onRetry: () => ref.invalidate(ordersProvider(keyStr)),
      data: (rows) => rows.isEmpty
          ? const SizedBox.shrink()
          : Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                GroupTitle('$title (${rows.length})'),
                for (final o in rows.take(10)) OrderTile(o: o, onTap: () => context.push('/doc/order/${o['id']}')),
              ],
            ),
    );
  }
}

class _Invoices extends ConsumerWidget {
  const _Invoices({required this.keyStr});
  final String keyStr;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(einvoicesProvider(keyStr));
    return AsyncBody(
      value: v,
      loading: const SkeletonList(count: 1, height: 80),
      onRetry: () => ref.invalidate(einvoicesProvider(keyStr)),
      data: (rows) => rows.isEmpty
          ? const SizedBox.shrink()
          : Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                GroupTitle('Hoá đơn 12 tháng (${rows.length})'),
                for (final r in rows.take(10)) InvoiceTile(r: r),
              ],
            ),
    );
  }
}
