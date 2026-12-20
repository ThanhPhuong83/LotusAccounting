import 'package:flutter_riverpod/legacy.dart';
import 'package:intl/intl.dart';

/// Loại kỳ báo cáo nhanh.
enum PeriodKind { day, week, month, quarter, year }

/// Kỳ báo cáo: từ ngày – đến ngày. Kỳ chứa hôm nay thì "đến ngày" là hôm nay (không xem trước ngày tương lai — tuổi nợ, tồn quỹ tính tới hôm nay).
class ReportPeriod {
  const ReportPeriod(this.kind, this.start, this.end);

  final PeriodKind kind;

  /// Ngày đầu kỳ / ngày cuối kỳ (trọn kỳ).
  final DateTime start;
  final DateTime end;

  factory ReportPeriod.of(PeriodKind kind, DateTime at) {
    final d = DateTime(at.year, at.month, at.day);
    return switch (kind) {
      PeriodKind.day => ReportPeriod(kind, d, d),
      PeriodKind.week => ReportPeriod(kind, d.subtract(Duration(days: d.weekday - 1)), d.add(Duration(days: 7 - d.weekday))),
      PeriodKind.month => ReportPeriod(kind, DateTime(d.year, d.month), DateTime(d.year, d.month + 1, 0)),
      PeriodKind.quarter => ReportPeriod(kind, DateTime(d.year, (d.month - 1) ~/ 3 * 3 + 1), DateTime(d.year, (d.month - 1) ~/ 3 * 3 + 4, 0)),
      PeriodKind.year => ReportPeriod(kind, DateTime(d.year), DateTime(d.year, 12, 31)),
    };
  }

  static DateTime get _today {
    final n = DateTime.now();
    return DateTime(n.year, n.month, n.day);
  }

  /// Ngày đầu / cuối gửi máy chủ.
  DateTime get from => start;
  DateTime get to => end.isAfter(_today) ? (start.isAfter(_today) ? start : _today) : end;

  bool get isCurrent => !_today.isBefore(start) && !_today.isAfter(end);
  bool get canNext => end.isBefore(_today);

  /// Kỳ trước / sau cùng loại.
  ReportPeriod shift(int n) => switch (kind) {
    PeriodKind.day => ReportPeriod.of(kind, start.add(Duration(days: n))),
    PeriodKind.week => ReportPeriod.of(kind, start.add(Duration(days: 7 * n))),
    PeriodKind.month => ReportPeriod.of(kind, DateTime(start.year, start.month + n)),
    PeriodKind.quarter => ReportPeriod.of(kind, DateTime(start.year, start.month + 3 * n)),
    PeriodKind.year => ReportPeriod.of(kind, DateTime(start.year + n)),
  };

  int get days => end.difference(start).inDays + 1;

  String get label {
    final dm = DateFormat('dd/MM');
    final dmy = DateFormat('dd/MM/yyyy');
    return switch (kind) {
      PeriodKind.day => start == _today ? 'Hôm nay, ${dmy.format(start)}' : dmy.format(start),
      PeriodKind.week => 'Tuần ${dm.format(start)} – ${dmy.format(end)}',
      PeriodKind.month => 'Tháng ${start.month}/${start.year}',
      PeriodKind.quarter => 'Quý ${(start.month - 1) ~/ 3 + 1}/${start.year}',
      PeriodKind.year => 'Năm ${start.year}',
    };
  }

  /// Khoá truy vấn (from|to) — cùng khoá dùng lại dữ liệu đã tải.
  String get key => '${from.toIso8601String().substring(0, 10)}|${to.toIso8601String().substring(0, 10)}';

  @override
  bool operator ==(Object other) => other is ReportPeriod && other.kind == kind && other.start == start;

  @override
  int get hashCode => Object.hash(kind, start);
}

const periodKindNames = {PeriodKind.day: 'Ngày', PeriodKind.week: 'Tuần', PeriodKind.month: 'Tháng', PeriodKind.quarter: 'Quý', PeriodKind.year: 'Năm'};

/// Kỳ đang xem — dùng chung cho thẻ Báo cáo và các màn chi tiết.
final reportPeriodProvider = StateProvider<ReportPeriod>((ref) => ReportPeriod.of(PeriodKind.month, DateTime.now()));
