import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import '../home/home_page.dart';
import '../requests/request_form_page.dart';
import '../requests/requests_page.dart';

List<Map<String, dynamic>> _rows(Object? v) => ((v as List?) ?? const []).map((x) => (x as Map).cast<String, dynamic>()).toList();
num _n(Object? v) => v is num ? v : num.tryParse('${v ?? ''}') ?? 0;

/// Tạm ứng của tôi (/mobile/my-advances): `people` = nhân viên trong các đề nghị tạm ứng tôi đã lập, kèm số còn phải hoàn ứng và từng khoản;
/// `requests` = các đề nghị tạm ứng gần đây của tôi.
final myAdvancesProvider = FutureProvider.autoDispose<Map<String, dynamic>>((ref) async {
  watchCompany(ref);
  return ref.read(apiProvider).get<Map<String, dynamic>>('/mobile/my-advances');
});

/// Tạm ứng của tôi: còn phải hoàn ứng, quá hạn, từng khoản tạm ứng (chạm để mở phiếu chi, chụp chứng từ chi làm hồ sơ thanh toán tạm ứng)
/// và các đề nghị tạm ứng đã lập. Giấy thanh toán tạm ứng (04-TT) do kế toán lập ở màn Theo dõi tạm ứng trên web.
class AdvancesPage extends ConsumerWidget {
  const AdvancesPage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    if (s == null) return const SizedBox.shrink();
    final v = ref.watch(myAdvancesProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Tạm ứng của tôi')),
      floatingActionButton: s.can(Perm.voucherEdit)
          ? FloatingActionButton.extended(
              key: const Key('advance-new'),
              onPressed: () async {
                final id = await openAdvanceRequestForm(context);
                ref.invalidate(myAdvancesProvider);
                ref.invalidate(myRequestsProvider);
                if (id != null && context.mounted) context.push('/doc/cash_request/$id');
              },
              icon: const Icon(Icons.add),
              label: const Text('Đề nghị tạm ứng'),
            )
          : null,
      body: RefreshIndicator(
        onRefresh: () async {
          ref.invalidate(myAdvancesProvider);
          await ref.read(myAdvancesProvider.future).catchError((_) => <String, dynamic>{});
        },
        child: AsyncBody(
          value: v,
          data: (d) => _Body(people: _rows(d['people']), requests: _rows(d['requests'])),
        ),
      ),
    );
  }
}

class _Body extends StatelessWidget {
  const _Body({required this.people, required this.requests});
  final List<Map<String, dynamic>> people;
  final List<Map<String, dynamic>> requests;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final cs = Theme.of(context).colorScheme;
    final balance = people.fold<num>(0, (a, p) => a + _n(p['balance']));
    final overdue = people.fold<num>(0, (a, p) => a + _n(p['overdue']));
    return ListView(
      physics: const AlwaysScrollableScrollPhysics(),
      padding: const EdgeInsets.only(top: 8, bottom: 96),
      children: [
        Panel(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  Expanded(
                    child: _Figure(label: 'Còn phải hoàn ứng', value: moneyVnd(balance), color: Brand.orange),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: _Figure(label: 'Quá hạn hoàn ứng', value: moneyVnd(overdue), color: overdue > 0 ? Brand.red : cs.onSurfaceVariant),
                  ),
                ],
              ),
              const SizedBox(height: 10),
              Text(
                'Tính theo nhân viên trong các đề nghị tạm ứng bạn đã lập. Thanh toán tạm ứng: chạm vào khoản tạm ứng để mở phiếu chi, '
                'chụp ảnh hoá đơn, chứng từ chi đính kèm — kế toán lập giấy thanh toán tạm ứng (04-TT) từ đó.',
                style: tt.bodySmall?.copyWith(color: cs.onSurfaceVariant),
              ),
            ],
          ),
        ),
        if (people.isEmpty) const _Note(icon: Icons.task_alt, text: 'Không có khoản tạm ứng nào còn phải hoàn ứng.'),
        for (final p in people) ...[
          SectionTitle(
            '${p['partner_name'] ?? ''}',
            trailing: Text(moneyVnd(p['balance']), style: const TextStyle(fontWeight: FontWeight.w800)),
          ),
          for (final d in _rows(p['docs'])) AdvanceDocTile(d: d),
        ],
        const GroupTitle('Đề nghị tạm ứng của tôi'),
        if (requests.isEmpty) const _Note(icon: Icons.request_quote_outlined, text: 'Chưa lập đề nghị tạm ứng nào.'),
        for (final r in requests) _RequestRow(r: r),
      ],
    );
  }
}

