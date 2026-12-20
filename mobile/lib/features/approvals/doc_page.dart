import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/widgets.dart';
import '../requests/request_form_page.dart';
import '../requests/requests_page.dart';
import 'approvals_page.dart';
import 'attachments.dart';

typedef DocKey = ({String kind, int id});

/// Nội dung chứng từ / đề nghị / đơn hàng để xem trước khi duyệt.
final docDetailProvider = FutureProvider.family<Map<String, dynamic>, DocKey>((ref, k) async {
  ref.watch(sessionProvider.select((s) => s?.companyId));
  final api = ref.read(apiProvider);
  switch (k.kind) {
    case 'cash_request':
      final r = await api.get<List<dynamic>>('/cash-requests', {'id': k.id});
      if (r.isEmpty) throw 'Không tìm thấy đề nghị (hoặc ngoài phạm vi dữ liệu của bạn).';
      return {'header': r.first, 'lines': <dynamic>[]};
    case 'order':
      return api.get<Map<String, dynamic>>('/orders/${k.id}');
    default:
      // Chứng từ mua / bán hàng có dòng mặt hàng; chứng từ khác có dòng hạch toán.
      try {
        final t = await api.get<Map<String, dynamic>>('/trade-vouchers/${k.id}');
        if (((t['lines'] as List?) ?? []).isNotEmpty) return {...t, 'trade': true};
      } catch (_) {}
      return api.get<Map<String, dynamic>>('/vouchers/${k.id}');
  }
});

/// Trạng thái duyệt của chứng từ: quy trình, các cấp, lịch sử, được duyệt / rút lại / gửi duyệt không.
final docApprovalProvider = FutureProvider.family<Map<String, dynamic>, DocKey>((ref, k) async {
  ref.watch(sessionProvider.select((s) => s?.companyId));
  final q = switch (k.kind) { 'cash_request' => {'cashRequestId': k.id}, 'order' => {'orderId': k.id}, _ => {'voucherId': k.id} };
  return ref.read(apiProvider).get<Map<String, dynamic>>('/approvals/doc', q);
});

class DocPage extends ConsumerStatefulWidget {
  const DocPage({super.key, required this.kind, required this.id});
  final String kind;
  final int id;

  @override
  ConsumerState<DocPage> createState() => _DocPageState();
}

class _DocPageState extends ConsumerState<DocPage> {
  var _busy = false;
  DocKey get _k => (kind: widget.kind, id: widget.id);

  void _reload() {
    ref.invalidate(docDetailProvider(_k));
    ref.invalidate(docApprovalProvider(_k));
    refreshApprovals(ref);
    ref.invalidate(myRequestsProvider);
  }

  Future<void> _do(Future<void> Function() f, String done) async {
    setState(() => _busy = true);
    final ok = await runAction(context, f, done: done);
    if (mounted) setState(() => _busy = false);
    if (ok) _reload();
  }

  Future<void> _decide(int requestId, bool approve) async {
    final note = approve
        ? await askText(context, title: 'Duyệt', hint: 'Ghi chú (không bắt buộc)', ok: 'Duyệt')
        : await askText(context, title: 'Từ chối', hint: 'Lý do từ chối', required: true, ok: 'Từ chối');
    if (note == null) return;
    await _do(() async {
      final r = await ref.read(apiProvider).post<Map<String, dynamic>>('/approvals/$requestId/${approve ? 'approve' : 'reject'}', {'note': note.isEmpty ? null : note});
      if (r['post_error'] != null) throw 'Đã duyệt nhưng chưa ghi sổ được: ${r['post_error']}';
    }, approve ? 'Đã duyệt.' : 'Đã từ chối.');
  }

  Future<void> _submit() => _do(() async {
        final api = ref.read(apiProvider);
        if (widget.kind == 'cash_request') {
          await api.post('/cash-requests/${widget.id}/submit', {});
        } else {
          await api.post('/approvals/submit', {widget.kind == 'order' ? 'order_id' : 'voucher_id': widget.id});
        }
      }, 'Đã gửi duyệt.');

