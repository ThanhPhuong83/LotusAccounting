import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/format.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import 'charts.dart';
import 'period.dart';
import 'period_bar.dart';
import 'reports_data.dart';
import 'reports_page.dart';

/// Khung chung màn chi tiết báo cáo: thanh tiêu đề + chọn kỳ + nội dung kéo để tải lại.
class _ReportScaffold extends ConsumerWidget {
  const _ReportScaffold({required this.title, required this.children, required this.onRefresh});
  final String title;
  final List<Widget> children;
  final Future<void> Function() onRefresh;

  @override
  Widget build(BuildContext context, WidgetRef ref) => Scaffold(
    appBar: AppBar(title: Text(title)),
    body: RefreshIndicator(
      onRefresh: onRefresh,
      child: ListView(
        padding: const EdgeInsets.only(bottom: 24),
        children: [
          const Padding(padding: EdgeInsets.fromLTRB(12, 4, 4, 4), child: PeriodBar()),
          ...children,
        ],
      ),
    ),
  );
}

/// Báo cáo kết quả hoạt động kinh doanh (B02) đầy đủ chỉ tiêu: kỳ này và kỳ so sánh.
class PlReportPage extends ConsumerWidget {
  const PlReportPage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final p = ref.watch(reportPeriodProvider);
    final v = ref.watch(plProvider(p.key));
    final tt = Theme.of(context).textTheme;
    return _ReportScaffold(
      title: 'Kết quả kinh doanh',
      onRefresh: () async {
        ref.invalidate(plProvider(p.key));
        await ref.read(plProvider(p.key).future).catchError((_) => <String, dynamic>{});
      },
      children: [
        AsyncBody(
          value: v,
          onRetry: () => ref.invalidate(plProvider(p.key)),
          data: (d) {
            final lines = rowsOf(d['lines']).where((l) => '${l['code'] ?? ''}'.isNotEmpty).toList();
            final warnings = ((d['warnings'] as List?) ?? const []).map((w) => '$w').toList();
            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Panel(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Text('${d['title'] ?? 'Báo cáo kết quả hoạt động kinh doanh'}', style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w800)),
                      const SizedBox(height: 10),
                      Row(
                        children: [
                          const Expanded(child: SizedBox()),
                          SizedBox(
                            width: 110,
                            child: Text(
                              '${d['current_label'] ?? 'Kỳ này'}',
                              textAlign: TextAlign.right,
                              style: tt.labelSmall?.copyWith(fontWeight: FontWeight.w700),
                            ),
                          ),
                          SizedBox(
                            width: 110,
                            child: Text('${d['previous_label'] ?? 'Kỳ trước'}', textAlign: TextAlign.right, style: tt.labelSmall),
                          ),
                        ],
                      ),
                      const Divider(height: 16),
                      for (final l in lines)
                        Container(
                          padding: const EdgeInsets.symmetric(vertical: 8),
                          decoration: BoxDecoration(
                            border: Border(bottom: BorderSide(color: Theme.of(context).dividerColor.withValues(alpha: .4))),
                          ),
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              Text.rich(
                                TextSpan(
                                  children: [
                                    TextSpan(text: '${l['code']}  ', style: tt.bodySmall),
                                    TextSpan(
                                      text: '${l['name'] ?? ''}',
                                      style: l['bold'] == true ? tt.bodyMedium?.copyWith(fontWeight: FontWeight.w800) : tt.bodyMedium,
                                    ),
                                  ],
                                ),
                              ),
                              const SizedBox(height: 2),
                              Row(
                                children: [
                                  const Spacer(),
                                  SizedBox(
                                    width: 110,
                                    child: Text(
                                      compactMoney(l['current']),
                                      textAlign: TextAlign.right,
                                      style: TextStyle(
                                        fontWeight: l['bold'] == true ? FontWeight.w800 : FontWeight.w600,
                                        color: n(l['current']) < 0 ? Brand.outflow : null,
                                      ),
                                    ),
                                  ),
                                  SizedBox(
                                    width: 110,
                                    child: Text(compactMoney(l['previous']), textAlign: TextAlign.right, style: tt.bodySmall),
                                  ),
                                ],
                              ),
                            ],
                          ),
                        ),
                    ],
                  ),
                ),
                for (final w in warnings)
                  Panel(
                    color: const Color(0xFFFFF4DC),
                    child: Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        const Icon(Icons.info_outline, color: Brand.warn),
                        const SizedBox(width: 10),
                        Expanded(child: Text(w)),
                      ],
                    ),
                  ),
                if ('${d['disclaimer'] ?? ''}'.isNotEmpty)
                  Padding(
                    padding: const EdgeInsets.fromLTRB(20, 0, 20, 8),
                    child: Text('${d['disclaimer']}', style: tt.bodySmall),
                  ),
                Padding(
                  padding: const EdgeInsets.fromLTRB(20, 0, 20, 8),
                  child: Text('Số gọn (tỷ / tr). Bản in đầy đủ theo mẫu: web ERP › Báo cáo tài chính.', style: tt.bodySmall),
                ),
              ],
            );
          },
        ),
      ],
    );
  }
}

