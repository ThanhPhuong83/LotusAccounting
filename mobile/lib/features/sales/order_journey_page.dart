import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import '../home/home_page.dart' show watchCompany;
import 'sales_data.dart' show orderStatus;

/// Hành trình một đơn bán (SO) / đơn mua (PO): các bước, số lượng từng dòng, công nợ, dòng thời gian — cùng API màn Hành trình trên web.
final orderJourneyProvider = FutureProvider.autoDispose.family<Map<String, dynamic>, int>((ref, id) async {
  watchCompany(ref);
  return (await ref.read(apiProvider).get<Map<String, dynamic>>('/orders/$id/journey')).cast<String, dynamic>();
});

num _n(Object? v) => v is num ? v : num.tryParse('${v ?? ''}') ?? 0;

/// Trạng thái một bước → chữ, màu, biểu tượng.
(String, Color, IconData) journeyState(String? s) => switch (s) {
  'done' => ('Xong', Brand.inflow, Icons.check_circle),
  'doing' => ('Đang làm', Brand.blue, Icons.timelapse),
  'problem' => ('Có vướng', Brand.red, Icons.error),
  'skip' => ('Không áp dụng', Colors.grey, Icons.remove_circle_outline),
  _ => ('Chưa làm', Colors.grey, Icons.radio_button_unchecked),
};

/// Trạng thái mốc trên dòng thời gian → chữ (như web).
String journeyEventStatus(String? s) => switch (s) {
  'draft' => 'Nháp',
  'posted' => 'Đã ghi sổ',
  'open' => 'Đang thực hiện',
  'done' => 'Hoàn thành',
  'cancelled' => 'Huỷ',
  'pending' => 'Chờ duyệt',
  'approved' => 'Đã duyệt',
  'rejected' => 'Từ chối',
  'recalled' => 'Rút lại',
  'picked' => 'Đã soạn xong',
  'shipped' => 'Đã giao',
  'assigned' => 'Chờ giao',
  'confirmed' => 'Khách đã nhận',
  'issued' || 'accepted' => 'Đã phát hành',
  'sent' => 'Đã gửi',
  'error' => 'Lỗi',
  'waiting' => 'Chờ kiểm',
  'rejected-open' => 'Không đạt, chưa xử lý',
  _ => s ?? '',
};

/// Đường dẫn trong app để mở một mốc: chứng từ, lần nhận hoá đơn (chứng từ NH), đơn / báo giá / đề nghị, lần gửi duyệt (mở đơn);
/// lệnh sản xuất, phiếu soạn, phiếu kiểm, giao hàng hiện trường… chỉ xem trên web → null.
String? journeyEventRoute(Map<String, dynamic> e, int orderId) {
  final id = e['id'];
  return switch (e['open']) {
    'voucher' || 'invoice-receipt' || 'einvoice' when id != null => '/doc/voucher/$id',
    'order' when id != null => '/doc/order/$id',
    'approval' => '/doc/order/$orderId',
    _ => null,
  };
}

/// Số lượng một dòng hàng để hiện trên điện thoại: (nhãn, số) — chỉ các ô có ý nghĩa với loại đơn và có số.
List<(String, String)> journeyLineFacts(String kind, Map<String, dynamic> l) {
  final out = <(String, String)>[];
  void add(String label, Object? v, {bool always = false}) {
    if (v == null) return;
    if (always || _n(v) != 0) out.add((label, qty(v)));
  }

  if (kind == 'PO') {
    add('Đã nhận', l['delivered_qty'], always: true);
    add('Nhập nháp', l['draft_delivered_qty']);
    add('Đã nhận HĐ', l['invoiced_qty'], always: true);
    add('Chờ hoá đơn', l['await_invoice_qty']);
    add('HĐ nháp', l['draft_invoiced_qty']);
    add('Còn phải nhận', l['remaining_qty'], always: true);
  } else {
    add('Đưa vào SX', l['production_qty']);
    add('Đã SX', l['produced_qty']);
    add('Cần soạn', l['pick_qty']);
    add('Đã soạn', l['picked_qty']);
    add('Soạn thiếu', l['short_qty']);
    add('Đã giao', l['delivered_qty'], always: true);
    add('Giao nháp', l['draft_delivered_qty']);
    add('Khách đã nhận', l['received_qty']);
    add('Đã lập HĐ', l['invoiced_qty'], always: true);
    add('HĐ nháp', l['draft_invoiced_qty']);
    add('Còn phải giao', l['remaining_qty'], always: true);
  }
  return out;
}

