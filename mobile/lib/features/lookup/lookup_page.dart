import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';

/// Tìm đối tượng / mặt hàng theo mã, tên, MST, số điện thoại, mã vạch (từ 2 ký tự).
typedef LookupKey = ({String what, String q});

final lookupProvider = FutureProvider.autoDispose.family<List<Map<String, dynamic>>, LookupKey>((ref, k) async {
  ref.watch(sessionProvider.select((s) => s?.companyId));
  if (k.q.trim().length < 2) return [];
  // `employees`: chỉ đối tượng là nhân viên (người đề nghị mua hàng, người nhận tạm ứng).
  final employees = k.what == 'employees';
  final r = await ref.read(apiProvider).get<List<dynamic>>('/mobile/${employees ? 'partners' : k.what}', {'q': k.q.trim(), if (employees) 'employee': 'true'});
  return r.cast<Map<String, dynamic>>();
});

/// Tra cứu nhanh: công nợ một khách hàng / nhà cung cấp; tồn kho theo kho và giá bán của một mặt hàng.
class LookupPage extends ConsumerStatefulWidget {
  const LookupPage({super.key, this.what = 'partners'});

  /// `partners` = công nợ đối tượng, `items` = tồn kho, giá.
  final String what;

  @override
  ConsumerState<LookupPage> createState() => _LookupPageState();
}

