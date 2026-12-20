import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/widgets.dart';

/// Đơn vị đang làm việc — dữ liệu theo đơn vị tải lại khi đổi đơn vị.
int? watchCompany(Ref ref) => ref.watch(sessionProvider.select((s) => s?.companyId));

final dashboardProvider = FutureProvider<Map<String, dynamic>>((ref) async {
  watchCompany(ref);
  return ref.read(apiProvider).get<Map<String, dynamic>>('/reports/dashboard');
});

final todoProvider = FutureProvider<List<Map<String, dynamic>>>((ref) async {
  watchCompany(ref);
  final r = await ref.read(apiProvider).get<Map<String, dynamic>>('/todo');
  return ((r['items'] as List?) ?? []).cast<Map<String, dynamic>>();
});

final notificationsProvider = FutureProvider<List<Map<String, dynamic>>>((ref) async {
  watchCompany(ref);
  final r = await ref.read(apiProvider).get<Map<String, dynamic>>('/notifications');
  return ((r['items'] as List?) ?? []).cast<Map<String, dynamic>>();
});

/// Tổng quan: tiền, công nợ, doanh thu / chi phí 6 tháng (quyền xem báo cáo) và việc cần làm của đơn vị (quyền xem chứng từ).
class HomePage extends ConsumerWidget {
  const HomePage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    // Vừa đăng xuất: màn còn vẽ một nhịp trước khi chuyển về đăng nhập.
    if (s == null) return const SizedBox.shrink();
    final unread = ref.watch(notificationsProvider).value?.where((n) => n['unread'] == true).length ?? 0;
    Future<void> reload() async {
      ref.invalidate(dashboardProvider);
      ref.invalidate(todoProvider);
      ref.invalidate(notificationsProvider);
      await Future.wait([
        if (s.can(Perm.reportView)) ref.read(dashboardProvider.future).catchError((_) => <String, dynamic>{}),
        if (s.can(Perm.voucherView)) ref.read(todoProvider.future).catchError((_) => <Map<String, dynamic>>[]),
      ]);
    }

    return Scaffold(
      appBar: AppBar(
        title: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          const Text('Tổng quan'),
          Text(s.company?.name ?? '', style: Theme.of(context).textTheme.bodySmall, overflow: TextOverflow.ellipsis),
        ]),
        actions: [
          IconButton(
            key: const Key('home-bell'),
            tooltip: 'Thông báo',
            onPressed: () => context.go('/home/notifications'),
            icon: Badge(isLabelVisible: unread > 0, label: Text('$unread'), child: const Icon(Icons.notifications_outlined)),
          ),
        ],
      ),
      body: RefreshIndicator(
        onRefresh: reload,
        child: ListView(padding: const EdgeInsets.only(bottom: 24), children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 12, 16, 0),
            child: Text('Xin chào, ${s.fullName}', style: Theme.of(context).textTheme.titleMedium),
          ),
          if (s.can(Perm.reportView)) const _Kpis(),
          if (s.can(Perm.voucherView)) const _Todo(),
          if (!s.can(Perm.reportView) && !s.can(Perm.voucherView))
            const Padding(
              padding: EdgeInsets.all(24),
              child: Text('Tài khoản chưa có quyền xem báo cáo / chứng từ. Bạn vẫn lập được đề nghị ở mục Đề nghị nếu được cấp quyền lập chứng từ.'),
            ),
        ]),
      ),
    );
  }
}

class _Kpis extends ConsumerWidget {
  const _Kpis();

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(dashboardProvider);
    return AsyncBody(
      value: v,
      onRetry: () => ref.invalidate(dashboardProvider),
      data: (d) {
        final b = (d['balances'] as Map?)?.cast<String, dynamic>() ?? {};
        final months = ((d['months'] as List?) ?? []).cast<Map<String, dynamic>>();
        final cur = months.isEmpty ? null : months.last;
        num n(Object? x) => x is num ? x : 0;
        final maxV = months.fold<num>(1, (m, x) => [m, n(x['revenue']), n(x['expense'])].reduce((a, b) => a > b ? a : b));
        return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          SectionTitle('Số dư tới ${date(d['at'])}'),
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 8),
            child: GridView.count(
              crossAxisCount: MediaQuery.sizeOf(context).width >= 600 ? 4 : 2,
              shrinkWrap: true,
              physics: const NeverScrollableScrollPhysics(),
              childAspectRatio: 1.9,
              children: [
                _Tile('Tiền mặt', b['cash'], Icons.payments_outlined),
                _Tile('Tiền gửi ngân hàng', b['bank'], Icons.account_balance_outlined),
                _Tile('Phải thu khách hàng', b['receivable'], Icons.call_received),
                _Tile('Phải trả nhà cung cấp', b['payable'], Icons.call_made),
              ],
            ),
          ),
          if (cur != null) ...[
            SectionTitle('Doanh thu / chi phí 6 tháng'),
            Card(
              child: Padding(
                padding: const EdgeInsets.all(12),
                child: Column(children: [
                  for (final m in months) _MonthBar(m['month'] as String? ?? '', n(m['revenue']), n(m['expense']), maxV),
                  const SizedBox(height: 6),
                  Row(children: [
                    _legend(context, Theme.of(context).colorScheme.primary, 'Doanh thu'),
                    const SizedBox(width: 16),
                    _legend(context, Theme.of(context).colorScheme.tertiary, 'Chi phí'),
                  ]),
                ]),
              ),
            ),
          ],
        ]);
      },
    );
  }

  Widget _legend(BuildContext context, Color c, String t) =>
      Row(children: [Container(width: 10, height: 10, color: c), const SizedBox(width: 4), Text(t, style: Theme.of(context).textTheme.bodySmall)]);
}

