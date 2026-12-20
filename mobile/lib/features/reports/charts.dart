import 'dart:math' as math;

import 'package:flutter/material.dart';

/// Một cột (hoặc cặp cột) của biểu đồ.
class ChartBar {
  const ChartBar(this.label, this.a, [this.b]);
  final String label;
  final num a;
  final num? b;
}

/// Biểu đồ cột đứng (một hoặc hai chuỗi). Chạm cột để chọn — [detail] vẽ số liệu cột đang chọn phía trên.
/// Nhiều cột thì cuộn ngang, mặc định đứng ở cột mới nhất.
class BarChart extends StatefulWidget {
  const BarChart({super.key, required this.bars, required this.colorA, this.colorB, this.height = 150, required this.detail});
  final List<ChartBar> bars;
  final Color colorA;
  final Color? colorB;
  final double height;
  final Widget Function(ChartBar bar) detail;

  @override
  State<BarChart> createState() => _BarChartState();
}

class _BarChartState extends State<BarChart> {
  int? _sel;

  /// Mặc định chọn cột mới nhất có số liệu.
  static int _lastWithData(List<ChartBar> bars) {
    for (var i = bars.length - 1; i >= 0; i--) {
      if (bars[i].a != 0 || (bars[i].b ?? 0) != 0) return i;
    }
    return bars.length - 1;
  }

  @override
  void didUpdateWidget(BarChart old) {
    super.didUpdateWidget(old);
    if (old.bars.length != widget.bars.length) _sel = null;
  }

  @override
  Widget build(BuildContext context) {
    final bars = widget.bars;
    if (bars.isEmpty) return const SizedBox.shrink();
    final sel = (_sel ?? _lastWithData(bars)).clamp(0, bars.length - 1);
    final maxV = bars.fold<num>(1, (m, x) => math.max(m, math.max(x.a.abs(), (x.b ?? 0).abs())));
    final two = widget.colorB != null;
    final tt = Theme.of(context).textTheme;
    final cs = Theme.of(context).colorScheme;
    return LayoutBuilder(
      builder: (context, k) {
        final groupW = math.max(38.0, k.maxWidth / bars.length);
        final scroll = groupW * bars.length > k.maxWidth + 1;
        final barW = math.min(two ? 12.0 : 18.0, groupW * (two ? .32 : .55));
        Widget bar(num v, Color c, bool on) => Container(
          width: barW,
          height: math.max(2, (widget.height - 22) * (v.abs() / maxV)).toDouble(),
          decoration: BoxDecoration(
            color: v < 0 ? cs.error : (on ? c : c.withValues(alpha: .55)),
            borderRadius: const BorderRadius.vertical(top: Radius.circular(4)),
          ),
        );
        final row = Row(
          crossAxisAlignment: CrossAxisAlignment.end,
          children: [
            for (var i = 0; i < bars.length; i++)
              GestureDetector(
                behavior: HitTestBehavior.opaque,
                onTap: () => setState(() => _sel = i),
                child: SizedBox(
                  width: groupW,
                  height: widget.height,
                  child: Column(
                    mainAxisAlignment: MainAxisAlignment.end,
                    children: [
                      Row(
                        mainAxisAlignment: MainAxisAlignment.center,
                        crossAxisAlignment: CrossAxisAlignment.end,
                        children: [
                          bar(bars[i].a, widget.colorA, i == sel),
                          if (two) ...[const SizedBox(width: 2), bar(bars[i].b ?? 0, widget.colorB!, i == sel)],
                        ],
                      ),
                      const SizedBox(height: 4),
                      Text(
                        bars[i].label,
                        maxLines: 1,
                        style: tt.labelSmall?.copyWith(
                          fontWeight: i == sel ? FontWeight.w800 : FontWeight.w400,
                          color: i == sel ? cs.onSurface : cs.onSurfaceVariant,
                        ),
                      ),
                    ],
                  ),
                ),
              ),
          ],
        );
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            widget.detail(bars[sel]),
            const SizedBox(height: 12),
            scroll ? SingleChildScrollView(scrollDirection: Axis.horizontal, reverse: true, child: row) : row,
          ],
        );
      },
    );
  }
}

/// Thanh ngang tỉ trọng (top khách hàng / mặt hàng).
class ShareBar extends StatelessWidget {
  const ShareBar(this.fraction, {super.key, required this.color});
  final double fraction;
  final Color color;

  @override
  Widget build(BuildContext context) => ClipRRect(
    borderRadius: BorderRadius.circular(4),
    child: LinearProgressIndicator(
      value: fraction.isFinite ? fraction.clamp(0, 1).toDouble() : 0,
      minHeight: 6,
      color: color,
      backgroundColor: color.withValues(alpha: .12),
    ),
  );
}

/// Thanh ngang xếp chồng (tuổi nợ: chưa đến hạn → quá hạn lâu).
class StackBar extends StatelessWidget {
  const StackBar(this.parts, {super.key, this.height = 10});
  final List<(num, Color)> parts;
  final double height;

  @override
  Widget build(BuildContext context) {
    final total = parts.fold<num>(0, (s, p) => s + math.max(0, p.$1));
    if (total <= 0) {
      return Container(
        height: height,
        decoration: BoxDecoration(color: Theme.of(context).colorScheme.surfaceContainerHighest, borderRadius: BorderRadius.circular(5)),
      );
    }
    return ClipRRect(
      borderRadius: BorderRadius.circular(5),
      child: SizedBox(
        height: height,
        child: Row(
          children: [
            for (final p in parts)
              if (p.$1 > 0)
                Expanded(
                  flex: math.max(1, (p.$1 / total * 1000).round()),
                  child: ColoredBox(color: p.$2),
                ),
          ],
        ),
      ),
    );
  }
}

/// Chú thích màu.
Widget legend(BuildContext context, Color c, String t) => Row(
  mainAxisSize: MainAxisSize.min,
  children: [
    Container(
      width: 10,
      height: 10,
      decoration: BoxDecoration(color: c, borderRadius: BorderRadius.circular(3)),
    ),
    const SizedBox(width: 6),
    Text(t, style: Theme.of(context).textTheme.bodySmall),
  ],
);

/// Màu 6 nhóm tuổi nợ: chưa đến hạn, 1–30, 31–60, 61–90, 91–180, trên 180 ngày.
const agingColors = [Color(0xFF7FA650), Color(0xFFF2C14E), Color(0xFFE9963E), Color(0xFFDB6B30), Color(0xFFC0392B), Color(0xFF7B1E14)];