/// Tồn quỹ chi tiết: từng tài khoản tiền (đầu kỳ, thu, chi, cuối kỳ) và thu – chi – tồn từng ngày có phát sinh.
class CashReportPage extends ConsumerWidget {
  const CashReportPage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final p = ref.watch(reportPeriodProvider);
    final bal = ref.watch(cashBalancesProvider(p.key));
    final daily = ref.watch(cashDailyProvider(p.key));
    final tt = Theme.of(context).textTheme;
    return _ReportScaffold(
      title: 'Tồn quỹ',
      onRefresh: () async {
        ref.invalidate(cashBalancesProvider(p.key));
        ref.invalidate(cashDailyProvider(p.key));
        await ref.read(cashBalancesProvider(p.key).future).catchError((_) => <Map<String, dynamic>>[]);
      },
      children: [
        AsyncBody(
          value: bal,
          loading: const SkeletonList(count: 1, height: 200),
          onRetry: () => ref.invalidate(cashBalancesProvider(p.key)),
          data: (rows) {
            final total = rows.fold<num>(0, (s, r) => s + n(r['closing']));
            final opening = rows.fold<num>(0, (s, r) => s + n(r['opening']));
            return Panel(
              key: const Key('cash-accounts'),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text('Tồn cuối ${date(p.to)}', style: tt.bodySmall),
                  Text(moneyVnd(total), style: const TextStyle(fontSize: 24, fontWeight: FontWeight.w800)),
                  Text('Đầu kỳ ${moneyVnd(opening)}', style: tt.bodySmall),
                  const Divider(height: 22),
                  if (rows.isEmpty) const Text('Chưa có tài khoản tiền có số dư.'),
                  for (final r in rows) CashAccountRow(r: r, detail: true),
                ],
              ),
            );
          },
        ),
        const GroupTitle('Thu, chi từng ngày'),
        AsyncBody(
          value: daily,
          loading: const SkeletonList(count: 3, height: 64),
          onRetry: () => ref.invalidate(cashDailyProvider(p.key)),
          data: (d) {
            final rows = rowsOf(d['rows']);
            final moved = rows.where((r) => r['moved'] == true).toList().reversed.toList();
            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (rows.length > 1)
                  Panel(
                    child: BarChart(
                      bars: [
                        for (final r in rows)
                          ChartBar(() {
                            final x = parseDate(r['date']);
                            return x == null ? '' : '${x.day}/${x.month}';
                          }(), n(r['total'])),
                      ],
                      colorA: Brand.blue,
                      height: 120,
                      detail: (b) => Text('Tồn quỹ ngày ${b.label}: ${moneyVnd(b.a)}', style: tt.labelLarge?.copyWith(fontWeight: FontWeight.w700)),
                    ),
                  ),
                if (moved.isEmpty) const Panel(child: Text('Không có phát sinh thu / chi trong kỳ.')),
                for (final r in moved)
                  Panel(
                    padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
                    child: Row(
                      children: [
                        Expanded(
                          child: Text(date(r['date']), style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
                        ),
                        Column(
                          crossAxisAlignment: CrossAxisAlignment.end,
                          children: [
                            Text(
                              '+ ${money(r['receipts'])}',
                              style: const TextStyle(color: Brand.inflow, fontWeight: FontWeight.w600),
                            ),
                            Text(
                              '− ${money(r['payments'])}',
                              style: const TextStyle(color: Brand.outflow, fontWeight: FontWeight.w600),
                            ),
                            Text('Tồn ${money(r['total'])}', style: tt.bodySmall),
                          ],
                        ),
                      ],
                    ),
                  ),
                Padding(
                  padding: const EdgeInsets.fromLTRB(20, 0, 20, 8),
                  child: Text('Thu / chi gồm cả chuyển tiền giữa các tài khoản tiền của đơn vị.', style: tt.bodySmall),
                ),
              ],
            );
          },
        ),
      ],
    );
  }
}