class _LookupPageState extends ConsumerState<LookupPage> {
  String get _what => widget.what;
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
    final title = _what == 'partners' ? 'Khách hàng, nhà cung cấp' : 'Tồn kho, giá';
    final allowed = _what == 'partners' ? s.can(Perm.reportView) || s.can(Perm.catView) : s.can(Perm.reportView);
    if (!allowed) {
      return Scaffold(
        appBar: AppBar(title: Text(title)),
        body: const Center(
          child: Padding(padding: EdgeInsets.all(24), child: Text('Tài khoản chưa có quyền xem danh mục / báo cáo.')),
        ),
      );
    }
    final v = ref.watch(lookupProvider((what: _what, q: _q)));
    // Nút chọn loại và ô tìm ở đầu thân màn, kết quả cuộn bên dưới.
    return Scaffold(
      appBar: AppBar(title: Text(title)),
      body: Column(
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 4, 16, 12),
            child: Column(
              children: [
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
                ? EmptyView(
                    text: _what == 'partners' ? 'Gõ mã, tên, mã số thuế hoặc số điện thoại (từ 2 ký tự). Chạm kết quả để mở hồ sơ: gọi, chỉ đường, đơn hàng, hoá đơn.' : 'Gõ mã, tên hoặc mã vạch (từ 2 ký tự) để xem tồn kho và giá.',
                    icon: _what == 'partners' ? Icons.account_balance_wallet_outlined : Icons.inventory_2_outlined)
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
    final hasBal = p['receivable'] != null;
    final over = p['credit_limit'] != null && (p['receivable'] as num? ?? 0) > (p['credit_limit'] as num);
    final sub = [if (p['tax_code'] != null) 'MST ${p['tax_code']}', if (p['phone'] != null) '${p['phone']}'].join(' · ');
    return Panel(
      // Chạm thẻ: hồ sơ đối tượng (gọi, chỉ đường, đơn hàng, hoá đơn).
      onTap: () => context.push('/apps/customer/${p['id']}'),
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
          const IconDot(Icons.business_outlined, color: Brand.blue),
          const SizedBox(width: 12),
          Expanded(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text('${p['name']}', style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
              Text('${p['code']}${sub.isEmpty ? '' : ' · $sub'}', style: tt.bodySmall),
              if (p['address'] != null) Text('${p['address']}', style: tt.bodySmall),
            ]),
          ),
        ]),
        if (hasBal) ...[
          const SizedBox(height: 12),
          Row(children: [
            Expanded(child: _amount(context, 'Phải thu (131)', p['receivable'], Brand.teal)),
            const SizedBox(width: 10),
            Expanded(child: _amount(context, 'Phải trả (331)', p['payable'], Brand.orange)),
          ]),
          if (p['credit_limit'] != null)
            Padding(
              padding: const EdgeInsets.only(top: 10),
              child: Row(children: [
                Icon(over ? Icons.warning_amber_rounded : Icons.verified_outlined, size: 18, color: over ? Brand.red : Brand.inflow),
                const SizedBox(width: 6),
                Expanded(
                  child: Text('Hạn mức nợ ${moneyVnd(p['credit_limit'])}${over ? ' — đã vượt' : ''}',
                      style: tt.bodySmall?.copyWith(color: over ? Brand.red : null, fontWeight: over ? FontWeight.w700 : null)),
                ),
              ]),
            ),
        ],
      ]),
    );
  }

  Widget _amount(BuildContext context, String label, Object? v, Color c) => Container(
        padding: const EdgeInsets.all(10),
        decoration: BoxDecoration(color: c.withValues(alpha: .08), borderRadius: BorderRadius.circular(12)),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text(label, style: Theme.of(context).textTheme.bodySmall),
          const SizedBox(height: 2),
          FittedBox(fit: BoxFit.scaleDown, child: Text(moneyVnd(v), style: TextStyle(fontSize: 16, fontWeight: FontWeight.w800, color: c))),
        ]),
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
    final whs = ((it['warehouses'] as List?) ?? []).cast<Map<String, dynamic>>();
    final low = (it['min_stock'] as num? ?? 0) > 0 && (it['quantity'] as num? ?? 0) < (it['min_stock'] as num);
    final none = (it['quantity'] as num? ?? 0) <= 0;
    final stockColor = none || low ? Brand.red : Brand.inflow;
    return Panel(
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
          const IconDot(Icons.inventory_2_outlined, color: Brand.orange),
          const SizedBox(width: 12),
          Expanded(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text('${it['name']}', style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
              Text('${it['code']}${it['barcode'] != null ? ' · ${it['barcode']}' : ''}', style: tt.bodySmall),
            ]),
          ),
        ]),
        const SizedBox(height: 12),
        Row(children: [
          Expanded(
            child: Container(
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(color: stockColor.withValues(alpha: .08), borderRadius: BorderRadius.circular(12)),
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text('Tồn hiện tại', style: tt.bodySmall),
                Text('${qty(it['quantity'])} ${it['unit'] ?? ''}', style: TextStyle(fontSize: 16, fontWeight: FontWeight.w800, color: stockColor)),
                if (low) Text('Dưới tối thiểu ${qty(it['min_stock'])}', style: tt.bodySmall?.copyWith(color: Brand.red)),
              ]),
            ),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Container(
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(color: Brand.blue.withValues(alpha: .08), borderRadius: BorderRadius.circular(12)),
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text('Giá bán danh mục', style: tt.bodySmall),
                FittedBox(fit: BoxFit.scaleDown, child: Text(moneyVnd(it['sale_price']), style: const TextStyle(fontSize: 16, fontWeight: FontWeight.w800, color: Brand.blue))),
              ]),
            ),
          ),
        ]),
        if (whs.isNotEmpty) ...[
          const SizedBox(height: 10),
          Text('Theo kho', style: tt.labelMedium),
          const SizedBox(height: 4),
          for (final w in whs)
            Padding(
              padding: const EdgeInsets.symmetric(vertical: 3),
              child: Row(children: [
                const Icon(Icons.warehouse_outlined, size: 16),
                const SizedBox(width: 6),
                Expanded(child: Text('${w['warehouse_code']} · ${w['warehouse_name']}', style: tt.bodySmall)),
                Text(qty(w['quantity']), style: tt.bodyMedium?.copyWith(fontWeight: FontWeight.w700)),
              ]),
            ),
        ],
        const SizedBox(height: 10),
        if (!_asked)
          SizedBox(
            width: double.infinity,
            child: FilledButton.tonalIcon(
              onPressed: _askPrice,
              icon: const Icon(Icons.sell_outlined, size: 18),
              label: const Text('Xem giá theo bảng giá'),
              style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(40)),
            ),
          )
        else
          Container(
            width: double.infinity,
            padding: const EdgeInsets.all(10),
            decoration: BoxDecoration(color: Theme.of(context).colorScheme.surfaceContainerHighest.withValues(alpha: .6), borderRadius: BorderRadius.circular(12)),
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
      ]),
    );
  }
}

/// Chọn đối tượng khi lập đề nghị (tìm trên máy chủ).
class PartnerPickerSheet extends ConsumerStatefulWidget {
  const PartnerPickerSheet({super.key, this.employees = false});

  /// Chỉ chọn nhân viên.
  final bool employees;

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
    final v = ref.watch(lookupProvider((what: widget.employees ? 'employees' : 'partners', q: _q)));
    return SafeArea(
      child: SizedBox(
        height: MediaQuery.sizeOf(context).height * .8,
        child: Column(
          children: [
            Padding(
              padding: const EdgeInsets.all(12),
              child: TextField(
                autofocus: true,
                decoration: InputDecoration(
                  labelText: widget.employees ? 'Tìm nhân viên (mã, tên…)' : 'Tìm đối tượng (mã, tên, MST…)',
                  prefixIcon: const Icon(Icons.search),
                ),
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
