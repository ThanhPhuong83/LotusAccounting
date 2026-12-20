import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import '../approvals/attachments.dart';
import '../home/home_page.dart';
import '../lookup/lookup_page.dart';
import 'requests_page.dart';

/// Tài khoản chi tiết đang dùng, trừ TK tiền (11x) — như ô "TK đối ứng" của màn Đề nghị thu / chi trên web.
final requestAccountsProvider = FutureProvider<List<Map<String, dynamic>>>((ref) async {
  watchCompany(ref);
  final r = await ref.read(apiProvider).get<List<dynamic>>('/accounts');
  return r.cast<Map<String, dynamic>>().where((a) => a['is_active'] == true && a['is_detail'] == true && !'${a['code']}'.startsWith('11')).toList();
});

/// Mở form lập / sửa đề nghị như hộp toàn màn hình — không ghi vào lịch sử trình duyệt (Web ESS): lưu xong nút Back không quay về form đã lưu.
/// Trả mã đề nghị đã lưu, null nếu đóng không lưu.
Future<int?> openRequestForm(BuildContext context, [Map<String, dynamic>? initial]) =>
    Navigator.of(context, rootNavigator: true).push<int>(MaterialPageRoute(fullscreenDialog: true, builder: (_) => RequestFormPage(initial: initial)));

/// Lập đề nghị tạm ứng: đề nghị chi, TK tạm ứng (141…), người nhận là nhân viên — sau khi được duyệt, kế toán lập phiếu chi tạm ứng từ đề nghị.
Future<int?> openAdvanceRequestForm(BuildContext context) => Navigator.of(context, rootNavigator: true)
    .push<int>(MaterialPageRoute(fullscreenDialog: true, builder: (_) => const RequestFormPage(advance: true)));

/// Lập / sửa đề nghị thu / chi (cùng nội dung màn Đề nghị thu / chi trên web) + chụp ảnh chứng từ đính kèm, lưu xong gửi duyệt luôn.
class RequestFormPage extends ConsumerStatefulWidget {
  const RequestFormPage({super.key, this.initial, this.advance = false});

  /// Đề nghị nháp / bị từ chối đang sửa (dòng của danh sách đề nghị).
  final Map<String, dynamic>? initial;

  /// Đề nghị tạm ứng mới: chỉ đề nghị chi, TK 141…, chọn nhân viên.
  final bool advance;

  @override
  ConsumerState<RequestFormPage> createState() => _RequestFormPageState();
}

class _RequestFormPageState extends ConsumerState<RequestFormPage> {
  late String _kind;
  late DateTime _date;
  DateTime? _due;
  int? _partnerId;
  String? _partnerLabel;
  late final TextEditingController _requester;
  late String _account;
  late final TextEditingController _amount;
  late final TextEditingController _reason;
  final _photos = <({Uint8List bytes, String name})>[];
  var _busy = false;
  String? _error;

  Map<String, dynamic>? get _r => widget.initial;
  bool get _advance => widget.advance;

  @override
  void initState() {
    super.initState();
    final r = _r;
    _kind = (r?['kind'] as String?) ?? 'payment';
    _date = parseDate(r?['request_date']) ?? DateTime.now();
    _due = parseDate(r?['due_date']);
    _partnerId = (r?['partner_id'] as num?)?.toInt();
    _partnerLabel = r == null || r['partner_id'] == null ? null : '${r['partner_code'] ?? ''} - ${r['partner_name'] ?? ''}';
    _requester = TextEditingController(text: r?['requester'] as String? ?? ref.read(sessionProvider)?.fullName ?? '');
    _account = (r?['account'] as String?) ?? (_advance ? '' : (_kind == 'payment' ? '331' : '131'));
    _amount = TextEditingController(text: r == null ? '' : money(r['amount']));
    _reason = TextEditingController(text: r?['reason'] as String? ?? '');
    if (_advance && _account.isEmpty) _defaultAdvanceAccount();
  }

  // TK 141 chia tài khoản con: chỉ điền sẵn khi có đúng một TK chi tiết, không thì để người dùng chọn (như phiếu chi tạm ứng trên web).
  Future<void> _defaultAdvanceAccount() async {
    try {
      final list = (await ref.read(requestAccountsProvider.future)).where((a) => '${a['code']}'.startsWith('141')).toList();
      if (mounted && list.length == 1 && _account.isEmpty) setState(() => _account = '${list.single['code']}');
    } catch (_) {
      // Không tải được danh mục TK: người dùng chọn tay.
    }
  }

