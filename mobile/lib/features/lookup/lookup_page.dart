import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/widgets.dart';

/// Tìm đối tượng / mặt hàng theo mã, tên, MST, số điện thoại, mã vạch (từ 2 ký tự).
typedef LookupKey = ({String what, String q});

final lookupProvider = FutureProvider.autoDispose.family<List<Map<String, dynamic>>, LookupKey>((ref, k) async {
  ref.watch(sessionProvider.select((s) => s?.companyId));
  if (k.q.trim().length < 2) return [];
  final r = await ref.read(apiProvider).get<List<dynamic>>('/mobile/${k.what}', {'q': k.q.trim()});
  return r.cast<Map<String, dynamic>>();
});

/// Tra cứu nhanh: công nợ một khách hàng / nhà cung cấp; tồn kho theo kho và giá bán của một mặt hàng.
class LookupPage extends ConsumerStatefulWidget {
  const LookupPage({super.key});

  @override
  ConsumerState<LookupPage> createState() => _LookupPageState();
}

class _LookupPageState extends ConsumerState<LookupPage> {
  var _what = 'partners';
  var _q = '';
  final _c = TextEditingController();
  Timer? _t;

  @override
  void dispose() {
    _t?.cancel();
    _c.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final s = ref.watch(sessionProvider);
    // Vừa đăng xuất: màn còn vẽ một nhịp trước khi chuyển về đăng nhập.
    if (s == null) return const SizedBox.shrink();
    final canItems = s.can(Perm.reportView);
    final canPartners = s.can(Perm.reportView) || s.can(Perm.catView);
    if (!canItems && !canPartners) {
      return Scaffold(
        appBar: AppBar(title: const Text('Tra cứu')),
        body: const Center(
          child: Padding(padding: EdgeInsets.all(24), child: Text('Tài khoản chưa có quyền xem danh mục / báo cáo.')),
        ),
      );
    }
    final v = ref.watch(lookupProvider((what: _what, q: _q)));
    // Nút chọn loại và ô tìm ở đầu thân màn, kết quả cuộn bên dưới.
    return Scaffold(
      appBar: AppBar(title: const Text('Tra cứu')),
      body: Column(
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(12, 4, 12, 8),
            child: Column(
              children: [
                SegmentedButton<String>(
                  segments: [
                    const ButtonSegment(value: 'partners', label: Text('Công nợ đối tượng'), icon: Icon(Icons.business_outlined)),
                    if (canItems) const ButtonSegment(value: 'items', label: Text('Tồn kho, giá'), icon: Icon(Icons.inventory_2_outlined)),
                  ],
                  selected: {_what},
                  onSelectionChanged: (x) => setState(() => _what = x.first),
                ),
                const SizedBox(height: 8),
                TextField(
                  key: const Key('lookup-q'),
                  controller: _c,
                  textInputAction: TextInputAction.search,
                  decoration: InputDecoration(
                    hintText: _what == 'partners' ? 'Mã, tên, MST, điện thoại…' : 'Mã, tên, mã vạch…',
                    prefixIcon: const Icon(Icons.search),
                    suffixIcon: _q.isEmpty
                        ? null
                        : IconButton(
                            tooltip: 'Xoá ô tìm',
                            icon: const Icon(Icons.clear),
                            onPressed: () => setState(() {
                              _c.clear();
                              _q = '';
                            }),
                          ),
                  ),
                  onChanged: (x) {
                    _t?.cancel();
                    _t = Timer(const Duration(milliseconds: 350), () => setState(() => _q = x));
                  },
                  onSubmitted: (x) => setState(() => _q = x),
                ),
              ],
            ),
          ),
          Expanded(
            child: _q.trim().length < 2
                ? const EmptyView(text: 'Gõ ít nhất 2 ký tự để tìm.', icon: Icons.search)
                : AsyncBody(
                    value: v,
                    onRetry: () => ref.invalidate(lookupProvider((what: _what, q: _q))),
                    data: (rows) => rows.isEmpty
                        ? const EmptyView(text: 'Không tìm thấy.', icon: Icons.search_off)
                        : ListView.builder(
                            padding: const EdgeInsets.only(bottom: 16),
                            itemCount: rows.length,
                            itemBuilder: (_, i) => _what == 'partners' ? _PartnerCard(p: rows[i]) : _ItemCard(it: rows[i]),
                          ),
                  ),
          ),
        ],
      ),
    );
  }
}

class _PartnerCard extends StatelessWidget {
  const _PartnerCard({required this.p});
  final Map<String, dynamic> p;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final cs = Theme.of(context).colorScheme;
    final hasBal = p['receivable'] != null;
    final over = p['credit_limit'] != null && (p['receivable'] as num? ?? 0) > (p['credit_limit'] as num);
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text('${p['code']} · ${p['name']}', style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
            if (p['tax_code'] != null || p['phone'] != null)
              Text([if (p['tax_code'] != null) 'MST ${p['tax_code']}', if (p['phone'] != null) '${p['phone']}'].join(' · '), style: tt.bodySmall),
            if (p['address'] != null) Text('${p['address']}', style: tt.bodySmall),
            if (hasBal) ...[
              const Divider(),
              Row(
                children: [
                  Expanded(child: _amount(context, 'Phải thu (TK 131)', p['receivable'])),
                  Expanded(child: _amount(context, 'Phải trả (TK 331)', p['payable'])),
                ],
              ),
              if (p['credit_limit'] != null)
                Padding(
                  padding: const EdgeInsets.only(top: 6),
                  child: Text(
                    'Hạn mức nợ ${moneyVnd(p['credit_limit'])}${over ? ' — đã vượt' : ''}',
                    style: tt.bodySmall?.copyWith(color: over ? cs.error : null, fontWeight: over ? FontWeight.w700 : null),
                  ),
                ),
            ],
          ],
        ),
      ),
    );
  }

  Widget _amount(BuildContext context, String label, Object? v) => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      Text(label, style: Theme.of(context).textTheme.bodySmall),
      Text(moneyVnd(v), style: Theme.of(context).textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
    ],
  );
}

