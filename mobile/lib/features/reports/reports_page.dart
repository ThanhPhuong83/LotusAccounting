import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import 'charts.dart';
import 'period.dart';
import 'period_bar.dart';
import 'reports_data.dart';

/// Tải lại toàn bộ số liệu báo cáo của kỳ.
Future<void> reloadReports(WidgetRef ref, ReportPeriod p) async {
  ref.invalidate(salesDashProvider(p.key));
  ref.invalidate(purchaseDashProvider(p.key));
  ref.invalidate(plProvider(p.key));
  ref.invalidate(cashBalancesProvider(p.key));
  ref.invalidate(cashDailyProvider(p.key));
  ref.invalidate(debtAgingProvider);
  ref.invalidate(debtDocsProvider);
  await ref.read(salesDashProvider(p.key).future).catchError((_) => <String, dynamic>{});
}

/// Thẻ Báo cáo: báo cáo nhanh cho lãnh đạo theo kỳ — doanh thu, lãi gộp, tiền, nợ quá hạn; biểu đồ doanh thu theo ngày / tuần / tháng;
/// kết quả kinh doanh (B02); tồn quỹ; tuổi nợ phải thu / phải trả; khách hàng, mặt hàng bán nhiều nhất. Chạm từng khối để xem chi tiết.
class ReportsPage extends ConsumerWidget {
  const ReportsPage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    if (s == null) return const SizedBox.shrink();
    if (!s.can(Perm.reportView)) {
      return Scaffold(
        appBar: AppBar(title: const Text('Báo cáo')),
        body: const EmptyState(text: 'Tài khoản chưa có quyền xem báo cáo.', icon: Icons.lock_outline),
      );
    }
    final p = ref.watch(reportPeriodProvider);
    return Scaffold(
      body: RefreshIndicator(
        onRefresh: () => reloadReports(ref, p),
        child: ListView(
          padding: const EdgeInsets.only(bottom: 24),
          children: [
            Stack(
              children: [
                Positioned(
                  top: 0,
                  left: 0,
                  right: 0,
                  height: MediaQuery.paddingOf(context).top + 160,
                  child: const DecoratedBox(
                    decoration: BoxDecoration(
                      gradient: LinearGradient(begin: Alignment.topLeft, end: Alignment.bottomRight, colors: [Brand.greenDark, Brand.green]),
                      borderRadius: BorderRadius.vertical(bottom: Radius.circular(28)),
                    ),
                  ),
                ),
                Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    SafeArea(
                      bottom: false,
                      child: Padding(
                        padding: const EdgeInsets.fromLTRB(16, 12, 8, 0),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Padding(
                              padding: const EdgeInsets.only(left: 4),
                              child: Text(
                                'Báo cáo nhanh',
                                style: Theme.of(context).textTheme.titleLarge?.copyWith(color: Colors.white, fontWeight: FontWeight.w800),
                              ),
                            ),
                            Padding(
                              padding: const EdgeInsets.only(left: 4, bottom: 8),
                              child: Text(
                                s.company?.name ?? '',
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: const TextStyle(color: Colors.white70),
                              ),
                            ),
                            const PeriodBar(onDark: true),
                          ],
                        ),
                      ),
                    ),
                    _Kpis(p: p),
                  ],
                ),
              ],
            ),
            _RevenueChart(p: p),
            _Profit(p: p),
            _Cash(p: p),
            _Debts(p: p),
            _Top(p: p, customers: true),
            _Top(p: p, customers: false),
          ],
        ),
      ),
    );
  }
}

