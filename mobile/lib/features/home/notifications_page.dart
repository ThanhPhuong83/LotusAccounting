import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import 'home_page.dart';

/// Chuông thông báo (như trên web): việc của chính mình (chờ mình duyệt, kết quả duyệt…) và việc của đơn vị. Mở màn là đánh dấu đã đọc.
class NotificationsPage extends ConsumerStatefulWidget {
  const NotificationsPage({super.key});

  @override
  ConsumerState<NotificationsPage> createState() => _NotificationsPageState();
}

class _NotificationsPageState extends ConsumerState<NotificationsPage> {
  var _marked = false;

  Future<void> _markRead(List<Map<String, dynamic>> items) async {
    if (_marked) return;
    _marked = true;
    final unread = items.where((n) => n['unread'] == true).toList();
    if (unread.isEmpty) return;
    try {
      await ref.read(apiProvider).post('/notifications/read', {
        'items': [for (final n in unread) {'key': n['key'], 'count': n['count']}],
      });
    } catch (_) {}
  }

  @override
  Widget build(BuildContext context) {
    final v = ref.watch(notificationsProvider);
    v.whenData((items) => WidgetsBinding.instance.addPostFrameCallback((_) => _markRead(items)));
    return Scaffold(
      appBar: AppBar(title: const Text('Thông báo')),
      body: RefreshIndicator(
        onRefresh: () async {
          _marked = false;
          ref.invalidate(notificationsProvider);
          await ref.read(notificationsProvider.future).catchError((_) => <Map<String, dynamic>>[]);
        },
        child: AsyncBody(
          value: v,
          onRetry: () => ref.invalidate(notificationsProvider),
          data: (items) => items.isEmpty
              ? const EmptyView(text: 'Không có thông báo.', icon: Icons.notifications_none)
              : ListView.builder(
                  padding: const EdgeInsets.only(top: 8, bottom: 16),
                  itemCount: items.length,
                  itemBuilder: (_, i) => _Item(n: items[i]),
                ),
        ),
      ),
    );
  }
}

class _Item extends StatelessWidget {
  const _Item({required this.n});
  final Map<String, dynamic> n;

  @override
  Widget build(BuildContext context) {
    final doc = (n['doc'] as Map?)?.cast<String, dynamic>();
    final unread = n['unread'] == true;
    String? target;
    if (doc != null) {
      final kind = doc['doc_kind'];
      final id = kind == 'order' ? doc['order_id'] : doc['voucher_id'];
      if (id != null && (kind == 'voucher' || kind == 'order')) target = '/doc/$kind/$id';
    }
    final key = '${n['key']}';
    final toApprovals = target == null && (key == 'approvals' || key.startsWith('approval'));
    final sev = n['severity'];
    final color = sev == 'high' ? Brand.red : (sev == 'warn' ? Brand.warn : (n['scope'] == 'me' ? Brand.purple : Brand.green));
    return Card(
      color: unread ? Brand.greenSoft : null,
      child: ListTile(
        contentPadding: const EdgeInsets.symmetric(horizontal: 14, vertical: 6),
        leading: IconDot(
          sev == 'high' ? Icons.error_outline : (n['scope'] == 'me' ? Icons.person_pin_outlined : Icons.business_outlined),
          color: color,
        ),
        title: Text('${n['title'] ?? ''}', style: unread ? const TextStyle(fontWeight: FontWeight.w700) : null),
        subtitle: Text([n['detail'], if (n['at'] != null) dateTime(n['at'])].whereType<Object>().where((x) => '$x'.isNotEmpty).join('\n')),
        isThreeLine: n['detail'] != null && n['at'] != null,
        trailing: target != null || toApprovals ? const Icon(Icons.chevron_right) : null,
        onTap: target != null ? () => context.push(target!) : (toApprovals ? () => context.go('/approvals') : null),
      ),
    );
  }
}
