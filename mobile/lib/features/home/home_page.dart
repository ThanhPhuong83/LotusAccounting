import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import '../approvals/approvals_page.dart';
import '../hub/registry.dart';
import '../me/me_page.dart';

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

/// Trang chủ: dải thương hiệu (lời chào, đơn vị, chuông), số dư tiền / công nợ, lối tắt, doanh thu – chi phí 6 tháng, việc cần làm.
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
      ref.invalidate(approvalsProvider);
      await Future.wait([
        if (s.can(Perm.reportView)) ref.read(dashboardProvider.future).catchError((_) => <String, dynamic>{}),
        if (s.can(Perm.voucherView)) ref.read(todoProvider.future).catchError((_) => <Map<String, dynamic>>[]),
      ]);
    }

    final showKpi = s.can(Perm.reportView);
    return Scaffold(
      body: RefreshIndicator(
        onRefresh: reload,
        child: ListView(padding: const EdgeInsets.only(bottom: 24), children: [
          // Dải thương hiệu phía sau, ô số dư và lối tắt nổi đè lên mép dưới.
          Stack(children: [
            Positioned(
              top: 0,
              left: 0,
              right: 0,
              height: MediaQuery.paddingOf(context).top + 172,
              child: const DecoratedBox(
                decoration: BoxDecoration(
                  gradient: LinearGradient(begin: Alignment.topLeft, end: Alignment.bottomRight, colors: [Brand.greenDark, Brand.green]),
                  borderRadius: BorderRadius.vertical(bottom: Radius.circular(28)),
                ),
              ),
            ),
            Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
              _Header(s: s, unread: unread),
              const SizedBox(height: 16),
              if (showKpi) const _Kpis(),
              const SizedBox(height: 8),
              const _Shortcuts(),
            ]),
          ]),
          if (showKpi) const _Chart(),
          if (s.can(Perm.voucherView)) const _Todo(),
          if (!s.can(Perm.reportView) && !s.can(Perm.voucherView))
            const Panel(child: Text('Tài khoản chưa có quyền xem báo cáo / chứng từ. Bạn vẫn dùng được các chức năng được cấp ở thẻ Chức năng.')),
        ]),
      ),
    );
  }
}

class _Header extends ConsumerWidget {
  const _Header({required this.s, required this.unread});
  final Session s;
  final int unread;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    const white = Colors.white;
    final multi = s.companies.length > 1;
    return SafeArea(
      bottom: false,
      child: Padding(
        padding: const EdgeInsets.fromLTRB(20, 12, 12, 0),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Row(children: [
          Container(
            padding: const EdgeInsets.all(4),
            decoration: const BoxDecoration(color: white, shape: BoxShape.circle),
            child: Image.asset('assets/images/logo.png', width: 34, height: 34),
          ),
          const SizedBox(width: 12),
          Expanded(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text('${greeting()},', style: const TextStyle(color: Colors.white70, fontSize: 13)),
              Text(s.fullName, maxLines: 1, overflow: TextOverflow.ellipsis, style: const TextStyle(color: white, fontSize: 19, fontWeight: FontWeight.w700)),
            ]),
          ),
          IconButton(
            key: const Key('home-bell'),
            tooltip: 'Thông báo',
            onPressed: () => context.go('/home/notifications'),
            icon: Badge(isLabelVisible: unread > 0, label: Text('$unread'), child: const Icon(Icons.notifications_outlined, color: white)),
          ),
        ]),
        const SizedBox(height: 14),
        Material(
          color: Colors.white.withValues(alpha: .16),
          borderRadius: BorderRadius.circular(20),
          child: InkWell(
            borderRadius: BorderRadius.circular(20),
            onTap: multi ? () => showCompanySheet(context, ref) : null,
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
              child: Row(mainAxisSize: MainAxisSize.min, children: [
                const Icon(Icons.apartment, size: 16, color: white),
                const SizedBox(width: 6),
                Flexible(child: Text(s.company?.name ?? '', overflow: TextOverflow.ellipsis, style: const TextStyle(color: white, fontWeight: FontWeight.w600))),
                if (multi) const Icon(Icons.expand_more, size: 18, color: white),
              ]),
            ),
          ),
        ),
      ]),
      ),
    );
  }
}