/// Ô số liệu: tên, số gọn, dòng phụ.
class KpiTile extends StatelessWidget {
  const KpiTile({super.key, required this.label, required this.value, this.sub, required this.icon, required this.color, this.valueColor, this.onTap});
  final String label;
  final Object? value;
  final String? sub;
  final IconData icon;
  final Color color;
  final Color? valueColor;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) => Panel(
    margin: const EdgeInsets.all(4),
    padding: const EdgeInsets.all(12),
    onTap: onTap,
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisAlignment: MainAxisAlignment.spaceBetween,
      children: [
        Row(
          children: [
            IconDot(icon, color: color, size: 30),
            const SizedBox(width: 8),
            Expanded(child: Text(label, maxLines: 2, style: Theme.of(context).textTheme.labelMedium?.copyWith(height: 1.15))),
          ],
        ),
        value == null
            ? Container(
                height: 20,
                width: 90,
                decoration: BoxDecoration(color: Theme.of(context).colorScheme.surfaceContainerHighest, borderRadius: BorderRadius.circular(6)),
              )
            : Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  FittedBox(
                    fit: BoxFit.scaleDown,
                    alignment: Alignment.centerLeft,
                    child: Text(
                      compactMoney(value),
                      style: TextStyle(fontSize: 20, fontWeight: FontWeight.w800, color: valueColor),
                    ),
                  ),
                  if (sub != null) Text(sub!, maxLines: 1, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.bodySmall),
                ],
              ),
      ],
    ),
  );
}

String pct(num part, num whole) => whole == 0 ? '–' : '${(part / whole * 100).toStringAsFixed(1).replaceAll('.', ',')}%';

class _Kpis extends ConsumerWidget {
  const _Kpis({required this.p});
  final ReportPeriod p;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final sales = ref.watch(salesDashProvider(p.key));
    final cash = ref.watch(cashBalancesProvider(p.key)).value;
    final d = sales.value;
    final k = (d?['kpi'] as Map?) ?? const {};
    final net = n(k['net']);
    final gross = net - n(k['cost']);
    final cashTotal = cash?.fold<num>(0, (s, r) => s + n(r['closing']));
    final cols = MediaQuery.sizeOf(context).width >= 600 ? 4 : 2;
    if (sales.hasError && d == null) {
      return Panel(
        margin: const EdgeInsets.fromLTRB(16, 8, 16, 12),
        child: ErrorView(message: '${sales.error}', onRetry: () => reloadReports(ref, p)),
      );
    }
    return Padding(
      padding: const EdgeInsets.fromLTRB(12, 4, 12, 8),
      child: GridView.count(
        crossAxisCount: cols,
        shrinkWrap: true,
        physics: const NeverScrollableScrollPhysics(),
        childAspectRatio: cols == 4 ? 2.3 : 1.55,
        children: [
          KpiTile(
            key: const Key('kpi-revenue'),
            label: 'Doanh thu bán hàng',
            value: d == null ? null : net,
            sub: d == null ? null : '${k['invoices'] ?? 0} hoá đơn · ${k['partners'] ?? 0} khách',
            icon: Icons.trending_up,
            color: Brand.green,
            onTap: () => context.go('/reports/top/customers'),
          ),
          KpiTile(
            label: 'Lãi gộp',
            value: d == null ? null : gross,
            sub: d == null ? null : 'Biên lãi gộp ${pct(gross, net)}',
            icon: Icons.savings_outlined,
            color: Brand.teal,
            valueColor: gross < 0 ? Brand.outflow : null,
            onTap: () => context.go('/reports/pl'),
          ),
          KpiTile(
            key: const Key('kpi-cash'),
            label: 'Tiền hiện có',
            value: cashTotal,
            sub: 'Tiền mặt + ngân hàng',
            icon: Icons.account_balance_wallet_outlined,
            color: Brand.blue,
            onTap: () => context.go('/reports/cash'),
          ),
          KpiTile(
            key: const Key('kpi-overdue'),
            label: 'Phải thu quá hạn',
            value: d == null ? null : d['overdue'],
            sub: d == null ? null : 'Tổng phải thu ${compactMoney(d['balance'])}',
            icon: Icons.warning_amber_rounded,
            color: Brand.red,
            valueColor: n(d?['overdue']) > 0 ? Brand.outflow : null,
            onTap: () => context.go('/reports/debt/131'),
          ),
        ],
      ),
    );
  }
}

