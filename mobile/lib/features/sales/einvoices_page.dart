import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/file_open.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import 'sales_data.dart';

/// Tra cứu hoá đơn bán trong tháng kèm trạng thái hoá đơn điện tử; chạm để xem bản PDF, gửi lại email cho khách.
class EInvoicesPage extends ConsumerStatefulWidget {
  const EInvoicesPage({super.key});

  @override
  ConsumerState<EInvoicesPage> createState() => _EInvoicesPageState();
}

class _EInvoicesPageState extends ConsumerState<EInvoicesPage> {
  late DateTime _month = DateTime(DateTime.now().year, DateTime.now().month);
  String _q = '';
  bool _problems = false;

  String get _key {
    final end = DateTime(_month.year, _month.month + 1, 0);
    return '${isoDate(_month)}|${isoDate(end)}';
  }

  @override
  Widget build(BuildContext context) {
    final v = ref.watch(einvoicesProvider(_key));
    final now = DateTime.now();
    final canNext = _month.isBefore(DateTime(now.year, now.month));
    return Scaffold(
      appBar: AppBar(title: const Text('Hoá đơn điện tử')),
      body: RefreshIndicator(
        onRefresh: () async {
          ref.invalidate(einvoicesProvider(_key));
          await ref.read(einvoicesProvider(_key).future).catchError((_) => <Map<String, dynamic>>[]);
        },
        child: ListView(
          padding: const EdgeInsets.only(bottom: 24),
          children: [
            Row(
              children: [
                IconButton(
                  tooltip: 'Tháng trước',
                  onPressed: () => setState(() => _month = DateTime(_month.year, _month.month - 1)),
                  icon: const Icon(Icons.chevron_left),
                ),
                Expanded(
                  child: Text(
                    'Tháng ${_month.month}/${_month.year}',
                    textAlign: TextAlign.center,
                    style: const TextStyle(fontWeight: FontWeight.w700, fontSize: 15),
                  ),
                ),
                IconButton(
                  tooltip: 'Tháng sau',
                  onPressed: canNext ? () => setState(() => _month = DateTime(_month.year, _month.month + 1)) : null,
                  icon: const Icon(Icons.chevron_right),
                ),
              ],
            ),
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 0, 16, 8),
              child: Row(
                children: [
                  Expanded(
                    child: TextField(
                      key: const Key('einv-q'),
                      decoration: const InputDecoration(prefixIcon: Icon(Icons.search), hintText: 'Số hoá đơn, khách, MST', isDense: true),
                      onChanged: (x) => setState(() => _q = x),
                    ),
                  ),
                  const SizedBox(width: 8),
                  FilterChip(label: const Text('Cần xử lý'), selected: _problems, onSelected: (x) => setState(() => _problems = x)),
                ],
              ),
            ),
            AsyncBody(
              value: v,
              onRetry: () => ref.invalidate(einvoicesProvider(_key)),
              data: (rows) {
                final q = _q.trim().toLowerCase();
                final list = rows
                    .where((r) => !_problems || const ['none', 'draft', 'error'].contains(r['status']))
                    .where(
                      (r) =>
                          q.isEmpty ||
                          '${r['voucher_no']} ${r['invoice_no'] ?? ''} ${r['customer'] ?? ''} ${r['customer_tax_code'] ?? ''}'.toLowerCase().contains(q),
                    )
                    .toList();
                final total = list.fold<num>(0, (s, r) => s + ((r['total_payment'] as num?) ?? 0) * (r['voucher_type'] == 'TL' ? -1 : 1));
                if (list.isEmpty) {
                  return SizedBox(
                    height: 360,
                    child: EmptyState(
                      text: rows.isEmpty ? 'Không có hoá đơn bán trong tháng.' : 'Không có hoá đơn phù hợp.',
                      icon: Icons.receipt_long_outlined,
                    ),
                  );
                }
                return Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Padding(
                      padding: const EdgeInsets.fromLTRB(20, 0, 20, 8),
                      child: Text('${list.length} hoá đơn · tổng thanh toán ${moneyVnd(total)}', style: Theme.of(context).textTheme.bodySmall),
                    ),
                    for (final r in list) InvoiceTile(r: r),
                  ],
                );
              },
            ),
          ],
        ),
      ),
    );
  }
}

/// Một hoá đơn bán: số hoá đơn (ký hiệu + số) hoặc số chứng từ, khách, tổng thanh toán, trạng thái HĐĐT.
class InvoiceTile extends ConsumerWidget {
  const InvoiceTile({super.key, required this.r});
  final Map<String, dynamic> r;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final tt = Theme.of(context).textTheme;
    final (label, chip) = einvoiceStatus(r['status'] as String?);
    final ret = r['voucher_type'] == 'TL';
    final no = r['invoice_no'] != null ? '${r['template_code'] ?? ''}${r['serial'] ?? ''} số ${r['invoice_no']}' : 'Chưa cấp số';
    return Panel(
      padding: const EdgeInsets.all(14),
      onTap: () => showModalBottomSheet(
        context: context,
        useRootNavigator: true,
        isScrollControlled: true,
        useSafeArea: true,
        builder: (_) => _InvoiceSheet(r: r),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          IconDot(ret ? Icons.assignment_return_outlined : Icons.receipt_long_outlined, color: ret ? Brand.orange : Brand.blue, size: 38),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  '${r['customer'] ?? ''}',
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                  style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700),
                ),
                Text('$no · ${date(r['issue_date'] ?? r['voucher_date'])}', style: tt.bodySmall),
                Text(
                  '${ret ? 'Trả lại / giảm giá' : 'Chứng từ'} ${r['voucher_no'] ?? ''}${r['emailed_at'] != null ? ' · đã gửi email' : ''}',
                  style: tt.bodySmall,
                ),
              ],
            ),
          ),
          const SizedBox(width: 8),
          Column(
            crossAxisAlignment: CrossAxisAlignment.end,
            children: [
              Text(money(r['total_payment']), style: const TextStyle(fontWeight: FontWeight.w800)),
              const SizedBox(height: 4),
              StatusChip(chip, label: label),
            ],
          ),
        ],
      ),
    );
  }
}

