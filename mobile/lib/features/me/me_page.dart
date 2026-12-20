import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:package_info_plus/package_info_plus.dart';

import '../../core/config.dart';
import '../../core/lock.dart';
import '../../core/push.dart';
import '../../core/session.dart';
import '../auth/company_page.dart';

final _lockProvider = FutureProvider<(bool supported, bool on)>((ref) async => (await AppLock.supported(), await AppLock.enabled()));
final _versionProvider = FutureProvider<String>((ref) async {
  final i = await PackageInfo.fromPlatform();
  return '${i.version} (${i.buildNumber})';
});

/// Mục Tôi: tài khoản, đổi đơn vị, uỷ quyền duyệt, khoá vân tay / khuôn mặt, thông báo đẩy, đăng xuất.
class MePage extends ConsumerWidget {
  const MePage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    // Vừa đăng xuất: màn còn vẽ một nhịp trước khi chuyển về đăng nhập.
    if (s == null) return const SizedBox.shrink();
    final lock = ref.watch(_lockProvider).value;
    return Scaffold(
      appBar: AppBar(title: const Text('Tôi')),
      body: ListView(children: [
        ListTile(
          leading: CircleAvatar(child: Text(s.fullName.isEmpty ? '?' : s.fullName.trim().split(' ').last.characters.first.toUpperCase())),
          title: Text(s.fullName, style: const TextStyle(fontWeight: FontWeight.w700)),
          subtitle: Text('${s.username}${s.isAdmin ? ' · Quản trị' : ''}'),
        ),
        const Divider(),
        ListTile(
          key: const Key('me-company'),
          leading: const Icon(Icons.apartment_outlined),
          title: const Text('Đơn vị làm việc'),
          subtitle: Text(s.company?.name ?? ''),
          trailing: s.companies.length > 1 ? const Icon(Icons.chevron_right) : null,
          onTap: s.companies.length < 2
              ? null
              : () => showModalBottomSheet<void>(
                    context: context,
                    builder: (c) => SafeArea(
                      child: CompanyList(
                        companies: s.companies,
                        selected: s.companyId,
                        onPick: (co) {
                          ref.read(sessionProvider.notifier).selectCompany(co.id);
                          Navigator.pop(c);
                        },
                      ),
                    ),
                  ),
        ),
        if (s.can(Perm.voucherView))
          ListTile(
            leading: const Icon(Icons.swap_horiz),
            title: const Text('Uỷ quyền duyệt khi vắng'),
            trailing: const Icon(Icons.chevron_right),
            onTap: () => context.go('/me/delegations'),
          ),
        ListTile(
          leading: const Icon(Icons.help_outline),
          title: const Text('Hướng dẫn sử dụng'),
          trailing: const Icon(Icons.chevron_right),
          onTap: () => context.go('/me/help'),
        ),
        if (lock != null && lock.$1)
          SwitchListTile(
            secondary: const Icon(Icons.fingerprint),
            title: const Text('Khoá bằng vân tay / khuôn mặt'),
            subtitle: const Text('Hỏi khi mở app và khi quay lại sau 2 phút'),
            value: lock.$2,
            onChanged: (on) async {
              // Bật: xác nhận một lần để chắc máy dùng được.
              if (on && !await AppLock.unlock()) return;
              await AppLock.setEnabled(on);
              ref.invalidate(_lockProvider);
            },
          ),
        ListTile(
          leading: const Icon(Icons.notifications_active_outlined),
          title: const Text('Thông báo đẩy'),
          subtitle: Text(PushService.configured
              ? 'Đã bật — báo chứng từ chờ duyệt, kết quả duyệt cả khi app đóng'
              : 'Bản này chưa cấu hình thông báo đẩy — xem chuông ở Tổng quan'),
        ),
        const Divider(),
        ListTile(
          key: const Key('me-logout'),
          leading: Icon(Icons.logout, color: Theme.of(context).colorScheme.error),
          title: Text('Đăng xuất', style: TextStyle(color: Theme.of(context).colorScheme.error)),
          onTap: () async {
            final ok = await showDialog<bool>(
              context: context,
              builder: (c) => AlertDialog(
                title: const Text('Đăng xuất?'),
                content: const Text('Máy này sẽ thôi nhận thông báo của tài khoản.'),
                actions: [
                  TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Huỷ')),
                  FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Đăng xuất')),
                ],
              ),
            );
            if (ok != true) return;
            await AppLock.setEnabled(false);
            await ref.read(sessionProvider.notifier).signOut(beforeLogout: () => PushService.instance.stop(ref.read(apiProvider)));
          },
        ),
        Padding(
          padding: const EdgeInsets.all(16),
          child: Text('${AppConfig.appName} · phiên bản ${ref.watch(_versionProvider).value ?? ''}\n${AppConfig.server}',
              textAlign: TextAlign.center, style: Theme.of(context).textTheme.bodySmall),
        ),
      ]),
    );
  }
}