/// Doanh thu thuần – giá vốn theo ngày / tuần / tháng.
class _RevenueChart extends ConsumerStatefulWidget {
  const _RevenueChart({required this.p});
  final ReportPeriod p;

  @override
  ConsumerState<_RevenueChart> createState() => _RevenueChartState();
}

class _RevenueChartState extends ConsumerState<_RevenueChart> {
  String? _mode;

  String get _defaultMode => switch (widget.p.kind) {
    PeriodKind.day || PeriodKind.year => 'month',
    PeriodKind.week || PeriodKind.month => 'day',
    PeriodKind.quarter => 'week',
  };

  @override
  void didUpdateWidget(_RevenueChart old) {
    super.didUpdateWidget(old);
    if (old.p.kind != widget.p.kind) _mode = null;
  }

  @override
  Widget build(BuildContext context) {
    final p = widget.p;
    final v = ref.watch(salesDashProvider(p.key));
    final mode = p.days == 1 ? 'month' : (_mode ?? _defaultMode);
    final d = v.value;
    final bars = d == null ? <ChartBar>[] : _bars(d, mode);
    final tt = Theme.of(context).textTheme;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        const GroupTitle('Doanh thu, giá vốn'),
        Panel(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              SegmentedButton<String>(
                key: const Key('chart-mode'),
                showSelectedIcon: false,
                segments: [
                  ButtonSegment(value: 'day', label: const Text('Ngày'), enabled: p.days > 1),
                  ButtonSegment(value: 'week', label: const Text('Tuần'), enabled: p.days > 7),
                  const ButtonSegment(value: 'month', label: Text('12 tháng')),
                ],
                selected: {mode},
                onSelectionChanged: (x) => setState(() => _mode = x.first),
              ),
              const SizedBox(height: 14),
              if (d == null && v.isLoading)
                const SizedBox(height: 190, child: Center(child: CircularProgressIndicator()))
              else if (d == null)
                ErrorView(message: '${v.error}', onRetry: () => ref.invalidate(salesDashProvider(p.key)))
              else if (bars.every((b) => b.a == 0 && (b.b ?? 0) == 0))
                Padding(
                  padding: const EdgeInsets.symmetric(vertical: 24),
                  child: Text('Chưa có doanh thu trong kỳ.', textAlign: TextAlign.center, style: tt.bodyMedium),
                )
              else
                BarChart(key: ValueKey('$mode-${p.key}'), bars: bars, colorA: Brand.green, colorB: Brand.orange, detail: (b) => _detail(context, b, mode)),
              const SizedBox(height: 10),
              Wrap(spacing: 16, children: [legend(context, Brand.green, 'Doanh thu thuần'), legend(context, Brand.orange, 'Giá vốn')]),
            ],
          ),
        ),
      ],
    );
  }

  Widget _detail(BuildContext context, ChartBar b, String mode) {
    final tt = Theme.of(context).textTheme;
    final gross = b.a - (b.b ?? 0);
    Widget fig(String label, num v, Color? c) => Expanded(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(label, style: tt.bodySmall),
          FittedBox(
            fit: BoxFit.scaleDown,
            alignment: Alignment.centerLeft,
            child: Text(
              compactMoney(v),
              style: TextStyle(fontSize: 17, fontWeight: FontWeight.w800, color: c),
            ),
          ),
        ],
      ),
    );
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(_fullLabel(b.label, mode), style: tt.labelLarge?.copyWith(fontWeight: FontWeight.w700)),
        const SizedBox(height: 4),
        Row(
          children: [
            fig('Doanh thu thuần', b.a, Brand.green),
            fig('Giá vốn', b.b ?? 0, Brand.orange),
            fig('Lãi gộp (${pct(gross, b.a)})', gross, gross < 0 ? Brand.outflow : null),
          ],
        ),
      ],
    );
  }

  // Nhãn cột ngắn → đầy đủ cho dòng chi tiết.
  final _labels = <String, String>{};
  String _fullLabel(String short, String mode) => _labels[short] ?? short;

  List<ChartBar> _bars(Map<String, dynamic> d, String mode) {
    _labels.clear();
    String dm(DateTime x) => '${x.day}/${x.month}';
    if (mode == 'month') {
      return [
        for (final m in rowsOf(d['months']))
          () {
            final s = '${m['month'] ?? ''}';
            final short = s.length == 7 ? '${s.substring(5)}/${s.substring(2, 4)}' : s;
            _labels[short] = s.length == 7 ? 'Tháng ${int.parse(s.substring(5))}/${s.substring(0, 4)}' : s;
            return ChartBar(short, n(m['net']), n(m['cost']));
          }(),
      ];
    }
    final p = widget.p;
    final byDay = <DateTime, (num, num)>{};
    for (final r in rowsOf(d['days'])) {
      final x = parseDate(r['date']);
      if (x == null) continue;
      byDay[DateTime(x.year, x.month, x.day)] = (n(r['net']), n(r['cost']));
    }
    final out = <ChartBar>[];
    if (mode == 'day') {
      for (var x = p.from; !x.isAfter(p.to); x = DateTime(x.year, x.month, x.day + 1)) {
        final v = byDay[x] ?? (0, 0);
        _labels[dm(x)] = date(x);
        out.add(ChartBar(dm(x), v.$1, v.$2));
      }
      return out;
    }
    // Tuần: thứ Hai → Chủ nhật, cắt theo kỳ.
    var x = p.from;
    while (!x.isAfter(p.to)) {
      final end0 = DateTime(x.year, x.month, x.day + 7 - x.weekday);
      final end = end0.isAfter(p.to) ? p.to : end0;
      num a = 0, b = 0;
      for (var y = x; !y.isAfter(end); y = DateTime(y.year, y.month, y.day + 1)) {
        final v = byDay[y];
        if (v != null) {
          a += v.$1;
          b += v.$2;
        }
      }
      _labels[dm(x)] = '${date(x)} – ${date(end)}';
      out.add(ChartBar(dm(x), a, b));
      x = DateTime(end.year, end.month, end.day + 1);
    }
    return out;
  }
}

