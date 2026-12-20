import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import '../home/home_page.dart' show watchCompany;

List<Map<String, dynamic>> _rows(Object? v) => ((v as List?) ?? const []).map((x) => (x as Map).cast<String, dynamic>()).toList();
num _n(Object? v) => v is num ? v : num.tryParse('${v ?? ''}') ?? 0;

/// Đơn hàng theo loại (SO đơn bán, QT báo giá, PR đề nghị mua, PO đơn mua): khoá "LOẠI|yyyy-MM-dd|yyyy-MM-dd|partnerId?".
final ordersProvider = FutureProvider.autoDispose.family<List<Map<String, dynamic>>, String>((ref, key) async {
  watchCompany(ref);
  final p = key.split('|');
  return _rows(
    await ref.read(apiProvider).get<List<dynamic>>('/orders', {'kind': p[0], 'from': p[1], 'to': p[2], if (p.length > 3 && p[3].isNotEmpty) 'partnerId': p[3]}),
  );
});

/// Khoá kỳ "từ ngày|đến ngày" lùi [days] ngày tới hôm nay.
String recentRange(int days) {
  final now = DateTime.now();
  return '${isoDate(now.subtract(Duration(days: days)))}|${isoDate(now)}';
}

/// Hồ sơ đối tượng: liên hệ + (có quyền xem báo cáo) công nợ, quá hạn, doanh thu 12 tháng.
final partnerProfileProvider = FutureProvider.autoDispose.family<Map<String, dynamic>, int>((ref, id) async {
  watchCompany(ref);
  return (await ref.read(apiProvider).get<Map<String, dynamic>>('/mobile/partners/$id')).cast<String, dynamic>();
});

/// Hoá đơn bán (kèm trạng thái hoá đơn điện tử): khoá "yyyy-MM-dd|yyyy-MM-dd|partnerId?".
final einvoicesProvider = FutureProvider.autoDispose.family<List<Map<String, dynamic>>, String>((ref, key) async {
  watchCompany(ref);
  final p = key.split('|');
  final rows = _rows(
    await ref.read(apiProvider).get<List<dynamic>>('/einvoices', {'from': p[0], 'to': p[1], if (p.length > 2 && p[2].isNotEmpty) 'partnerId': p[2]}),
  );
  // Mới nhất lên đầu.
  rows.sort((a, b) => '${b['voucher_date']}${b['voucher_no']}'.compareTo('${a['voucher_date']}${a['voucher_no']}'));
  return rows;
});

/// Trạng thái đơn hàng → chữ, màu.
(String, String) orderStatus(String? s) => switch (s) {
  'draft' => ('Nháp', 'draft'),
  'open' => ('Đang thực hiện', 'pending'),
  'done' => ('Hoàn thành', 'approved'),
  'cancelled' => ('Đã huỷ', 'cancelled'),
  _ => (s ?? '', ''),
};

/// Trạng thái hoá đơn điện tử → chữ, kiểu nhãn (như màn Hoá đơn điện tử trên web).
(String, String) einvoiceStatus(String? s) => switch (s) {
  'none' => ('Chưa lập HĐĐT', 'draft'),
  'draft' => ('Đã lập XML', 'draft'),
  'sent' => ('Đã gửi', 'pending'),
  'issued' => ('Đã phát hành', 'approved'),
  'accepted' => ('Đã có mã CQT', 'approved'),
  'error' => ('Lỗi', 'rejected'),
  'cancelled' => ('Đã huỷ', 'cancelled'),
  'replaced' => ('Đã bị thay thế', 'cancelled'),
  'external' => ('Xuất ngoài phần mềm', 'approved'),
  _ => (s ?? '', ''),
};

/// Hoá đơn do phần mềm phát hành, còn hiệu lực — gửi lại email cho khách được.
bool einvoiceLive(String? s) => s == 'sent' || s == 'issued' || s == 'accepted';

/// Mở số điện thoại / bản đồ / email bằng ứng dụng của máy.
Future<void> launchExternal(BuildContext context, Uri uri) async {
  try {
    if (await launchUrl(uri, mode: LaunchMode.externalApplication)) return;
  } catch (_) {}
  if (context.mounted) toast(context, 'Máy không mở được ${uri.scheme == 'tel' ? 'cuộc gọi' : 'liên kết'} này.', error: true);
}

Uri telUri(String phone) => Uri(scheme: 'tel', path: phone.replaceAll(RegExp(r'[^0-9+]'), ''));
Uri mapsUri(String address) => Uri.https('www.google.com', '/maps/search/', {'api': '1', 'query': address});