/// Thẻ tóm tắt trên màn chi tiết đơn: đơn đang ở bước nào; chạm để mở hành trình đầy đủ.
class OrderJourneyTile extends ConsumerWidget {
  const OrderJourneyTile({super.key, required this.id});
  final int id;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(orderJourneyProvider(id));
    final j = v.value;
    final cur = (j?['current'] as Map?)?.cast<String, dynamic>();
    final stages = ((j?['stages'] as List?) ?? const []).cast<Map>();
    final done = stages.where((s) => s['state'] == 'done').length;
    final active = stages.where((s) => s['state'] != 'skip').length;
    final (stateText, color, _) = cur == null ? ('Xong', Brand.inflow, Icons.check_circle) : journeyState(cur['state'] as String?);
    final tt = Theme.of(context).textTheme;
    return Panel(
      key: const Key('doc-journey'),
      onTap: () => context.push('/journey/$id'),
      child: Row(children: [
        IconDot(Icons.route_outlined, color: j == null ? Brand.green : color),
        const SizedBox(width: 12),
        Expanded(
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text('Hành trình đơn hàng', style: tt.labelMedium?.copyWith(color: Theme.of(context).colorScheme.onSurfaceVariant)),
            Text(
              v.isLoading && j == null
                  ? 'Đang tải…'
                  : v.hasError
                      ? 'Chạm để xem đơn đã tới bước nào'
                      : cur == null
                          ? 'Đã xong mọi bước'
                          : 'Đang ở bước ${cur['label']} · $stateText',
              style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700, color: j == null ? null : color),
            ),
            if (j != null && active > 0) Text('$done/$active bước xong', style: tt.bodySmall),
            if ((cur?['issue'] ?? '') != '') Text('${cur!['issue']}', style: tt.bodySmall?.copyWith(color: Brand.red), maxLines: 2, overflow: TextOverflow.ellipsis),
          ]),
        ),
        const Icon(Icons.chevron_right),
      ]),
    );
  }
}

/// Màn hành trình đầy đủ của một đơn bán / đơn mua.
class OrderJourneyPage extends ConsumerWidget {
  const OrderJourneyPage({super.key, required this.id});
  final int id;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(orderJourneyProvider(id));
    final no = (v.value?['header'] as Map?)?['order_no'];
    return Scaffold(
      appBar: AppBar(
        leading: context.canPop() ? null : IconButton(tooltip: 'Về Tổng quan', icon: const Icon(Icons.home_outlined), onPressed: () => context.go('/home')),
        title: Text(no == null ? 'Hành trình đơn hàng' : 'Hành trình $no'),
      ),
      body: RefreshIndicator(
        onRefresh: () async {
          ref.invalidate(orderJourneyProvider(id));
          await ref.read(orderJourneyProvider(id).future).catchError((_) => <String, dynamic>{});
        },
        child: ListView(padding: const EdgeInsets.only(top: 8, bottom: 24), children: [
          AsyncBody(value: v, onRetry: () => ref.invalidate(orderJourneyProvider(id)), data: (j) => _Journey(id: id, j: j)),
        ]),
      ),
    );
  }
}

