import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/format.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';
import '../home/home_page.dart';
import 'request_form_page.dart';

/// Đề nghị thu / chi: `true` = do chính mình lập, `false` = cả đơn vị (trong phạm vi dữ liệu).
final myRequestsProvider = FutureProvider.family<List<Map<String, dynamic>>, bool>((ref, mine) async {
  watchCompany(ref);
  final r = await ref.read(apiProvider).get<List<dynamic>>('/cash-requests', {'mine': mine ? 'true' : null});
  return r.cast<Map<String, dynamic>>();
});

/// Mục Đề nghị: lập đề nghị chi (tạm ứng, thanh toán…) / đề nghị thu, chụp hoá đơn đính kèm, gửi duyệt, theo dõi trạng thái.
class RequestsPage extends ConsumerStatefulWidget {
  const RequestsPage({super.key});

  @override
  ConsumerState<RequestsPage> createState() => _RequestsPageState();
}

class _RequestsPageState extends ConsumerState<RequestsPage> {
  var _mine = true;

  @override
  Widget build(BuildContext context) {
    final s = ref.watch(sessionProvider);
    // Vừa đăng xuất: màn còn vẽ một nhịp trước khi chuyển về đăng nhập.
    if (s == null) return const SizedBox.shrink();
    if (!s.can(Perm.voucherView)) {
      return Scaffold(
        appBar: AppBar(title: const Text('Đề nghị thu / chi')),
        body: const Center(child: Padding(padding: EdgeInsets.all(24), child: Text('Tài khoản chưa có quyền xem chứng từ.'))),
      );
    }
    final v = ref.watch(myRequestsProvider(_mine));
    return Scaffold(
      appBar: AppBar(
        title: const Text('Đề nghị thu / chi'),
        bottom: PreferredSize(
          preferredSize: const Size.fromHeight(52),
          child: Padding(
            padding: const EdgeInsets.only(bottom: 8),
            child: SegmentedButton<bool>(
              segments: const [
                ButtonSegment(value: true, label: Text('Của tôi'), icon: Icon(Icons.person_outline)),
                ButtonSegment(value: false, label: Text('Cả đơn vị'), icon: Icon(Icons.groups_outlined)),
              ],
              selected: {_mine},
              onSelectionChanged: (x) => setState(() => _mine = x.first),
            ),
          ),
        ),
      ),
      floatingActionButton: s.can(Perm.voucherEdit)
          ? FloatingActionButton.extended(
              key: const Key('req-new'),
              onPressed: () async {
                final id = await openRequestForm(context);
                ref.invalidate(myRequestsProvider);
                if (id != null && context.mounted) context.push('/doc/cash_request/$id');
              },
              icon: const Icon(Icons.add),
              label: const Text('Lập đề nghị'),
            )
          : null,
      body: RefreshIndicator(
        onRefresh: () async {
          ref.invalidate(myRequestsProvider(_mine));
          await ref.read(myRequestsProvider(_mine).future).catchError((_) => <Map<String, dynamic>>[]);
        },
        child: AsyncBody(
          value: v,
          onRetry: () => ref.invalidate(myRequestsProvider(_mine)),
          data: (rows) => rows.isEmpty
              ? const EmptyView(text: 'Chưa có đề nghị.', icon: Icons.request_quote_outlined)
              : ListView.builder(
                  padding: const EdgeInsets.only(top: 4, bottom: 88),
                  itemCount: rows.length,
                  itemBuilder: (_, i) => _RequestTile(r: rows[i]),
                ),
        ),
      ),
    );
  }
}

class _RequestTile extends StatelessWidget {
  const _RequestTile({required this.r});
  final Map<String, dynamic> r;

  @override
  Widget build(BuildContext context) {
    final tt = Theme.of(context).textTheme;
    final cs = Theme.of(context).colorScheme;
    final receipt = r['kind'] == 'receipt';
    final (icon, color) = docVisual('cash_request', receipt ? 'receipt' : 'payment');
    final pendingStep = r['approval_id'] != null
        ? 'Chờ ${r['approval_step'] ?? 'duyệt'}${(r['approval_levels'] as num? ?? 1) > 1 ? ' (cấp ${r['approval_level']}/${r['approval_levels']})' : ''}: ${r['approval_approver'] ?? ''}'
        : null;
    return Panel(
      padding: const EdgeInsets.all(14),
      onTap: () => context.push('/doc/cash_request/${r['id']}'),
      child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
        IconDot(icon, color: color),
        const SizedBox(width: 12),
        Expanded(
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Row(children: [
              Expanded(child: Text('${r['request_no']}', style: tt.titleSmall?.copyWith(fontWeight: FontWeight.w700))),
              AmountText(moneyVnd(r['amount']), inflow: receipt),
            ]),
            Text('${receipt ? 'Đề nghị thu' : 'Đề nghị chi'} · ${date(r['request_date'])}', style: tt.bodySmall),
            const SizedBox(height: 4),
            Text('${r['reason'] ?? ''}', maxLines: 2, overflow: TextOverflow.ellipsis),
            if (r['partner_name'] != null) Text('${r['partner_name']}', style: tt.bodySmall?.copyWith(color: cs.onSurfaceVariant)),
            const SizedBox(height: 8),
            Wrap(spacing: 8, runSpacing: 6, crossAxisAlignment: WrapCrossAlignment.center, children: [
              StatusChip(r['status'] as String?),
              if ((r['file_count'] as num? ?? 0) > 0)
                Row(mainAxisSize: MainAxisSize.min, children: [const Icon(Icons.attach_file, size: 14), Text('${r['file_count']}', style: tt.bodySmall)]),
              if (r['voucher_no'] != null) Text('Phiếu ${r['voucher_no']}', style: tt.bodySmall),
            ]),
            if (pendingStep != null) Padding(padding: const EdgeInsets.only(top: 6), child: Text(pendingStep, style: tt.bodySmall)),
          ]),
        ),
      ]),
    );
  }
}