/// Kết quả kinh doanh theo sổ kế toán (B02): các chỉ tiêu chính, so với kỳ trước.
class _Profit extends ConsumerWidget {
  const _Profit({required this.p});
  final ReportPeriod p;

  static const rows = [
    ('10', 'Doanh thu thuần'),
    ('11', 'Giá vốn hàng bán'),
    ('20', 'Lợi nhuận gộp'),
    ('25', 'Chi phí bán hàng'),
    ('26', 'Chi phí quản lý doanh nghiệp'),
    ('30', 'Lợi nhuận thuần từ kinh doanh'),
    ('60', 'Lợi nhuận sau thuế'),
  ];

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(plProvider(p.key));
    final tt = Theme.of(context).textTheme;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        GroupTitle('Kết quả kinh doanh', action: 'Đầy đủ', onAction: () => context.go('/reports/pl')),
        AsyncBody(
          value: v,
          loading: const SkeletonList(count: 1, height: 220),
          onRetry: () => ref.invalidate(plProvider(p.key)),
          data: (d) {
            final lines = {for (final l in rowsOf(d['lines'])) '${l['code']}': l};
            return Panel(
              key: const Key('rep-pl'),
              onTap: () => context.go('/reports/pl'),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text('Theo sổ kế toán, so với ${d['previous_label'] ?? 'kỳ trước'}', style: tt.bodySmall),
                  const SizedBox(height: 6),
                  for (final r in rows)
                    if (lines[r.$1] != null)
                      _PlRow(
                        label: r.$2,
                        cur: n(lines[r.$1]!['current']),
                        prev: n(lines[r.$1]!['previous']),
                        strong: r.$1 == '60',
                        costLine: r.$1 == '11' || r.$1 == '25' || r.$1 == '26',
                      ),
                ],
              ),
            );
          },
        ),
      ],
    );
  }
}