/// Tuổi nợ phải thu (131) / phải trả (331) theo đối tượng tại ngày cuối kỳ; chạm đối tượng để xem chứng từ còn nợ.
class DebtReportPage extends ConsumerStatefulWidget {
  const DebtReportPage({super.key, required this.account});
  final String account;

  @override
  ConsumerState<DebtReportPage> createState() => _DebtReportPageState();
}

class _DebtReportPageState extends ConsumerState<DebtReportPage> {
  bool _overdueOnly = false;
  String _q = '';

  static const _buckets = [
    ('not_due', 'Chưa đến hạn'),
    ('d1_30', '1–30 ngày'),
    ('d31_60', '31–60 ngày'),
    ('d61_90', '61–90 ngày'),
    ('d91_180', '91–180 ngày'),
    ('over_180', 'Trên 180 ngày'),
  ];

  @override
  Widget build(BuildContext context) {
    final p = ref.watch(reportPeriodProvider);
    final key = '${widget.account}|${p.key.split('|')[1]}';
    final v = ref.watch(debtAgingProvider(key));
    final tt = Theme.of(context).textTheme;
    final ar = widget.account == '131';
    return _ReportScaffold(
      title: ar ? 'Phải thu khách hàng' : 'Phải trả nhà cung cấp',
      onRefresh: () async {
        ref.invalidate(debtAgingProvider(key));
        await ref.read(debtAgingProvider(key).future).catchError((_) => <String, dynamic>{});
      },
      children: [
        AsyncBody(
          value: v,
          onRetry: () => ref.invalidate(debtAgingProvider(key)),
          data: (d) {
            final all = rowsOf(d['rows']);
            final sums = [for (final b in _buckets) all.fold<num>(0, (s, r) => s + n(r[b.$1]))];
            final balance = all.fold<num>(0, (s, r) => s + n(r['balance']));
            final overdue = all.fold<num>(0, (s, r) => s + n(r['overdue']));
            final q = _q.trim().toLowerCase();
            final rows =
                all
                    .where((r) => !_overdueOnly || n(r['overdue']) > 0)
                    .where((r) => q.isEmpty || '${r['partner_code']} ${r['partner_name']}'.toLowerCase().contains(q))
                    .toList()
                  ..sort((a, b) {
                    final c = n(b['overdue']).compareTo(n(a['overdue']));
                    return c != 0 ? c : n(b['balance']).compareTo(n(a['balance']));
                  });
            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Panel(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Text('Tại ngày ${date(d['as_of'] ?? p.to)} · ${all.length} đối tượng', style: tt.bodySmall),
                      const SizedBox(height: 6),
                      Row(
                        children: [
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text('Tổng nợ', style: tt.bodySmall),
                                Text(compactMoney(balance), style: const TextStyle(fontSize: 20, fontWeight: FontWeight.w800)),
                              ],
                            ),
                          ),
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text('Quá hạn', style: tt.bodySmall),
                                Text(
                                  compactMoney(overdue),
                                  style: TextStyle(fontSize: 20, fontWeight: FontWeight.w800, color: overdue > 0 ? Brand.outflow : null),
                                ),
                              ],
                            ),
                          ),
                        ],
                      ),
                      const SizedBox(height: 12),
                      StackBar([for (var i = 0; i < sums.length; i++) (sums[i], agingColors[i])], height: 12),
                      const SizedBox(height: 10),
                      for (var i = 0; i < _buckets.length; i++)
                        Padding(
                          padding: const EdgeInsets.symmetric(vertical: 3),
                          child: Row(
                            children: [
                              legend(context, agingColors[i], _buckets[i].$2),
                              const Spacer(),
                              Text(money(sums[i]), style: const TextStyle(fontWeight: FontWeight.w600)),
                            ],
                          ),
                        ),
                    ],
                  ),
                ),
                Padding(
                  padding: const EdgeInsets.fromLTRB(16, 0, 16, 8),
                  child: Row(
                    children: [
                      Expanded(
                        child: TextField(
                          key: const Key('debt-search'),
                          decoration: const InputDecoration(prefixIcon: Icon(Icons.search), hintText: 'Tìm mã, tên đối tượng', isDense: true),
                          onChanged: (x) => setState(() => _q = x),
                        ),
                      ),
                      const SizedBox(width: 8),
                      FilterChip(
                        key: const Key('debt-overdue'),
                        label: const Text('Quá hạn'),
                        selected: _overdueOnly,
                        onSelected: (x) => setState(() => _overdueOnly = x),
                      ),
                    ],
                  ),
                ),
                if (rows.isEmpty) Panel(child: Text(all.isEmpty ? 'Không có công nợ tại ngày này.' : 'Không có đối tượng phù hợp.')),
                for (final r in rows)
                  Panel(
                    padding: const EdgeInsets.all(14),
                    onTap: () => _docs(context, r, d['as_of'] ?? p.to),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Row(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    '${r['partner_name'] ?? ''}',
                                    maxLines: 2,
                                    overflow: TextOverflow.ellipsis,
                                    style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700),
                                  ),
                                  Text([r['partner_code'], r['group_name']].where((x) => x != null && '$x'.isNotEmpty).join(' · '), style: tt.bodySmall),
                                ],
                              ),
                            ),
                            const SizedBox(width: 8),
                            Column(
                              crossAxisAlignment: CrossAxisAlignment.end,
                              children: [
                                Text(money(r['balance']), style: const TextStyle(fontWeight: FontWeight.w800)),
                                if (n(r['overdue']) > 0)
                                  Text(
                                    'Quá hạn ${money(r['overdue'])}',
                                    style: const TextStyle(color: Brand.outflow, fontSize: 12, fontWeight: FontWeight.w600),
                                  ),
                                if (n(r['advance']) != 0) Text('${ar ? 'Nhận trước' : 'Trả trước'} ${money(r['advance'])}', style: tt.bodySmall),
                              ],
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        StackBar([for (var i = 0; i < _buckets.length; i++) (n(r[_buckets[i].$1]), agingColors[i])], height: 6),
                        if (n(r['max_days_overdue']) > 0)
                          Padding(
                            padding: const EdgeInsets.only(top: 6),
                            child: Text(
                              'Quá hạn lâu nhất ${r['max_days_overdue']} ngày${r['oldest_due'] != null ? ' (hạn ${date(r['oldest_due'])})' : ''}',
                              style: tt.bodySmall,
                            ),
                          ),
                      ],
                    ),
                  ),
              ],
            );
          },
        ),
      ],
    );
  }

  void _docs(BuildContext context, Map<String, dynamic> r, Object asOf) {
    final day = isoDate(parseDate(asOf) ?? DateTime.now());
    showModalBottomSheet(
      context: context,
      useRootNavigator: true,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (_) => DraggableScrollableSheet(
        expand: false,
        initialChildSize: .7,
        maxChildSize: .95,
        builder: (context, sc) => _DebtDocs(keyStr: '${widget.account}|$day|${r['partner_id']}', title: '${r['partner_name'] ?? ''}', controller: sc),
      ),
    );
  }
}