/// Thẻ một đơn hàng / báo giá trong danh sách: số, khách, ngày, tổng tiền, trạng thái, tiến độ giao / lập hoá đơn.
class OrderTile extends StatelessWidget {
  const OrderTile({super.key, required this.o, required this.onTap});
  final Map<String, dynamic> o;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final kind = '${o['kind'] ?? ''}';
    final (icon, color) = docVisual('order', kind);
    final (label, chip) = orderStatus(o['status'] as String?);
    final ordered = _n(o['ordered_qty']);
    final sub = <String>[
      date(o['order_date']),
      if ((kind == 'SO' || kind == 'PO') && o['delivery_date'] != null) 'giao ${date(o['delivery_date'])}',
      if (kind == 'PR' && o['delivery_date'] != null) 'cần ${date(o['delivery_date'])}',
      if (kind == 'PO' && o['request_no'] != null) 'theo ${o['request_no']}',
      if (kind == 'PR' && o['purchase_orders'] != null) 'đơn mua ${o['purchase_orders']}',
      if (kind == 'QT' && o['valid_until'] != null) 'hiệu lực tới ${date(o['valid_until'])}',
      if (kind == 'QT' && o['converted_order_no'] != null) 'đã lên đơn ${o['converted_order_no']}',
      if (kind == 'SO' && o['source_order_no'] != null) 'từ ${o['source_order_no']}',
    ];
    return Panel(
      padding: const EdgeInsets.all(14),
      onTap: onTap,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              IconDot(icon, color: color, size: 38),
              const SizedBox(width: 12),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      '${o['partner_name'] ?? ''}',
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                      style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700),
                    ),
                    Text('${o['order_no'] ?? ''} · ${sub.join(' · ')}', style: tt.bodySmall),
                  ],
                ),
              ),
              const SizedBox(width: 8),
              Column(
                crossAxisAlignment: CrossAxisAlignment.end,
                children: [
                  Text(money(o['total_amount']), style: const TextStyle(fontWeight: FontWeight.w800)),
                  if (o['currency'] != null && o['currency'] != 'VND') Text('${o['currency']}', style: tt.bodySmall),
                  const SizedBox(height: 4),
                  StatusChip(chip, label: label),
                ],
              ),
            ],
          ),
          // Tiến độ như cột của danh sách trên web: đơn bán đã giao / đã xuất HĐ; đơn mua đã nhận HĐ; đề nghị mua đã đặt mua.
          if (ordered > 0 && o['status'] != 'draft') ...[
            if (kind == 'SO') ...[
              const SizedBox(height: 10),
              _Progress(label: 'Đã giao', done: _n(o['delivered_qty']), total: ordered, color: Brand.blue),
              const SizedBox(height: 6),
              _Progress(label: 'Đã lập hoá đơn', done: _n(o['invoiced_qty']), total: ordered, color: Brand.green),
            ],
            if (kind == 'PO') ...[
              const SizedBox(height: 10),
              _Progress(label: 'Đã nhận hoá đơn', done: _n(o['invoiced_qty']), total: ordered, color: Brand.green),
            ],
            if (kind == 'PR') ...[const SizedBox(height: 10), _Progress(label: 'Đã đặt mua', done: _n(o['purchased_qty']), total: ordered, color: Brand.blue)],
          ],
          if ('${o['description'] ?? ''}'.isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(top: 8),
              child: Text('${o['description']}', maxLines: 2, overflow: TextOverflow.ellipsis, style: tt.bodySmall),
            ),
        ],
      ),
    );
  }
}

class _Progress extends StatelessWidget {
  const _Progress({required this.label, required this.done, required this.total, required this.color});
  final String label;
  final num done;
  final num total;
  final Color color;

  @override
  Widget build(BuildContext context) {
    final f = total == 0 ? 0.0 : (done / total).clamp(0, 1).toDouble();
    return Row(
      children: [
        SizedBox(width: 104, child: Text(label, style: Theme.of(context).textTheme.bodySmall)),
        Expanded(
          child: ClipRRect(
            borderRadius: BorderRadius.circular(4),
            child: LinearProgressIndicator(value: f, minHeight: 6, color: color, backgroundColor: color.withValues(alpha: .12)),
          ),
        ),
        const SizedBox(width: 8),
        SizedBox(
          width: 40,
          child: Text('${(f * 100).round()}%', textAlign: TextAlign.right, style: Theme.of(context).textTheme.bodySmall),
        ),
      ],
    );
  }
}
