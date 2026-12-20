import 'package:erp_mobile/features/reports/period.dart';
import 'package:erp_mobile/features/reports/report_detail_pages.dart';
import 'package:erp_mobile/features/reports/reports_data.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';

void main() {
  setUpAll(() => initializeDateFormatting('vi_VN'));

  test('kỳ báo cáo: tuần thứ Hai – Chủ nhật, tháng, quý, năm, lùi kỳ', () {
    final w = ReportPeriod.of(PeriodKind.week, DateTime(2025, 2, 12));
    expect(w.start, DateTime(2025, 2, 10));
    expect(w.end, DateTime(2025, 2, 16));
    final m = ReportPeriod.of(PeriodKind.month, DateTime(2025, 2, 10));
    expect((m.start, m.end), (DateTime(2025, 2, 1), DateTime(2025, 2, 28)));
    expect(m.to, DateTime(2025, 2, 28));
    expect(m.key, '2025-02-01|2025-02-28');
    expect(m.label, 'Tháng 2/2025');
    final q = ReportPeriod.of(PeriodKind.quarter, DateTime(2025, 5, 5));
    expect((q.start, q.end), (DateTime(2025, 4, 1), DateTime(2025, 6, 30)));
    expect(q.label, 'Quý 2/2025');
    expect(ReportPeriod.of(PeriodKind.month, DateTime(2025, 1, 15)).shift(-1).start, DateTime(2024, 12, 1));
    expect(ReportPeriod.of(PeriodKind.quarter, DateTime(2025, 2, 1)).shift(-1).start, DateTime(2024, 10, 1));
    expect(ReportPeriod.of(PeriodKind.year, DateTime(2025, 7, 1)).shift(1).end, DateTime(2026, 12, 31));
    // Kỳ hiện tại: đến ngày = hôm nay, không cho sang kỳ sau.
    final now = DateTime.now();
    final cur = ReportPeriod.of(PeriodKind.year, now);
    expect(cur.to, DateTime(now.year, now.month, now.day));
    expect(cur.canNext, isFalse);
  });

  Widget app(Widget child, List overrides) => ProviderScope(
    overrides: [...overrides],
    child: MaterialApp(home: child),
  );

  testWidgets('tuổi nợ phải thu: tổng, quá hạn, lọc quá hạn, tìm đối tượng', (t) async {
    await t.binding.setSurfaceSize(const Size(390, 1600));
    final data = {
      'as_of': '2025-02-28T00:00:00+07:00',
      'account': '131',
      'rows': [
        {
          'partner_id': 1,
          'partner_code': 'KH001',
          'partner_name': 'Công ty An Phát',
          'balance': 150000000,
          'advance': 0,
          'not_due': 50000000,
          'd1_30': 100000000,
          'd31_60': 0,
          'd61_90': 0,
          'd91_180': 0,
          'over_180': 0,
          'overdue': 100000000,
          'max_days_overdue': 12,
          'oldest_due': '2025-02-16T00:00:00',
        },
        {
          'partner_id': 2,
          'partner_code': 'KH002',
          'partner_name': 'Cửa hàng Bình Minh',
          'balance': 30000000,
          'advance': 0,
          'not_due': 30000000,
          'd1_30': 0,
          'd31_60': 0,
          'd61_90': 0,
          'd91_180': 0,
          'over_180': 0,
          'overdue': 0,
          'max_days_overdue': 0,
          'oldest_due': null,
        },
      ],
    };
    await t.pumpWidget(app(const DebtReportPage(account: '131'), [debtAgingProvider.overrideWith((ref, key) async => data)]));
    await t.pumpAndSettle();
    expect(find.text('Phải thu khách hàng'), findsOneWidget);
    expect(find.text('180 tr'), findsOneWidget); // tổng nợ
    expect(find.text('Công ty An Phát'), findsOneWidget);
    expect(find.text('Cửa hàng Bình Minh'), findsOneWidget);
    expect(find.textContaining('Quá hạn lâu nhất 12 ngày'), findsOneWidget);
    await t.tap(find.byKey(const Key('debt-overdue')));
    await t.pumpAndSettle();
    expect(find.text('Cửa hàng Bình Minh'), findsNothing);
    await t.tap(find.byKey(const Key('debt-overdue')));
    await t.enterText(find.byKey(const Key('debt-search')), 'bình');
    await t.pumpAndSettle();
    expect(find.text('Công ty An Phát'), findsNothing);
    expect(find.text('Cửa hàng Bình Minh'), findsOneWidget);
    expect(t.takeException(), isNull);
  });

  testWidgets('kết quả kinh doanh: đủ chỉ tiêu, kỳ này và kỳ so sánh', (t) async {
    await t.binding.setSurfaceSize(const Size(390, 1600));
    final data = {
      'title': 'Báo cáo kết quả hoạt động kinh doanh',
      'current_label': 'Kỳ này',
      'previous_label': 'Cùng kỳ năm trước',
      'lines': [
        {'code': '10', 'name': '3. Doanh thu thuần về bán hàng và cung cấp dịch vụ', 'bold': true, 'current': 2587500000, 'previous': 2250000000},
        {'code': '60', 'name': '18. Lợi nhuận sau thuế thu nhập doanh nghiệp', 'bold': true, 'current': -15000000, 'previous': 0},
      ],
      'warnings': ['Chưa kết chuyển cuối kỳ'],
    };
    await t.pumpWidget(app(const PlReportPage(), [plProvider.overrideWith((ref, key) async => data)]));
    await t.pumpAndSettle();
    expect(find.textContaining('Doanh thu thuần'), findsOneWidget);
    expect(find.text('2,59 tỷ'), findsOneWidget);
    expect(find.text('-15 tr'), findsOneWidget);
    expect(find.text('Chưa kết chuyển cuối kỳ'), findsOneWidget);
    expect(t.takeException(), isNull);
  });
}