class _Tile extends StatelessWidget {
  const _Tile(this.label, this.value, this.icon);
  final String label;
  final Object? value;
  final IconData icon;

  @override
  Widget build(BuildContext context) => Card(
        margin: const EdgeInsets.all(4),
        child: Padding(
          padding: const EdgeInsets.all(10),
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, mainAxisAlignment: MainAxisAlignment.center, children: [
            Row(children: [
              Icon(icon, size: 16, color: Theme.of(context).colorScheme.primary),
              const SizedBox(width: 4),
              Expanded(child: Text(label, style: Theme.of(context).textTheme.bodySmall, overflow: TextOverflow.ellipsis)),
            ]),
            const SizedBox(height: 4),
            FittedBox(
              fit: BoxFit.scaleDown,
              alignment: Alignment.centerLeft,
              child: Text(money(value), style: Theme.of(context).textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
            ),
          ]),
        ),
      );
}

class _MonthBar extends StatelessWidget {
  const _MonthBar(this.month, this.revenue, this.expense, this.maxV);
  final String month;
  final num revenue, expense, maxV;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    Widget bar(num v, Color c) => LayoutBuilder(
          builder: (_, k) => Container(height: 7, width: k.maxWidth * (v <= 0 ? 0 : v / maxV).clamp(0, 1).toDouble(), color: c),
        );
    final label = month.length == 7 ? '${month.substring(5)}/${month.substring(2, 4)}' : month;
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 4),
      child: Row(children: [
        SizedBox(width: 44, child: Text(label, style: Theme.of(context).textTheme.bodySmall)),
        Expanded(
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Align(alignment: Alignment.centerLeft, child: bar(revenue, cs.primary)),
            const SizedBox(height: 2),
            Align(alignment: Alignment.centerLeft, child: bar(expense, cs.tertiary)),
          ]),
        ),
        SizedBox(
          width: 104,
          child: Text('${money(revenue / 1e6)} / ${money(expense / 1e6)} tr',
              textAlign: TextAlign.right, style: Theme.of(context).textTheme.bodySmall),
        ),
      ]),
    );
  }
}

class _Todo extends ConsumerWidget {
  const _Todo();

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(todoProvider);
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const SectionTitle('Việc cần làm'),
      AsyncBody(
        value: v,
        onRetry: () => ref.invalidate(todoProvider),
        data: (items) => items.isEmpty
            ? const Padding(padding: EdgeInsets.all(16), child: Text('Không có việc tồn đọng.'))
            : Column(children: [for (final t in items) TodoTile(item: t)]),
      ),
    ]);
  }
}

class TodoTile extends StatelessWidget {
  const TodoTile({super.key, required this.item});
  final Map<String, dynamic> item;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final sev = item['severity'];
    final color = sev == 'high' ? cs.error : (sev == 'warn' ? const Color(0xFFB7791F) : cs.primary);
    final isApproval = item['key'] == 'approvals' || '${item['route']}' == 'approvals' || '${item['key']}'.startsWith('approval');
    return Card(
      child: ListTile(
        leading: CircleAvatar(
          backgroundColor: color.withValues(alpha: .12),
          child: Text('${item['count'] ?? ''}', style: TextStyle(color: color, fontWeight: FontWeight.w700, fontSize: 13)),
        ),
        title: Text('${item['title'] ?? ''}'),
        subtitle: Text('${item['detail'] ?? ''}'),
        trailing: isApproval ? const Icon(Icons.chevron_right) : null,
        onTap: isApproval ? () => context.go('/approvals') : null,
      ),
    );
  }
}
