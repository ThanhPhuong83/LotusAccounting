import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import '../sales/order_journey_page.dart';
import '../sales/sales_data.dart' show orderStatus;
import '../requests/request_form_page.dart';
import '../requests/requests_page.dart';
import 'approvals_page.dart';
import 'attachments.dart';

typedef DocKey = ({String kind, int id});

/// Số của chứng từ / đề nghị / đơn. Đơn mua có cả số đề nghị mua gốc (request_no) — lấy số đơn.
String? _docNo(String kind, Map<String, dynamic>? h) =>
    h == null ? null : (kind == 'order' ? h['order_no'] : h['request_no'] ?? h['voucher_no'] ?? h['order_no']) as String?;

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
    if (widget.kind == 'order') ref.invalidate(orderJourneyProvider(widget.id));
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
        title: Text(a?['doc']?['no'] as String? ?? _docNo(widget.kind, header) ?? 'Chi tiết'),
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
            data: (d) => _Detail(kind: widget.kind, id: widget.id, d: d),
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
  const _Detail({required this.kind, required this.id, required this.d});
  final String kind;
  final int id;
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
        InfoRow('Ngày', date(h['request_date'])),
        InfoRow('Hạn thanh toán', date(h['due_date'])),
        InfoRow('Người đề nghị', h['requester'] as String?),
        InfoRow('TK đối ứng', '${h['account'] ?? ''}'),
        InfoRow('Lý do', h['reason'] as String?),
        InfoRow('Người lập', h['created_by_name'] as String?),
        InfoRow('Phiếu thu / chi', h['voucher_no'] as String?),
        if (h['decision_note'] != null) InfoRow('Ghi chú duyệt', '${h['decision_note']}'),
      ];
    } else {
      info = [
        InfoRow('Ngày', date(h['voucher_date'] ?? h['order_date'])),
        if (kind == 'order') ...[
          InfoRow(h['kind'] == 'PR' ? 'Ngày cần hàng' : 'Ngày giao hàng', date(h['delivery_date'])),
          InfoRow('Hiệu lực đến', date(h['valid_until'])),
          InfoRow('Lập từ', h['source_order_no'] as String?),
          InfoRow('Đã lên đơn', h['converted_order_no'] as String?),
        ],
        InfoRow('Diễn giải', h['description'] as String?),
        if (h['currency'] != null && h['currency'] != 'VND') InfoRow('Loại tiền', '${h['currency']} (tỷ giá ${money(h['exchange_rate'])})'),
        // Ngoại tệ chưa quy đổi: số ở thẻ tóm tắt là nguyên tệ.
        if (h['currency'] != null && h['currency'] != 'VND' && h['total_amount_vnd'] == null) InfoRow('Tổng tiền nguyên tệ', '${money(h['total_amount'])} ${h['currency']}', bold: true),
      ];
    }
    final cr = kind == 'cash_request';
    final type = cr ? (h['kind'] == 'receipt' ? 'receipt' : 'payment') : '${(kind == 'order' ? h['kind'] : h['voucher_type']) ?? ''}';
    final (icon, color) = docVisual(kind, type);
    final amount = cr ? h['amount'] : (h['total_amount_vnd'] ?? h['total_amount']);
    final foreign = !cr && h['currency'] != null && h['currency'] != 'VND' && h['total_amount_vnd'] == null;
    final partner = [h['partner_code'], h['partner_name']].whereType<Object>().where((x) => '$x'.isNotEmpty).join(' - ');
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const SizedBox(height: 8),
      Panel(
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            IconDot(icon, color: color),
            const SizedBox(width: 12),
            Expanded(
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text(cr ? (type == 'receipt' ? 'Đề nghị thu' : 'Đề nghị chi') : docTypeName(kind, type.isEmpty ? null : type),
                    style: tt.labelMedium?.copyWith(color: Theme.of(context).colorScheme.onSurfaceVariant)),
                Text(_docNo(kind, h) ?? '', style: tt.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
              ]),
            ),
            kind == 'order'
                ? StatusChip(orderStatus(h['status'] as String?).$2, label: orderStatus(h['status'] as String?).$1)
                : StatusChip(h['status'] as String?),
          ]),
          const SizedBox(height: 14),
          FittedBox(
            fit: BoxFit.scaleDown,
            alignment: Alignment.centerLeft,
            child: Text(foreign ? '${money(amount)} ${h['currency']}' : moneyVnd(amount),
                style: TextStyle(fontSize: 28, fontWeight: FontWeight.w800, color: cr ? (type == 'receipt' ? Brand.inflow : Brand.outflow) : null)),
          ),
          if (partner.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 4), child: Text(partner, style: tt.bodyMedium)),
        ]),
      ),
      Panel(child: Column(children: info)),
      // Đơn bán / đơn mua: đơn đang ở bước nào (chạm mở hành trình đầy đủ).
      if (kind == 'order' && (h['kind'] == 'SO' || h['kind'] == 'PO')) OrderJourneyTile(id: id),
      if (lines.isNotEmpty) ...[
        GroupTitle(trade ? 'Hàng hoá (${lines.length} dòng)' : 'Hạch toán (${lines.length} dòng)'),
        Panel(
          padding: const EdgeInsets.symmetric(vertical: 6),
          child: Column(children: [
            for (final l in lines)
              ListTile(
                dense: true,
                title: Text(trade
                    ? '${l['item_code'] ?? ''} ${l['item_name'] ?? l['description'] ?? ''}'
                    : '${l['description'] ?? h['description'] ?? ''}'),
                subtitle: Text(trade
                    ? '${qty(l['quantity'])} ${l['unit'] ?? l['uom'] ?? ''} × ${money(l['unit_price'])}'
                        // Đơn bán: tiến độ giao hàng / lập hoá đơn từng dòng (chứng từ đã ghi sổ).
                        '${kind == 'order' && h['kind'] == 'SO' && h['status'] != 'draft' ? '\nĐã giao ${qty(l['delivered_qty'])} · đã lập HĐ ${qty(l['invoiced_qty'])}' : ''}'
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
      GroupTitle('Phê duyệt'),
      Panel(
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            Expanded(child: Text('${req['rule_name'] ?? ''}', style: Theme.of(context).textTheme.bodySmall)),
            StatusChip(req['status'] as String?),
          ]),
          const SizedBox(height: 10),
          for (var i = 0; i < steps.length; i++)
            _StepRow(
              step: steps[i],
              done: (steps[i]['level'] as num).toInt() < cur || req['status'] == 'approved',
              current: (steps[i]['level'] as num).toInt() == cur && req['status'] == 'pending',
              rejected: (steps[i]['level'] as num).toInt() == cur && req['status'] == 'rejected',
              last: i == steps.length - 1,
            ),
        ]),
      ),
      if (actions.isNotEmpty) ...[
        const GroupTitle('Lịch sử'),
        Panel(
          padding: const EdgeInsets.symmetric(vertical: 6),
          child: Column(children: [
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
          ]),
        ),
      ],
    ]);
  }
}

