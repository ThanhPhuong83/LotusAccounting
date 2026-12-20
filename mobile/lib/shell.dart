import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import 'app.dart';
import 'core/push.dart';
import 'core/session.dart';
import 'features/approvals/approvals_page.dart';
import 'features/home/home_page.dart';

/// Khung chính: các thẻ Trang chủ, Duyệt, Báo cáo (khi có quyền xem báo cáo), Chức năng, Tôi — thanh dưới trên điện thoại, cột trái trên màn rộng (Web ESS trên máy tính).
class Shell extends ConsumerStatefulWidget {
  const Shell({super.key, required this.nav});
  final StatefulNavigationShell nav;

  @override
  ConsumerState<Shell> createState() => _ShellState();
}

class _ShellState extends ConsumerState<Shell> {
  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) => _startPush());
  }

  Future<void> _startPush() async {
    if (!PushService.configured) return;
    await PushService.instance.start(ref.read(apiProvider), onMessage: _onMessage, onOpen: _open);
  }

  /// Có thông báo khi đang mở app: tải lại danh sách, hiện thanh báo có nút Xem.
  void _onMessage(RemoteMessage m) {
    ref.invalidate(approvalsProvider);
    ref.invalidate(notificationsProvider);
    final n = m.notification;
    if (n == null) return;
    messengerKey.currentState?.showSnackBar(
      SnackBar(
        behavior: SnackBarBehavior.floating,
        content: Text([n.title, n.body].whereType<String>().join('\n')),
        action: SnackBarAction(label: 'Xem', onPressed: () => _open(m.data)),
      ),
    );
  }

  /// Bấm thông báo: chuyển đúng đơn vị rồi mở chứng từ (hoặc danh sách chờ duyệt).
  Future<void> _open(Map<String, dynamic> data) async {
    final cid = int.tryParse('${data['company_id'] ?? ''}');
    final s = ref.read(sessionProvider);
    if (s == null) return;
    if (cid != null && cid != s.companyId && s.companies.any((c) => c.id == cid)) {
      await ref.read(sessionProvider.notifier).selectCompany(cid);
    }
    if (!mounted) return;
    final kind = data['doc_kind'];
    final id = data['doc_id'];
    if (kind != null && id != null) {
      context.push('/doc/$kind/$id');
    } else {
      context.go('/approvals');
    }
  }

  /// Thẻ theo thứ tự nhánh trong router.dart.
  static const _items = [
    (Icons.home_outlined, Icons.home, 'Trang chủ'),
    (Icons.fact_check_outlined, Icons.fact_check, 'Duyệt'),
    (Icons.insights_outlined, Icons.insights, 'Báo cáo'),
    (Icons.apps_outlined, Icons.apps, 'Chức năng'),
    (Icons.person_outline, Icons.person, 'Tôi'),
  ];
  static const _reportsBranch = 2;

  @override
  Widget build(BuildContext context) {
    final pending = ref.watch(approvalsProvider('mine')).value?.length ?? 0;
    final canReport = ref.watch(sessionProvider.select((s) => s?.can(Perm.reportView) ?? false));
    // Thẻ hiện ra (chỉ số nhánh); không có quyền xem báo cáo thì ẩn thẻ Báo cáo.
    final shown = [
      for (var i = 0; i < _items.length; i++)
        if (i != _reportsBranch || canReport) i,
    ];
    final sel = shown.indexOf(widget.nav.currentIndex).clamp(0, shown.length - 1);
    Widget icon(int i, bool on) {
      final ic = Icon(on ? _items[i].$2 : _items[i].$1);
      return i == 1 && pending > 0 ? Badge(label: Text(pending > 99 ? '99+' : '$pending'), child: ic) : ic;
    }

    void go(int pos) {
      final i = shown[pos];
      widget.nav.goBranch(i, initialLocation: i == widget.nav.currentIndex);
    }

    final wide = MediaQuery.sizeOf(context).width >= 840;
    if (wide) {
      return Scaffold(
        body: Row(
          children: [
            NavigationRail(
              selectedIndex: sel,
              onDestinationSelected: go,
              labelType: NavigationRailLabelType.all,
              leading: Padding(padding: const EdgeInsets.symmetric(vertical: 12), child: Image.asset('assets/images/logo.png', width: 40)),
              destinations: [for (final i in shown) NavigationRailDestination(icon: icon(i, false), selectedIcon: icon(i, true), label: Text(_items[i].$3))],
            ),
            const VerticalDivider(width: 1),
            Expanded(
              child: Align(
                alignment: Alignment.topCenter,
                child: ConstrainedBox(constraints: const BoxConstraints(maxWidth: 960), child: widget.nav),
              ),
            ),
          ],
        ),
      );
    }
    return Scaffold(
      body: widget.nav,
      bottomNavigationBar: NavigationBar(
        selectedIndex: sel,
        onDestinationSelected: go,
        destinations: [for (final i in shown) NavigationDestination(icon: icon(i, false), selectedIcon: icon(i, true), label: _items[i].$3)],
      ),
    );
  }
}