class _PlRow extends StatelessWidget {
  const _PlRow({required this.label, required this.cur, required this.prev, this.strong = false, this.costLine = false});
  final String label;
  final num cur;
  final num prev;
  final bool strong;
  final bool costLine;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final change = prev == 0 ? null : (cur - prev) / prev.abs() * 100;
    // Chi phí tăng là xấu; doanh thu / lợi nhuận tăng là tốt.
    final good = change == null ? null : (costLine ? change <= 0 : change >= 0);
    return Container(
      padding: EdgeInsets.symmetric(vertical: strong ? 10 : 7, horizontal: strong ? 10 : 0),
      margin: EdgeInsets.only(top: strong ? 6 : 0),
      decoration: strong ? BoxDecoration(color: Brand.greenSoft, borderRadius: BorderRadius.circular(10)) : null,
      child: Row(
        children: [
          Expanded(
            child: Text(label, style: strong ? tt.titleSmall?.copyWith(fontWeight: FontWeight.w800) : tt.bodyMedium),
          ),
          Text(
            compactMoney(cur),
            style: TextStyle(fontWeight: strong ? FontWeight.w800 : FontWeight.w600, fontSize: strong ? 16 : 14, color: cur < 0 ? Brand.outflow : null),
          ),
          SizedBox(
            width: 64,
            child: change == null
                ? const SizedBox.shrink()
                : Text(
                    '${change >= 0 ? '▲' : '▼'} ${change.abs() >= 1000 ? '>999' : change.abs().toStringAsFixed(0)}%',
                    textAlign: TextAlign.right,
                    style: TextStyle(fontSize: 12, fontWeight: FontWeight.w700, color: good! ? Brand.inflow : Brand.outflow),
                  ),
          ),
        ],
      ),
    );
  }
}

/// Biểu tượng + tên tài khoản tiền.
(IconData, String) cashAccountLabel(Map<String, dynamic> r) {
  final kind = r['kind'];
  final name = kind == 'bank' && '${r['bank'] ?? ''}'.isNotEmpty && !'${r['bank']}'.startsWith('(')
      ? '${r['bank']}'
      : '${r['account']} · ${r['account_name'] ?? ''}';
  return (
    switch (kind) {
      'cash' => Icons.payments_outlined,
      'bank' => Icons.account_balance_outlined,
      _ => Icons.swap_horiz,
    },
    name,
  );
}

class _Cash extends ConsumerWidget {
  const _Cash({required this.p});
  final ReportPeriod p;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(cashBalancesProvider(p.key));
    final tt = Theme.of(context).textTheme;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        GroupTitle('Tồn quỹ', action: 'Chi tiết', onAction: () => context.go('/reports/cash')),
        AsyncBody(
          value: v,
          loading: const SkeletonList(count: 1, height: 180),
          onRetry: () => ref.invalidate(cashBalancesProvider(p.key)),
          data: (rows) {
            final total = rows.fold<num>(0, (s, r) => s + n(r['closing']));
            final inflow = rows.fold<num>(0, (s, r) => s + n(r['debit']));
            final outflow = rows.fold<num>(0, (s, r) => s + n(r['credit']));
            final shown = [...rows]..sort((a, b) => n(b['closing']).compareTo(n(a['closing'])));
            return Panel(
              key: const Key('rep-cash'),
              onTap: () => context.go('/reports/cash'),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text('Tồn cuối ${date(p.to)}', style: tt.bodySmall),
                  Text(moneyVnd(total), style: const TextStyle(fontSize: 22, fontWeight: FontWeight.w800)),
                  const SizedBox(height: 8),
                  Row(
                    children: [
                      Expanded(child: _flow(context, Icons.south_west, 'Thu trong kỳ', inflow, Brand.inflow)),
                      Expanded(child: _flow(context, Icons.north_east, 'Chi trong kỳ', outflow, Brand.outflow)),
                    ],
                  ),
                  const Divider(height: 24),
                  for (final r in shown.take(5)) CashAccountRow(r: r),
                  if (shown.length > 5) Text('và ${shown.length - 5} tài khoản khác', style: tt.bodySmall),
                ],
              ),
            );
          },
        ),
      ],
    );
  }

  Widget _flow(BuildContext context, IconData i, String label, num v, Color c) => Row(
    children: [
      IconDot(i, color: c, size: 28),
      const SizedBox(width: 8),
      Expanded(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(label, style: Theme.of(context).textTheme.bodySmall),
            Text(
              compactMoney(v),
              style: TextStyle(fontWeight: FontWeight.w700, color: c),
            ),
          ],
        ),
      ),
    ],
  );
}

