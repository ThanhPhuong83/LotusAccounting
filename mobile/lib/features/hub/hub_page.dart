import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/session.dart';
import '../../core/ui.dart';
import '../field/field_apps.dart';
import 'registry.dart';

/// Thẻ Chức năng: lưới biểu tượng theo nhóm, chỉ hiện chức năng tài khoản được quyền.
class HubPage extends ConsumerWidget {
  const HubPage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    if (s == null) return const SizedBox.shrink();
    final scope = ref.watch(dataScopeProvider).value;
    final groups = [
      for (final g in featureGroups)
        (g, appFeatures.where((f) => f.group == g && f.visible(s) && (f.screen == null || !screenHidden(scope, f.screen!))).toList()),
    ].where((g) => g.$2.isNotEmpty).toList();
    final cols = MediaQuery.sizeOf(context).width >= 600 ? 6 : 4;
    return Scaffold(
      appBar: AppBar(title: const Text('Chức năng')),
      body: groups.isEmpty
          ? const EmptyState(text: 'Tài khoản chưa được cấp quyền dùng chức năng nào trên app.', icon: Icons.lock_outline)
          : ListView(padding: const EdgeInsets.only(bottom: 24), children: [
              for (final (name, items) in groups) ...[
                GroupTitle(name),
                Panel(
                  padding: const EdgeInsets.fromLTRB(8, 12, 8, 8),
                  child: GridView.count(
                    crossAxisCount: cols,
                    shrinkWrap: true,
                    physics: const NeverScrollableScrollPhysics(),
                    childAspectRatio: .82,
                    children: [
                      for (final f in items)
                        QuickAction(key: Key('hub-${f.id}'), icon: f.icon, label: f.title, color: f.color, onTap: () => f.open(context, ref)),
                    ],
                  ),
                ),
              ],
            ]),
    );
  }
}
