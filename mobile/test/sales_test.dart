import 'package:erp_mobile/features/sales/order_form_page.dart';
import 'package:erp_mobile/features/sales/sales_data.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('dòng hàng: tiền hàng, chiết khấu, thuế GTGT làm tròn như máy chủ; dữ liệu gửi đi', () {
    final l = OrderLine(item: {'id': 7, 'code': 'TP-BO'}, quantity: 3, price: 1234567, discountRate: 2.5, vatRate: 10);
    expect(l.goods, 3703701);
    expect(l.discount, 92593); // 3.703.701 × 2,5% = 92.592,525 → 92.593
    expect(l.vat, 361111); // (3.703.701 − 92.593) × 10% = 361.110,8 → 361.111
    expect(l.total, 3703701 - 92593 + 361111);
    expect(l.toJson(), {'item_id': 7, 'quantity': 3, 'unit_price': 1234567, 'discount_rate': 2.5, 'vat_rate': 10});
    final free = OrderLine(item: {'id': 8}, quantity: 2, price: 500000);
    expect(free.vat, 0);
    expect(free.toJson()['discount_rate'], isNull);
    expect(free.toJson()['vat_rate'], isNull);
  });

  test('trạng thái đơn hàng, hoá đơn điện tử; liên kết gọi / bản đồ', () {
    expect(orderStatus('open').$1, 'Đang thực hiện');
    expect(orderStatus('done').$1, 'Hoàn thành');
    expect(einvoiceStatus('accepted').$1, 'Đã có mã CQT');
    expect(einvoiceLive('issued'), isTrue);
    expect(einvoiceLive('external'), isFalse); // xuất ngoài phần mềm — không gửi lại từ ERP
    expect(telUri('0903 123.456').toString(), 'tel:0903123456');
    expect(mapsUri('12 Nguyễn Huệ, Q.1').queryParameters['query'], '12 Nguyễn Huệ, Q.1');
  });
}