class _InvoiceSheet extends ConsumerStatefulWidget {
  const _InvoiceSheet({required this.r});
  final Map<String, dynamic> r;

  @override
  ConsumerState<_InvoiceSheet> createState() => _InvoiceSheetState();
}

class _InvoiceSheetState extends ConsumerState<_InvoiceSheet> {
  var _busy = false;

  Map<String, dynamic> get r => widget.r;

  Future<void> _pdf() async {
    setState(() => _busy = true);
    try {
      final bytes = await ref.read(apiProvider).bytes('/einvoices/${r['id']}/pdf');
      await openFileBytes(bytes, 'HDDT_${r['serial'] ?? ''}_${r['invoice_no'] ?? r['voucher_no']}.pdf', 'application/pdf');
    } catch (e) {
      if (mounted) toast(context, '$e', error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _email() async {
    final c = TextEditingController();
    final to = await showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Gửi lại hoá đơn cho khách'),
        content: TextField(
          controller: c,
          keyboardType: TextInputType.emailAddress,
          decoration: const InputDecoration(
            labelText: 'Email nhận',
            helperText: 'Để trống: gửi tới email người mua trên hoá đơn / danh mục khách.',
            helperMaxLines: 2,
          ),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('Đóng')),
          FilledButton(onPressed: () => Navigator.pop(ctx, c.text.trim()), child: const Text('Gửi')),
        ],
      ),
    );
    c.dispose();
    if (to == null || !mounted) return;
    setState(() => _busy = true);
    final ok = await runAction(context, () async {
      final res = await ref.read(apiProvider).post<Map<String, dynamic>>('/einvoices/${r['id']}/email', {'to': to.isEmpty ? null : to});
      if (mounted) toast(context, 'Đã gửi hoá đơn tới ${res['to'] ?? to}.');
    });
    if (mounted) setState(() => _busy = false);
    if (ok) ref.invalidate(einvoicesProvider);
  }

  @override
  Widget build(BuildContext context) {
    final s = ref.watch(sessionProvider);
    final tt = Theme.of(context).textTheme;
    final (label, chip) = einvoiceStatus(r['status'] as String?);
    final hasDoc = r['id'] != null && r['status'] != 'none';
    final canEmail = einvoiceLive(r['status'] as String?) && (s?.can(Perm.einvoiceIssue) ?? false);
    return Padding(
      padding: const EdgeInsets.fromLTRB(20, 4, 20, 20),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(
                child: Text('${r['customer'] ?? ''}', style: tt.titleMedium?.copyWith(fontWeight: FontWeight.w800)),
              ),
              StatusChip(chip, label: label),
            ],
          ),
          const SizedBox(height: 8),
          InfoRow('MST người mua', r['customer_tax_code'] as String?),
          InfoRow('Ký hiệu', r['serial'] == null ? null : '${r['template_code'] ?? ''}${r['serial']}'),
          InfoRow('Số hoá đơn', r['invoice_no']?.toString()),
          InfoRow('Ngày hoá đơn', date(r['issue_date'])),
          InfoRow('Chứng từ', '${r['voucher_no'] ?? ''} · ${date(r['voucher_date'])}'),
          InfoRow('Tổng thanh toán', moneyVnd(r['total_payment']), bold: true),
          InfoRow('Mã CQT', r['tax_auth_code'] as String?),
          InfoRow('Mã tra cứu', r['lookup_code'] as String?),
          InfoRow('Đã gửi email', r['emailed_at'] == null ? null : dateTime(r['emailed_at'])),
          if (r['related_label'] != null) InfoRow('Liên quan', '${r['related_label']}'),
          if ('${r['error'] ?? ''}'.isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(top: 6),
              child: Text('${r['error']}', style: TextStyle(color: Theme.of(context).colorScheme.error)),
            ),
          if (r['status'] == 'none' || r['status'] == 'draft' || r['status'] == 'error')
            Padding(
              padding: const EdgeInsets.only(top: 8),
              child: Text('Lập / phát hành hoá đơn điện tử trên web ERP (màn Hoá đơn điện tử).', style: tt.bodySmall),
            ),
          const SizedBox(height: 14),
          Row(
            children: [
              if (hasDoc)
                Expanded(
                  child: OutlinedButton.icon(
                    key: const Key('einv-pdf'),
                    onPressed: _busy ? null : _pdf,
                    icon: const Icon(Icons.picture_as_pdf_outlined),
                    label: const Text('Xem hoá đơn'),
                  ),
                ),
              if (hasDoc && canEmail) const SizedBox(width: 10),
              if (canEmail)
                Expanded(
                  child: FilledButton.icon(
                    key: const Key('einv-email'),
                    onPressed: _busy ? null : _email,
                    icon: const Icon(Icons.forward_to_inbox),
                    label: const Text('Gửi lại cho khách'),
                  ),
                ),
            ],
          ),
        ],
      ),
    );
  }
}