/// Một tài khoản tiền: tên, số dư cuối (ngoại tệ thì kèm nguyên tệ).
class CashAccountRow extends StatelessWidget {
  const CashAccountRow({super.key, required this.r, this.detail = false});
  final Map<String, dynamic> r;
  final bool detail;

  @override
  Widget build(BuildContext context) {
    final (icon, name) = cashAccountLabel(r);
    final tt = Theme.of(context).textTheme;
    final cur = '${r['currency'] ?? 'VND'}';
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 6),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          IconDot(icon, color: r['kind'] == 'cash' ? Brand.green : Brand.blue, size: 32),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  name,
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                  style: tt.bodyMedium?.copyWith(fontWeight: FontWeight.w600),
                ),
                if (detail)
                  Text('Đầu kỳ ${money(r['opening'])} · Thu ${money(r['debit'])} · Chi ${money(r['credit'])}', style: tt.bodySmall)
                else if (cur != 'VND' && r['closing_fc'] != null)
                  Text('${qty(r['closing_fc'])} $cur', style: tt.bodySmall),
              ],
            ),
          ),
          const SizedBox(width: 8),
          Column(
            crossAxisAlignment: CrossAxisAlignment.end,
            children: [
              Text(
                money(r['closing']),
                style: TextStyle(fontWeight: FontWeight.w700, color: n(r['closing']) < 0 ? Brand.outflow : null),
              ),
              if (detail && cur != 'VND' && r['closing_fc'] != null) Text('${qty(r['closing_fc'])} $cur', style: tt.bodySmall),
            ],
          ),
        ],
      ),
    );
  }
}

/// Phải thu / phải trả: tổng, quá hạn, tuổi nợ.
class _Debts extends ConsumerWidget {
  const _Debts({required this.p});
  final ReportPeriod p;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final ar = ref.watch(salesDashProvider(p.key));
    final ap = ref.watch(purchaseDashProvider(p.key));
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        const GroupTitle('Công nợ'),
        DebtSummary(key: const Key('rep-ar'), title: 'Phải thu khách hàng', value: ar, account: '131', onRetry: () => ref.invalidate(salesDashProvider(p.key))),
        DebtSummary(
          key: const Key('rep-ap'),
          title: 'Phải trả nhà cung cấp',
          value: ap,
          account: '331',
          onRetry: () => ref.invalidate(purchaseDashProvider(p.key)),
        ),
      ],
    );
  }
}

