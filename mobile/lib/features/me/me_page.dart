import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:package_info_plus/package_info_plus.dart';

import '../../core/config.dart';
import '../../core/lock.dart';
import '../../core/push.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../auth/company_page.dart';

final _lockProvider = FutureProvider<(bool supported, bool on)>((ref) async => (await AppLock.supported(), await AppLock.enabled()));
final _versionProvider = FutureProvider<String>((ref) async {
  final i = await PackageInfo.fromPlatform();
  return '${i.version} (${i.buildNumber})';
});

/// Chọn đơn vị làm việc (bảng trượt từ dưới) — dùng ở trang chủ và mục Tôi.
void showCompanySheet(BuildContext context, WidgetRef ref) {
  final s = ref.read(sessionProvider);
  if (s == null || s.companies.length < 2) return;
  showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    builder: (c) => SafeArea(
      child: ConstrainedBox(
        constraints: BoxConstraints(maxHeight: MediaQuery.sizeOf(context).height * .7),
        child: Column(mainAxisSize: MainAxisSize.min, children: [
          Text('Đơn vị làm việc', style: Theme.of(context).textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
          const SizedBox(height: 8),
          Flexible(
            child: CompanyList(
              companies: s.companies,
              selected: s.companyId,
              onPick: (co) {
                ref.read(sessionProvider.notifier).selectCompany(co.id);
                Navigator.pop(c);
              },
            ),
          ),
        ]),
      ),
    ),
  );
}

/// Mục Tôi: tài khoản, đổi đơn vị, uỷ quyền duyệt, khoá vân tay / khuôn mặt, thông báo đẩy, hướng dẫn, đăng xuất.
class MePage extends ConsumerWidget {
  const MePage({super.key});

  Future<void> _logout(BuildContext context, WidgetRef ref) async {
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
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    // Vừa đăng xuất: màn còn vẽ một nhịp trước khi chuyển về đăng nhập.
    if (s == null) return const SizedBox.shrink();
    final lock = ref.watch(_lockProvider).value;
    final tt = Theme.of(context).textTheme;
    final cs = Theme.of(context).colorScheme;
    Widget row(IconData icon, Color color, String title, {String? subtitle, Widget? trailing, VoidCallback? onTap, Key? key}) => ListTile(
          key: key,
          leading: IconDot(icon, color: color, size: 36),
          title: Text(title, style: const TextStyle(fontWeight: FontWeight.w600)),
          subtitle: subtitle == null ? null : Text(subtitle),
          trailing: trailing ?? (onTap != null ? const Icon(Icons.chevron_right) : null),
          onTap: onTap,
        );
    return Scaffold(
      body: ListView(padding: const EdgeInsets.only(bottom: 32), children: [
        BrandHeader(
          bottomSpace: 28,
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            const Text('Tôi', style: TextStyle(color: Colors.white, fontSize: 20, fontWeight: FontWeight.w700)),
            const SizedBox(height: 16),
            Row(children: [
              CircleAvatar(
                radius: 30,
                backgroundColor: Colors.white,
                child: Text(initials(s.fullName), style: const TextStyle(color: Brand.green, fontSize: 24, fontWeight: FontWeight.w800)),
              ),
              const SizedBox(width: 14),
              Expanded(
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Text(s.fullName, style: const TextStyle(color: Colors.white, fontSize: 19, fontWeight: FontWeight.w700)),
                  const SizedBox(height: 2),
                  Text('${s.username}${s.isAdmin ? ' · Quản trị hệ thống' : ''}', style: const TextStyle(color: Colors.white70)),
                  Text(s.company?.name ?? '', maxLines: 1, overflow: TextOverflow.ellipsis, style: const TextStyle(color: Colors.white70)),
                ]),
              ),
            ]),
          ]),
        ),
        const SizedBox(height: 16),
        const GroupTitle('Công việc'),
        Panel(
          padding: const EdgeInsets.symmetric(vertical: 6),
          child: Column(children: [
            row(Icons.apartment_outlined, Brand.blue, 'Đơn vị làm việc',
                key: const Key('me-company'),
                subtitle: s.company?.name ?? '',
                trailing: s.companies.length > 1 ? null : const SizedBox.shrink(),
                onTap: s.companies.length > 1 ? () => showCompanySheet(context, ref) : null),
            if (s.can(Perm.voucherView))
              row(Icons.swap_horiz, Brand.purple, 'Uỷ quyền duyệt khi vắng', subtitle: 'Người duyệt thay trong khoảng ngày', onTap: () => context.go('/me/delegations')),
          ]),
        ),
        const GroupTitle('Bảo mật, thông báo'),
        Panel(
          padding: const EdgeInsets.symmetric(vertical: 6),
          child: Column(children: [
            if (lock != null && lock.$1)
              row(Icons.fingerprint, Brand.green, 'Khoá bằng vân tay / khuôn mặt',
                  subtitle: 'Hỏi khi mở app và khi quay lại sau 2 phút',
                  trailing: Switch(
                    value: lock.$2,
                    onChanged: (on) async {
                      // Bật: xác nhận một lần để chắc máy dùng được.
                      if (on && !await AppLock.unlock()) return;
                      await AppLock.setEnabled(on);
                      ref.invalidate(_lockProvider);
                    },
                  )),
            row(Icons.notifications_active_outlined, Brand.orange, 'Thông báo đẩy',
                subtitle: PushService.configured
                    ? 'Đã bật — báo chứng từ chờ duyệt, kết quả duyệt cả khi app đóng'
                    : 'Bản này chưa cấu hình thông báo đẩy — xem chuông ở trang chủ'),
          ]),
        ),
        const GroupTitle('Hỗ trợ'),
        Panel(
          padding: const EdgeInsets.symmetric(vertical: 6),
          child: Column(children: [
            row(Icons.help_outline, Brand.teal, 'Hướng dẫn sử dụng', onTap: () => context.go('/me/help')),
            row(Icons.info_outline, Brand.brown, 'Phiên bản ${ref.watch(_versionProvider).value ?? ''}', subtitle: AppConfig.server),
          ]),
        ),
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 8, 16, 0),
          child: OutlinedButton.icon(
            key: const Key('me-logout'),
            onPressed: () => _logout(context, ref),
            icon: const Icon(Icons.logout),
            label: const Text('Đăng xuất'),
            style: OutlinedButton.styleFrom(foregroundColor: cs.error, side: BorderSide(color: cs.error.withValues(alpha: .5))),
          ),
        ),
        Padding(
          padding: const EdgeInsets.all(16),
          child: Text(AppConfig.appName, textAlign: TextAlign.center, style: tt.bodySmall),
        ),
      ]),
    );
  }
}