  @override
  void dispose() {
    _requester.dispose();
    _amount.dispose();
    _reason.dispose();
    super.dispose();
  }

  int get _amountValue => int.tryParse(_amount.text.replaceAll(RegExp(r'[^0-9]'), '')) ?? 0;

  Future<void> _pickDate(bool due) async {
    final d = await showDatePicker(
      context: context,
      initialDate: (due ? _due : _date) ?? _date,
      firstDate: DateTime(2000),
      lastDate: DateTime(2100),
    );
    if (d != null) setState(() => due ? _due = d : _date = d);
  }

  Future<void> _pickAccount() async {
    final all = await ref.read(requestAccountsProvider.future);
    final list = _advance ? all.where((a) => '${a['code']}'.startsWith('141')).toList() : all;
    if (!mounted) return;
    final v = await showModalBottomSheet<String>(
      context: context,
      isScrollControlled: true,
      builder: (c) => _SearchSheet(
        title: _advance ? 'TK tạm ứng' : 'TK đối ứng',
        items: [for (final a in list) (value: '${a['code']}', title: '${a['code']}', subtitle: '${a['name']}')],
      ),
    );
    if (v != null) setState(() => _account = v);
  }

  Future<void> _pickPartner() async {
    final p = await showModalBottomSheet<Map<String, dynamic>>(
      context: context,
      isScrollControlled: true,
      builder: (c) => PartnerPickerSheet(employees: _advance),
    );
    if (p != null) {
      setState(() {
        _partnerId = (p['id'] as num).toInt();
        _partnerLabel = '${p['code']} - ${p['name']}';
      });
    }
  }

  Future<void> _addPhoto() async {
    final p = await pickPhoto(context);
    if (p != null) setState(() => _photos.add(p));
  }