class DebtSummary extends StatelessWidget {
  const DebtSummary({super.key, required this.title, required this.value, required this.account, required this.onRetry});
  final String title;
  final AsyncValue<Map<String, dynamic>> value;
  final String account;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final d = value.value;
    if (d == null) {
      return value.hasError
          ? Panel(
              child: ErrorView(message: '${value.error}', onRetry: onRetry),
            )
          : const SkeletonList(count: 1, height: 120);
    }
    final aging = rowsOf(d['aging']);
    return Panel(
      onTap: () => context.go('/reports/debt/$account'),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              IconDot(account == '131' ? Icons.south_west : Icons.north_east, color: account == '131' ? Brand.teal : Brand.orange, size: 34),
              const SizedBox(width: 10),
              Expanded(
                child: Text(title, style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
              ),
              const Icon(Icons.chevron_right),
            ],
          ),
          const SizedBox(height: 10),
          Row(
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text('Tổng nợ', style: tt.bodySmall),
                    Text(compactMoney(d['balance']), style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w800)),
                  ],
                ),
              ),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text('Quá hạn', style: tt.bodySmall),
                    Text(
                      compactMoney(d['overdue']),
                      style: TextStyle(fontSize: 18, fontWeight: FontWeight.w800, color: n(d['overdue']) > 0 ? Brand.outflow : null),
                    ),
                  ],
                ),
              ),
            ],
          ),
          const SizedBox(height: 10),
          StackBar([for (var i = 0; i < aging.length && i < agingColors.length; i++) (n(aging[i]['amount']), agingColors[i])]),
          const SizedBox(height: 8),
          Wrap(
            spacing: 12,
            runSpacing: 4,
            children: [
              for (var i = 0; i < aging.length && i < agingColors.length; i++)
                if (n(aging[i]['amount']) != 0) legend(context, agingColors[i], '${aging[i]['label']}: ${compactMoney(aging[i]['amount'])}'),
            ],
          ),
        ],
      ),
    );
  }
}

/// Khách hàng / mặt hàng bán nhiều nhất trong kỳ (5 dòng đầu).
class _Top extends ConsumerWidget {
  const _Top({required this.p, required this.customers});
  final ReportPeriod p;
  final bool customers;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final d = ref.watch(salesDashProvider(p.key)).value;
    if (d == null) return const SizedBox.shrink();
    final rows = rowsOf(d[customers ? 'partners' : 'items']);
    final what = customers ? 'customers' : 'items';
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        GroupTitle(
          customers ? 'Khách hàng mua nhiều nhất' : 'Mặt hàng bán chạy',
          action: rows.isEmpty ? null : 'Xem thêm',
          onAction: () => context.go('/reports/top/$what'),
        ),
        Panel(
          key: Key('rep-top-$what'),
          child: rows.isEmpty
              ? const Text('Chưa có doanh thu trong kỳ.')
              : Column(
                  children: [
                    for (var i = 0; i < rows.length && i < 5; i++) TopRow(rank: i + 1, r: rows[i], total: n((d['kpi'] as Map?)?['net']), customers: customers),
                  ],
                ),
        ),
      ],
    );
  }
}

class TopRow extends StatelessWidget {
  const TopRow({super.key, required this.rank, required this.r, required this.total, required this.customers});
  final int rank;
  final Map<String, dynamic> r;
  final num total;
  final bool customers;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final net = n(r['net']);
    final gross = net - n(r['cost']);
    final color = customers ? Brand.blue : Brand.orange;
    final sub = customers
        ? '${r['code'] ?? ''} · ${r['invoices'] ?? 0} hoá đơn · lãi gộp ${pct(gross, net)}'
        : '${r['code'] ?? ''} · ${qty(r['qty'])} ${r['unit'] ?? ''} · lãi gộp ${pct(gross, net)}';
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 7),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Container(
            width: 26,
            height: 26,
            alignment: Alignment.center,
            decoration: BoxDecoration(color: color.withValues(alpha: .13), borderRadius: BorderRadius.circular(8)),
            child: Text(
              '$rank',
              style: TextStyle(color: color, fontWeight: FontWeight.w800, fontSize: 12),
            ),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Row(
                  children: [
                    Expanded(
                      child: Text(
                        '${r['name'] ?? ''}',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: tt.bodyMedium?.copyWith(fontWeight: FontWeight.w600),
                      ),
                    ),
                    const SizedBox(width: 8),
                    Text(compactMoney(net), style: const TextStyle(fontWeight: FontWeight.w700)),
                  ],
                ),
                const SizedBox(height: 4),
                ShareBar(total == 0 ? 0 : net / total, color: color),
                const SizedBox(height: 3),
                Text('$sub · ${pct(net, total)} doanh thu', maxLines: 1, overflow: TextOverflow.ellipsis, style: tt.bodySmall),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