class _DebtDocs extends ConsumerWidget {
  const _DebtDocs({required this.keyStr, required this.title, required this.controller});
  final String keyStr;
  final String title;
  final ScrollController controller;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(debtDocsProvider(keyStr));
    final tt = Theme.of(context).textTheme;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(20, 4, 20, 2),
          child: Text(title, style: tt.titleMedium?.copyWith(fontWeight: FontWeight.w800)),
        ),
        Padding(
          padding: const EdgeInsets.fromLTRB(20, 0, 20, 8),
          child: Text('Chứng từ còn nợ', style: tt.bodySmall),
        ),
        Expanded(
          child: AsyncBody(
            value: v,
            onRetry: () => ref.invalidate(debtDocsProvider(keyStr)),
            data: (d) {
              final docs = rowsOf(d['docs'])..sort((a, b) => n(b['days_overdue']).compareTo(n(a['days_overdue'])));
              if (docs.isEmpty) return const EmptyState(text: 'Không có chứng từ còn nợ.', icon: Icons.task_alt);
              return ListView(
                controller: controller,
                padding: const EdgeInsets.only(bottom: 16),
                children: [
                  for (final x in docs)
                    Panel(
                      padding: const EdgeInsets.all(12),
                      child: Row(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  [x['doc_no'], if ('${x['invoice_no'] ?? ''}'.isNotEmpty) 'HĐ ${x['invoice_no']}'].join(' · '),
                                  style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700),
                                ),
                                Text('Ngày ${date(x['doc_date'])}${x['due_date'] != null ? ' · hạn ${date(x['due_date'])}' : ''}', style: tt.bodySmall),
                                Text('Số tiền ${money(x['amount'])} · đã trả ${money(n(x['amount']) - n(x['remaining']))}', style: tt.bodySmall),
                              ],
                            ),
                          ),
                          const SizedBox(width: 8),
                          Column(
                            crossAxisAlignment: CrossAxisAlignment.end,
                            children: [
                              Text(money(x['remaining']), style: const TextStyle(fontWeight: FontWeight.w800)),
                              n(x['days_overdue']) > 0
                                  ? Text(
                                      'Quá ${x['days_overdue']} ngày',
                                      style: const TextStyle(color: Brand.outflow, fontSize: 12, fontWeight: FontWeight.w600),
                                    )
                                  : Text('Trong hạn', style: tt.bodySmall?.copyWith(color: Brand.inflow)),
                            ],
                          ),
                        ],
                      ),
                    ),
                ],
              );
            },
          ),
        ),
      ],
    );
  }
}