/// Bốn ô số dư nổi đè lên mép dưới dải thương hiệu.
class _Kpis extends ConsumerWidget {
  const _Kpis();

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(dashboardProvider);
    final b = (v.value?['balances'] as Map?)?.cast<String, dynamic>();
    final at = v.value?['at'];
    final cols = MediaQuery.sizeOf(context).width >= 600 ? 4 : 2;
    if (v.hasError && b == null) {
      return Panel(child: ErrorView(message: '${v.error}', onRetry: () => ref.invalidate(dashboardProvider)));
    }
    final tiles = [
      ('Tiền mặt', b?['cash'], Icons.payments_outlined, Brand.green),
      ('Tiền gửi ngân hàng', b?['bank'], Icons.account_balance_outlined, Brand.blue),
      ('Phải thu khách hàng', b?['receivable'], Icons.south_west, Brand.teal),
      ('Phải trả nhà cung cấp', b?['payable'], Icons.north_east, Brand.orange),
    ];
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 12),
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        GridView.count(
          crossAxisCount: cols,
          shrinkWrap: true,
          physics: const NeverScrollableScrollPhysics(),
          childAspectRatio: cols == 4 ? 2.3 : 1.55,
          children: [
            for (final t in tiles)
              Panel(
                margin: const EdgeInsets.all(4),
                padding: const EdgeInsets.all(12),
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, mainAxisAlignment: MainAxisAlignment.spaceBetween, children: [
                  Row(children: [
                    IconDot(t.$3, color: t.$4, size: 30),
                    const SizedBox(width: 8),
                    Expanded(child: Text(t.$1, maxLines: 2, style: Theme.of(context).textTheme.labelMedium?.copyWith(height: 1.15))),
                  ]),
                  b == null
                      ? Container(height: 20, width: 90, decoration: BoxDecoration(color: Theme.of(context).colorScheme.surfaceContainerHighest, borderRadius: BorderRadius.circular(6)))
                      : Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                          FittedBox(
                            fit: BoxFit.scaleDown,
                            alignment: Alignment.centerLeft,
                            child: Text(compactMoney(t.$2), style: const TextStyle(fontSize: 20, fontWeight: FontWeight.w800)),
                          ),
                          Text(moneyVnd(t.$2), maxLines: 1, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.bodySmall),
                        ]),
                ]),
              ),
          ],
        ),
        if (at != null)
          Padding(
            padding: const EdgeInsets.fromLTRB(8, 4, 8, 0),
            child: Text('Số dư tới ${date(at)}', textAlign: TextAlign.right, style: Theme.of(context).textTheme.bodySmall),
          ),
      ]),
    );
  }
}

/// Lối tắt: Duyệt (kèm số chờ) và các chức năng trong homeShortcuts.
class _Shortcuts extends ConsumerWidget {
  const _Shortcuts();

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider)!;
    final pending = s.can(Perm.voucherView) ? ref.watch(approvalsProvider('mine')).value?.length ?? 0 : 0;
    final feats = [for (final id in homeShortcuts) ...appFeatures.where((f) => f.id == id && f.visible(s))];
    final items = <Widget>[
      if (s.can(Perm.voucherView))
        QuickAction(key: const Key('home-approvals'), icon: Icons.fact_check_outlined, label: 'Duyệt', color: Brand.purple, badge: pending, onTap: () => context.go('/approvals')),
      for (final f in feats.take(s.can(Perm.voucherView) ? 3 : 4))
        QuickAction(key: Key('home-${f.id}'), icon: f.icon, label: f.title, color: f.color, onTap: () => f.open(context, ref)),
    ];
    if (items.isEmpty) return const SizedBox.shrink();
    return Panel(
      padding: const EdgeInsets.fromLTRB(4, 10, 4, 6),
      child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
        for (final w in items) Expanded(child: w),
        for (var i = items.length; i < 4; i++) const Expanded(child: SizedBox()),
      ]),
    );
  }
}

