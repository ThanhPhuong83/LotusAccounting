import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/format.dart';
import '../../core/session.dart';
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
    Navigator.of(context).push<int>(MaterialPageRoute(fullscreenDialog: true, builder: (_) => RequestFormPage(initial: initial)));

/// Lập / sửa đề nghị thu / chi (cùng nội dung màn Đề nghị thu / chi trên web) + chụp ảnh chứng từ đính kèm, lưu xong gửi duyệt luôn.
class RequestFormPage extends ConsumerStatefulWidget {
  const RequestFormPage({super.key, this.initial});

  /// Đề nghị nháp / bị từ chối đang sửa (dòng của danh sách đề nghị).
  final Map<String, dynamic>? initial;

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
    _account = (r?['account'] as String?) ?? (_kind == 'payment' ? '331' : '131');
    _amount = TextEditingController(text: r == null ? '' : money(r['amount']));
    _reason = TextEditingController(text: r?['reason'] as String? ?? '');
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
    final list = await ref.read(requestAccountsProvider.future);
    if (!mounted) return;
    final v = await showModalBottomSheet<String>(
      context: context,
      isScrollControlled: true,
      builder: (c) => _SearchSheet(
        title: 'TK đối ứng',
        items: [for (final a in list) (value: '${a['code']}', title: '${a['code']}', subtitle: '${a['name']}')],
      ),
    );
    if (v != null) setState(() => _account = v);
  }

  Future<void> _pickPartner() async {
    final p = await showModalBottomSheet<Map<String, dynamic>>(
      context: context,
      isScrollControlled: true,
      builder: (c) => const PartnerPickerSheet(),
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
      if (_reason.text.trim().isEmpty) throw 'Ghi lý do thu / chi.';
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
    return Scaffold(
      appBar: AppBar(title: Text(_r == null ? 'Lập đề nghị' : 'Sửa đề nghị ${_r!['request_no'] ?? ''}')),
      body: ListView(padding: const EdgeInsets.all(16), children: [
        SegmentedButton<String>(
          segments: const [
            ButtonSegment(value: 'payment', label: Text('Đề nghị chi'), icon: Icon(Icons.call_made)),
            ButtonSegment(value: 'receipt', label: Text('Đề nghị thu'), icon: Icon(Icons.call_received)),
          ],
          selected: {_kind},
          onSelectionChanged: (x) => setState(() {
            // Đổi loại khi TK còn mặc định thì đổi TK mặc định theo (như web).
            if (_account == (_kind == 'payment' ? '331' : '131')) _account = x.first == 'payment' ? '331' : '131';
            _kind = x.first;
          }),
        ),
        const SizedBox(height: 16),
        TextField(
          key: const Key('req-amount'),
          controller: _amount,
          keyboardType: TextInputType.number,
          inputFormatters: [FilteringTextInputFormatter.digitsOnly, _MoneyFormatter()],
          decoration: const InputDecoration(labelText: 'Số tiền (đ)', prefixIcon: Icon(Icons.payments_outlined)),
          style: const TextStyle(fontSize: 20, fontWeight: FontWeight.w700),
        ),
        const SizedBox(height: 12),
        TextField(
          key: const Key('req-reason'),
          controller: _reason,
          maxLines: 3,
          maxLength: 500,
          decoration: const InputDecoration(labelText: 'Lý do thu / chi'),
        ),
        Row(children: [
          Expanded(child: _field('Ngày đề nghị', date(_date), Icons.event, () => _pickDate(false))),
          const SizedBox(width: 12),
          Expanded(
            child: _field('Hạn thanh toán', _due == null ? 'Không' : date(_due), Icons.event_available, () => _pickDate(true),
                onClear: _due == null ? null : () => setState(() => _due = null)),
          ),
        ]),
        const SizedBox(height: 12),
        _field('Đối tượng', _partnerLabel ?? 'Chọn (bắt buộc nếu TK theo dõi đối tượng)', Icons.business_outlined, _pickPartner,
            onClear: _partnerId == null ? null : () => setState(() {
                  _partnerId = null;
                  _partnerLabel = null;
                })),
        const SizedBox(height: 12),
        _field('TK đối ứng', _account, Icons.account_tree_outlined, _pickAccount),
        const SizedBox(height: 12),
        TextField(controller: _requester, decoration: const InputDecoration(labelText: 'Người đề nghị', prefixIcon: Icon(Icons.person_outline))),
        const SizedBox(height: 16),
        Row(children: [
          Expanded(child: Text('Ảnh chứng từ (${_photos.length})', style: Theme.of(context).textTheme.titleSmall)),
          TextButton.icon(key: const Key('req-photo'), onPressed: _busy ? null : _addPhoto, icon: const Icon(Icons.add_a_photo_outlined), label: const Text('Chụp / chọn ảnh')),
        ]),
        if (_photos.isNotEmpty)
          SizedBox(
            height: 96,
            child: ListView(scrollDirection: Axis.horizontal, children: [
              for (final p in _photos)
                Padding(
                  padding: const EdgeInsets.only(right: 8),
                  child: Stack(children: [
                    ClipRRect(borderRadius: BorderRadius.circular(8), child: Image.memory(p.bytes, width: 96, height: 96, fit: BoxFit.cover)),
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
                ),
            ]),
          ),
        if (_r != null) const Text('Ảnh đã đính kèm trước đó xem ở màn chi tiết đề nghị.', style: TextStyle(fontSize: 12)),
        if (_error != null) Padding(padding: const EdgeInsets.only(top: 12), child: Text(_error!, style: TextStyle(color: cs.error))),
        const SizedBox(height: 20),
        FilledButton.icon(
          key: const Key('req-submit'),
          onPressed: _busy ? null : () => _save(submit: true),
          icon: _busy ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.send),
          label: const Text('Lưu và gửi duyệt'),
          style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(48)),
        ),
        const SizedBox(height: 8),
        OutlinedButton(
          key: const Key('req-draft'),
          onPressed: _busy ? null : () => _save(submit: false),
          style: OutlinedButton.styleFrom(minimumSize: const Size.fromHeight(44)),
          child: const Text('Lưu nháp'),
        ),
      ]),
    );
  }

  Widget _field(String label, String value, IconData icon, VoidCallback onTap, {VoidCallback? onClear}) => InkWell(
        onTap: _busy ? null : onTap,
        child: InputDecorator(
          decoration: InputDecoration(
            labelText: label,
            prefixIcon: Icon(icon),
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