  Future<void> _save({required bool submit}) async {
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      if (_amountValue <= 0) throw 'Nhập số tiền.';
      if (_reason.text.trim().isEmpty) throw _advance ? 'Ghi lý do tạm ứng.' : 'Ghi lý do thu / chi.';
      if (_account.isEmpty) throw 'Chọn TK tạm ứng (141…).';
      if (_advance && _partnerId == null) throw 'Chọn nhân viên nhận tạm ứng.';
      final api = ref.read(apiProvider);
      final res = await api.post<Map<String, dynamic>>('/cash-requests', {
        'id': _r?['id'],
        'kind': _kind,
        'request_date': isoDate(_date),
        'due_date': _due == null ? null : isoDate(_due!),
        'partner_id': _partnerId,
        'requester': _requester.text.trim().isEmpty ? null : _requester.text.trim(),
        'account': _account,
        'amount': _amountValue,
        'reason': _reason.text.trim(),
        'stat_code_id': _r?['stat_code_id'],
        'job_id': _r?['job_id'],
        'expense_item_id': _r?['expense_item_id'],
      });
      final id = (res['id'] as num).toInt();
      final failed = <String>[];
      for (final p in List.of(_photos)) {
        try {
          await api.upload('/cash-requests/$id/attachments', p.bytes, p.name);
          _photos.remove(p);
        } catch (e) {
          failed.add('${p.name}: $e');
        }
      }
      if (submit && res['submitted'] != true) await api.post('/cash-requests/$id/submit', {});
      if (!mounted) return;
      toast(context, failed.isNotEmpty
          ? 'Đã lưu đề nghị, nhưng chưa đính kèm được: ${failed.join('; ')}'
          : (submit || res['submitted'] == true ? 'Đã lưu và gửi duyệt.' : 'Đã lưu nháp.'), error: failed.isNotEmpty);
      ref.invalidate(myRequestsProvider);
      Navigator.pop(context, id);
    } catch (e) {
      if (mounted) setState(() => _error = '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final tt = Theme.of(context).textTheme;
    final receipt = _kind == 'receipt';
    return Scaffold(
      appBar: AppBar(title: Text(_r?['id'] != null ? 'Sửa đề nghị ${_r!['request_no'] ?? ''}' : (_advance ? 'Đề nghị tạm ứng' : 'Lập đề nghị'))),
      body: ListView(padding: const EdgeInsets.only(top: 4, bottom: 16), children: [
        if (!_advance)
          Padding(
          padding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
          child: SegmentedButton<String>(
            segments: const [
              ButtonSegment(value: 'payment', label: Text('Đề nghị chi'), icon: Icon(Icons.north_east)),
              ButtonSegment(value: 'receipt', label: Text('Đề nghị thu'), icon: Icon(Icons.south_west)),
            ],
            selected: {_kind},
            onSelectionChanged: (x) => setState(() {
              // Đổi loại khi TK còn mặc định thì đổi TK mặc định theo (như web).
              if (_account == (_kind == 'payment' ? '331' : '131')) _account = x.first == 'payment' ? '331' : '131';
              _kind = x.first;
            }),
          ),
        ),
        Panel(
          child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            Text('Số tiền', style: tt.labelLarge?.copyWith(color: cs.onSurfaceVariant)),
            TextField(
              key: const Key('req-amount'),
              controller: _amount,
              keyboardType: TextInputType.number,
              inputFormatters: [FilteringTextInputFormatter.digitsOnly, _MoneyFormatter()],
              decoration: const InputDecoration(
                hintText: '0',
                suffixText: 'đ',
                filled: false,
                border: InputBorder.none,
                enabledBorder: InputBorder.none,
                focusedBorder: InputBorder.none,
                contentPadding: EdgeInsets.symmetric(vertical: 6),
              ),
              style: TextStyle(fontSize: 30, fontWeight: FontWeight.w800, color: receipt ? Brand.inflow : Brand.outflow),
            ),
            const Divider(height: 8),
            const SizedBox(height: 10),
            TextField(
              key: const Key('req-reason'),
              controller: _reason,
              maxLines: 3,
              minLines: 2,
              maxLength: 500,
              decoration: InputDecoration(labelText: _advance ? 'Lý do tạm ứng' : 'Lý do thu / chi', alignLabelWithHint: true, counterText: ''),
            ),
            const SizedBox(height: 12),
            Row(children: [
              Expanded(child: _field('Ngày đề nghị', date(_date), null, () => _pickDate(false))),
              const SizedBox(width: 12),
              Expanded(
                child: _field('Hạn thanh toán', _due == null ? 'Không' : date(_due), null, () => _pickDate(true),
                    onClear: _due == null ? null : () => setState(() => _due = null)),
              ),
            ]),
          ]),
        ),
        Panel(
          child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            _field(_advance ? 'Người nhận tạm ứng (nhân viên)' : 'Đối tượng',
                _partnerLabel ?? (_advance ? 'Chọn nhân viên' : 'Chọn (bắt buộc nếu TK theo dõi đối tượng)'),
                _advance ? Icons.badge_outlined : Icons.business_outlined, _pickPartner,
                onClear: _partnerId == null ? null : () => setState(() {
                      _partnerId = null;
                      _partnerLabel = null;
                    })),
            const SizedBox(height: 12),
            _field(_advance ? 'TK tạm ứng' : 'TK đối ứng', _account.isEmpty ? 'Chọn' : _account, Icons.account_tree_outlined, _pickAccount),
            const SizedBox(height: 12),
            TextField(controller: _requester, decoration: const InputDecoration(labelText: 'Người đề nghị', prefixIcon: Icon(Icons.person_outline))),
          ]),
        ),
        Panel(
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text('Ảnh chứng từ (${_photos.length})', style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
            const SizedBox(height: 4),
            Text('Hoá đơn, biên nhận… ảnh tự thu nhỏ trước khi gửi.', style: tt.bodySmall),
            const SizedBox(height: 10),
            Wrap(spacing: 8, runSpacing: 8, children: [
              for (final p in _photos)
                Stack(children: [
                  ClipRRect(borderRadius: BorderRadius.circular(12), child: Image.memory(p.bytes, width: 88, height: 88, fit: BoxFit.cover)),
                  Positioned(
                    right: 0,
                    top: 0,
                    child: IconButton.filledTonal(
                      visualDensity: VisualDensity.compact,
                      tooltip: 'Bỏ ảnh',
                      icon: const Icon(Icons.close, size: 16),
                      onPressed: () => setState(() => _photos.remove(p)),
                    ),
                  ),
                ]),
              Semantics(
                button: true,
                label: 'Chụp / chọn ảnh',
                child: InkWell(
                  key: const Key('req-photo'),
                  borderRadius: BorderRadius.circular(12),
                  onTap: _busy ? null : _addPhoto,
                  child: Container(
                    width: 88,
                    height: 88,
                    decoration: BoxDecoration(
                      color: Brand.green.withValues(alpha: .06),
                      borderRadius: BorderRadius.circular(12),
                      border: Border.all(color: Brand.green.withValues(alpha: .4)),
                    ),
                    child: const Column(mainAxisAlignment: MainAxisAlignment.center, children: [
                      Icon(Icons.add_a_photo_outlined, color: Brand.green),
                      SizedBox(height: 4),
                      Text('Chụp / chọn', style: TextStyle(fontSize: 12, color: Brand.green)),
                    ]),
                  ),
                ),
              ),
            ]),
            if (_r != null) const Padding(padding: EdgeInsets.only(top: 8), child: Text('Ảnh đã đính kèm trước đó xem ở màn chi tiết đề nghị.', style: TextStyle(fontSize: 12))),
          ]),
        ),
        if (_error != null)
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
            child: Container(
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(color: cs.errorContainer, borderRadius: BorderRadius.circular(12)),
              child: Text(_error!, style: TextStyle(color: cs.onErrorContainer)),
            ),
          ),
      ]),
      bottomNavigationBar: Material(
        elevation: 6,
        color: Theme.of(context).brightness == Brightness.dark ? cs.surfaceContainer : Colors.white,
        child: SafeArea(
          child: Padding(
            padding: const EdgeInsets.fromLTRB(16, 10, 16, 10),
            child: Row(children: [
              Expanded(
                child: OutlinedButton(
                  key: const Key('req-draft'),
                  onPressed: _busy ? null : () => _save(submit: false),
                  child: const Text('Lưu nháp'),
                ),
              ),
              const SizedBox(width: 12),
              Expanded(
                flex: 2,
                child: FilledButton.icon(
                  key: const Key('req-submit'),
                  onPressed: _busy ? null : () => _save(submit: true),
                  icon: _busy ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.send),
                  label: const Text('Lưu và gửi duyệt'),
                ),
              ),
            ]),
          ),
        ),
      ),
    );
  }

  Widget _field(String label, String value, IconData? icon, VoidCallback onTap, {VoidCallback? onClear}) => InkWell(
        onTap: _busy ? null : onTap,
        child: InputDecorator(
          decoration: InputDecoration(
            labelText: label,
            prefixIcon: icon == null ? null : Icon(icon),
            suffixIcon: onClear == null ? null : IconButton(tooltip: 'Bỏ chọn', icon: const Icon(Icons.clear), onPressed: onClear),
          ),
          child: Text(value, overflow: TextOverflow.ellipsis),
        ),
      );
}

