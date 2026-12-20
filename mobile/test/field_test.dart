import 'package:erp_mobile/core/session.dart';
import 'package:erp_mobile/features/field/field_apps.dart';
import 'package:erp_mobile/features/hub/registry.dart';
import 'package:flutter_test/flutter_test.dart';

Session _s(Set<String> perms) =>
    Session(token: 't', expires: DateTime(2100), userId: 1, username: 'u', fullName: 'U', isAdmin: false, perms: perms, companies: const [], companyId: 1);

void main() {
  test('ẩn theo phân hệ đơn vị đã tắt: cùng quy tắc screenHidden của web', () {
    expect(screenHidden(null, 'sales/dms-setup'), isFalse);
    final scope = {
      'hidden_screens': ['inventory/', 'costing/shopfloor'],
      'shown_screens': ['inventory/wms-setup'],
    };
    expect(screenHidden(scope, 'costing/shopfloor'), isTrue); // đúng mã màn
    expect(screenHidden(scope, 'inventory/stock'), isTrue); // cả nhóm "inventory/"
    expect(screenHidden(scope, 'inventory/wms-setup'), isFalse); // ngoại lệ được hiện
    expect(screenHidden(scope, 'sales/dms-setup'), isFalse);
  });

  test('nhóm Hiện trường: bán hàng theo quyền dms.field / dms.deliver; kho, xưởng cho người xem chứng từ', () {
    AppFeature f(String id) => appFeatures.firstWhere((x) => x.id == id);
    expect(f('field-ban').visible(_s({Perm.voucherView})), isFalse);
    expect(f('field-ban').visible(_s({Perm.dmsField})), isTrue);
    expect(f('field-ban').visible(_s({Perm.dmsDeliver})), isTrue);
    expect(f('field-kho').visible(_s({Perm.voucherView})), isTrue);
    expect(f('field-xuong').visible(_s({})), isFalse);
    expect(f('field-ban').screen, 'sales/dms-setup');
    // Chỉ trang bán hàng dùng phiên người dùng; kho / xưởng gắn mã máy, mã trạm.
    expect(fieldApps['ban']!.session, isTrue);
    expect(fieldApps['kho']!.session, isFalse);
    expect(fieldApps['xuong']!.hash, '#/xuong');
  });
}
