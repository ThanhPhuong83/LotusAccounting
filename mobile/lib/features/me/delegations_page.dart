import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/widgets.dart';
import '../home/home_page.dart';

final delegationsProvider = FutureProvider<List<Map<String, dynamic>>>((ref) async {
  watchCompany(ref);
  final r = await ref.read(apiProvider).get<List<dynamic>>('/approval-delegations');
  return r.cast<Map<String, dynamic>>();
});

final _usersProvider = FutureProvider<List<Map<String, dynamic>>>((ref) async {
  watchCompany(ref);
  final r = await ref.read(apiProvider).get<List<dynamic>>('/approval-delegations/users');
  return r.cast<Map<String, dynamic>>();
});

/// Uỷ quyền duyệt khi vắng (như web): trong khoảng ngày, người được uỷ quyền duyệt thay các cấp của mình.
class DelegationsPage extends ConsumerWidget {
  const DelegationsPage({super.key});

  Future<void> _add(BuildContext context, WidgetRef ref) async {
    final me = ref.read(sessionProvider)!.userId;
    final users = (await ref.read(_usersProvider.future)).where((u) => (u['id'] as num).toInt() != me).toList();
    if (!context.mounted) return;
    final r = await showModalBottomSheet<Map<String, dynamic>>(
      context: context,
      isScrollControlled: true,
      builder: (c) => _NewDelegation(users: users),
    );
    if (r == null || !context.mounted) return;
    await runAction(context, () async {
      await ref.read(apiProvider).post('/approval-delegations', r);
      ref.invalidate(delegationsProvider);
    }, done: 'Đã uỷ quyền.');
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final v = ref.watch(delegationsProvider);
    final meSession = ref.watch(sessionProvider);
    // Vừa đăng xuất: màn còn vẽ một nhịp trước khi chuyển về đăng nhập.
    if (meSession == null) return const SizedBox.shrink();
    final me = meSession.userId;
    return Scaffold(
      appBar: AppBar(title: const Text('Uỷ quyền duyệt')),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: () => _add(context, ref),
        icon: const Icon(Icons.add),
        label: const Text('Uỷ quyền'),
      ),
      body: RefreshIndicator(
        onRefresh: () async {
          ref.invalidate(delegationsProvider);
          await ref.read(delegationsProvider.future).catchError((_) => <Map<String, dynamic>>[]);
        },
        child: AsyncBody(
          value: v,
          onRetry: () => ref.invalidate(delegationsProvider),
          data: (rows) => rows.isEmpty
              ? const EmptyView(text: 'Chưa có uỷ quyền nào.', icon: Icons.swap_horiz)
              : ListView(padding: const EdgeInsets.only(bottom: 88), children: [
                  for (final d in rows)
                    Card(
                      child: ListTile(
                        title: Text('${d['user_name']} → ${d['delegate_name']}'),
                        subtitle: Text('${date(d['from_date'])} – ${date(d['to_date'])}${d['note'] != null ? '\n${d['note']}' : ''}'),
                        isThreeLine: d['note'] != null,
                        leading: StatusChip(d['active'] == true ? 'approved' : (d['expired'] == true ? 'cancelled' : 'pending'),
                            label: d['active'] == true ? 'Đang hiệu lực' : (d['expired'] == true ? 'Đã hết' : 'Sắp tới')),
                        trailing: (d['user_id'] as num).toInt() == me && d['expired'] != true
                            ? IconButton(
                                tooltip: 'Huỷ uỷ quyền',
                                icon: const Icon(Icons.delete_outline),
                                onPressed: () => runAction(context, () async {
                                  await ref.read(apiProvider).delete('/approval-delegations/${d['id']}');
                                  ref.invalidate(delegationsProvider);
                                }, done: 'Đã huỷ uỷ quyền.'),
                              )
                            : null,
                      ),
                    ),
                ]),
        ),
      ),
    );
  }
}

class _NewDelegation extends StatefulWidget {
  const _NewDelegation({required this.users});
  final List<Map<String, dynamic>> users;

  @override
  State<_NewDelegation> createState() => _NewDelegationState();
}

class _NewDelegationState extends State<_NewDelegation> {
  int? _to;
  DateTimeRange? _range;
  final _note = TextEditingController();

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Padding(
        padding: EdgeInsets.fromLTRB(16, 16, 16, 16 + MediaQuery.viewInsetsOf(context).bottom),
        child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Text('Uỷ quyền duyệt thay', style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 12),
          DropdownButtonFormField<int>(
            initialValue: _to,
            isExpanded: true,
            decoration: const InputDecoration(labelText: 'Người được uỷ quyền'),
            items: [for (final u in widget.users) DropdownMenuItem(value: (u['id'] as num).toInt(), child: Text('${u['full_name']} (${u['username']})'))],
            onChanged: (v) => setState(() => _to = v),
          ),
          const SizedBox(height: 12),
          OutlinedButton.icon(
            icon: const Icon(Icons.date_range),
            label: Text(_range == null ? 'Chọn từ ngày – đến ngày' : '${date(_range!.start)} – ${date(_range!.end)}'),
            onPressed: () async {
              final now = DateTime.now();
              final r = await showDateRangePicker(context: context, firstDate: DateTime(now.year, now.month, now.day), lastDate: DateTime(now.year + 1, 12, 31));
              if (r != null) setState(() => _range = r);
            },
          ),
          const SizedBox(height: 12),
          TextField(controller: _note, decoration: const InputDecoration(labelText: 'Ghi chú (vd. đi công tác)')),
          const SizedBox(height: 16),
          FilledButton(
            onPressed: _to == null || _range == null
                ? null
                : () => Navigator.pop(context, {
                      'delegate_id': _to,
                      'from_date': isoDate(_range!.start),
                      'to_date': isoDate(_range!.end),
                      'note': _note.text.trim().isEmpty ? null : _note.text.trim(),
                    }),
            child: const Text('Uỷ quyền'),
          ),
        ]),
      );
}
