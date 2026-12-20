import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/push.dart';
import '../../core/session.dart';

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
  Widget build(BuildContext context) => ListView(children: [
        for (final c in companies)
          ListTile(
            leading: CircleAvatar(child: Text(c.code.isEmpty ? '?' : c.code.substring(0, c.code.length.clamp(0, 2)))),
            title: Text(c.name),
            subtitle: Text(c.code),
            trailing: c.id == selected ? const Icon(Icons.check_circle) : const Icon(Icons.chevron_right),
            onTap: () => onPick(c),
          ),
      ]);
}