/// Một cấp duyệt: chấm tròn (xong / đang chờ / từ chối / chưa tới) nối bằng vạch dọc.
class _StepRow extends StatelessWidget {
  const _StepRow({required this.step, required this.done, required this.current, required this.rejected, required this.last});
  final Map<String, dynamic> step;
  final bool done, current, rejected, last;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final color = rejected ? Brand.red : (done ? Brand.inflow : (current ? Brand.warn : cs.outline));
    return IntrinsicHeight(
      child: Row(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Column(children: [
          Container(
            width: 28,
            height: 28,
            decoration: BoxDecoration(color: color.withValues(alpha: done || current || rejected ? .15 : .08), shape: BoxShape.circle, border: Border.all(color: color, width: 1.5)),
            child: Center(
              child: done
                  ? Icon(Icons.check, size: 16, color: color)
                  : rejected
                      ? Icon(Icons.close, size: 16, color: color)
                      : Text('${step['level']}', style: TextStyle(fontSize: 12, fontWeight: FontWeight.w700, color: color)),
            ),
          ),
          if (!last) Expanded(child: Container(width: 2, color: done ? Brand.inflow.withValues(alpha: .5) : cs.outlineVariant)),
        ]),
        const SizedBox(width: 12),
        Expanded(
          child: Padding(
            padding: EdgeInsets.only(top: 3, bottom: last ? 0 : 14),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text('${step['name'] ?? ''}', style: const TextStyle(fontWeight: FontWeight.w600)),
              Text('${step['approver'] ?? ''}${current ? ' · đang chờ' : ''}', style: Theme.of(context).textTheme.bodySmall),
            ]),
          ),
        ),
      ]),
    );
  }
}