/// Doanh thu / chi phí 6 tháng: cột đứng hai màu.
class _Chart extends ConsumerWidget {
  const _Chart();

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final d = ref.watch(dashboardProvider).value;
    final months = ((d?['months'] as List?) ?? []).cast<Map<String, dynamic>>();
    if (months.isEmpty) return const SizedBox.shrink();
    num n(Object? x) => x is num ? x : 0;
    final maxV = months.fold<num>(1, (m, x) => [m, n(x['revenue']), n(x['expense'])].reduce((a, b) => a > b ? a : b));
    final cur = months.last;
    final tt = Theme.of(context).textTheme;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const GroupTitle('Doanh thu, chi phí'),
      Panel(
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            Expanded(child: _figure(context, 'Doanh thu tháng này', cur['revenue'], Brand.green)),
            Expanded(child: _figure(context, 'Chi phí tháng này', cur['expense'], Brand.orange)),
          ]),
          const SizedBox(height: 16),
          SizedBox(
            height: 130,
            child: Row(crossAxisAlignment: CrossAxisAlignment.end, children: [
              for (final m in months)
                Expanded(
                  child: Column(mainAxisAlignment: MainAxisAlignment.end, children: [
                    Expanded(
                      child: Row(crossAxisAlignment: CrossAxisAlignment.end, mainAxisAlignment: MainAxisAlignment.center, children: [
                        _bar(n(m['revenue']) / maxV, Brand.green),
                        const SizedBox(width: 3),
                        _bar(n(m['expense']) / maxV, Brand.orange),
                      ]),
                    ),
                    const SizedBox(height: 6),
                    Text(_mm('${m['month'] ?? ''}'), style: tt.bodySmall),
                  ]),
                ),
            ]),
          ),
          const SizedBox(height: 8),
          Row(children: [_legend(context, Brand.green, 'Doanh thu'), const SizedBox(width: 16), _legend(context, Brand.orange, 'Chi phí')]),
        ]),
      ),
    ]);
  }

  static String _mm(String m) => m.length == 7 ? '${m.substring(5)}/${m.substring(2, 4)}' : m;

  Widget _bar(double f, Color c) => LayoutBuilder(
        builder: (_, k) => Container(
          width: 12,
          height: (k.maxHeight * f.clamp(0, 1)).clamp(2, k.maxHeight).toDouble(),
          decoration: BoxDecoration(color: c, borderRadius: const BorderRadius.vertical(top: Radius.circular(4))),
        ),
      );

  Widget _figure(BuildContext context, String label, Object? v, Color c) => Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(label, style: Theme.of(context).textTheme.bodySmall),
        const SizedBox(height: 2),
        Text(compactMoney(v), style: TextStyle(fontSize: 20, fontWeight: FontWeight.w800, color: c)),
      ]);

  Widget _legend(BuildContext context, Color c, String t) => Row(children: [
        Container(width: 10, height: 10, decoration: BoxDecoration(color: c, borderRadius: BorderRadius.circular(3))),
        const SizedBox(width: 6),
        Text(t, style: Theme.of(context).textTheme.bodySmall),
      ]);
}

class _Todo extends ConsumerWidget {
  const _Todo();

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(todoProvider);
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const GroupTitle('Việc cần làm'),
      AsyncBody(
        value: v,
        loading: const SkeletonList(count: 2, height: 72),
        onRetry: () => ref.invalidate(todoProvider),
        data: (items) => items.isEmpty
            ? const Panel(
                child: Row(children: [
                  IconDot(Icons.task_alt, color: Brand.inflow),
                  SizedBox(width: 12),
                  Expanded(child: Text('Không có việc tồn đọng.')),
                ]),
              )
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
    final sev = item['severity'];
    final color = sev == 'high' ? Brand.red : (sev == 'warn' ? Brand.warn : Brand.green);
    final isApproval = item['key'] == 'approvals' || '${item['route']}' == 'approvals' || '${item['key']}'.startsWith('approval');
    final tt = Theme.of(context).textTheme;
    return Panel(
      padding: const EdgeInsets.all(14),
      onTap: isApproval ? () => context.go('/approvals') : null,
      child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Container(
          width: 40,
          height: 40,
          alignment: Alignment.center,
          decoration: BoxDecoration(color: color.withValues(alpha: .13), borderRadius: BorderRadius.circular(12)),
          child: Text('${item['count'] ?? ''}', style: TextStyle(color: color, fontWeight: FontWeight.w800, fontSize: 15)),
        ),
        const SizedBox(width: 12),
        Expanded(
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text('${item['title'] ?? ''}', style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
            if ('${item['detail'] ?? ''}'.isNotEmpty)
              Padding(padding: const EdgeInsets.only(top: 3), child: Text('${item['detail']}', style: tt.bodySmall?.copyWith(height: 1.35))),
          ]),
        ),
        if (isApproval) const Icon(Icons.chevron_right),
      ]),
    );
  }
}