  @override
  Widget build(BuildContext context) {
    final detail = ref.watch(docDetailProvider(_k));
    final appr = ref.watch(docApprovalProvider(_k));
    final a = appr.value;
    final req = (a?['request'] as Map?)?.cast<String, dynamic>();
    final canAct = a?['can_act'] == true && req != null;
    final header = (detail.value?['header'] as Map?)?.cast<String, dynamic>();
    final me = ref.watch(sessionProvider);
    final canEditRequest = widget.kind == 'cash_request' && header != null &&
        (header['status'] == 'draft' || header['status'] == 'rejected') && (me?.can(Perm.voucherEdit) ?? false);
    return Scaffold(
      appBar: AppBar(
        // Mở thẳng bằng địa chỉ (Web ESS) / từ thông báo khi app vừa mở: không có màn trước để quay lại.
        leading: context.canPop() ? null : IconButton(tooltip: 'Về Tổng quan', icon: const Icon(Icons.home_outlined), onPressed: () => context.go('/home')),
        title: Text(a?['doc']?['no'] as String? ?? header?['voucher_no'] as String? ?? header?['request_no'] as String? ?? header?['order_no'] as String? ?? 'Chi tiết'),
        actions: [
          if (canEditRequest)
            IconButton(
              tooltip: 'Sửa đề nghị',
              icon: const Icon(Icons.edit_outlined),
              onPressed: () async {
                await openRequestForm(context, header);
                _reload();
              },
            ),
          PopupMenuButton<String>(
            onSelected: (v) async {
              if (v == 'recall') {
                await _do(() => ref.read(apiProvider).post('/approvals/${req!['id']}/recall'), 'Đã rút lại.');
              } else if (v == 'submit') {
                await _submit();
              }
            },
            itemBuilder: (_) => [
              if (a?['can_submit'] == true) const PopupMenuItem(value: 'submit', child: Text('Gửi duyệt')),
              if (a?['can_recall'] == true) const PopupMenuItem(value: 'recall', child: Text('Rút lại (huỷ gửi duyệt)')),
            ],
          ),
        ],
      ),
      body: RefreshIndicator(
        onRefresh: () async {
          _reload();
          await ref.read(docApprovalProvider(_k).future).catchError((_) => <String, dynamic>{});
        },
        child: ListView(padding: const EdgeInsets.only(bottom: 24), children: [
          if (_busy) const LinearProgressIndicator(),
          AsyncBody(
            value: detail,
            onRetry: () => ref.invalidate(docDetailProvider(_k)),
            data: (d) => _Detail(kind: widget.kind, d: d),
          ),
          if (a != null) _Approval(a: a),
          if (appr.hasError) Padding(padding: const EdgeInsets.all(16), child: Text('${appr.error}')),
          AttachmentsSection(kind: widget.kind, id: widget.id),
          if (a?['can_submit'] == true && !canAct)
            Padding(
              padding: const EdgeInsets.all(16),
              child: FilledButton.icon(
                key: const Key('doc-submit'),
                onPressed: _busy ? null : _submit,
                icon: const Icon(Icons.send),
                label: const Text('Gửi duyệt'),
                style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(46)),
              ),
            ),
        ]),
      ),
      bottomNavigationBar: canAct
          ? SafeArea(
              child: Padding(
                padding: const EdgeInsets.all(12),
                child: Row(children: [
                  Expanded(
                    child: OutlinedButton.icon(
                      key: const Key('doc-reject'),
                      onPressed: _busy ? null : () => _decide((req['id'] as num).toInt(), false),
                      icon: const Icon(Icons.close),
                      label: const Text('Từ chối'),
                      style: OutlinedButton.styleFrom(foregroundColor: Theme.of(context).colorScheme.error, minimumSize: const Size.fromHeight(48)),
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: FilledButton.icon(
                      key: const Key('doc-approve'),
                      onPressed: _busy ? null : () => _decide((req['id'] as num).toInt(), true),
                      icon: const Icon(Icons.check),
                      label: const Text('Duyệt'),
                      style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(48)),
                    ),
                  ),
                ]),
              ),
            )
          : null,
    );
  }
}

class _Detail extends StatelessWidget {
  const _Detail({required this.kind, required this.d});
  final String kind;
  final Map<String, dynamic> d;

