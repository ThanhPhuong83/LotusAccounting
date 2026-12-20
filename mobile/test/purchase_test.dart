import 'package:erp_mobile/core/session.dart';
import 'package:erp_mobile/features/purchase/advances_page.dart';
import 'package:erp_mobile/features/sales/sales_data.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';

class _Signed extends SessionController {
  @override
  Session? build() => Session(
    token: 't',
    expires: DateTime(2100),
    userId: 9,
    username: 'nv',
    fullName: 'Nhân viên',
    isAdmin: false,
    perms: const {Perm.voucherView, Perm.voucherEdit},
    companies: const [],
    companyId: 1,
  );
}

void main() {
  setUpAll(() => initializeDateFormatting('vi_VN'));

  Widget app(Widget child, [List overrides = const []]) => ProviderScope(
    overrides: [sessionProvider.overrideWith(_Signed.new), ...overrides],
    child: MaterialApp(
      home: Scaffold(body: SingleChildScrollView(child: child)),
    ),
  );

  testWidgets('tiến độ theo loại đơn: đề nghị mua đã đặt mua, đơn mua đã nhận hoá đơn', (t) async {
    await t.pumpWidget(
      app(
        Column(
          children: [
            OrderTile(
              o: const {
                'kind': 'PR',
                'status': 'open',
                'order_no': 'PR1',
                'partner_name': 'Lan',
                'order_date': '2026-12-01',
                'delivery_date': '2026-12-15',
                'ordered_qty': 10,
                'purchased_qty': 4,
                'purchase_orders': 'PO7',
                'total_amount': 0,
              },
              onTap: () {},
            ),
            OrderTile(
              o: const {
                'kind': 'PO',
                'status': 'open',
                'order_no': 'PO7',
                'partner_name': 'NCC',
                'order_date': '2026-12-02',
                'request_no': 'PR1',
                'ordered_qty': 4,
                'invoiced_qty': 1,
                'delivered_qty': 3,
                'total_amount': 100,
              },
              onTap: () {},
            ),
          ],
        ),
      ),
    );
    expect(find.text('Đã đặt mua'), findsOneWidget);
    expect(find.text('40%'), findsOneWidget);
    expect(find.textContaining('cần 15/12/2026'), findsOneWidget);
    expect(find.textContaining('đơn mua PO7'), findsOneWidget);
    expect(find.text('Đã nhận hoá đơn'), findsOneWidget);
    expect(find.text('25%'), findsOneWidget);
    expect(find.textContaining('theo PR1'), findsOneWidget);
    expect(find.text('Đã giao'), findsNothing); // đơn mua không có tiến độ giao như đơn bán
  });

  testWidgets('tạm ứng của tôi: tổng còn phải hoàn ứng, quá hạn, từng khoản, đề nghị', (t) async {
    await t.binding.setSurfaceSize(const Size(390, 1400));
    final data = {
      'people': [
        {
          'partner_id': 6,
          'partner_name': 'Nguyễn Thị Lan',
          'balance': 5000000,
          'overdue': 3000000,
          'docs': [
            {
              'voucher_id': 1,
              'voucher_type': 'PC',
              'doc_no': 'PC01',
              'doc_date': '2026-10-15',
              'due_date': '2026-11-14',
              'amount': 3000000,
              'remaining': 3000000,
              'days_overdue': 36,
            },
            {
              'voucher_id': 2,
              'voucher_type': 'PC',
              'doc_no': 'PC02',
              'doc_date': '2026-12-10',
              'due_date': '2027-01-09',
              'amount': 2500000,
              'remaining': 2000000,
              'days_overdue': 0,
            },
          ],
        },
      ],
      'requests': [
        {
          'id': 9,
          'request_no': 'DNC05',
          'request_date': '2026-12-20',
          'amount': 5000000,
          'status': 'submitted',
          'partner_name': 'Nguyễn Thị Lan',
          'reason': 'Công tác',
        },
      ],
    };
    await t.pumpWidget(
      ProviderScope(
        overrides: [sessionProvider.overrideWith(_Signed.new), myAdvancesProvider.overrideWith((ref) async => data)],
        child: const MaterialApp(home: AdvancesPage()),
      ),
    );
    await t.pumpAndSettle();
    expect(find.text('5.000.000 đ'), findsWidgets);
    expect(find.text('3.000.000 đ'), findsWidgets);
    expect(find.text('Quá hạn 36 ngày'), findsOneWidget);
    expect(find.text('Trong hạn'), findsOneWidget);
    expect(find.text('Tạm ứng 2.500.000 đ'), findsOneWidget); // đã hoàn một phần
    expect(find.textContaining('DNC05'), findsOneWidget);
    expect(find.text('Đề nghị tạm ứng'), findsOneWidget); // nút lập đề nghị (có quyền lập chứng từ)
  });

  testWidgets('tạm ứng của tôi: chưa có dữ liệu', (t) async {
    await t.pumpWidget(
      ProviderScope(
        overrides: [
          sessionProvider.overrideWith(_Signed.new),
          myAdvancesProvider.overrideWith((ref) async => {'people': [], 'requests': []}),
        ],
        child: const MaterialApp(home: AdvancesPage()),
      ),
    );
    await t.pumpAndSettle();
    expect(find.text('Không có khoản tạm ứng nào còn phải hoàn ứng.'), findsOneWidget);
    expect(find.text('Chưa lập đề nghị tạm ứng nào.'), findsOneWidget);
  });
}