/// 1234567 → 1.234.567 khi gõ.
class _MoneyFormatter extends TextInputFormatter {
  @override
  TextEditingValue formatEditUpdate(TextEditingValue oldValue, TextEditingValue newValue) {
    final digits = newValue.text.replaceAll(RegExp(r'[^0-9]'), '');
    if (digits.isEmpty) return const TextEditingValue();
    final t = money(int.parse(digits.length > 15 ? digits.substring(0, 15) : digits));
    return TextEditingValue(text: t, selection: TextSelection.collapsed(offset: t.length));
  }
}

/// Danh sách chọn có ô tìm.
class _SearchSheet extends StatefulWidget {
  const _SearchSheet({required this.title, required this.items});
  final String title;
  final List<({String value, String title, String subtitle})> items;

  @override
  State<_SearchSheet> createState() => _SearchSheetState();
}

class _SearchSheetState extends State<_SearchSheet> {
  var _q = '';

  @override
  Widget build(BuildContext context) {
    final q = _q.toLowerCase();
    final list = widget.items.where((i) => q.isEmpty || i.title.toLowerCase().contains(q) || i.subtitle.toLowerCase().contains(q)).take(200).toList();
    return SafeArea(
      child: SizedBox(
        height: MediaQuery.sizeOf(context).height * .8,
        child: Column(children: [
          Padding(
            padding: const EdgeInsets.all(12),
            child: TextField(
              autofocus: true,
              decoration: InputDecoration(labelText: 'Tìm ${widget.title}', prefixIcon: const Icon(Icons.search)),
              onChanged: (v) => setState(() => _q = v.trim()),
            ),
          ),
          Expanded(
            child: ListView.builder(
              itemCount: list.length,
              itemBuilder: (_, i) => ListTile(
                title: Text(list[i].title),
                subtitle: Text(list[i].subtitle),
                onTap: () => Navigator.pop(context, list[i].value),
              ),
            ),
          ),
        ]),
      ),
    );
  }
}