class _Journey extends StatelessWidget {
  const _Journey({required this.id, required this.j});
  final int id;
  final Map<String, dynamic> j;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final cs = Theme.of(context).colorScheme;
    final po = j['kind'] == 'PO';
    final h = (j['header'] as Map?)?.cast<String, dynamic>() ?? {};
    final cur = (j['current'] as Map?)?.cast<String, dynamic>();
    final stages = ((j['stages'] as List?) ?? const []).map((x) => (x as Map).cast<String, dynamic>()).toList();
    final lines = ((j['lines'] as List?) ?? const []).map((x) => (x as Map).cast<String, dynamic>()).toList();
    final pay = (j['payment'] as Map?)?.cast<String, dynamic>() ?? {};
    final events = ((j['events'] as List?) ?? const []).map((x) => (x as Map).cast<String, dynamic>()).toList();
    final (statusText, statusChip) = orderStatus(h['status'] as String?);
    final (curText, curColor, _) = cur == null ? ('', Brand.inflow, Icons.check) : journeyState(cur['state'] as String?);
    final partner = [h['partner_code'], h['partner_name']].whereType<Object>().where((x) => '$x'.isNotEmpty).join(' - ');
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Panel(
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            IconDot(po ? Icons.local_shipping_outlined : Icons.shopping_bag_outlined, color: po ? Brand.orange : Brand.blue),
            const SizedBox(width: 12),
            Expanded(
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text(po ? 'Đơn mua hàng' : 'Đơn đặt hàng', style: tt.labelMedium?.copyWith(color: cs.onSurfaceVariant)),
                Text('${h['order_no'] ?? ''}', style: tt.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
              ]),
            ),
            StatusChip(statusChip, label: statusText),
          ]),
          if (partner.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 8), child: Text(partner)),
          const SizedBox(height: 6),
          InfoRow('Ngày đặt', date(h['order_date'])),
          InfoRow(po ? 'Ngày hàng về' : 'Hẹn giao', date(h['delivery_date'])),
          InfoRow('Tổng tiền', '${money(h['total_amount'])} ${h['currency'] ?? 'VND'}'),
          if (po) InfoRow('Đề nghị mua', h['request_no'] as String?),
          InfoRow(po ? 'Báo giá NCC' : 'Báo giá', h['quote_no'] as String?),
          const SizedBox(height: 4),
          OutlinedButton.icon(
            key: const Key('journey-open-order'),
            onPressed: () => context.push('/doc/order/$id'),
            icon: const Icon(Icons.open_in_new, size: 18),
            label: const Text('Mở đơn'),
          ),
        ]),
      ),
      Panel(
        key: const Key('journey-current'),
        color: cur == null ? const Color(0xFFDCEFD8) : curColor.withValues(alpha: .10),
        child: Text(
          cur == null
              ? (po ? 'Đơn đã xong mọi bước: nhận đủ hàng, nhận hoá đơn, trả tiền.' : 'Đơn đã xong mọi bước: giao đủ, lập hoá đơn, thu tiền.')
              : 'Đơn đang ở bước ${cur['label']} ($curText)${(cur['issue'] ?? '') != '' ? ': ${cur['issue']}' : ''}',
          style: TextStyle(fontWeight: FontWeight.w600, color: cur == null ? const Color(0xFF1E5B1A) : curColor),
        ),
      ),
      const GroupTitle('Các bước'),
      Panel(
        padding: const EdgeInsets.fromLTRB(16, 14, 16, 4),
        child: Column(children: [
          for (var i = 0; i < stages.length; i++) _StageRow(s: stages[i], last: i == stages.length - 1, current: stages[i]['key'] == cur?['key']),
        ]),
      ),
      GroupTitle('Số lượng từng dòng (${lines.length})'),
      for (final l in lines)
        Panel(
          padding: const EdgeInsets.all(14),
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text('${l['item_code'] ?? ''} ${l['item_name'] ?? ''}', style: const TextStyle(fontWeight: FontWeight.w600)),
            Text('Đặt ${qty(l['quantity'])} ${l['unit'] ?? ''}${l['warehouse_code'] != null ? ' · kho ${l['warehouse_code']}' : ''}', style: tt.bodySmall),
            const SizedBox(height: 8),
            Wrap(spacing: 8, runSpacing: 6, children: [
              for (final (label, value) in journeyLineFacts(po ? 'PO' : 'SO', l))
                Container(
                  padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
                  decoration: BoxDecoration(color: cs.surfaceContainerHighest, borderRadius: BorderRadius.circular(10)),
                  child: Text.rich(TextSpan(children: [
                    TextSpan(text: '$label ', style: tt.bodySmall?.copyWith(color: cs.onSurfaceVariant)),
                    TextSpan(text: value, style: tt.bodySmall?.copyWith(fontWeight: FontWeight.w700)),
                  ])),
                ),
            ]),
          ]),
        ),
      GroupTitle(po ? 'Trả tiền nhà cung cấp' : 'Thu tiền'),
      Panel(
        key: const Key('journey-payment'),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          InfoRow(po ? 'Hoá đơn mua đã ghi sổ' : 'Hoá đơn đã ghi sổ', moneyVnd(pay['invoiced'])),
          InfoRow(po ? 'Đã trả' : 'Đã thu', moneyVnd(pay['paid'])),
          InfoRow(po ? 'Còn phải trả' : 'Còn phải thu', moneyVnd(pay['remaining']), bold: true),
          if (_n(pay['overdue']) > 0) InfoRow('Quá hạn', '${moneyVnd(pay['overdue'])} (${pay['max_days_overdue']} ngày)'),
          const SizedBox(height: 4),
          Text(
            po
                ? 'Tính theo công nợ phải trả của các hoá đơn mua của đơn (gồm thuế của lần nhận hoá đơn): đối trừ đích danh trước, phần còn lại tự trừ theo hạn sớm nhất.'
                : 'Tính theo công nợ phải thu của các hoá đơn của đơn: đối trừ đích danh trước, phần còn lại tự trừ theo hạn sớm nhất.',
            style: tt.bodySmall?.copyWith(color: cs.onSurfaceVariant),
          ),
        ]),
      ),
      GroupTitle('Dòng thời gian (${events.length})'),
      Panel(
        key: const Key('journey-timeline'),
        padding: const EdgeInsets.symmetric(vertical: 6),
        child: Column(children: [
          for (final e in events) _EventTile(e: e, route: journeyEventRoute(e, id)),
        ]),
      ),
    ]);
  }
}