  @override
  Widget build(BuildContext context) {
    final h = (d['header'] as Map?)?.cast<String, dynamic>() ?? {};
    final lines = ((d['lines'] as List?) ?? []).cast<Map<String, dynamic>>();
    final tt = Theme.of(context).textTheme;
    final trade = d['trade'] == true || kind == 'order';
    final List<Widget> info;
    if (kind == 'cash_request') {
      info = [
        InfoRow('Loại', h['kind'] == 'receipt' ? 'Đề nghị thu' : 'Đề nghị chi'),
        InfoRow('Số', '${h['request_no'] ?? ''}'),
        InfoRow('Ngày', date(h['request_date'])),
        InfoRow('Hạn thanh toán', date(h['due_date'])),
        InfoRow('Người đề nghị', h['requester'] as String?),
        InfoRow('Đối tượng', [h['partner_code'], h['partner_name']].whereType<Object>().join(' - ')),
        InfoRow('TK đối ứng', '${h['account'] ?? ''}'),
        InfoRow('Số tiền', moneyVnd(h['amount']), bold: true),
        InfoRow('Lý do', h['reason'] as String?),
        InfoRow('Người lập', h['created_by_name'] as String?),
        InfoRow('Phiếu thu / chi', h['voucher_no'] as String?),
        if (h['decision_note'] != null) InfoRow('Ghi chú duyệt', '${h['decision_note']}'),
      ];
    } else {
      final total = h['total_amount_vnd'] ?? h['total_amount'];
      info = [
        InfoRow('Số', '${h['voucher_no'] ?? h['order_no'] ?? ''}'),
        InfoRow('Ngày', date(h['voucher_date'] ?? h['order_date'])),
        InfoRow('Đối tượng', [h['partner_code'], h['partner_name']].whereType<Object>().where((x) => '$x'.isNotEmpty).join(' - ')),
        InfoRow('Diễn giải', h['description'] as String?),
        if (h['currency'] != null && h['currency'] != 'VND') InfoRow('Loại tiền', '${h['currency']} (tỷ giá ${money(h['exchange_rate'])})'),
        InfoRow('Tổng tiền', '${money(total)} ${h['currency'] != null && h['currency'] != 'VND' && h['total_amount_vnd'] == null ? h['currency'] : 'đ'}', bold: true),
        InfoRow('Trạng thái', statusName(h['status'] as String?)),
      ];
    }
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Card(child: Padding(padding: const EdgeInsets.all(12), child: Column(children: info))),
      if (lines.isNotEmpty) ...[
        SectionTitle(trade ? 'Hàng hoá (${lines.length} dòng)' : 'Hạch toán (${lines.length} dòng)'),
        Card(
          child: Column(children: [
            for (final l in lines)
              ListTile(
                dense: true,
                title: Text(trade
                    ? '${l['item_code'] ?? ''} ${l['item_name'] ?? l['description'] ?? ''}'
                    : '${l['description'] ?? h['description'] ?? ''}'),
                subtitle: Text(trade
                    ? '${qty(l['quantity'])} ${l['unit'] ?? l['uom'] ?? ''} × ${money(l['unit_price'])}'
                    : 'Nợ ${l['debit_account'] ?? ''} / Có ${l['credit_account'] ?? ''}${l['partner_name'] != null ? ' · ${l['partner_name']}' : ''}'),
                trailing: Text(money(trade ? l['amount'] : (l['amount_vnd'] ?? l['amount'])), style: tt.bodyMedium?.copyWith(fontWeight: FontWeight.w600)),
              ),
          ]),
        ),
      ],
    ]);
  }
}

class _Approval extends StatelessWidget {
  const _Approval({required this.a});
  final Map<String, dynamic> a;

  @override
  Widget build(BuildContext context) {
    final req = (a['request'] as Map?)?.cast<String, dynamic>();
    final rule = (a['rule'] as Map?)?.cast<String, dynamic>();
    final cs = Theme.of(context).colorScheme;
    if (req == null) {
      return Padding(
        padding: const EdgeInsets.fromLTRB(16, 12, 16, 0),
        child: Text(rule == null ? 'Chứng từ không thuộc quy trình duyệt nào.' : 'Chưa gửi duyệt — quy trình "${rule['name']}".',
            style: TextStyle(color: cs.onSurfaceVariant)),
      );
    }
    final steps = ((req['steps'] as List?) ?? []).cast<Map<String, dynamic>>();
    final actions = ((req['actions'] as List?) ?? []).cast<Map<String, dynamic>>();
    final cur = (req['current_level'] as num?)?.toInt() ?? 0;
    const actName = {'submit': 'Gửi duyệt', 'approve': 'Duyệt', 'reject': 'Từ chối', 'auto': 'Tự qua', 'recall': 'Rút lại'};
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      SectionTitle('Phê duyệt — ${req['rule_name'] ?? ''}', trailing: StatusChip(req['status'] as String?)),
      Card(
        child: Column(children: [
          for (final s in steps)
            ListTile(
              dense: true,
              leading: CircleAvatar(
                radius: 13,
                backgroundColor: (s['level'] as num).toInt() < cur || req['status'] == 'approved'
                    ? const Color(0xFFDCEFD8)
                    : ((s['level'] as num).toInt() == cur && req['status'] == 'pending' ? const Color(0xFFFFF0C2) : cs.surfaceContainerHighest),
                child: Text('${s['level']}', style: const TextStyle(fontSize: 12)),
              ),
              title: Text('${s['name'] ?? ''}'),
              subtitle: Text('${s['approver'] ?? ''}'),
            ),
        ]),
      ),
      if (actions.isNotEmpty) ...[
        const SectionTitle('Lịch sử'),
        for (final x in actions)
          ListTile(
            dense: true,
            leading: Icon(
              x['action'] == 'reject' ? Icons.cancel_outlined : (x['action'] == 'approve' || x['action'] == 'auto' ? Icons.check_circle_outline : Icons.history),
              color: x['action'] == 'reject' ? cs.error : cs.primary,
            ),
            title: Text('${actName[x['action']] ?? x['action']}${x['level'] != null && x['action'] != 'submit' ? ' cấp ${x['level']}' : ''} — ${x['by'] ?? ''}'
                '${x['on_behalf_of'] != null ? ' (thay ${x['on_behalf_of']})' : ''}'),
            subtitle: Text([dateTime(x['at']), if ((x['note'] ?? '') != '') '${x['note']}'].join(' · ')),
          ),
      ],
    ]);
  }
}