/// Khách hàng / mặt hàng nhiều nhất trong kỳ (10 dòng đầu + phần còn lại).
class TopReportPage extends ConsumerWidget {
  const TopReportPage({super.key, required this.what});
  final String what;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final p = ref.watch(reportPeriodProvider);
    final v = ref.watch(salesDashProvider(p.key));
    final customers = what == 'customers';
    final tt = Theme.of(context).textTheme;
    return _ReportScaffold(
      title: 'Khách hàng, mặt hàng',
      onRefresh: () async {
        ref.invalidate(salesDashProvider(p.key));
        await ref.read(salesDashProvider(p.key).future).catchError((_) => <String, dynamic>{});
      },
      children: [
        AsyncBody(
          value: v,
          onRetry: () => ref.invalidate(salesDashProvider(p.key)),
          data: (d) {
            final total = n((d['kpi'] as Map?)?['net']);
            Widget block(bool c) {
              final rows = rowsOf(d[c ? 'partners' : 'items']);
              final other = n(d[c ? 'partners_other' : 'items_other']);
              final count = n(d[c ? 'partners_count' : 'items_count']).toInt();
              return Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  GroupTitle(c ? 'Khách hàng' : 'Mặt hàng'),
                  Panel(
                    key: Key('top-${c ? 'customers' : 'items'}'),
                    child: rows.isEmpty
                        ? const Text('Chưa có doanh thu trong kỳ.')
                        : Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              for (var i = 0; i < rows.length; i++) TopRow(rank: i + 1, r: rows[i], total: total, customers: c),
                              if (count > rows.length) ...[
                                const Divider(height: 20),
                                Row(
                                  children: [
                                    Expanded(child: Text('${count - rows.length} ${c ? 'khách hàng' : 'mặt hàng'} khác', style: tt.bodyMedium)),
                                    Text(compactMoney(other), style: const TextStyle(fontWeight: FontWeight.w700)),
                                  ],
                                ),
                              ],
                            ],
                          ),
                  ),
                ],
              );
            }

            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Panel(
                  child: Row(
                    children: [
                      const IconDot(Icons.trending_up, color: Brand.green),
                      const SizedBox(width: 12),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text('Doanh thu thuần trong kỳ', style: tt.bodySmall),
                            Text(moneyVnd(total), style: const TextStyle(fontSize: 20, fontWeight: FontWeight.w800)),
                          ],
                        ),
                      ),
                    ],
                  ),
                ),
                if (customers) ...[block(true), block(false)] else ...[block(false), block(true)],
              ],
            );
          },
        ),
      ],
    );
  }
}