/// Một bước: biểu tượng trạng thái nối vạch dọc, tên bước, thanh phần trăm, diễn giải, lý do vướng.
class _StageRow extends StatelessWidget {
  const _StageRow({required this.s, required this.last, required this.current});
  final Map<String, dynamic> s;
  final bool last, current;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final cs = Theme.of(context).colorScheme;
    final (stateText, color, icon) = journeyState(s['state'] as String?);
    final pct = s['percent'] == null ? null : _n(s['percent']).toDouble();
    return IntrinsicHeight(
      key: Key('journey-stage-${s['key']}'),
      child: Row(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Column(children: [
          Icon(icon, color: color, size: 26),
          if (!last) Expanded(child: Container(width: 2, color: s['state'] == 'done' ? Brand.inflow.withValues(alpha: .5) : cs.outlineVariant)),
        ]),
        const SizedBox(width: 12),
        Expanded(
          child: Padding(
            padding: EdgeInsets.only(top: 2, bottom: last ? 10 : 16),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Row(children: [
                Expanded(
                  child: Text('${s['label'] ?? ''}',
                      style: tt.titleSmall?.copyWith(fontWeight: current ? FontWeight.w800 : FontWeight.w600, color: s['state'] == 'skip' ? cs.onSurfaceVariant : null)),
                ),
                Text(stateText, style: tt.labelSmall?.copyWith(color: color, fontWeight: FontWeight.w700)),
              ]),
              if (pct != null && s['state'] != 'skip') ...[
                const SizedBox(height: 6),
                ClipRRect(
                  borderRadius: BorderRadius.circular(4),
                  child: LinearProgressIndicator(value: (pct / 100).clamp(0, 1), minHeight: 6, color: color, backgroundColor: cs.surfaceContainerHighest),
                ),
              ],
              if ((s['text'] ?? '') != '') Padding(padding: const EdgeInsets.only(top: 4), child: Text('${s['text']}', style: tt.bodySmall)),
              if ((s['issue'] ?? '') != '')
                Padding(padding: const EdgeInsets.only(top: 2), child: Text('${s['issue']}', style: tt.bodySmall?.copyWith(color: Brand.red, fontWeight: FontWeight.w600))),
            ]),
          ),
        ),
      ]),
    );
  }
}

class _EventTile extends StatelessWidget {
  const _EventTile({required this.e, required this.route});
  final Map<String, dynamic> e;
  final String? route;

  @override
  Widget build(BuildContext context) {
    final st = e['status'] as String?;
    final bad = st == 'error' || st == 'rejected' || st == 'cancelled' || st == 'rejected-open';
    final good = const {'posted', 'done', 'approved', 'shipped', 'confirmed', 'issued', 'accepted'}.contains(st);
    final sub = [date(e['at']), if (st != null) journeyEventStatus(st), if ((e['text'] ?? '') != '') '${e['text']}'].join(' · ');
    return ListTile(
      dense: true,
      leading: Icon(bad ? Icons.error_outline : good ? Icons.check_circle_outline : Icons.circle_outlined,
          size: 20, color: bad ? Brand.red : good ? Brand.inflow : Theme.of(context).colorScheme.outline),
      title: Text('${e['title'] ?? ''}', style: TextStyle(fontWeight: FontWeight.w600, color: route != null ? Brand.blue : null)),
      subtitle: Text(sub),
      trailing: route != null ? const Icon(Icons.chevron_right) : null,
      onTap: route == null ? null : () => context.push(route!),
    );
  }
}