/// Dòng ghi chú khi một mục trống (EmptyView là danh sách cuộn riêng, không đặt được trong ListView).
class _Note extends StatelessWidget {
  const _Note({required this.icon, required this.text});
  final IconData icon;
  final String text;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    return Padding(
      padding: const EdgeInsets.fromLTRB(20, 4, 20, 12),
      child: Row(
        children: [
          Icon(icon, size: 20, color: cs.onSurfaceVariant),
          const SizedBox(width: 10),
          Expanded(
            child: Text(text, style: TextStyle(color: cs.onSurfaceVariant)),
          ),
        ],
      ),
    );
  }
}

class _Figure extends StatelessWidget {
  const _Figure({required this.label, required this.value, required this.color});
  final String label;
  final String value;
  final Color color;

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      Text(label, style: Theme.of(context).textTheme.labelMedium?.copyWith(color: Theme.of(context).colorScheme.onSurfaceVariant)),
      const SizedBox(height: 2),
      FittedBox(
        fit: BoxFit.scaleDown,
        alignment: Alignment.centerLeft,
        child: Text(
          value,
          style: TextStyle(fontSize: 20, fontWeight: FontWeight.w800, color: color),
        ),
      ),
    ],
  );
}

/// Một khoản tạm ứng còn phải hoàn ứng (phiếu chi / số dư đầu kỳ): số còn lại / số tạm ứng, hạn hoàn ứng, số ngày quá hạn.
class AdvanceDocTile extends StatelessWidget {
  const AdvanceDocTile({super.key, required this.d});
  final Map<String, dynamic> d;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final days = _n(d['days_overdue']).toInt();
    final id = d['voucher_id'];
    final (icon, color) = docVisual('voucher', '${d['voucher_type'] ?? ''}');
    return Panel(
      padding: const EdgeInsets.all(14),
      onTap: id == null ? null : () => context.push('/doc/voucher/$id'),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          IconDot(icon, color: color),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text('${d['doc_no'] ?? ''}', style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
                Text('Ngày ${date(d['doc_date'])} · hạn hoàn ứng ${date(d['due_date'])}', style: tt.bodySmall),
                if (_n(d['remaining']) != _n(d['amount'])) Text('Tạm ứng ${moneyVnd(d['amount'])}', style: tt.bodySmall),
              ],
            ),
          ),
          const SizedBox(width: 8),
          Column(
            crossAxisAlignment: CrossAxisAlignment.end,
            children: [
              Text(moneyVnd(d['remaining']), style: const TextStyle(fontWeight: FontWeight.w800)),
              const SizedBox(height: 4),
              if (days > 0) StatusChip('rejected', label: 'Quá hạn $days ngày') else const StatusChip('approved', label: 'Trong hạn'),
            ],
          ),
        ],
      ),
    );
  }
}

class _RequestRow extends StatelessWidget {
  const _RequestRow({required this.r});
  final Map<String, dynamic> r;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final (icon, color) = docVisual('cash_request', 'payment');
    return Panel(
      padding: const EdgeInsets.all(14),
      onTap: () => context.push('/doc/cash_request/${r['id']}'),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          IconDot(icon, color: color),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text('${r['request_no']} · ${date(r['request_date'])}', style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
                if (r['partner_name'] != null) Text('${r['partner_name']}', style: tt.bodySmall),
                Text('${r['reason'] ?? ''}', maxLines: 2, overflow: TextOverflow.ellipsis),
                if (r['voucher_no'] != null) Text('Phiếu chi ${r['voucher_no']}', style: tt.bodySmall),
              ],
            ),
          ),
          const SizedBox(width: 8),
          Column(
            crossAxisAlignment: CrossAxisAlignment.end,
            children: [
              Text(moneyVnd(r['amount']), style: const TextStyle(fontWeight: FontWeight.w800)),
              const SizedBox(height: 4),
              StatusChip(r['status'] as String?),
            ],
          ),
        ],
      ),
    );
  }
}
