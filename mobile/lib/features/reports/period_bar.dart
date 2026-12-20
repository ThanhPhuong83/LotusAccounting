import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'period.dart';

/// Chọn kỳ: Ngày / Tuần / Tháng / Quý / Năm + lùi / tới + chạm nhãn để chọn ngày. [onDark]: đặt trên dải màu thương hiệu.
class PeriodBar extends ConsumerWidget {
  const PeriodBar({super.key, this.onDark = false});
  final bool onDark;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final p = ref.watch(reportPeriodProvider);
    final cs = Theme.of(context).colorScheme;
    final fg = onDark ? Colors.white : cs.onSurface;
    void set(ReportPeriod v) => ref.read(reportPeriodProvider.notifier).state = v;

    Future<void> pick() async {
      final now = DateTime.now();
      final d = await showDatePicker(
        context: context,
        initialDate: p.isCurrent ? now : p.start,
        firstDate: DateTime(now.year - 10),
        lastDate: now,
        helpText: 'Chọn ngày trong kỳ cần xem',
      );
      if (d != null) set(ReportPeriod.of(p.kind, d));
    }

    return Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        SingleChildScrollView(
          scrollDirection: Axis.horizontal,
          child: Row(
            children: [
              for (final k in PeriodKind.values)
                Padding(
                  padding: const EdgeInsets.only(right: 6),
                  child: _Pill(
                    key: Key('period-${k.name}'),
                    label: periodKindNames[k]!,
                    selected: p.kind == k,
                    onDark: onDark,
                    onTap: () => set(ReportPeriod.of(k, p.isCurrent ? DateTime.now() : p.end)),
                  ),
                ),
            ],
          ),
        ),
        const SizedBox(height: 6),
        Row(
          children: [
            IconButton(
              key: const Key('period-prev'),
              tooltip: 'Kỳ trước',
              onPressed: () => set(p.shift(-1)),
              icon: Icon(Icons.chevron_left, color: fg),
            ),
            Expanded(
              child: InkWell(
                key: const Key('period-pick'),
                borderRadius: BorderRadius.circular(10),
                onTap: pick,
                child: Padding(
                  padding: const EdgeInsets.symmetric(vertical: 8),
                  child: Row(
                    mainAxisAlignment: MainAxisAlignment.center,
                    children: [
                      Icon(Icons.event, size: 18, color: fg),
                      const SizedBox(width: 6),
                      Flexible(
                        child: Text(
                          p.label,
                          overflow: TextOverflow.ellipsis,
                          style: TextStyle(color: fg, fontWeight: FontWeight.w700, fontSize: 15),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
            IconButton(
              key: const Key('period-next'),
              tooltip: 'Kỳ sau',
              onPressed: p.canNext ? () => set(p.shift(1)) : null,
              icon: Icon(Icons.chevron_right, color: p.canNext ? fg : fg.withValues(alpha: .3)),
            ),
          ],
        ),
      ],
    );
  }
}

/// Nút chọn loại kỳ (viên thuốc): nền trắng khi chọn; trên dải màu thì chữ trắng khi chưa chọn.
class _Pill extends StatelessWidget {
  const _Pill({super.key, required this.label, required this.selected, required this.onDark, required this.onTap});
  final String label;
  final bool selected;
  final bool onDark;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final bg = onDark ? (selected ? Colors.white : Colors.white.withValues(alpha: .14)) : (selected ? const Color(0xFF55692E) : cs.surfaceContainerHighest);
    final fg = onDark ? (selected ? const Color(0xFF34431A) : Colors.white) : (selected ? Colors.white : cs.onSurface);
    return Semantics(
      button: true,
      selected: selected,
      child: Material(
        color: bg,
        borderRadius: BorderRadius.circular(20),
        child: InkWell(
          borderRadius: BorderRadius.circular(20),
          onTap: onTap,
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 18, vertical: 8),
            child: Text(
              label,
              style: TextStyle(color: fg, fontWeight: FontWeight.w700),
            ),
          ),
        ),
      ),
    );
  }
}
