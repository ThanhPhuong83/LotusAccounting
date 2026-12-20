import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import '../lookup/lookup_page.dart';

/// Mở form lập báo giá (QT) / đơn bán (SO) / đề nghị mua hàng (PR) toàn màn hình. [partner]: khách chọn sẵn (từ hồ sơ khách hàng).
/// Trả mã đơn đã lưu, null nếu đóng không lưu.
Future<int?> openOrderForm(BuildContext context, {required String kind, Map<String, dynamic>? partner}) => Navigator.of(context, rootNavigator: true).push<int>(
  MaterialPageRoute(
    fullscreenDialog: true,
    builder: (_) => OrderFormPage(kind: kind, partner: partner),
  ),
);

num _n(Object? v) => v is num ? v : num.tryParse('${v ?? ''}') ?? 0;

/// Làm tròn tiền như máy chủ (VND không số lẻ).
num _m(num v) => v.roundToDouble();

/// Một dòng hàng đang nhập.
class OrderLine {
  OrderLine({required this.item, required this.quantity, required this.price, this.discountRate = 0, this.vatRate, this.priceNote, this.manualPrice = false});
  final Map<String, dynamic> item;
  num quantity;
  num price;
  num discountRate;
  num? vatRate;

  /// Nguồn giá: "Bảng giá X" / "Giá danh mục" / "Giá mua gần nhất".
  String? priceNote;

  /// Người dùng tự sửa giá — đổi khách / số lượng không hỏi giá lại.
  bool manualPrice;

  int get itemId => (item['id'] as num).toInt();
  num get goods => _m(quantity * price);
  num get discount => discountRate > 0 ? _m(goods * discountRate / 100) : 0;
  num get vat => (vatRate ?? 0) > 0 ? _m((goods - discount) * vatRate! / 100) : 0;
  num get total => goods - discount + vat;

  Map<String, dynamic> toJson() => {
    'item_id': itemId,
    'quantity': quantity,
    'unit_price': price,
    'discount_rate': discountRate > 0 ? discountRate : null,
    'vat_rate': vatRate,
  };
}

/// Lập báo giá / đơn bán / đề nghị mua hàng trên điện thoại: chọn khách (nhân viên đề nghị), mặt hàng, số lượng; giá lấy theo bảng giá bán của khách
/// (như form trên web), không có bảng giá thì giá danh mục; chiết khấu, thuế suất GTGT theo danh mục, sửa được. Máy chủ tính lại tiền, kiểm hạn mức nợ,
/// ngân sách khi lưu. Lưu xong mở màn chi tiết để gửi duyệt (nếu đơn thuộc quy trình duyệt).
class OrderFormPage extends ConsumerStatefulWidget {
  const OrderFormPage({super.key, required this.kind, this.partner});
  final String kind;
  final Map<String, dynamic>? partner;

  @override
  ConsumerState<OrderFormPage> createState() => _OrderFormPageState();
}

class _OrderFormPageState extends ConsumerState<OrderFormPage> {
  late DateTime _date = DateTime.now();
  DateTime? _date2;
  Map<String, dynamic>? _partner;
  final _desc = TextEditingController();
  final _lines = <OrderLine>[];
  var _busy = false;
  String? _error;

  String get _kind => widget.kind;
  bool get _purchase => _kind == 'PR' || _kind == 'PO';
  String get _title => switch (_kind) {
    'QT' => 'Lập báo giá',
    'SO' => 'Lập đơn bán hàng',
    'PR' => 'Lập đề nghị mua hàng',
    _ => 'Lập đơn hàng',
  };
  String get _partnerLabel => _kind == 'PR' ? 'Người đề nghị (nhân viên)' : (_purchase ? 'Nhà cung cấp' : 'Khách hàng');
  String? get _date2Label => switch (_kind) {
    'SO' => 'Ngày giao hàng',
    'QT' => 'Báo giá hiệu lực đến',
    'PR' => 'Ngày cần hàng',
    _ => null,
  };

  @override
  void initState() {
    super.initState();
    _partner = widget.partner;
  }

  @override
  void dispose() {
    _desc.dispose();
    super.dispose();
  }

  num get _goods => _lines.fold<num>(0, (s, l) => s + l.goods);
  num get _discount => _lines.fold<num>(0, (s, l) => s + l.discount);
  num get _vat => _lines.fold<num>(0, (s, l) => s + l.vat);

