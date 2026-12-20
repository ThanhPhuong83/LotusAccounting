import 'package:erp_mobile/core/format.dart';
import 'package:erp_mobile/core/session.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';

void main() {
  setUpAll(() => initializeDateFormatting('vi_VN'));

  test('định dạng tiền, số lượng, ngày kiểu Việt Nam', () {
    expect(money(1234000), '1.234.000');
    expect(moneyVnd('2500000.0'), '2.500.000 đ');
    expect(qty(12.5), '12,5');
    expect(date('2026-12-20T00:00:00'), '20/12/2026');
    expect(statusName('submitted'), 'Chờ duyệt');
    expect(docTypeName('cash_request', 'payment'), 'Đề nghị chi');
  });

  test('phiên đăng nhập: một đơn vị thì chọn sẵn, quyền quản trị đủ mọi quyền', () {
    final s = Session.fromLogin({
      'token': 't',
      'expires': '2026-12-21T00:00:00Z',
      'user': {'id': 5, 'username': 'kt', 'full_name': 'Kế toán', 'is_admin': false, 'permissions': ['voucher.view']},
      'companies': [
        {'id': 3, 'code': '01', 'name': 'Công ty A'},
      ],
    });
    expect(s.companyId, 3);
    expect(s.can(Perm.voucherView), isTrue);
    expect(s.can(Perm.reportView), isFalse);
    final back = Session.fromJson(s.toJson());
    expect(back.company?.name, 'Công ty A');
    final multi = Session.fromLogin({
      'token': 't', 'expires': '2026-12-21T00:00:00Z',
      'user': {'id': 1, 'username': 'admin', 'is_admin': true},
      'companies': [{'id': 1, 'code': '01', 'name': 'A'}, {'id': 2, 'code': '02', 'name': 'B'}],
    }, keepCompany: 2);
    expect(multi.companyId, 2);
    expect(multi.can(Perm.reportView), isTrue);
  });
}
