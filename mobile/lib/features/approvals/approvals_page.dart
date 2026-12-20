import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import '../home/home_page.dart';

/// Danh sách duyệt: `mine` = đang chờ chính mình duyệt (kể cả được uỷ quyền), `sent` = mình đã gửi.
final approvalsProvider = FutureProvider.family<List<Map<String, dynamic>>, String>((ref, scope) async {
  watchCompany(ref);
  if (!(ref.read(sessionProvider)?.can(Perm.voucherView) ?? false)) return [];
  final r = await ref.read(apiProvider).get<List<dynamic>>('/approvals', {'scope': scope});
  return r.cast<Map<String, dynamic>>();
});

/// Đường dẫn chi tiết của một lần gửi duyệt.
String docPath(Map<String, dynamic> a) {
  final kind = a['doc_kind'] as String? ?? 'voucher';
  final id = switch (kind) { 'cash_request' => a['cash_request_id'], 'order' => a['order_id'], _ => a['voucher_id'] };
  return '/doc/$kind/$id';
}

void refreshApprovals(WidgetRef ref) {
  ref.invalidate(approvalsProvider);
  ref.invalidate(todoProvider);
  ref.invalidate(notificationsProvider);
}

class ApprovalsPage extends ConsumerStatefulWidget {
  const ApprovalsPage({super.key});

  @override
  ConsumerState<ApprovalsPage> createState() => _ApprovalsPageState();
}

class _ApprovalsPageState extends ConsumerState<ApprovalsPage> {
  final _selected = <int>{};

  Future<void> _batch(bool approve) async {
    final ids = _selected.toList();
    String? note;
    if (!approve) {
      note = await askText(context, title: 'Từ chối ${ids.length} chứng từ', hint: 'Lý do từ chối', required: true, ok: 'Từ chối');
      if (note == null) return;
    } else {
      final ok = await showDialog<bool>(
        context: context,
        builder: (c) => AlertDialog(
          title: Text('Duyệt ${ids.length} chứng từ?'),
          content: const Text('Mỗi chứng từ được duyệt ở cấp bạn đang giữ; chứng từ nào lỗi sẽ được báo riêng.'),
          actions: [
            TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Huỷ')),
            FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Duyệt')),
          ],
        ),
      );
      if (ok != true) return;
    }
    if (!mounted) return;
    await runAction(context, () async {
      final r = await ref.read(apiProvider).post<List<dynamic>>('/approvals/batch', {'ids': ids, 'approve': approve, 'note': note});
      final fails = r.cast<Map<String, dynamic>>().where((x) => x['ok'] != true).toList();
      setState(_selected.clear);
      refreshApprovals(ref);
      if (fails.isNotEmpty) throw '${ids.length - fails.length}/${ids.length} xong. Lỗi: ${fails.map((f) => f['error']).toSet().join('; ')}';
    }, done: approve ? 'Đã duyệt ${ids.length} chứng từ.' : 'Đã từ chối ${ids.length} chứng từ.');
  }

  @override
  Widget build(BuildContext context) {
    final s = ref.watch(sessionProvider);
    // Vừa đăng xuất: màn còn vẽ một nhịp trước khi chuyển về đăng nhập.
    if (s == null) return const SizedBox.shrink();
    if (!s.can(Perm.voucherView)) {
      return Scaffold(
        appBar: AppBar(title: const Text('Duyệt')),
        body: const Center(child: Padding(padding: EdgeInsets.all(24), child: Text('Tài khoản chưa có quyền xem chứng từ.'))),
      );
    }
    final selecting = _selected.isNotEmpty;
    return DefaultTabController(
      length: 2,
      child: Scaffold(
        appBar: AppBar(
          leading: selecting ? IconButton(icon: const Icon(Icons.close), onPressed: () => setState(_selected.clear)) : null,
          title: Text(selecting ? 'Đã chọn ${_selected.length}' : 'Duyệt chứng từ'),
          actions: [
            if (!selecting) IconButton(tooltip: 'Uỷ quyền duyệt', icon: const Icon(Icons.swap_horiz), onPressed: () => context.go('/me/delegations')),
          ],
          bottom: TabBar(
            onTap: (_) => setState(_selected.clear),
            tabs: [
              Tab(text: 'Chờ tôi duyệt (${ref.watch(approvalsProvider('mine')).value?.length ?? '…'})'),
              const Tab(text: 'Tôi đã gửi'),
            ],
          ),
        ),
        body: TabBarView(children: [
          _List(scope: 'mine', selected: _selected, onToggle: (id) => setState(() => _selected.contains(id) ? _selected.remove(id) : _selected.add(id))),
          const _List(scope: 'sent'),
        ]),
        bottomNavigationBar: selecting
            ? Material(elevation: 6, child: SafeArea(
                child: Padding(
                  padding: const EdgeInsets.all(12),
                  child: Row(children: [
                    Expanded(
                      child: OutlinedButton.icon(
                        key: const Key('batch-reject'),
                        onPressed: () => _batch(false),
                        icon: const Icon(Icons.close),
                        label: const Text('Từ chối'),
                        style: OutlinedButton.styleFrom(foregroundColor: Theme.of(context).colorScheme.error, minimumSize: const Size.fromHeight(46)),
                      ),
                    ),
                    const SizedBox(width: 12),
                    Expanded(
                      child: FilledButton.icon(
                        key: const Key('batch-approve'),
                        onPressed: () => _batch(true),
                        icon: const Icon(Icons.check),
                        label: const Text('Duyệt'),
                        style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(46)),
                      ),
                    ),
                  ]),
                ),
              ))
            : null,
      ),
    );
  }
}