  /// Hỏi giá theo bảng giá cho các dòng (không sửa tay): bảng giá bán theo khách / bảng giá mua; không có bảng giá → giá danh mục.
  Future<void> _lookup(List<OrderLine> lines) async {
    final ls = lines.where((l) => !l.manualPrice).toList();
    if (ls.isEmpty || _kind == 'PR') return;
    try {
      final r = await ref.read(apiProvider).post<List<dynamic>>('/prices/lookup', {
        'side': _purchase ? 'purchase' : 'sale',
        'partner_id': _partner?['id'],
        'date': isoDate(_date),
        'lines': [
          for (final l in ls) {'item_id': l.itemId, 'quantity': l.quantity},
        ],
      });
      if (!mounted) return;
      setState(() {
        for (var i = 0; i < ls.length && i < r.length; i++) {
          final p = (r[i] as Map?)?.cast<String, dynamic>();
          final l = ls[i];
          if (p != null) {
            l.price = _n(p['price']);
            l.discountRate = _n(p['discount_rate']);
            l.priceNote = 'Bảng giá ${p['price_list_code'] ?? ''}';
          } else {
            l.price = _n(l.item[_purchase ? 'purchase_price' : 'sale_price']);
            l.discountRate = 0;
            l.priceNote = 'Giá danh mục';
          }
        }
      });
    } catch (_) {
      // Không hỏi được giá: giữ giá đang có, người dùng sửa tay.
    }
  }

  Future<void> _pickPartner() async {
    final p = await showModalBottomSheet<Map<String, dynamic>>(
      context: context,
      isScrollControlled: true,
      builder: (_) => PartnerPickerSheet(employees: _kind == 'PR'),
    );
    if (p == null) return;
    setState(() => _partner = p);
    await _lookup(_lines);
  }

