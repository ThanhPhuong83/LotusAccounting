import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/push.dart';
import '../../core/session.dart';
import '../../core/ui.dart';

/// Chọn đơn vị làm việc (tài khoản được vào nhiều đơn vị). Đổi đơn vị sau ở mục Tôi.
class CompanyPage extends ConsumerWidget {
  const CompanyPage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    final list = s?.companies ?? const <Company>[];
    return Scaffold(
      appBar: AppBar(
        title: const Text('Chọn đơn vị làm việc'),
        actions: [
          TextButton(
            onPressed: () => ref.read(sessionProvider.notifier).signOut(beforeLogout: () => PushService.instance.stop(ref.read(apiProvider))),
            child: const Text('Đăng xuất'),
          ),
        ],
      ),
      body: list.isEmpty
          ? const Center(child: Padding(padding: EdgeInsets.all(24), child: Text('Tài khoản chưa được gán đơn vị nào — liên hệ quản trị hệ thống.')))
          : CompanyList(companies: list, selected: s?.companyId, onPick: (c) => ref.read(sessionProvider.notifier).selectCompany(c.id)),
    );
  }
}

class CompanyList extends StatelessWidget {
  const CompanyList({super.key, required this.companies, required this.selected, required this.onPick});
  final List<Company> companies;
  final int? selected;
  final void Function(Company c) onPick;

  @override
  Widget build(BuildContext context) => ListView(shrinkWrap: true, padding: const EdgeInsets.only(bottom: 12), children: [
        for (final c in companies)
          ListTile(
            leading: Container(
              width: 40,
              height: 40,
              alignment: Alignment.center,
              decoration: BoxDecoration(color: Brand.green.withValues(alpha: .13), borderRadius: BorderRadius.circular(12)),
              child: Text(c.code.isEmpty ? '?' : c.code.substring(0, c.code.length.clamp(0, 3)),
                  style: const TextStyle(color: Brand.green, fontWeight: FontWeight.w800)),
            ),
            title: Text(c.name, style: const TextStyle(fontWeight: FontWeight.w600)),
            subtitle: Text(c.code),
            trailing: c.id == selected ? const Icon(Icons.check_circle, color: Brand.green) : const Icon(Icons.chevron_right),
            onTap: () => onPick(c),
          ),
      ]);
}