class _List extends ConsumerWidget {
  const _List({required this.scope, this.selected, this.onToggle});
  final String scope;
  final Set<int>? selected;
  final void Function(int id)? onToggle;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(approvalsProvider(scope));
    return RefreshIndicator(
      onRefresh: () async {
        ref.invalidate(approvalsProvider(scope));
        await ref.read(approvalsProvider(scope).future).catchError((_) => <Map<String, dynamic>>[]);
      },
      child: AsyncBody(
        value: v,
        onRetry: () => ref.invalidate(approvalsProvider(scope)),
        data: (rows) => rows.isEmpty
            ? EmptyView(text: scope == 'mine' ? 'Không có chứng từ nào chờ bạn duyệt.' : 'Bạn chưa gửi duyệt chứng từ nào.', icon: Icons.task_alt)
            : ListView.builder(
                padding: const EdgeInsets.only(top: 12, bottom: 16),
                itemCount: rows.length,
                itemBuilder: (_, i) {
                  final a = rows[i];
                  final id = (a['id'] as num).toInt();
                  return ApprovalTile(
                    a: a,
                    selected: selected?.contains(id) ?? false,
                    onTap: selected != null && selected!.isNotEmpty ? () => onToggle!(id) : () => context.push(docPath(a)),
                    onLongPress: onToggle == null || a['can_act'] != true ? null : () => onToggle!(id),
                  );
                },
              ),
      ),
    );
  }
}

class ApprovalTile extends StatelessWidget {
  const ApprovalTile({super.key, required this.a, this.selected = false, this.onTap, this.onLongPress});
  final Map<String, dynamic> a;
  final bool selected;
  final VoidCallback? onTap;
  final VoidCallback? onLongPress;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final tt = Theme.of(context).textTheme;
    final status = a['status'] as String?;
    final levels = (a['levels'] as num?)?.toInt() ?? 1;
    final kind = '${a['doc_kind']}';
    final type = a['doc_type'] as String?;
    final (icon, color) = docVisual(kind, type);
    final inflow = kind == 'cash_request' ? type == 'receipt' : null;
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
      child: Material(
        color: selected ? Brand.greenSoft : (Theme.of(context).brightness == Brightness.dark ? cs.surfaceContainer : Colors.white),
        borderRadius: BorderRadius.circular(16),
        elevation: .6,
        shadowColor: Colors.black26,
        child: InkWell(
          borderRadius: BorderRadius.circular(16),
          onTap: onTap,
          onLongPress: onLongPress,
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
              selected ? const IconDot(Icons.check, color: Brand.green) : IconDot(icon, color: color),
              const SizedBox(width: 12),
              Expanded(
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    Expanded(
                      child: Text(docTypeName(kind, type), style: tt.labelMedium?.copyWith(color: cs.onSurfaceVariant)),
                    ),
                    AmountText(moneyVnd(a['current_amount'] ?? a['amount']), inflow: inflow),
                  ]),
                  Text('${a['doc_no'] ?? ''}', style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
                  if ((a['partner_name'] ?? '') != '') Padding(padding: const EdgeInsets.only(top: 2), child: Text('${a['partner_name']}')),
                  if ((a['description'] ?? '') != '')
                    Padding(
                      padding: const EdgeInsets.only(top: 2),
                      child: Text('${a['description']}', maxLines: 2, overflow: TextOverflow.ellipsis, style: TextStyle(color: cs.onSurfaceVariant)),
                    ),
                  const SizedBox(height: 8),
                  Wrap(spacing: 8, runSpacing: 6, crossAxisAlignment: WrapCrossAlignment.center, children: [
                    StatusChip(status),
                    if (status == 'pending' && levels > 1) Text('Cấp ${a['current_level']}/$levels · ${a['step_name'] ?? ''}', style: tt.bodySmall),
                    if (a['overdue'] == true) StatusChip('rejected', label: 'Quá hạn ${money(a['waiting_hours'])} giờ'),
                    if (a['acting_for'] != null) Text('Thay ${a['acting_for']}', style: tt.bodySmall?.copyWith(color: cs.primary)),
                  ]),
                  const SizedBox(height: 6),
                  Row(children: [
                    Icon(Icons.person_outline, size: 14, color: cs.onSurfaceVariant),
                    const SizedBox(width: 4),
                    Expanded(child: Text('${a['submitted_by_name'] ?? ''} · ${dateTime(a['submitted_at'])}', style: tt.bodySmall)),
                  ]),
                  if (status == 'rejected' && a['reject_note'] != null)
                    Padding(padding: const EdgeInsets.only(top: 6), child: Text('Lý do: ${a['reject_note']}', style: TextStyle(color: cs.error))),
                ]),
              ),
            ]),
          ),
        ),
      ),
    );
  }
}