class _ItemCard extends ConsumerStatefulWidget {
  const _ItemCard({required this.it});
  final Map<String, dynamic> it;

  @override
  ConsumerState<_ItemCard> createState() => _ItemCardState();
}

class _ItemCardState extends ConsumerState<_ItemCard> {
  Map<String, dynamic>? _price;
  var _asked = false;

  /// Giá theo bảng giá bán đang hiệu lực (giá chung, không theo khách) — như khi lập chứng từ bán hàng.
  Future<void> _askPrice() async {
    setState(() => _asked = true);
    try {
      final r = await ref.read(apiProvider).post<List<dynamic>>('/prices/lookup', {
        'side': 'sale',
        'lines': [
          {'item_id': widget.it['id'], 'quantity': 1},
        ],
      });
      if (mounted) setState(() => _price = r.isEmpty || r.first == null ? {} : (r.first as Map).cast<String, dynamic>());
    } catch (e) {
      if (mounted) setState(() => _price = {'error': '$e'});
    }
  }

  @override
  Widget build(BuildContext context) {
    final it = widget.it;
    final tt = Theme.of(context).textTheme;
    final cs = Theme.of(context).colorScheme;
    final whs = ((it['warehouses'] as List?) ?? []).cast<Map<String, dynamic>>();
    final low = (it['min_stock'] as num? ?? 0) > 0 && (it['quantity'] as num? ?? 0) < (it['min_stock'] as num);
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text('${it['code']} · ${it['name']}', style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
            const SizedBox(height: 6),
            Row(
              children: [
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text('Tồn hiện tại', style: tt.bodySmall),
                      Text(
                        '${qty(it['quantity'])} ${it['unit'] ?? ''}',
                        style: tt.titleMedium?.copyWith(fontWeight: FontWeight.w700, color: low ? cs.error : null),
                      ),
                      if (low) Text('Dưới tồn tối thiểu ${qty(it['min_stock'])}', style: tt.bodySmall?.copyWith(color: cs.error)),
                    ],
                  ),
                ),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text('Giá bán danh mục', style: tt.bodySmall),
                      Text(moneyVnd(it['sale_price']), style: tt.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
                    ],
                  ),
                ),
              ],
            ),
            if (whs.isNotEmpty) ...[
              const Divider(),
              for (final w in whs)
                Row(
                  children: [
                    Expanded(child: Text('${w['warehouse_code']} · ${w['warehouse_name']}', style: tt.bodySmall)),
                    Text(qty(w['quantity']), style: tt.bodyMedium?.copyWith(fontWeight: FontWeight.w600)),
                  ],
                ),
            ],
            Align(
              alignment: Alignment.centerLeft,
              child: !_asked
                  ? TextButton.icon(onPressed: _askPrice, icon: const Icon(Icons.sell_outlined, size: 18), label: const Text('Xem giá theo bảng giá'))
                  : Padding(
                      padding: const EdgeInsets.only(top: 8),
                      child: Text(
                        _price == null
                            ? 'Đang hỏi giá…'
                            : _price!['error'] != null
                            ? '${_price!['error']}'
                            : _price!['price'] == null
                            ? 'Không có bảng giá bán chung đang hiệu lực cho mặt hàng này.'
                            : 'Bảng giá ${_price!['price_list_code']}: ${moneyVnd(_price!['price'])}'
                                  '${(_price!['discount_rate'] as num? ?? 0) > 0 ? ' (chiết khấu ${qty(_price!['discount_rate'])}%)' : ''}',
                        style: tt.bodyMedium,
                      ),
                    ),
            ),
          ],
        ),
      ),
    );
  }
}

/// Chọn đối tượng khi lập đề nghị (tìm trên máy chủ).
class PartnerPickerSheet extends ConsumerStatefulWidget {
  const PartnerPickerSheet({super.key});

  @override
  ConsumerState<PartnerPickerSheet> createState() => _PartnerPickerSheetState();
}

class _PartnerPickerSheetState extends ConsumerState<PartnerPickerSheet> {
  var _q = '';
  Timer? _t;

  @override
  void dispose() {
    _t?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final v = ref.watch(lookupProvider((what: 'partners', q: _q)));
    return SafeArea(
      child: SizedBox(
        height: MediaQuery.sizeOf(context).height * .8,
        child: Column(
          children: [
            Padding(
              padding: const EdgeInsets.all(12),
              child: TextField(
                autofocus: true,
                decoration: const InputDecoration(labelText: 'Tìm đối tượng (mã, tên, MST…)', prefixIcon: Icon(Icons.search)),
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
                      data: (rows) => ListView(
                        children: [
                          for (final p in rows)
                            ListTile(
                              title: Text('${p['code']} · ${p['name']}'),
                              subtitle: p['tax_code'] == null ? null : Text('MST ${p['tax_code']}'),
                              onTap: () => Navigator.pop(context, p),
                            ),
                        ],
                      ),
                    ),
            ),
          ],
        ),
      ),
    );
  }
}