  Future<void> _editLine([OrderLine? line]) async {
    final r = await showModalBottomSheet<Object>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (_) => _LineSheet(line: line, purchase: _purchase, estimate: _kind == 'PR'),
    );
    if (r == null) return;
    if (r == 'delete' && line != null) {
      setState(() => _lines.remove(line));
      return;
    }
    if (r is OrderLine) {
      setState(() {
        if (line == null) {
          _lines.add(r);
        } else {
          _lines[_lines.indexOf(line)] = r;
        }
      });
      await _lookup([r]);
    }
  }

  Future<void> _pickDate(bool second) async {
    final d = await showDatePicker(
      context: context,
      initialDate: (second ? _date2 : _date) ?? _date,
      firstDate: DateTime(DateTime.now().year - 2),
      lastDate: DateTime(DateTime.now().year + 3),
    );
    if (d == null) return;
    setState(() => second ? _date2 = d : _date = d);
    if (!second) await _lookup(_lines);
  }

  Future<void> _save({required bool draft}) async {
    if (_partner == null) return setState(() => _error = 'Chưa chọn ${_partnerLabel.toLowerCase()}.');
    if (_lines.isEmpty) return setState(() => _error = 'Chưa có mặt hàng.');
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final r = await ref.read(apiProvider).post<Map<String, dynamic>>('/orders', {
        'kind': _kind,
        'order_date': isoDate(_date),
        'delivery_date': _kind == 'QT' || _date2 == null ? null : isoDate(_date2!),
        'valid_until': _kind == 'QT' && _date2 != null ? isoDate(_date2!) : null,
        'partner_id': _partner!['id'],
        'description': _desc.text.trim().isEmpty ? null : _desc.text.trim(),
        'status': draft ? 'draft' : 'open',
        'lines': [for (final l in _lines) l.toJson()],
      });
      if (mounted) Navigator.of(context).pop((r['id'] as num).toInt());
    } on ApiException catch (e) {
      setState(() => _error = e.message);
    } catch (e) {
      setState(() => _error = '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final cs = Theme.of(context).colorScheme;
    final total = _goods - _discount + _vat;
    return Scaffold(
      appBar: AppBar(title: Text(_title)),
      body: ListView(
        padding: const EdgeInsets.only(top: 4, bottom: 24),
        children: [
          Panel(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                InkWell(
                  key: const Key('order-partner'),
                  onTap: _busy ? null : _pickPartner,
                  child: InputDecorator(
                    decoration: InputDecoration(labelText: _partnerLabel, prefixIcon: Icon(_kind == 'PR' ? Icons.badge_outlined : Icons.business_outlined)),
                    child: Text(_partner == null ? 'Chạm để chọn' : '${_partner!['code']} · ${_partner!['name']}', overflow: TextOverflow.ellipsis),
                  ),
                ),
                if (_partner?['receivable'] != null && !_purchase)
                  Padding(
                    padding: const EdgeInsets.only(top: 6, left: 4),
                    child: Text(
                      'Đang nợ ${moneyVnd(_partner!['receivable'])}${_partner!['credit_limit'] != null ? ' · hạn mức ${moneyVnd(_partner!['credit_limit'])}' : ''}',
                      style: tt.bodySmall,
                    ),
                  ),
                const SizedBox(height: 12),
                Row(
                  children: [
                    Expanded(child: _dateField('Ngày', _date, () => _pickDate(false))),
                    if (_date2Label != null) ...[
                      const SizedBox(width: 10),
                      Expanded(child: _dateField(_date2Label!, _date2, () => _pickDate(true), onClear: () => setState(() => _date2 = null))),
                    ],
                  ],
                ),
                const SizedBox(height: 12),
                TextField(
                  key: const Key('order-desc'),
                  controller: _desc,
                  maxLength: 500,
                  decoration: const InputDecoration(labelText: 'Diễn giải', counterText: ''),
                ),
              ],
            ),
          ),
          GroupTitle('Mặt hàng (${_lines.length})', action: 'Thêm', onAction: _busy ? null : () => _editLine()),
          if (_lines.isEmpty)
            Panel(
              onTap: _busy ? null : () => _editLine(),
              child: Row(
                children: [
                  const IconDot(Icons.add_shopping_cart, color: Brand.blue),
                  const SizedBox(width: 12),
                  Expanded(child: Text('Chạm để thêm mặt hàng', style: tt.bodyMedium)),
                ],
              ),
            ),
          for (final l in _lines)
            Panel(
              padding: const EdgeInsets.all(14),
              onTap: _busy ? null : () => _editLine(l),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          '${l.item['name']}',
                          maxLines: 2,
                          overflow: TextOverflow.ellipsis,
                          style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700),
                        ),
                        Text('${l.item['code']} · ${qty(l.quantity)} ${l.item['unit'] ?? ''} × ${money(l.price)}', style: tt.bodySmall),
                        Text(
                          [
                            if (l.discountRate > 0) 'CK ${qty(l.discountRate)}%',
                            l.vatRate == null ? 'không thuế GTGT' : 'GTGT ${qty(l.vatRate)}%',
                            if (l.priceNote != null) l.manualPrice ? 'giá sửa tay' : l.priceNote!,
                          ].join(' · '),
                          style: tt.bodySmall?.copyWith(color: cs.onSurfaceVariant),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(width: 8),
                  Text(money(l.total), style: const TextStyle(fontWeight: FontWeight.w800)),
                ],
              ),
            ),
          if (_lines.isNotEmpty)
            Panel(
              child: Column(
                children: [
                  _sum('Tiền hàng', _goods),
                  if (_discount > 0) _sum('Chiết khấu', -_discount),
                  _sum('Thuế GTGT', _vat),
                  const Divider(height: 18),
                  _sum('Tổng cộng', total, bold: true),
                  Padding(
                    padding: const EdgeInsets.only(top: 6),
                    child: Text('Số chính xác do máy chủ tính lại khi lưu.', style: tt.bodySmall),
                  ),
                ],
              ),
            ),
          if (_error != null)
            Panel(
              color: cs.errorContainer,
              child: Row(
                children: [
                  Icon(Icons.error_outline, color: cs.onErrorContainer),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(_error!, style: TextStyle(color: cs.onErrorContainer)),
                  ),
                ],
              ),
            ),
        ],
      ),
      bottomNavigationBar: Material(
        elevation: 6,
        color: Theme.of(context).brightness == Brightness.dark ? cs.surfaceContainer : Colors.white,
        child: SafeArea(
          child: Padding(
            padding: const EdgeInsets.fromLTRB(16, 10, 16, 10),
            child: Row(
              children: [
                Expanded(
                  child: OutlinedButton(key: const Key('order-draft'), onPressed: _busy ? null : () => _save(draft: true), child: const Text('Lưu nháp')),
                ),
                const SizedBox(width: 12),
                Expanded(
                  flex: 2,
                  child: FilledButton.icon(
                    key: const Key('order-save'),
                    onPressed: _busy ? null : () => _save(draft: false),
                    icon: _busy ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.check),
                    label: Text(_kind == 'QT' ? 'Lưu báo giá' : (_kind == 'PR' ? 'Lưu đề nghị' : 'Lưu đơn')),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  Widget _sum(String label, num v, {bool bold = false}) => Padding(
    padding: const EdgeInsets.symmetric(vertical: 3),
    child: Row(
      children: [
        Expanded(
          child: Text(label, style: bold ? const TextStyle(fontWeight: FontWeight.w800, fontSize: 16) : null),
        ),
        Text(
          moneyVnd(v),
          style: TextStyle(fontWeight: bold ? FontWeight.w800 : FontWeight.w600, fontSize: bold ? 18 : 14),
        ),
      ],
    ),
  );

  Widget _dateField(String label, DateTime? d, VoidCallback onTap, {VoidCallback? onClear}) => InkWell(
    onTap: _busy ? null : onTap,
    child: InputDecorator(
      decoration: InputDecoration(
        labelText: label,
        suffixIcon: onClear == null || d == null ? null : IconButton(tooltip: 'Bỏ ngày', icon: const Icon(Icons.clear, size: 18), onPressed: onClear),
      ),
      child: Text(d == null ? '—' : date(d)),
    ),
  );
}

/// Tìm mặt hàng (mã, tên, mã vạch) rồi nhập số lượng, đơn giá, chiết khấu, thuế suất. Trả OrderLine, 'delete' (xoá dòng) hoặc null.
class _LineSheet extends ConsumerStatefulWidget {
  const _LineSheet({this.line, required this.purchase, required this.estimate});
  final OrderLine? line;
  final bool purchase;

  /// Đề nghị mua: giá dự kiến (giá mua danh mục), không chiết khấu / thuế.
  final bool estimate;

  @override
  ConsumerState<_LineSheet> createState() => _LineSheetState();
}

final _pickItemsProvider = FutureProvider.autoDispose.family<List<Map<String, dynamic>>, String>((ref, q) async {
  if (q.trim().length < 2) return [];
  final r = await ref.read(apiProvider).get<List<dynamic>>('/mobile/pick-items', {'q': q.trim()});
  return r.cast<Map<String, dynamic>>();
});

class _LineSheetState extends ConsumerState<_LineSheet> {
  Map<String, dynamic>? _item;
  final _qty = TextEditingController();
  final _price = TextEditingController();
  final _disc = TextEditingController();
  final _vat = TextEditingController();
  var _q = '';
  Timer? _t;
  bool _priceEdited = false;

  @override
  void initState() {
    super.initState();
    final l = widget.line;
    if (l != null) {
      _item = l.item;
      _qty.text = qty(l.quantity);
      _price.text = money(l.price);
      _disc.text = l.discountRate > 0 ? qty(l.discountRate) : '';
      _vat.text = l.vatRate == null ? '' : qty(l.vatRate);
    }
  }

  @override
  void dispose() {
    _t?.cancel();
    for (final c in [_qty, _price, _disc, _vat]) {
      c.dispose();
    }
    super.dispose();
  }

  void _choose(Map<String, dynamic> it) => setState(() {
    _item = it;
    _qty.text = '1';
    _price.text = money(it[widget.purchase ? 'purchase_price' : 'sale_price']);
    _disc.text = '';
    _vat.text = it['vat_rate'] == null || widget.estimate ? '' : qty(it['vat_rate']);
    _priceEdited = false;
  });

  /// "1.234,5" → 1234.5
  num? _parse(String s) {
    final t = s.trim().replaceAll('.', '').replaceAll(',', '.');
    return t.isEmpty ? null : num.tryParse(t);
  }

  String? _err;

  void _ok() {
    final q = _parse(_qty.text);
    final p = _parse(_price.text) ?? 0;
    final d = _parse(_disc.text) ?? 0;
    final v = _parse(_vat.text);
    if (q == null || q <= 0) return setState(() => _err = 'Số lượng phải lớn hơn 0.');
    if (p < 0) return setState(() => _err = 'Đơn giá không âm.');
    if (d < 0 || d > 100) return setState(() => _err = 'Chiết khấu từ 0 đến 100%.');
    if (v != null && (v < 0 || v > 100)) return setState(() => _err = 'Thuế suất từ 0 đến 100%.');
    final old = widget.line;
    final samePrice = old != null && old.price == p && old.itemId == (_item!['id'] as num).toInt();
    Navigator.pop(
      context,
      OrderLine(
        item: _item!,
        quantity: q,
        price: p,
        discountRate: d,
        vatRate: v,
        priceNote: samePrice ? old.priceNote : (widget.estimate ? 'Giá mua danh mục' : null),
        manualPrice: widget.estimate || _priceEdited || (old?.manualPrice ?? false),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final it = _item;
    final inset = MediaQuery.viewInsetsOf(context).bottom;
    if (it == null) {
      final v = ref.watch(_pickItemsProvider(_q));
      return SizedBox(
        height: MediaQuery.sizeOf(context).height * .85,
        child: Column(
          children: [
            Padding(
              padding: const EdgeInsets.all(12),
              child: TextField(
                key: const Key('line-q'),
                autofocus: true,
                decoration: const InputDecoration(labelText: 'Tìm mặt hàng (mã, tên, mã vạch)', prefixIcon: Icon(Icons.search)),
                onChanged: (x) {
                  _t?.cancel();
                  _t = Timer(const Duration(milliseconds: 350), () => setState(() => _q = x));
                },
              ),
            ),
            Expanded(
              child: _q.trim().length < 2
                  ? const EmptyView(text: 'Gõ ít nhất 2 ký tự.', icon: Icons.search)
                  : AsyncBody(
                      value: v,
                      onRetry: () => ref.invalidate(_pickItemsProvider(_q)),
                      data: (rows) => rows.isEmpty
                          ? const EmptyView(text: 'Không tìm thấy.', icon: Icons.search_off)
                          : ListView(
                              children: [
                                for (final x in rows)
                                  ListTile(
                                    title: Text('${x['name']}'),
                                    subtitle: Text(
                                      '${x['code']} · ${x['unit'] ?? ''} · giá ${money(x[widget.purchase ? 'purchase_price' : 'sale_price'])}'
                                      '${x['item_type'] == 'service' ? '' : ' · tồn ${qty(x['quantity'])}'}',
                                    ),
                                    onTap: () => _choose(x),
                                  ),
                              ],
                            ),
                    ),
            ),
          ],
        ),
      );
    }
    InputDecoration dec(String label, {String? suffix}) => InputDecoration(labelText: label, suffixText: suffix);
    const numKb = TextInputType.numberWithOptions(decimal: true);
    final digits = [FilteringTextInputFormatter.allow(RegExp(r'[0-9.,]'))];
    return Padding(
      padding: EdgeInsets.fromLTRB(16, 8, 16, 16 + inset),
      child: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text('${it['name']}', style: tt.titleMedium?.copyWith(fontWeight: FontWeight.w800)),
                      Text('${it['code']} · ${it['unit'] ?? ''}${it['item_type'] == 'service' ? '' : ' · tồn ${qty(it['quantity'])}'}', style: tt.bodySmall),
                    ],
                  ),
                ),
                TextButton(onPressed: () => setState(() => _item = null), child: const Text('Đổi hàng')),
              ],
            ),
            const SizedBox(height: 12),
            Row(
              children: [
                Expanded(
                  child: TextField(
                    key: const Key('line-qty'),
                    controller: _qty,
                    keyboardType: numKb,
                    inputFormatters: digits,
                    decoration: dec('Số lượng', suffix: '${it['unit'] ?? ''}'),
                  ),
                ),
                const SizedBox(width: 10),
                Expanded(
                  child: TextField(
                    key: const Key('line-price'),
                    controller: _price,
                    keyboardType: numKb,
                    inputFormatters: digits,
                    decoration: dec(widget.estimate ? 'Giá dự kiến' : 'Đơn giá'),
                    onChanged: (_) => _priceEdited = true,
                  ),
                ),
              ],
            ),
            if (!widget.estimate) ...[
              const SizedBox(height: 10),
              Row(
                children: [
                  Expanded(
                    child: TextField(
                      controller: _disc,
                      keyboardType: numKb,
                      inputFormatters: digits,
                      decoration: dec('Chiết khấu', suffix: '%'),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: TextField(
                      controller: _vat,
                      keyboardType: numKb,
                      inputFormatters: digits,
                      decoration: dec('Thuế GTGT (trống = không chịu thuế)', suffix: '%'),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 6),
              Text('Để giá theo bảng giá của khách, đừng sửa ô Đơn giá — app tự hỏi giá khi chọn khách / đổi số lượng.', style: tt.bodySmall),
            ],
            if (_err != null)
              Padding(
                padding: const EdgeInsets.only(top: 8),
                child: Text(_err!, style: TextStyle(color: Theme.of(context).colorScheme.error)),
              ),
            const SizedBox(height: 14),
            Row(
              children: [
                if (widget.line != null) ...[
                  Expanded(
                    child: OutlinedButton.icon(
                      onPressed: () => Navigator.pop(context, 'delete'),
                      icon: const Icon(Icons.delete_outline),
                      label: const Text('Xoá dòng'),
                      style: OutlinedButton.styleFrom(foregroundColor: Brand.red),
                    ),
                  ),
                  const SizedBox(width: 10),
                ],
                Expanded(
                  flex: 2,
                  child: FilledButton(key: const Key('line-ok'), onPressed: _ok, child: const Text('Xong')),
                ),
              ],
            ),
          ],
        ),
      ),
    );
  }
}
